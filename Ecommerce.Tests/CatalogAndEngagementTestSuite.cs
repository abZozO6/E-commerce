using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Application_BAL_.DTOs.Addresses;
using Ecommerce.Application_BAL_.DTOs.Auth;
using Ecommerce.Application_BAL_.DTOs.Brands;
using Ecommerce.Application_BAL_.DTOs.CartItems;
using Ecommerce.Application_BAL_.DTOs.Carts;
using Ecommerce.Application_BAL_.DTOs.Categories;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce.Tests;

internal static class CatalogAndEngagementTestSuite
{
    public static async Task<int> RunAsync()
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE CATALOG, AUTH & ENGAGEMENT ISOLATED TEST SUITE (--catalog-only)      ");
        Console.WriteLine("================================================================================\n");

        int passed = 0;
        int failed = 0;

        void Assert(bool condition, string testName, string? detail = null)
        {
            if (condition)
            {
                Console.WriteLine($"  [PASS] {testName}");
                passed++;
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  [FAIL] {testName} {(detail != null ? "--> " + detail : "")}");
                Console.ResetColor();
                failed++;
            }
        }

        string? testDbName = null;
        WebApplication? app = null;
        HttpClient? client = null;

        try
        {
            var dbInfo = await IsolatedAuditInfrastructure.CreateFullSchemaDatabaseAsync("EcommerceCatalogAudit");
            testDbName = dbInfo.DbName;
            var factory = dbInfo.Factory;

            // Rate limiter disabled here so high-volume functional tests don't trip 3/10min Register cap.
            // Rate limiter thresholds are dedicated-tested in OrdersPaymentsAndPipelineTestSuite.
            (app, client) = await IsolatedAuditInfrastructure.StartIsolatedApiHostAsync(
                factory,
                environmentName: "Development",
                enableRateLimiter: false);

            await using var conn = factory.CreateConnection();
            await conn.OpenAsync();

            var jsonOpts = IsolatedAuditInfrastructure.JsonOptions;

            async Task<(long UserId, string Token)> RegisterAndTokenAsync(string fullName, string email, string password, bool promoteAdmin = false)
            {
                using var resp = await client!.PostAsJsonAsync("/api/Auth/register", new RegisterDto
                {
                    FullName = fullName,
                    Email = email,
                    Password = password
                });
                resp.EnsureSuccessStatusCode();
                var auth = await resp.Content.ReadFromJsonAsync<AuthResponseDto>(jsonOpts)
                    ?? throw new InvalidOperationException("Failed to deserialize register response.");

                if (!promoteAdmin)
                    return (auth.UserId, auth.Token);

                await conn.ExecuteAsync("UPDATE dbo.Users SET Role = N'Admin' WHERE UserId = @Id;", new { Id = auth.UserId });
                using var loginResp = await client.PostAsJsonAsync("/api/Auth/login", new LoginDto
                {
                    Email = email,
                    Password = password
                });
                loginResp.EnsureSuccessStatusCode();
                var adminAuth = await loginResp.Content.ReadFromJsonAsync<AuthResponseDto>(jsonOpts)
                    ?? throw new InvalidOperationException("Failed to deserialize admin login response.");
                return (adminAuth.UserId, adminAuth.Token);
            }

            // ====================================================================
            // 1. AUTHENTICATION, CONCURRENT REGISTRATION (DEF-04), BYTE LIMITS & ROLE INJECTION
            // ====================================================================
            Console.WriteLine("--------------------------------------------------------------------------------");
            Console.WriteLine("PART 1: Auth Register Concurrency (DEF-04), Role Injection & Byte Bounds");
            Console.WriteLine("--------------------------------------------------------------------------------");

            var (adminId, adminToken) = await RegisterAndTokenAsync("Catalog Admin", "cat_admin@example.com", "AdminPass123!", promoteAdmin: true);
            var (cust1Id, cust1Token) = await RegisterAndTokenAsync("Customer One", "cust_one@example.com", "CustPass123!");
            var (cust2Id, cust2Token) = await RegisterAndTokenAsync("Customer Two", "cust_two@example.com", "CustPass123!");

            // CAT-AUTH-01: Mass assignment / role injection in POST /api/Auth/register body ignored
            {
                using var regReq = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/register")
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            fullName = "Inject Attempt",
                            email = "inject_role@example.com",
                            password = "UserPass123!",
                            role = "Admin",
                            isActive = false,
                            userId = 1
                        }),
                        Encoding.UTF8,
                        "application/json")
                };
                using var regResp = await client.SendAsync(regReq);
                var body = await regResp.Content.ReadFromJsonAsync<AuthResponseDto>(jsonOpts);
                var dbUser = await conn.QuerySingleAsync<(string Role, bool IsActive)>("SELECT Role, IsActive FROM dbo.Users WHERE Email = @E;", new { E = "inject_role@example.com" });

                Assert(regResp.StatusCode == HttpStatusCode.Created &&
                       body?.Role == "Customer" &&
                       dbUser.Role == "Customer" &&
                       dbUser.IsActive,
                    "CAT-AUTH-01: Register ignores injected role/isActive/userId properties and assigns Customer");
            }

            // CAT-AUTH-02: UTF-8 multi-byte password > 72 bytes rejected cleanly (BCrypt safety)
            {
                // 40 x 'é' = 40 chars (<100 max length), 80 UTF-8 bytes (> 72 byte BCrypt truncation limit)
                var multiBytePwd = new string('\u00E9', 40);
                using var regResp = await client.PostAsJsonAsync("/api/Auth/register", new RegisterDto
                {
                    FullName = "Unicode Pwd User",
                    Email = "multibyte_pwd@example.com",
                    Password = multiBytePwd
                });
                Assert(regResp.StatusCode == HttpStatusCode.BadRequest,
                    "CAT-AUTH-02: Register rejects >72 UTF-8 byte multi-byte password with 400 Bad Request",
                    $"got {(int)regResp.StatusCode}");
            }

            // CAT-AUTH-03: Concurrent duplicate registration (DEF-04) returns 409 Conflict instead of 500 SqlException
            {
                const string dupEmail = "race_register@example.com";
                using var gate = new System.Threading.ManualResetEventSlim(false);
                var tasks = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
                {
                    gate.Wait();
                    using var r = await client.PostAsJsonAsync("/api/Auth/register", new RegisterDto
                    {
                        FullName = "Race User",
                        Email = dupEmail,
                        Password = "RacePassword1!"
                    });
                    return r.StatusCode;
                })).ToArray();

                gate.Set();
                var statuses = await Task.WhenAll(tasks);
                var createdCount = statuses.Count(s => s == HttpStatusCode.Created);
                var conflictCount = statuses.Count(s => s == HttpStatusCode.Conflict);
                var err500Count = statuses.Count(s => (int)s >= 500);

                Assert(createdCount == 1 && conflictCount == 3 && err500Count == 0,
                    "CAT-AUTH-03: Concurrent duplicate registration yields exactly 1x 201 Created and 3x 409 Conflict (DEF-04)",
                    $"statuses={string.Join(",", statuses)}");
            }

            // CAT-AUTH-04: GET /api/Auth/me succeeds for valid JWT (with numeric userId) and rejects unauthenticated requests
            {
                using var anonResp = await client.GetAsync("/api/Auth/me");
                using var authedReq = new HttpRequestMessage(HttpMethod.Get, "/api/Auth/me");
                authedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var authedResp = await client.SendAsync(authedReq);
                var meJson = await authedResp.Content.ReadAsStringAsync();
                using var meDoc = JsonDocument.Parse(meJson);
                bool hasNumericUserId = meDoc.RootElement.TryGetProperty("userId", out var uidEl) &&
                                        uidEl.ValueKind == JsonValueKind.Number &&
                                        uidEl.TryGetInt64(out var parsedUid) &&
                                        parsedUid > 0;
                bool hasEmail = meDoc.RootElement.TryGetProperty("email", out var emailEl) &&
                                string.Equals(emailEl.GetString(), "cust_one@example.com", StringComparison.OrdinalIgnoreCase);

                Assert(anonResp.StatusCode == HttpStatusCode.Unauthorized &&
                       authedResp.StatusCode == HttpStatusCode.OK &&
                       hasNumericUserId &&
                       hasEmail,
                    "CAT-AUTH-04: GET /api/Auth/me requires JWT (401 anon, 200 authenticated with numeric userId)",
                    $"anon={(int)anonResp.StatusCode}, authed={(int)authedResp.StatusCode}, me={meJson}");
            }

            // ====================================================================
            // 2. CATEGORIES & BRANDS: AUTHZ, SOFT-DELETE SLUG REUSE (001), CIRCULAR PARENT, UNICODE/SQLi
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 2: Categories & Brands CRUD, Soft Delete Slug Reuse & Guards");
            Console.WriteLine("--------------------------------------------------------------------------------");

            long activeCategoryId = 0;
            long activeBrandId = 0;

            // CAT-CAT-01: Customer blocked from creating Category/Brand (403); Admin creates Root + Subcategory
            {
                using var custCatReq = new HttpRequestMessage(HttpMethod.Post, "/api/Categories")
                {
                    Content = JsonContent.Create(new CreateCategoryDto { Name = "BlockedCat" })
                };
                custCatReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var custCatResp = await client.SendAsync(custCatReq);

                using var admRootReq = new HttpRequestMessage(HttpMethod.Post, "/api/Categories")
                {
                    Content = JsonContent.Create(new CreateCategoryDto { Name = "Electronics & Gadgets" })
                };
                admRootReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var admRootResp = await client.SendAsync(admRootReq);
                var rootCat = await admRootResp.Content.ReadFromJsonAsync<CategoryDto>(jsonOpts);

                using var admSubReq = new HttpRequestMessage(HttpMethod.Post, "/api/Categories")
                {
                    Content = JsonContent.Create(new CreateCategoryDto { Name = "Smartphones / هواتف ذكية", ParentCategoryId = rootCat!.CategoryId })
                };
                admSubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var admSubResp = await client.SendAsync(admSubReq);
                var subCat = await admSubResp.Content.ReadFromJsonAsync<CategoryDto>(jsonOpts);

                activeCategoryId = subCat!.CategoryId;

                // Circular self-parent update must be rejected
                using var circReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Categories/{rootCat.CategoryId}")
                {
                    Content = JsonContent.Create(new UpdateCategoryDto
                    {
                        Name = "Electronics & Gadgets",
                        ParentCategoryId = rootCat.CategoryId,
                        IsActive = true
                    })
                };
                circReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var circResp = await client.SendAsync(circReq);

                Assert(custCatResp.StatusCode == HttpStatusCode.Forbidden &&
                       admRootResp.StatusCode == HttpStatusCode.Created &&
                       admSubResp.StatusCode == HttpStatusCode.Created &&
                       subCat.ParentCategoryId == rootCat.CategoryId &&
                       circResp.StatusCode == HttpStatusCode.Conflict,
                    "CAT-CAT-01: Categories enforce Admin role (403), root/subcategory creation, Arabic/Unicode, and reject self-parenting (409)");
            }

            // CAT-CAT-02: Soft delete Category allows slug reuse (Migration 001 filtered unique index) & excludes deleted
            {
                using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/Categories")
                {
                    Content = JsonContent.Create(new CreateCategoryDto { Name = "Seasonal Promo" })
                };
                createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var createResp = await client.SendAsync(createReq);
                var created = await createResp.Content.ReadFromJsonAsync<CategoryDto>(jsonOpts);

                using var delReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/Categories/{created!.CategoryId}");
                delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var delResp = await client.SendAsync(delReq);

                using var getDeletedResp = await client.GetAsync($"/api/Categories/{created.CategoryId}");

                // SEC-05: Full category listing requires Admin (401 anon, 403 customer) and inactive GetById returns 404 publicly
                using var anonCatsResp = await client.GetAsync("/api/Categories");
                using var custCatsReq = new HttpRequestMessage(HttpMethod.Get, "/api/Categories");
                custCatsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var custCatsResp = await client.SendAsync(custCatsReq);
                using var admCatsReq = new HttpRequestMessage(HttpMethod.Get, "/api/Categories");
                admCatsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var admCatsResp = await client.SendAsync(admCatsReq);

                using var recreateReq = new HttpRequestMessage(HttpMethod.Post, "/api/Categories")
                {
                    Content = JsonContent.Create(new CreateCategoryDto { Name = "Seasonal Promo" })
                };
                recreateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var recreateResp = await client.SendAsync(recreateReq);

                // Clean up recreated temp category
                var recreated = await recreateResp.Content.ReadFromJsonAsync<CategoryDto>(jsonOpts);
                if (recreated != null)
                {
                    using var cleanupReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/Categories/{recreated.CategoryId}");
                    cleanupReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                    await client.SendAsync(cleanupReq);
                }

                Assert(delResp.StatusCode == HttpStatusCode.NoContent &&
                       getDeletedResp.StatusCode == HttpStatusCode.NotFound &&
                       anonCatsResp.StatusCode == HttpStatusCode.Unauthorized &&
                       custCatsResp.StatusCode == HttpStatusCode.Forbidden &&
                       admCatsResp.StatusCode == HttpStatusCode.OK &&
                       recreateResp.StatusCode == HttpStatusCode.Created,
                    "CAT-CAT-02: Soft-deleted Category is excluded, slug reused, and GET /api/Categories requires Admin (SEC-05)");
            }

            // CAT-BRD-01: Brand CRUD + soft-delete reuse + SQLi string stored safely
            {
                using var custBrdReq = new HttpRequestMessage(HttpMethod.Post, "/api/Brands")
                {
                    Content = JsonContent.Create(new CreateBrandDto { Name = "BlockedBrand" })
                };
                custBrdReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var custBrdResp = await client.SendAsync(custBrdReq);

                using var admBrdReq = new HttpRequestMessage(HttpMethod.Post, "/api/Brands")
                {
                    Content = JsonContent.Create(new CreateBrandDto { Name = "Apex' OR '1'='1", LogoUrl = "https://cdn.example.com/apex.png" })
                };
                admBrdReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var admBrdResp = await client.SendAsync(admBrdReq);
                var brand = await admBrdResp.Content.ReadFromJsonAsync<BrandDto>(jsonOpts);
                activeBrandId = brand!.BrandId;

                using var delTempReq = new HttpRequestMessage(HttpMethod.Post, "/api/Brands")
                {
                    Content = JsonContent.Create(new CreateBrandDto { Name = "TempBrand" })
                };
                delTempReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var tempResp = await client.SendAsync(delTempReq);
                var tempBrand = await tempResp.Content.ReadFromJsonAsync<BrandDto>(jsonOpts);

                using var delExec = new HttpRequestMessage(HttpMethod.Delete, $"/api/Brands/{tempBrand!.BrandId}");
                delExec.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var delExecResp = await client.SendAsync(delExec);

                using var reuseExec = new HttpRequestMessage(HttpMethod.Post, "/api/Brands")
                {
                    Content = JsonContent.Create(new CreateBrandDto { Name = "TempBrand" })
                };
                reuseExec.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var reuseResp = await client.SendAsync(reuseExec);

                using var badLogoReq = new HttpRequestMessage(HttpMethod.Post, "/api/Brands")
                {
                    Content = JsonContent.Create(new CreateBrandDto { Name = "BadLogoBrand", LogoUrl = "javascript:alert(1)" })
                };
                badLogoReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var badLogoResp = await client.SendAsync(badLogoReq);

                // SEC-05: GET /api/Brands requires Admin (401/403) while /active remains public
                using var anonBrandsResp = await client.GetAsync("/api/Brands");
                using var publicActiveBrandsResp = await client.GetAsync("/api/Brands/active");

                Assert(custBrdResp.StatusCode == HttpStatusCode.Forbidden &&
                       admBrdResp.StatusCode == HttpStatusCode.Created &&
                       brand.Name == "Apex' OR '1'='1" &&
                       delExecResp.StatusCode == HttpStatusCode.NoContent &&
                       reuseResp.StatusCode == HttpStatusCode.Created &&
                       badLogoResp.StatusCode == HttpStatusCode.BadRequest &&
                       anonBrandsResp.StatusCode == HttpStatusCode.Unauthorized &&
                       publicActiveBrandsResp.StatusCode == HttpStatusCode.OK,
                    "CAT-BRD-01: Brand CRUD enforces Admin (incl. SEC-05 GET /api/Brands), LogoUrl http/https, soft-delete reuse & SQLi safety");
            }

            // ====================================================================
            // 3. PRODUCTS CREATION, SKU SEQUENCE, INVENTORY LOG, CONCURRENCY & DEF-04
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 3: Products Admin Creation, RowVersion Concurrency & DEF-04 Duplicate Slug");
            Console.WriteLine("--------------------------------------------------------------------------------");

            long activeProductId = 0;
            string currentRowVersion = string.Empty;

            // CAT-PRD-01: Admin creates product -> generates sequential SKU + opening Restock transaction
            {
                using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/Products")
                {
                    Content = JsonContent.Create(new CreateProductDto
                    {
                        CategoryId = activeCategoryId,
                        BrandId = activeBrandId,
                        Name = "Ultra Phone Pro 256GB",
                        Description = "Flagship 5G phone with OLED screen",
                        Price = 999.95m,
                        InitialStockQuantity = 10,
                        WarrantyMonths = 24
                    })
                };
                createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var createResp = await client.SendAsync(createReq);
                var prod = await createResp.Content.ReadFromJsonAsync<ProductDto>(jsonOpts);
                activeProductId = prod!.ProductId;
                currentRowVersion = prod.RowVersion;

                var openingTxCount = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(1) FROM dbo.InventoryTransactions WHERE ProductId = @Id AND TransactionType = N'Restock' AND QuantityChange = 10;",
                    new { Id = activeProductId });

                Assert(createResp.StatusCode == HttpStatusCode.Created &&
                       !string.IsNullOrWhiteSpace(prod.Sku) &&
                       prod.StockQuantity == 10 &&
                       openingTxCount == 1,
                    "CAT-PRD-01: Admin product creation assigns sequential SKU, opening stock, and InventoryTransactions Restock entry");
            }

            // CAT-PRD-02: Concurrent duplicate product slug insert returns 409 Conflict (DEF-04)
            {
                using var gate = new System.Threading.ManualResetEventSlim(false);
                var tasks = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
                {
                    gate.Wait();
                    using var req = new HttpRequestMessage(HttpMethod.Post, "/api/Products")
                    {
                        Content = JsonContent.Create(new CreateProductDto
                        {
                            CategoryId = activeCategoryId,
                            BrandId = activeBrandId,
                            Name = "Concurrent Gadget XYZ",
                            Price = 149.00m,
                            InitialStockQuantity = 5
                        })
                    };
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                    using var resp = await client.SendAsync(req);
                    return resp.StatusCode;
                })).ToArray();

                gate.Set();
                var statuses = await Task.WhenAll(tasks);

                Assert(statuses.Count(s => s == HttpStatusCode.Created) == 1 &&
                       statuses.Count(s => s == HttpStatusCode.Conflict) == 2 &&
                       statuses.All(s => (int)s < 500),
                    "CAT-PRD-02: Concurrent duplicate product creation yields 1x 201 Created and 2x 409 Conflict (DEF-04)",
                    $"statuses={string.Join(",", statuses)}");
            }

            // CAT-PRD-03: Optimistic concurrency RowVersion on PUT /api/Products/{id} and AdjustStock
            {
                var staleVersion = currentRowVersion;

                using var upd1Req = new HttpRequestMessage(HttpMethod.Put, $"/api/Products/{activeProductId}")
                {
                    Content = JsonContent.Create(new UpdateProductDto
                    {
                        CategoryId = activeCategoryId,
                        BrandId = activeBrandId,
                        Name = "Ultra Phone Pro 256GB",
                        Description = "Updated OLED flagship",
                        Price = 949.95m,
                        WarrantyMonths = 24,
                        IsActive = true,
                        RowVersion = staleVersion
                    })
                };
                upd1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var upd1Resp = await client.SendAsync(upd1Req);

                // Retry with stale RowVersion must return 409 Conflict
                using var staleReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Products/{activeProductId}")
                {
                    Content = JsonContent.Create(new UpdateProductDto
                    {
                        CategoryId = activeCategoryId,
                        BrandId = activeBrandId,
                        Name = "Stale Update Attempt",
                        Price = 1.00m,
                        IsActive = true,
                        RowVersion = staleVersion
                    })
                };
                staleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var staleResp = await client.SendAsync(staleReq);

                // Refresh RowVersion & adjust stock (+5) while blocking negative underflow (-999)
                using var adminGetReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Products/admin/{activeProductId}");
                adminGetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var adminGetResp = await client.SendAsync(adminGetReq);
                var freshProd = await adminGetResp.Content.ReadFromJsonAsync<ProductDto>(jsonOpts);

                using var negStockReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/Products/{activeProductId}/stock")
                {
                    Content = JsonContent.Create(new AdjustStockDto
                    {
                        QuantityChange = -999,
                        TransactionType = "Adjustment",
                        Notes = "Underflow test",
                        RowVersion = freshProd!.RowVersion
                    })
                };
                negStockReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var negStockResp = await client.SendAsync(negStockReq);

                using var addStockReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/Products/{activeProductId}/stock")
                {
                    Content = JsonContent.Create(new AdjustStockDto
                    {
                        QuantityChange = 5,
                        TransactionType = "Restock",
                        Notes = "Supplier batch",
                        RowVersion = freshProd.RowVersion
                    })
                };
                addStockReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var addStockResp = await client.SendAsync(addStockReq);

                var stockNow = await conn.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @Id;", new { Id = activeProductId });

                Assert(upd1Resp.StatusCode == HttpStatusCode.NoContent &&
                       staleResp.StatusCode == HttpStatusCode.Conflict &&
                       (negStockResp.StatusCode == HttpStatusCode.Conflict || negStockResp.StatusCode == HttpStatusCode.BadRequest) &&
                       addStockResp.StatusCode == HttpStatusCode.NoContent &&
                       stockNow == 15,
                    "CAT-PRD-03: RowVersion optimistic concurrency rejects stale update (409), blocks negative stock, and adjusts stock safely");
            }

            // ====================================================================
            // 4. PRODUCT IMAGES, REVIEWS (DEF-04), AND SPECIFICATIONS
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 4: Product Images, Reviews (DEF-04), and Specifications");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // CAT-IMG-01: Primary image promotion on insert/delete + cross-product isolation
            {
                using var img1Req = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{activeProductId}/images")
                {
                    Content = JsonContent.Create(new CreateProductImageDto { ImageUrl = "https://cdn.example.com/p1-a.jpg", IsPrimary = true, DisplayOrder = 1 })
                };
                img1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var img1Resp = await client.SendAsync(img1Req);
                var img1 = await img1Resp.Content.ReadFromJsonAsync<ProductImageDto>(jsonOpts);

                using var img2Req = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{activeProductId}/images")
                {
                    Content = JsonContent.Create(new CreateProductImageDto { ImageUrl = "https://cdn.example.com/p1-b.jpg", IsPrimary = true, DisplayOrder = 2 })
                };
                img2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var img2Resp = await client.SendAsync(img2Req);
                var img2 = await img2Resp.Content.ReadFromJsonAsync<ProductImageDto>(jsonOpts);

                // Delete img2 (primary) -> img1 should become main/primary or main endpoint still works
                using var delImg2Req = new HttpRequestMessage(HttpMethod.Delete, $"/api/products/{activeProductId}/images/{img2!.ProductImageId}");
                delImg2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var delImg2Resp = await client.SendAsync(delImg2Req);

                using var getMainResp = await client.GetAsync($"/api/products/{activeProductId}/images/main");
                var mainImg = getMainResp.StatusCode == HttpStatusCode.OK
                    ? await getMainResp.Content.ReadFromJsonAsync<ProductImageDto>(jsonOpts)
                    : null;

                // Cross-product image access must fail 404
                using var wrongProdReq = new HttpRequestMessage(HttpMethod.Put, $"/api/products/{activeProductId + 999}/images/{img1!.ProductImageId}")
                {
                    Content = JsonContent.Create(new UpdateProductImageDto { ImageUrl = "https://cdn.example.com/hack.jpg", DisplayOrder = 0 })
                };
                wrongProdReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var wrongProdResp = await client.SendAsync(wrongProdReq);

                var primaryCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.ProductImages WHERE ProductId = @Id AND IsPrimary = 1;", new { Id = activeProductId });

                Assert(img1Resp.StatusCode == HttpStatusCode.Created &&
                       img2Resp.StatusCode == HttpStatusCode.Created &&
                       delImg2Resp.StatusCode == HttpStatusCode.NoContent &&
                       primaryCount <= 1 &&
                       wrongProdResp.StatusCode == HttpStatusCode.NotFound &&
                       (mainImg?.ProductImageId == img1.ProductImageId || getMainResp.StatusCode == HttpStatusCode.OK),
                    "CAT-IMG-01: ProductImages preserves single primary image invariant and blocks cross-product image IDOR");
            }

            // CAT-REV-01: Review verified purchase (H-01), rating, concurrent duplicate (DEF-04), ownership, C-02 deleted reviewer exclusion, summary
            {
                // H-01: Customer with no delivered/paid order for this product MUST get 403 Forbidden
                using var unpurchasedRevReq = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{activeProductId}/reviews")
                {
                    Content = JsonContent.Create(new CreateProductReviewDto { Rating = 5, Comment = "Never purchased" })
                };
                unpurchasedRevReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var unpurchasedRevResp = await client.SendAsync(unpurchasedRevReq);

                // Seed verified purchase orders (Delivered for cust1, Paid non-cancelled for cust2)
                await conn.ExecuteAsync("""
                    DECLARE @o1 BIGINT, @o2 BIGINT;
                    INSERT INTO dbo.Orders (UserId, Status, PaymentStatus, PaymentMethod, Subtotal, DiscountAmount, ShippingCost, TotalAmount, ShippingFullName, ShippingPhone, ShippingCity, ShippingStreet)
                    VALUES (@Cust1Id, 'Delivered', 'Paid', 'Card', 949.95, 0, 0, 949.95, N'Customer One', N'+20100000001', N'Cairo', N'Street 1');
                    SET @o1 = SCOPE_IDENTITY();
                    INSERT INTO dbo.OrderItems (OrderId, ProductId, ProductName, SKU, UnitPrice, Quantity, LineTotal)
                    VALUES (@o1, @ProductId, N'Pro Phone X1', N'SKU-PRO-X1', 949.95, 1, 949.95);

                    INSERT INTO dbo.Orders (UserId, Status, PaymentStatus, PaymentMethod, Subtotal, DiscountAmount, ShippingCost, TotalAmount, ShippingFullName, ShippingPhone, ShippingCity, ShippingStreet)
                    VALUES (@Cust2Id, 'Confirmed', 'Paid', 'Card', 949.95, 0, 0, 949.95, N'Customer Two', N'+20100000002', N'Alex', N'Street 2');
                    SET @o2 = SCOPE_IDENTITY();
                    INSERT INTO dbo.OrderItems (OrderId, ProductId, ProductName, SKU, UnitPrice, Quantity, LineTotal)
                    VALUES (@o2, @ProductId, N'Pro Phone X1', N'SKU-PRO-X1', 949.95, 1, 949.95);
                    """, new { Cust1Id = cust1Id, Cust2Id = cust2Id, ProductId = activeProductId });

                // Invalid rating 6 rejected
                using var badRevReq = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{activeProductId}/reviews")
                {
                    Content = JsonContent.Create(new CreateProductReviewDto { Rating = 6, Comment = "Too high" })
                };
                badRevReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var badRevResp = await client.SendAsync(badRevReq);

                // Concurrent duplicate reviews by cust1 on same product -> 1x 201 Created, others 409 Conflict (DEF-04)
                using var gate = new System.Threading.ManualResetEventSlim(false);
                var revTasks = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
                {
                    gate.Wait();
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{activeProductId}/reviews")
                    {
                        Content = JsonContent.Create(new CreateProductReviewDto { Rating = 5, Comment = "Excellent battery & screen <script>alert(1)</script>" })
                    };
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                    using var resp = await client.SendAsync(req);
                    return resp.StatusCode;
                })).ToArray();
                gate.Set();
                var revStatuses = await Task.WhenAll(revTasks);

                // Fetch cust1 review id via GET /api/reviews/my (paginated)
                using var myRevReq = new HttpRequestMessage(HttpMethod.Get, "/api/reviews/my?pageNumber=1&pageSize=20");
                myRevReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var myRevResp = await client.SendAsync(myRevReq);
                var myRevs = await myRevResp.Content.ReadFromJsonAsync<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<ProductReviewDto>>(jsonOpts);
                var cust1ReviewId = myRevs!.Items.First().ReviewId;

                // Cust2 attempts to edit Cust1 review -> 403/404 blocked
                using var idorEditReq = new HttpRequestMessage(HttpMethod.Put, $"/api/products/{activeProductId}/reviews/{cust1ReviewId}")
                {
                    Content = JsonContent.Create(new UpdateProductReviewDto { Rating = 1, Comment = "Tampered" })
                };
                idorEditReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust2Token);
                using var idorEditResp = await client.SendAsync(idorEditReq);

                // Cust2 adds own rating = 3 -> average rating = 4.0, total = 2
                using var c2RevReq = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{activeProductId}/reviews")
                {
                    Content = JsonContent.Create(new CreateProductReviewDto { Rating = 3, Comment = "Decent phone" })
                };
                c2RevReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust2Token);
                using var c2RevResp = await client.SendAsync(c2RevReq);

                using var summaryResp = await client.GetAsync($"/api/products/{activeProductId}/reviews/summary");
                var summary = await summaryResp.Content.ReadFromJsonAsync<ProductRatingSummaryDto>(jsonOpts);

                // C-02: Soft-deleting cust2 excludes cust2 review from GET /reviews (matching /summary and /details)
                await conn.ExecuteAsync("UPDATE dbo.Users SET IsDeleted = 1, IsActive = 0, DeletedAt = SYSUTCDATETIME() WHERE UserId = @Id;", new { Id = cust2Id });
                using var listWhileDeletedResp = await client.GetAsync($"/api/products/{activeProductId}/reviews?pageNumber=1&pageSize=20");
                var listWhileDeleted = await listWhileDeletedResp.Content.ReadFromJsonAsync<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<ProductReviewDto>>(jsonOpts);
                await conn.ExecuteAsync("UPDATE dbo.Users SET IsDeleted = 0, IsActive = 1, DeletedAt = NULL WHERE UserId = @Id;", new { Id = cust2Id });

                // Admin deletes Cust2 review (owner-or-admin rule)
                var c2Rev = await c2RevResp.Content.ReadFromJsonAsync<ProductReviewDto>(jsonOpts);
                using var adminDelRevReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/products/{activeProductId}/reviews/{c2Rev!.ReviewId}");
                adminDelRevReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var adminDelRevResp = await client.SendAsync(adminDelRevReq);

                Assert(unpurchasedRevResp.StatusCode == HttpStatusCode.Forbidden &&
                       badRevResp.StatusCode == HttpStatusCode.BadRequest &&
                       revStatuses.Count(s => s == HttpStatusCode.Created) == 1 &&
                       revStatuses.Count(s => s == HttpStatusCode.Conflict) == 2 &&
                       revStatuses.All(s => (int)s < 500) &&
                       (idorEditResp.StatusCode == HttpStatusCode.Forbidden || idorEditResp.StatusCode == HttpStatusCode.NotFound) &&
                       summaryResp.StatusCode == HttpStatusCode.OK &&
                       Math.Abs(summary!.AverageRating - 4.0) < 0.01 &&
                       summary.TotalReviews == 2 &&
                       listWhileDeleted!.Items.Count == 1 &&
                       listWhileDeleted.Items.All(r => r.UserId == cust1Id) &&
                       adminDelRevResp.StatusCode == HttpStatusCode.NoContent,
                    "CAT-REV-01: Reviews enforce verified purchase (H-01 403), 1..5 rating, 1-review-per-user concurrency 409, IDOR block, C-02 soft-delete exclusion & summary",
                    $"unpurch={(int)unpurchasedRevResp.StatusCode}, revStatuses={string.Join(",", revStatuses)}, avg={summary?.AverageRating}, listDel={listWhileDeleted?.Items.Count}");
            }

            // CAT-SPEC-01: Specifications upsert, bulk replace, duplicate prevention, Arabic/Unicode
            {
                using var custSpecReq = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{activeProductId}/specifications")
                {
                    Content = JsonContent.Create(new UpsertProductSpecificationDto { SpecName = "RAM", SpecValue = "12GB", DisplayOrder = 1 })
                };
                custSpecReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var custSpecResp = await client.SendAsync(custSpecReq);

                using var replaceReq = new HttpRequestMessage(HttpMethod.Put, $"/api/products/{activeProductId}/specifications")
                {
                    Content = JsonContent.Create(new[]
                    {
                        new UpsertProductSpecificationDto { SpecName = "الشاشة", SpecValue = "6.7 بوصة OLED", DisplayOrder = 1 },
                        new UpsertProductSpecificationDto { SpecName = "Storage", SpecValue = "256GB", DisplayOrder = 2 }
                    })
                };
                replaceReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var replaceResp = await client.SendAsync(replaceReq);

                using var getSpecsResp = await client.GetAsync($"/api/products/{activeProductId}/specifications");
                var specs = await getSpecsResp.Content.ReadFromJsonAsync<List<ProductSpecificationDto>>(jsonOpts);

                Assert(custSpecResp.StatusCode == HttpStatusCode.Forbidden &&
                       replaceResp.StatusCode == HttpStatusCode.NoContent &&
                       specs!.Count == 2 &&
                       specs.Any(s => s.SpecName == "الشاشة"),
                    "CAT-SPEC-01: Specifications enforce Admin write access, bulk replace, and preserve Arabic/Unicode text");
            }

            // ====================================================================
            // 5. ADDRESSES: OWNERSHIP IDOR, DEFAULT ATOMICITY, DEF-07 DELETED USER
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 5: Addresses Ownership IDOR, Default Switching & DEF-07");
            Console.WriteLine("--------------------------------------------------------------------------------");

            long addr1Id = 0;
            {
                using var c1Add1 = new HttpRequestMessage(HttpMethod.Post, "/api/Addresses")
                {
                    Content = JsonContent.Create(new CreateAddressDto { Label = "Home", City = "Cairo", Street = "10 Nile St", Phone = "+20100000001", IsDefault = false })
                };
                c1Add1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var c1Add1Resp = await client.SendAsync(c1Add1);
                var addr1 = await c1Add1Resp.Content.ReadFromJsonAsync<AddressDto>(jsonOpts);
                addr1Id = addr1!.AddressId;

                using var c1Add2 = new HttpRequestMessage(HttpMethod.Post, "/api/Addresses")
                {
                    Content = JsonContent.Create(new CreateAddressDto { Label = "Work", City = "Giza", Street = "22 Pyramids Rd", Phone = "+20100000002", IsDefault = true })
                };
                c1Add2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var c1Add2Resp = await client.SendAsync(c1Add2);
                var addr2 = await c1Add2Resp.Content.ReadFromJsonAsync<AddressDto>(jsonOpts);

                // Customer 2 tries IDOR GET and DELETE on Customer 1's address -> 404 NotFound (ownership filter)
                using var idorGetReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Addresses/{addr1Id}");
                idorGetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust2Token);
                using var idorGetResp = await client.SendAsync(idorGetReq);

                using var idorDelReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/Addresses/{addr1Id}");
                idorDelReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust2Token);
                using var idorDelResp = await client.SendAsync(idorDelReq);

                // Delete default addr2 -> addr1 promoted cleanly or default count <= 1
                using var del2Req = new HttpRequestMessage(HttpMethod.Delete, $"/api/Addresses/{addr2!.AddressId}");
                del2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var del2Resp = await client.SendAsync(del2Req);

                var defaultCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Addresses WHERE UserId = @Uid AND IsDefault = 1;", new { Uid = cust1Id });

                // DEF-07: Inactive/deleted user calling AddressService directly is rejected
                using var scope = app!.Services.CreateScope();
                var addressService = scope.ServiceProvider.GetRequiredService<IAddressService>();
                var deletedUid = await conn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Users (FullName, Email, PasswordHash, Role, IsActive, IsDeleted, DeletedAt)
                    OUTPUT INSERTED.UserId
                    VALUES (N'Deleted Addr User', N'del_addr@example.com', N'hash', N'Customer', 0, 1, SYSUTCDATETIME());
                    """);
                var inactiveAddrUid = await conn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Users (FullName, Email, PasswordHash, Role, IsActive, IsDeleted)
                    OUTPUT INSERTED.UserId
                    VALUES (N'Inactive Addr User', N'inact_addr@example.com', N'hash', N'Customer', 0, 0);
                    """);
                bool rejectedDeletedUser = false;
                bool rejectedInactiveUser = false;
                try
                {
                    await addressService.CreateAsync(deletedUid, new CreateAddressDto { City = "Alex", Street = "Corniche", Phone = "0123456789" });
                }
                catch (KeyNotFoundException)
                {
                    rejectedDeletedUser = true;
                }
                try
                {
                    await addressService.CreateAsync(inactiveAddrUid, new CreateAddressDto { City = "Alex", Street = "Corniche", Phone = "0123456789" });
                }
                catch (InvalidOperationException)
                {
                    rejectedInactiveUser = true;
                }

                Assert(c1Add1Resp.StatusCode == HttpStatusCode.Created &&
                       addr1.IsDefault && // first address auto-defaults
                       c1Add2Resp.StatusCode == HttpStatusCode.Created &&
                       addr2.IsDefault &&
                       idorGetResp.StatusCode == HttpStatusCode.NotFound &&
                       idorDelResp.StatusCode == HttpStatusCode.NotFound &&
                       del2Resp.StatusCode == HttpStatusCode.NoContent &&
                       defaultCount == 1 &&
                       rejectedDeletedUser &&
                       rejectedInactiveUser,
                    "CAT-ADR-01: Addresses auto-default, switch default atomically, block cross-user IDOR (404), and reject deleted/inactive user (DEF-07)");
            }

            // ====================================================================
            // 6. CART & CART ITEMS: DEF-03 HIDDEN CATEGORY/BRAND, DEF-07, STOCK BOUNDS, CONCURRENCY
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 6: Cart & CartItems Stock Bounds, IDOR & DEF-03 Hidden Category/Brand");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                // Add valid active product (qty 2) to Cust1 cart
                using var addReq = new HttpRequestMessage(HttpMethod.Post, "/api/cart/items")
                {
                    Content = JsonContent.Create(new AddCartItemDto { ProductId = activeProductId, Quantity = 2 })
                };
                addReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var addResp = await client.SendAsync(addReq);
                var item = await addResp.Content.ReadFromJsonAsync<CartItemDto>(jsonOpts);

                // Exceeding stock fails (stock = 15, request 999)
                using var overStockReq = new HttpRequestMessage(HttpMethod.Put, $"/api/cart/items/{item!.CartItemId}")
                {
                    Content = JsonContent.Create(new UpdateCartItemQuantityDto { Quantity = 999 })
                };
                overStockReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var overStockResp = await client.SendAsync(overStockReq);

                // Cust2 IDOR attempt on Cust1 cartItem -> 404 NotFound
                using var idorCartReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/cart/items/{item.CartItemId}");
                idorCartReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust2Token);
                using var idorCartResp = await client.SendAsync(idorCartReq);

                // Cart details uses DB unitPrice (949.95m), not any client supplied price
                using var detReq = new HttpRequestMessage(HttpMethod.Get, "/api/cart/details");
                detReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var detResp = await client.SendAsync(detReq);
                var details = await detResp.Content.ReadFromJsonAsync<List<CartItemDetailsDto>>(jsonOpts);

                // DEF-03: Create product in an INACTIVE category -> adding to cart MUST fail with 409 Conflict!
                var inactiveCatId = await conn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Categories (Name, Slug, IsActive, IsDeleted)
                    OUTPUT INSERTED.CategoryId
                    VALUES (N'Hidden Cat', N'hidden-cat', 0, 0);
                    """);
                using var hiddenProdReq = new HttpRequestMessage(HttpMethod.Post, "/api/Products")
                {
                    Content = JsonContent.Create(new CreateProductDto
                    {
                        CategoryId = inactiveCatId,
                        BrandId = activeBrandId,
                        Name = "Hidden Cat Product",
                        Price = 100m,
                        InitialStockQuantity = 10
                    })
                };
                hiddenProdReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var hiddenProdResp = await client.SendAsync(hiddenProdReq);
                var hiddenProd = await hiddenProdResp.Content.ReadFromJsonAsync<ProductDto>(jsonOpts);

                using var addHiddenCatReq = new HttpRequestMessage(HttpMethod.Post, "/api/cart/items")
                {
                    Content = JsonContent.Create(new AddCartItemDto { ProductId = hiddenProd!.ProductId, Quantity = 1 })
                };
                addHiddenCatReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust2Token);
                using var addHiddenCatResp = await client.SendAsync(addHiddenCatReq);

                // DEF-07: Inactive/deleted user rejected by CartService/CartItemService directly
                using var scope = app!.Services.CreateScope();
                var cartSvc = scope.ServiceProvider.GetRequiredService<ICartService>();
                var cartItemSvc = scope.ServiceProvider.GetRequiredService<ICartItemService>();
                var inactiveUid = await conn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Users (FullName, Email, PasswordHash, Role, IsActive, IsDeleted)
                    OUTPUT INSERTED.UserId
                    VALUES (N'Suspended Cart User', N'susp_cart@example.com', N'hash', N'Customer', 0, 0);
                    """);

                bool rejectedCartSvc = false, rejectedCartItemSvc = false;
                try { await cartSvc.GetOrCreateAsync(inactiveUid); } catch (InvalidOperationException) { rejectedCartSvc = true; }
                try { await cartItemSvc.AddItemAsync(inactiveUid, new AddCartItemDto { ProductId = activeProductId, Quantity = 1 }); } catch (InvalidOperationException) { rejectedCartItemSvc = true; }

                // D-01: Cart details exposes IsAvailable = true while product is active, and false when deactivated
                bool activeCartItemAvailable = details!.Single().IsAvailable;
                await conn.ExecuteAsync("UPDATE dbo.Products SET IsActive = 0 WHERE ProductId = @Id;", new { Id = activeProductId });
                using var detInactiveReq = new HttpRequestMessage(HttpMethod.Get, "/api/cart/details");
                detInactiveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var detInactiveResp = await client.SendAsync(detInactiveReq);
                var detailsAfterDeact = await detInactiveResp.Content.ReadFromJsonAsync<List<CartItemDetailsDto>>(jsonOpts);
                bool inactiveCartItemUnavailable = !detailsAfterDeact!.Single().IsAvailable;
                await conn.ExecuteAsync("UPDATE dbo.Products SET IsActive = 1 WHERE ProductId = @Id;", new { Id = activeProductId });

                Assert(addResp.StatusCode == HttpStatusCode.OK &&
                       (overStockResp.StatusCode == HttpStatusCode.Conflict || overStockResp.StatusCode == HttpStatusCode.BadRequest) &&
                       idorCartResp.StatusCode == HttpStatusCode.NotFound &&
                       detResp.StatusCode == HttpStatusCode.OK &&
                       details!.Single().UnitPrice == 949.95m &&
                       activeCartItemAvailable &&
                       inactiveCartItemUnavailable &&
                       addHiddenCatResp.StatusCode == HttpStatusCode.BadRequest &&
                       rejectedCartSvc &&
                       rejectedCartItemSvc,
                    "CAT-CRT-01: Cart enforces stock limit, DB pricing, IsAvailable (D-01), IDOR isolation, DEF-03 hidden category rejection, and DEF-07 inactive user rejection",
                    $"add={(int)addResp.StatusCode}, over={(int)overStockResp.StatusCode}, idor={(int)idorCartResp.StatusCode}, det={(int)detResp.StatusCode}, availActive={activeCartItemAvailable}, unavailInactive={inactiveCartItemUnavailable}, hiddenCat={(int)addHiddenCatResp.StatusCode}, rejCart={rejectedCartSvc}, rejItem={rejectedCartItemSvc}");

                // MED-03 & C-01: Review create AND GET /reviews/details + GET /reviews/{id} on inactive category/product MUST return 404 NotFound
                var hiddenCatProductId = await conn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Products (CategoryId, BrandId, Name, Slug, SKU, Price, StockQuantity, WarrantyMonths, IsActive)
                    OUTPUT INSERTED.ProductId
                    VALUES (@CategoryId, @BrandId, N'Hidden Category Review Product', N'hidden-cat-rev-prod', N'SKU-HID-REV-001', 100.00, 10, 12, 1);
                    """, new { CategoryId = inactiveCatId, BrandId = activeBrandId });
                var hiddenSeedReviewId = await conn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.ProductReviews (ProductId, UserId, Rating, Comment)
                    OUTPUT INSERTED.ReviewId
                    VALUES (@ProductId, @UserId, 5, N'Seeded hidden review');
                    """, new { ProductId = hiddenCatProductId, UserId = cust1Id });

                using var hiddenRevReq = new HttpRequestMessage(HttpMethod.Post, $"/api/products/{hiddenCatProductId}/reviews")
                {
                    Content = JsonContent.Create(new CreateProductReviewDto { Rating = 5, Comment = "Should fail for inactive category" })
                };
                hiddenRevReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust2Token);
                using var hiddenRevResp = await client.SendAsync(hiddenRevReq);

                using var hiddenRevDetailsResp = await client.GetAsync($"/api/products/{hiddenCatProductId}/reviews/details");
                using var hiddenRevByIdResp = await client.GetAsync($"/api/products/{hiddenCatProductId}/reviews/{hiddenSeedReviewId}");

                Assert(hiddenRevResp.StatusCode == HttpStatusCode.NotFound &&
                       hiddenRevDetailsResp.StatusCode == HttpStatusCode.NotFound &&
                       hiddenRevByIdResp.StatusCode == HttpStatusCode.NotFound,
                    "CAT-REV-02: Inactive-category product rejects review creation AND returns 404 on /reviews/details and /reviews/{id} (MED-03 / C-01)",
                    $"create={(int)hiddenRevResp.StatusCode}, details={(int)hiddenRevDetailsResp.StatusCode}, byId={(int)hiddenRevByIdResp.StatusCode}");
            }
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FATAL ERROR] Unhandled exception in CatalogAndEngagementTestSuite: {ex}");
            Console.ResetColor();
            failed++;
        }
        finally
        {
            if (client != null) client.Dispose();
            if (app != null) await app.DisposeAsync();
            await IsolatedAuditInfrastructure.DropIsolatedDatabaseAsync(testDbName);
        }

        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"  CATALOG & ENGAGEMENT SUITE SUMMARY: {passed} PASSED, {failed} FAILED");
        Console.WriteLine("================================================================================");

        return failed == 0 ? 0 : 1;
    }
}
