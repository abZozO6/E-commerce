using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.API.Middleware;
using Ecommerce.Application_BAL_.DTOs.Addresses;
using Ecommerce.Application_BAL_.DTOs.Auth;
using Ecommerce.Application_BAL_.DTOs.Brands;
using Ecommerce.Application_BAL_.DTOs.CartItems;
using Ecommerce.Application_BAL_.DTOs.Categories;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Coupons;
using Ecommerce.Application_BAL_.DTOs.Inventory;
using Ecommerce.Application_BAL_.DTOs.Orders;
using Ecommerce.Application_BAL_.DTOs.Payments;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Options;
using Ecommerce.Infrastructure_DAL_.BackgroundServices;
using Ecommerce.Infrastructure_DAL_.Providers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ecommerce.Tests;

internal static class OrdersPaymentsAndPipelineTestSuite
{
    private sealed class TestDbException : DbException
    {
        public TestDbException(string message) : base(message) { }
    }

    public static async Task<int> RunAsync()
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE ORDERS, PAYMENTS, CONCURRENCY, PIPELINE & PERF SUITE                ");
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

        string? mainDbName = null;
        WebApplication? app = null;
        HttpClient? client = null;

        try
        {
            var dbInfo = await IsolatedAuditInfrastructure.CreateFullSchemaDatabaseAsync("EcommerceOrdersAudit");
            mainDbName = dbInfo.DbName;
            var factory = dbInfo.Factory;

            // Enable rate limiter so POST /api/Coupons/validate (10/min) is tested natively here.
            // Pre-create users via direct SQL/service only when needed if >3 accounts are needed, or stay <= 3 Register calls before Login limiter tests.
            (app, client) = await IsolatedAuditInfrastructure.StartIsolatedApiHostAsync(
                factory,
                environmentName: "Development",
                enableRateLimiter: true);

            await using var conn = factory.CreateConnection();
            await conn.OpenAsync();
            var jsonOpts = IsolatedAuditInfrastructure.JsonOptions;

            async Task<(long UserId, string Token)> RegisterUserAsync(string name, string email, string password, bool admin = false)
            {
                using var resp = await client!.PostAsJsonAsync("/api/Auth/register", new RegisterDto
                {
                    FullName = name,
                    Email = email,
                    Password = password
                });
                resp.EnsureSuccessStatusCode();
                var auth = await resp.Content.ReadFromJsonAsync<AuthResponseDto>(jsonOpts)!;
                if (!admin) return (auth!.UserId, auth.Token);

                await conn.ExecuteAsync("UPDATE dbo.Users SET Role = N'Admin' WHERE UserId = @Id;", new { Id = auth!.UserId });
                using var scope = app!.Services.CreateScope();
                var jwtGen = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>();
                var admToken = jwtGen.GenerateToken(new User
                {
                    UserId = auth.UserId,
                    FullName = name,
                    Email = email,
                    Role = "Admin",
                    IsActive = true
                }, out _);
                return (auth.UserId, admToken);
            }

            // Register exactly 3 accounts (within 3/10min Register limit on shared 127.0.0.1 IP)
            var (adminId, adminToken) = await RegisterUserAsync("Ops Admin", "ops_admin@example.com", "AdminPass123!", admin: true);
            var (cust1Id, cust1Token) = await RegisterUserAsync("Buyer One", "buyer_one@example.com", "BuyerPass123!");
            var (cust2Id, cust2Token) = await RegisterUserAsync("Buyer Two", "buyer_two@example.com", "BuyerPass123!");

            HttpRequestMessage Authed(HttpMethod method, string url, string token, object? body = null)
            {
                var req = new HttpRequestMessage(method, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (body != null) req.Content = JsonContent.Create(body);
                return req;
            }

            // Seed category, brand, addresses & products via Admin/Customer HTTP APIs
            using var catResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Categories", adminToken, new CreateCategoryDto { Name = "Laptops" }));
            var cat = await catResp.Content.ReadFromJsonAsync<CategoryDto>(jsonOpts);

            using var brdResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Brands", adminToken, new CreateBrandDto { Name = "NovaTech" }));
            var brand = await brdResp.Content.ReadFromJsonAsync<BrandDto>(jsonOpts);

            using var p1Resp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Products", adminToken, new CreateProductDto
            {
                CategoryId = cat!.CategoryId,
                BrandId = brand!.BrandId,
                Name = "NovaBook 14",
                Price = 100.05m,
                InitialStockQuantity = 20,
                WarrantyMonths = 12
            }));
            var prodNormal = await p1Resp.Content.ReadFromJsonAsync<ProductDto>(jsonOpts);

            using var pLastUnitResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Products", adminToken, new CreateProductDto
            {
                CategoryId = cat.CategoryId,
                BrandId = brand.BrandId,
                Name = "Limited Edition Dock",
                Price = 50.00m,
                InitialStockQuantity = 1
            }));
            var prodScarce = await pLastUnitResp.Content.ReadFromJsonAsync<ProductDto>(jsonOpts);

            using var c1AddrResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Addresses", cust1Token, new CreateAddressDto { City = "Cairo", Street = "1 Tahrir Sq", Phone = "01011111111", IsDefault = true }));
            var addr1 = await c1AddrResp.Content.ReadFromJsonAsync<AddressDto>(jsonOpts);

            using var c2AddrResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Addresses", cust2Token, new CreateAddressDto { City = "Alex", Street = "2 Corniche", Phone = "01022222222", IsDefault = true }));
            var addr2 = await c2AddrResp.Content.ReadFromJsonAsync<AddressDto>(jsonOpts);

            // ====================================================================
            // 1. COUPONS: ROUNDING, CAPS, DATES, MIN ORDER & RATE LIMIT (10/MIN)
            // ====================================================================
            Console.WriteLine("--------------------------------------------------------------------------------");
            Console.WriteLine("PART 1: Coupons Validation, Rounding, Boundaries & Coupon Rate Limit");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                var now = DateTimeOffset.UtcNow;
                // 33.33% off 100.05 = 33.346665 -> MidpointRounding.AwayFromZero = 33.35
                using var createPctResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Coupons", adminToken, new CreateCouponDto
                {
                    Code = "PCT3333",
                    DiscountType = "Percentage",
                    DiscountValue = 33.33m,
                    MinOrderAmount = 50.00m,
                    MaxDiscountAmount = 40.00m,
                    StartsAt = now.AddHours(-1),
                    ExpiresAt = now.AddDays(5),
                    UsageLimit = 1,
                    IsActive = true
                }));

                // Expired coupon -> safe generic rejection message
                using var createExpResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Coupons", adminToken, new CreateCouponDto
                {
                    Code = "OLDEXP",
                    DiscountType = "Fixed",
                    DiscountValue = 10.00m,
                    MinOrderAmount = 0m,
                    StartsAt = now.AddDays(-5),
                    ExpiresAt = now.AddDays(-1),
                    IsActive = true
                }));

                // Valid calculation
                using var valOkResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Coupons/validate?code=PCT3333&orderAmount=100.05", cust1Token));
                var valOk = await valOkResp.Content.ReadFromJsonAsync<CouponValidationDto>(jsonOpts);

                // Below MinOrderAmount (20 < 50)
                using var valLowResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Coupons/validate?code=PCT3333&orderAmount=20.00", cust1Token));
                var valLow = await valLowResp.Content.ReadFromJsonAsync<CouponValidationDto>(jsonOpts);

                // Expired
                using var valExpResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Coupons/validate?code=OLDEXP&orderAmount=100.00", cust1Token));
                var valExp = await valExpResp.Content.ReadFromJsonAsync<CouponValidationDto>(jsonOpts);

                // Rate limit check for cust1 ("CouponValidation" = 10/min): already used 3, send 8 more -> last must be 429 + Retry-After
                var rlStatuses = new List<HttpStatusCode>();
                bool hasRetryAfter = false;
                for (int i = 0; i < 8; i++)
                {
                    using var r = await client.SendAsync(Authed(HttpMethod.Post, "/api/Coupons/validate?code=PCT3333&orderAmount=100.05", cust1Token));
                    rlStatuses.Add(r.StatusCode);
                    if (r.StatusCode == HttpStatusCode.TooManyRequests)
                    {
                        hasRetryAfter = r.Headers.RetryAfter != null;
                    }
                }

                Assert(createPctResp.StatusCode == HttpStatusCode.Created &&
                       createExpResp.StatusCode == HttpStatusCode.Created &&
                       valOk!.IsValid &&
                       valOk.DiscountAmount == 33.35m &&
                       valOk.FinalAmount == 66.70m &&
                       !valLow!.IsValid &&
                       !valExp!.IsValid &&
                       valExp.Message == "This coupon is invalid or cannot be applied." &&
                       rlStatuses.Count(s => s == HttpStatusCode.OK) == 7 &&
                       rlStatuses.Last() == HttpStatusCode.TooManyRequests &&
                       hasRetryAfter,
                    "ORD-CPN-01: Coupons apply AwayFromZero rounding, bounds, generic failure text, and 10/min CouponValidation 429 rate limit",
                    $"discount={valOk?.DiscountAmount}, rl={string.Join(",", rlStatuses)}");
            }

            // ====================================================================
            // 2. ORDERS CHECKOUT, DEF-03 HIDDEN CATEGORY & CONCURRENCY RACES (STOCK & COUPON)
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 2: Orders Checkout, DEF-03, Overselling Stock Race & Coupon UsageLimit Race");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // ORD-CHK-01: Empty cart & wrong user's address (IDOR) rejected; DEF-03 inactive category item blocked
            {
                using var emptyResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr1!.AddressId, PaymentMethod = "Card" }));

                // Add item to Cust1 cart, attempt checkout with Cust2's AddressId (IDOR)
                using var addResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust1Token, new AddCartItemDto { ProductId = prodNormal!.ProductId, Quantity = 1 }));
                using var idorAddrResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr2!.AddressId, PaymentMethod = "Card" }));

                // Clear cart cleanly for next test
                await client.SendAsync(Authed(HttpMethod.Delete, "/api/cart/items", cust1Token));

                // DEF-03 check: add product while active, then admin deactivates category, then checkout must fail 409!
                var tempCatId = await conn.ExecuteScalarAsync<long>("INSERT INTO dbo.Categories (Name, Slug, IsActive, IsDeleted) OUTPUT INSERTED.CategoryId VALUES (N'ToggleCat', N'toggle-cat', 1, 0);");
                using var pTogResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Products", adminToken, new CreateProductDto
                {
                    CategoryId = tempCatId,
                    BrandId = brand!.BrandId,
                    Name = "Toggled Cat Item",
                    Price = 75.00m,
                    InitialStockQuantity = 5
                }));
                var pTog = await pTogResp.Content.ReadFromJsonAsync<ProductDto>(jsonOpts);

                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust1Token, new AddCartItemDto { ProductId = pTog!.ProductId, Quantity = 1 }));
                await conn.ExecuteAsync("UPDATE dbo.Categories SET IsActive = 0 WHERE CategoryId = @Id;", new { Id = tempCatId });

                using var def03CheckoutResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr1.AddressId, PaymentMethod = "Card" }));
                await client.SendAsync(Authed(HttpMethod.Delete, "/api/cart/items", cust1Token));

                Assert(emptyResp.StatusCode == HttpStatusCode.Conflict &&
                       (idorAddrResp.StatusCode == HttpStatusCode.NotFound || idorAddrResp.StatusCode == HttpStatusCode.Conflict) &&
                       def03CheckoutResp.StatusCode == HttpStatusCode.Conflict,
                    "ORD-CHK-01: Checkout blocks empty cart, cross-user AddressId IDOR, and inactive-category product (DEF-03)");
            }

            // ORD-CON-01: Final-Stock Race (2 simultaneous buyers for 1 remaining unit -> zero overselling!)
            {
                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust1Token, new AddCartItemDto { ProductId = prodScarce!.ProductId, Quantity = 1 }));
                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust2Token, new AddCartItemDto { ProductId = prodScarce.ProductId, Quantity = 1 }));

                using var gate = new ManualResetEventSlim(false);
                var t1 = Task.Run(async () =>
                {
                    gate.Wait();
                    using var r = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr1!.AddressId, PaymentMethod = "Card" }));
                    return r.StatusCode;
                });
                var t2 = Task.Run(async () =>
                {
                    gate.Wait();
                    using var r = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust2Token, new CreateOrderDto { AddressId = addr2!.AddressId, PaymentMethod = "Card" }));
                    return r.StatusCode;
                });
                gate.Set();
                var statuses = await Task.WhenAll(t1, t2);

                var remainingStock = await conn.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @Id;", new { Id = prodScarce.ProductId });
                var scarceOrderCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.OrderItems WHERE ProductId = @Id;", new { Id = prodScarce.ProductId });

                // Clean remaining cart item from the loser
                await client.SendAsync(Authed(HttpMethod.Delete, "/api/cart/items", cust1Token));
                await client.SendAsync(Authed(HttpMethod.Delete, "/api/cart/items", cust2Token));

                Assert(statuses.Count(s => s == HttpStatusCode.Created) == 1 &&
                       statuses.Count(s => s == HttpStatusCode.Conflict) == 1 &&
                       remainingStock == 0 &&
                       scarceOrderCount == 1,
                    "ORD-CON-01: Concurrent checkout on final unit allows exactly 1 order, prevents negative stock, and leaves zero orphan rows",
                    $"statuses={string.Join(",", statuses)}, stock={remainingStock}");
            }

            // ORD-CON-02: Coupon UsageLimit = 1 Race (2 buyers simultaneous checkout using PCT3333 -> only 1 succeeds!)
            {
                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust1Token, new AddCartItemDto { ProductId = prodNormal!.ProductId, Quantity = 1 }));
                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust2Token, new AddCartItemDto { ProductId = prodNormal.ProductId, Quantity = 1 }));

                using var gate = new ManualResetEventSlim(false);
                var t1 = Task.Run(async () =>
                {
                    gate.Wait();
                    using var r = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr1!.AddressId, CouponCode = "PCT3333", PaymentMethod = "Card" }));
                    return r.StatusCode;
                });
                var t2 = Task.Run(async () =>
                {
                    gate.Wait();
                    using var r = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust2Token, new CreateOrderDto { AddressId = addr2!.AddressId, CouponCode = "PCT3333", PaymentMethod = "Card" }));
                    return r.StatusCode;
                });
                gate.Set();
                var statuses = await Task.WhenAll(t1, t2);

                var couponUses = await conn.ExecuteScalarAsync<int>("""
                    SELECT COUNT(1)
                    FROM dbo.Orders o
                    JOIN dbo.Coupons c ON o.CouponId = c.CouponId
                    WHERE c.Code = N'PCT3333' AND o.Status <> N'Cancelled';
                    """);

                await client.SendAsync(Authed(HttpMethod.Delete, "/api/cart/items", cust1Token));
                await client.SendAsync(Authed(HttpMethod.Delete, "/api/cart/items", cust2Token));

                Assert(statuses.Count(s => s == HttpStatusCode.Created) == 1 &&
                       statuses.Count(s => s == HttpStatusCode.Conflict) == 1 &&
                       couponUses == 1,
                    "ORD-CON-02: Concurrent checkout with UsageLimit=1 coupon allows exactly 1 redemptions atomically",
                    $"statuses={string.Join(",", statuses)}, uses={couponUses}");
            }

            // ====================================================================
            // 3. PAYMENTS, WEBHOOKS (DEF-01), EXPIRATION SERVICE, REFUNDS & COD FLOW
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 3: Payments, Webhooks (DEF-01), ExpirationWorker, Refunds & COD");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // ORD-PAY-01: Card Checkout -> Initiate Payment -> DEF-01 Malformed Hex 401 -> Valid HMAC Webhook -> Duplicate Idempotency -> Full Refund -> Inventory Transactions & Cancel
            {
                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust1Token, new AddCartItemDto { ProductId = prodNormal!.ProductId, Quantity = 2 }));
                using var createOrdResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr1!.AddressId, PaymentMethod = "Card" }));
                var createdOrderJson = await createOrdResp.Content.ReadFromJsonAsync<JsonElement>(jsonOpts);
                long orderId = createdOrderJson.GetProperty("orderId").GetInt64();

                // Initiate payment
                using var initResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{orderId}", cust1Token, new CreatePaymentDto { Provider = "Simulator" }));
                var initRes = await initResp.Content.ReadFromJsonAsync<InitiatePaymentResult>(jsonOpts);
                long paymentId = initRes!.PaymentId;

                // Duplicate active Pending initiation blocked
                using var dupInitResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{orderId}", cust1Token, new CreatePaymentDto { Provider = "Simulator" }));

                // Malformed hex signature -> MUST return 401 Unauthorized, NEVER 500 (DEF-01 regression!)
                using var malformedHexReq = new HttpRequestMessage(HttpMethod.Post, "/api/Payments/webhook")
                {
                    Content = new StringContent($"paymentId={paymentId}&status=Succeeded&ref=BADHEX")
                };
                malformedHexReq.Headers.TryAddWithoutValidation("X-Signature", "sha256=not-hex-zzz!");
                using var malformedHexResp = await client.SendAsync(malformedHexReq);

                // Tampered payload rejected 401
                var (validPayload, validSig) = SimulatedPaymentProvider.BuildWebhookPayload(paymentId, "Succeeded", $"SIM-OK-{paymentId}");
                using var tamperedReq = new HttpRequestMessage(HttpMethod.Post, "/api/Payments/webhook")
                {
                    Content = new StringContent($"paymentId={paymentId}&status=Succeeded&ref=TAMPERED")
                };
                tamperedReq.Headers.TryAddWithoutValidation("X-Signature", validSig);
                using var tamperedResp = await client.SendAsync(tamperedReq);

                // Valid HMAC webhook settles payment + confirms order
                using var validWhReq = new HttpRequestMessage(HttpMethod.Post, "/api/Payments/webhook")
                {
                    Content = new StringContent(validPayload)
                };
                validWhReq.Headers.TryAddWithoutValidation("X-Signature", validSig);
                using var validWhResp = await client.SendAsync(validWhReq);

                // Duplicate Succeeded webhook is idempotent (200)
                using var dupWhReq = new HttpRequestMessage(HttpMethod.Post, "/api/Payments/webhook")
                {
                    Content = new StringContent(validPayload)
                };
                dupWhReq.Headers.TryAddWithoutValidation("X-Signature", validSig);
                using var dupWhResp = await client.SendAsync(dupWhReq);

                // Paid order cannot be cancelled by admin before refund
                using var cancelPaidResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Orders/{orderId}/cancel", adminToken));

                // Customer cannot inspect InventoryTransactions (403) while Admin sees Sale transaction
                using var invCustResp = await client.SendAsync(Authed(HttpMethod.Get, $"/api/inventory-transactions/order/{orderId}", cust1Token));
                using var invAdmResp = await client.SendAsync(Authed(HttpMethod.Get, $"/api/inventory-transactions/order/{orderId}", adminToken));
                var invTxList = await invAdmResp.Content.ReadFromJsonAsync<List<InventoryTransactionDto>>(jsonOpts);

                // Admin full refund -> succeeds, duplicate refund -> 409 Conflict
                using var refundResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/{paymentId}/refund", adminToken, new RefundPaymentDto { Reason = "Customer requested refund" }));
                using var dupRefundResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/{paymentId}/refund", adminToken, new RefundPaymentDto { Reason = "Duplicate refund" }));

                // Admin can now cancel the refunded order cleanly + stock restores
                var stockBeforeCancel = await conn.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @Id;", new { Id = prodNormal.ProductId });
                using var cancelAfterRefundResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Orders/{orderId}/cancel", adminToken));
                var stockAfterCancel = await conn.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @Id;", new { Id = prodNormal.ProductId });

                // Verify Order & Payment audit logs populated
                using var ordAuditResp = await client.SendAsync(Authed(HttpMethod.Get, $"/api/Orders/{orderId}/audit-logs", adminToken));
                using var payAuditResp = await client.SendAsync(Authed(HttpMethod.Get, $"/api/Payments/{paymentId}/audit-logs", adminToken));
                var ordAuditRaw = await ordAuditResp.Content.ReadAsStringAsync();
                var payAuditRaw = await payAuditResp.Content.ReadAsStringAsync();
                var ordAudits = ordAuditResp.IsSuccessStatusCode
                    ? JsonSerializer.Deserialize<List<OrderStatusAuditLogDto>>(ordAuditRaw, jsonOpts)
                    : null;
                var payAudits = payAuditResp.IsSuccessStatusCode
                    ? JsonSerializer.Deserialize<List<PaymentStatusAuditLogDto>>(payAuditRaw, jsonOpts)
                    : null;

                Assert(initResp.StatusCode == HttpStatusCode.Created &&
                       dupInitResp.StatusCode == HttpStatusCode.Conflict &&
                       malformedHexResp.StatusCode == HttpStatusCode.Unauthorized &&
                       tamperedResp.StatusCode == HttpStatusCode.Unauthorized &&
                       validWhResp.StatusCode == HttpStatusCode.OK &&
                       dupWhResp.StatusCode == HttpStatusCode.OK &&
                       cancelPaidResp.StatusCode == HttpStatusCode.Conflict &&
                       invCustResp.StatusCode == HttpStatusCode.Forbidden &&
                       invTxList!.Any(t => t.TransactionType == "Sale" && t.QuantityChange == -2) &&
                       refundResp.StatusCode == HttpStatusCode.NoContent &&
                       dupRefundResp.StatusCode == HttpStatusCode.Conflict &&
                       cancelAfterRefundResp.StatusCode == HttpStatusCode.NoContent &&
                       stockAfterCancel == stockBeforeCancel + 2 &&
                       (ordAudits?.Count ?? 0) >= 1 &&
                       (payAudits?.Count ?? 0) >= 1,
                    "ORD-PAY-01: Full Card Payment/Webhook (DEF-01 401)/Idempotency/Refund/Cancel/StockRestore/Audit lifecycle verified",
                    $"init={(int)initResp.StatusCode}, refund={(int)refundResp.StatusCode}, dupRefund={(int)dupRefundResp.StatusCode}, cancel={(int)cancelAfterRefundResp.StatusCode}, ordAudit={(int)ordAuditResp.StatusCode}, payAudit={(int)payAuditResp.StatusCode} ({payAuditRaw})");
            }

            // ORD-EXP-01: Payment Retry & PaymentExpirationService batch expiration
            {
                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust1Token, new AddCartItemDto { ProductId = prodNormal!.ProductId, Quantity = 1 }));
                using var ordResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr1!.AddressId, PaymentMethod = "Card" }));
                long orderId = (await ordResp.Content.ReadFromJsonAsync<JsonElement>(jsonOpts)).GetProperty("orderId").GetInt64();

                using var initResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{orderId}", cust1Token, new CreatePaymentDto { Provider = "Simulator" }));
                var init = await initResp.Content.ReadFromJsonAsync<InitiatePaymentResult>(jsonOpts);

                // Expire the pending payment by moving ExpiresAt into the past and run PaymentExpirationService once
                await conn.ExecuteAsync("UPDATE dbo.Payments SET ExpiresAt = DATEADD(MINUTE, -30, SYSUTCDATETIME()) WHERE PaymentId = @Id;", new { Id = init!.PaymentId });

                var expService = new PaymentExpirationService(
                    app!.Services.GetRequiredService<IServiceScopeFactory>(),
                    app.Services.GetRequiredService<ILogger<PaymentExpirationService>>(),
                    app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PaymentExpirationOptions>>());

                var expiredCount = await expService.ProcessExpiredPaymentsAsync(CancellationToken.None);
                var oldPayStatus = await conn.ExecuteScalarAsync<string>("SELECT Status FROM dbo.Payments WHERE PaymentId = @Id;", new { Id = init.PaymentId });

                // Now customer retries payment cleanly
                using var retryResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{orderId}/retry", cust1Token, new CreatePaymentDto { Provider = "Simulator" }));
                var retryRes = await retryResp.Content.ReadFromJsonAsync<InitiatePaymentResult>(jsonOpts);

                // Customer cancels unpaid Pending order directly -> cancels payment & restores stock!
                var stockBefore = await conn.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @Id;", new { Id = prodNormal.ProductId });
                using var custCancelResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Orders/my/{orderId}/cancel", cust1Token));
                var retryPayStatusAfterCancel = await conn.ExecuteScalarAsync<string>("SELECT Status FROM dbo.Payments WHERE PaymentId = @Id;", new { Id = retryRes!.PaymentId });
                var stockAfter = await conn.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @Id;", new { Id = prodNormal.ProductId });

                Assert(expiredCount == 1 &&
                       oldPayStatus == "Cancelled" &&
                       retryResp.StatusCode == HttpStatusCode.Created &&
                       retryRes.PaymentId != init.PaymentId &&
                       custCancelResp.StatusCode == HttpStatusCode.NoContent &&
                       retryPayStatusAfterCancel == "Cancelled" &&
                       stockAfter == stockBefore + 1,
                    "ORD-EXP-01: PaymentExpirationService expires overdue payment, Retry creates new attempt, Customer cancel restores stock & cancels Pending payment",
                    $"expCount={expiredCount}, oldStatus={oldPayStatus}, retry={(int)retryResp.StatusCode}, cancel={(int)custCancelResp.StatusCode}, afterCancelPay={retryPayStatusAfterCancel}, stockDiff={stockAfter - stockBefore}");
            }

            // ORD-COD-01: CashOnDelivery workflow, online payment block, Delivery gate, COD collection, double collect block, COD refund limitation
            {
                await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust2Token, new AddCartItemDto { ProductId = prodNormal!.ProductId, Quantity = 1 }));
                using var codOrdResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust2Token, new CreateOrderDto { AddressId = addr2!.AddressId, PaymentMethod = "CashOnDelivery" }));
                long codOrderId = (await codOrdResp.Content.ReadFromJsonAsync<JsonElement>(jsonOpts)).GetProperty("orderId").GetInt64();

                // COD blocks online initiation
                using var codOnlineInitResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{codOrderId}", cust2Token, new CreatePaymentDto { Provider = "Simulator" }));

                // Admin moves COD order: Pending -> Confirmed -> Processing -> Shipped
                using var s1 = await client.SendAsync(Authed(HttpMethod.Put, $"/api/Orders/{codOrderId}/status", adminToken, new AdminUpdateOrderStatusDto { NewStatus = "Confirmed", Reason = "OK" }));
                using var s2 = await client.SendAsync(Authed(HttpMethod.Put, $"/api/Orders/{codOrderId}/status", adminToken, new AdminUpdateOrderStatusDto { NewStatus = "Processing", Reason = "Packing" }));
                using var s3 = await client.SendAsync(Authed(HttpMethod.Put, $"/api/Orders/{codOrderId}/status", adminToken, new AdminUpdateOrderStatusDto { NewStatus = "Shipped", Reason = "Courier" }));

                // Delivered blocked before COD collected (409)
                using var preCodDelivResp = await client.SendAsync(Authed(HttpMethod.Put, $"/api/Orders/{codOrderId}/status", adminToken, new AdminUpdateOrderStatusDto { NewStatus = "Delivered", Reason = "Premature" }));

                // Customer cannot collect COD (403); Admin collects COD (200); duplicate collect blocked (409)
                using var custCollectResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{codOrderId}/collect-cod", cust2Token, new CollectCodPaymentDto { CollectionReference = "C-1" }));
                using var admCollectResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{codOrderId}/collect-cod", adminToken, new CollectCodPaymentDto { CollectionReference = "COD-REC-100", Reason = "Courier settled" }));
                long codPaymentId = await conn.ExecuteScalarAsync<long>("SELECT PaymentId FROM dbo.Payments WHERE OrderId = @Id;", new { Id = codOrderId });

                using var dupCollectResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/order/{codOrderId}/collect-cod", adminToken, new CollectCodPaymentDto { CollectionReference = "COD-REC-101" }));

                // Now Shipped -> Delivered -> Returned works, while Delivered -> Pending forbidden (409)
                using var delivOkResp = await client.SendAsync(Authed(HttpMethod.Put, $"/api/Orders/{codOrderId}/status", adminToken, new AdminUpdateOrderStatusDto { NewStatus = "Delivered", Reason = "Handed over" }));
                using var invalidBackResp = await client.SendAsync(Authed(HttpMethod.Put, $"/api/Orders/{codOrderId}/status", adminToken, new AdminUpdateOrderStatusDto { NewStatus = "Pending", Reason = "Invalid" }));

                // Refund on COD (no online ProviderReference) cleanly rejected
                using var codRefundResp = await client.SendAsync(Authed(HttpMethod.Post, $"/api/Payments/{codPaymentId}/refund", adminToken, new RefundPaymentDto { Reason = "Test COD refund" }));

                Assert(codOrdResp.StatusCode == HttpStatusCode.Created &&
                       codOnlineInitResp.StatusCode == HttpStatusCode.Conflict &&
                       s1.StatusCode == HttpStatusCode.NoContent &&
                       s2.StatusCode == HttpStatusCode.NoContent &&
                       s3.StatusCode == HttpStatusCode.NoContent &&
                       preCodDelivResp.StatusCode == HttpStatusCode.Conflict &&
                       custCollectResp.StatusCode == HttpStatusCode.Forbidden &&
                       admCollectResp.StatusCode == HttpStatusCode.OK &&
                       dupCollectResp.StatusCode == HttpStatusCode.Conflict &&
                       delivOkResp.StatusCode == HttpStatusCode.NoContent &&
                       invalidBackResp.StatusCode == HttpStatusCode.Conflict &&
                       (int)codRefundResp.StatusCode is 400 or 409,
                    "ORD-COD-01: COD blocks online pay, blocks Delivered before cash collection, enforces Admin collection idempotency & state transitions",
                    $"codOrd={(int)codOrdResp.StatusCode}, s1={(int)s1.StatusCode}, preDel={(int)preCodDelivResp.StatusCode}, admCol={(int)admCollectResp.StatusCode}, delOk={(int)delivOkResp.StatusCode}, codRef={(int)codRefundResp.StatusCode}");
            }

            // ====================================================================
            // 4. RATE LIMITING: LOGIN (5/MIN), REGISTER (3/10MIN), SPOOFED X-FORWARDED-FOR
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 4: Rate Limiting Thresholds & X-Forwarded-For Spoof Resistance");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                // Register already used 3 permits on 127.0.0.1 in this host -> 4th Register MUST be 429!
                using var reg4Resp = await client.PostAsJsonAsync("/api/Auth/register", new RegisterDto
                {
                    FullName = "Fourth User",
                    Email = "fourth_reg@example.com",
                    Password = "Password123!"
                });

                // Login limiter: 5 permits/min -> fire 5 invalid logins + 6th with spoofed X-Forwarded-For!
                var loginStatuses = new List<HttpStatusCode>();
                for (int i = 0; i < 6; i++)
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login")
                    {
                        Content = JsonContent.Create(new LoginDto { Email = "nobody_rl@example.com", Password = "WrongPassword1!" })
                    };
                    if (i == 5)
                    {
                        req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.99");
                    }
                    using var r = await client.SendAsync(req);
                    loginStatuses.Add(r.StatusCode);
                }

                Assert(reg4Resp.StatusCode == HttpStatusCode.TooManyRequests &&
                       reg4Resp.Headers.RetryAfter != null &&
                       loginStatuses.Take(5).All(s => s == HttpStatusCode.Unauthorized) &&
                       loginStatuses[5] == HttpStatusCode.TooManyRequests,
                    "SEC-RL-01: Register (3/10min) & Login (5/min) return 429 + Retry-After and resist X-Forwarded-For spoofing",
                    $"reg4={(int)reg4Resp.StatusCode}, login={string.Join(",", loginStatuses)}");
            }

            // ====================================================================
            // 5. SEEDED ISOLATED LOCALDB PERFORMANCE / LATENCY BENCHMARK (200 PRODUCTS)
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 5: Seeded LocalDB Latency Measurements (200 Products, Warm Queries)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                // Bulk seed 200 active products in isolated LocalDB
                var seedRows = Enumerable.Range(1, 200).Select(i => new
                {
                    BrandId = brand!.BrandId,
                    CategoryId = cat!.CategoryId,
                    Name = $"Benchmark Gear Model {i:D3}",
                    Slug = $"benchmark-gear-model-{i:D3}",
                    SKU = $"BMK-{i:D6}",
                    Price = 25.00m + (i * 2.50m),
                    Stock = 50
                });
                await conn.ExecuteAsync("""
                    INSERT INTO dbo.Products (BrandId, CategoryId, Name, Slug, SKU, Price, StockQuantity, IsActive)
                    VALUES (@BrandId, @CategoryId, @Name, @Slug, @SKU, @Price, @Stock, 1);
                    """, seedRows);

                var sampleIds = (await conn.QueryAsync<long>("SELECT TOP 3 ProductId FROM dbo.Products WHERE SKU LIKE N'BMK-%' ORDER BY ProductId;")).ToList();

                // Warm-up calls before measuring
                await client.GetAsync("/api/Products?pageNumber=1&pageSize=12");
                await client.GetAsync($"/api/Products/{sampleIds[0]}/details");

                var sw = Stopwatch.StartNew();
                using var catalogResp = await client.GetAsync("/api/Products?pageNumber=1&pageSize=12");
                sw.Stop();
                var catalogMs = sw.Elapsed.TotalMilliseconds;

                sw.Restart();
                using var filterResp = await client.GetAsync($"/api/Products?categoryId={cat!.CategoryId}&minPrice=50&maxPrice=300&sortBy=price_asc&pageNumber=1&pageSize=12");
                sw.Stop();
                var filterMs = sw.Elapsed.TotalMilliseconds;

                sw.Restart();
                using var detailsResp = await client.GetAsync($"/api/Products/{sampleIds[0]}/details");
                sw.Stop();
                var detailsMs = sw.Elapsed.TotalMilliseconds;

                foreach (var pid in sampleIds)
                {
                    await client.SendAsync(Authed(HttpMethod.Post, "/api/cart/items", cust1Token, new AddCartItemDto { ProductId = pid, Quantity = 1 }));
                }
                sw.Restart();
                using var checkoutPerfResp = await client.SendAsync(Authed(HttpMethod.Post, "/api/Orders", cust1Token, new CreateOrderDto { AddressId = addr1!.AddressId, PaymentMethod = "Card" }));
                sw.Stop();
                var checkoutMs = sw.Elapsed.TotalMilliseconds;

                sw.Restart();
                using var myOrdersResp = await client.SendAsync(Authed(HttpMethod.Get, "/api/Orders/my", cust1Token));
                sw.Stop();
                var myOrdersMs = sw.Elapsed.TotalMilliseconds;

                Console.WriteLine($"  [PERF] 200-Product LocalDB Latency Metrics:");
                Console.WriteLine($"         Catalog Page (12 items): {catalogMs:F1} ms");
                Console.WriteLine($"         Filtered Sort Catalog  : {filterMs:F1} ms");
                Console.WriteLine($"         Product Details        : {detailsMs:F1} ms");
                Console.WriteLine($"         3-Item Checkout        : {checkoutMs:F1} ms");
                Console.WriteLine($"         My Orders History      : {myOrdersMs:F1} ms");

                Assert(catalogResp.StatusCode == HttpStatusCode.OK &&
                       filterResp.StatusCode == HttpStatusCode.OK &&
                       detailsResp.StatusCode == HttpStatusCode.OK &&
                       checkoutPerfResp.StatusCode == HttpStatusCode.Created &&
                       myOrdersResp.StatusCode == HttpStatusCode.OK &&
                       catalogMs < 2000 && checkoutMs < 2000,
                    "PERF-01: Seeded 200-product catalog, filter, details, 3-item checkout & order history succeed within 2000ms budget");
            }

            // ====================================================================
            // 6. GLOBAL EXCEPTION HANDLER: PRODUCTION SANITIZATION & NESTED SQL 500
            // ====================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("PART 6: GlobalExceptionHandler Production Mapping & Stack-Trace Sanitization");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                var prodBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    EnvironmentName = Environments.Production
                });
                prodBuilder.Logging.ClearProviders();
                prodBuilder.WebHost.UseUrls("http://127.0.0.1:0");
                prodBuilder.Services.AddProblemDetails();
                prodBuilder.Services.AddExceptionHandler<GlobalExceptionHandler>();

                await using var prodApp = prodBuilder.Build();
                prodApp.UseExceptionHandler();
                prodApp.MapGet("/throw/val", () => { throw new ValidationException("Invalid quantity field."); });
                prodApp.MapGet("/throw/unauth", () => { throw new UnauthorizedException("Invalid signature token."); });
                prodApp.MapGet("/throw/forbid", () => { throw new ForbiddenException("Admin only resource."); });
                prodApp.MapGet("/throw/notfound", () => { throw new NotFoundException("Order missing."); });
                prodApp.MapGet("/throw/conflict", () => { throw new ConflictException("Duplicate slug."); });
                prodApp.MapGet("/throw/pay502", () => { throw new PaymentProviderException("Gateway failed", "INTERNAL_KEY=secret_123_timeout"); });
                prodApp.MapGet("/throw/nesteddb", () => { throw new InvalidOperationException("Wrapped business op", new TestDbException("SQL Server secret internal detail: Server=10.0.0.5")); });

                await prodApp.StartAsync();
                using var prodClient = new HttpClient { BaseAddress = new Uri(prodApp.Urls.First()) };

                async Task<(HttpStatusCode Status, string Body)> HitAsync(string path)
                {
                    using var r = await prodClient.GetAsync(path);
                    return (r.StatusCode, await r.Content.ReadAsStringAsync());
                }

                var rVal = await HitAsync("/throw/val");
                var rUnauth = await HitAsync("/throw/unauth");
                var rForbid = await HitAsync("/throw/forbid");
                var rNf = await HitAsync("/throw/notfound");
                var rConf = await HitAsync("/throw/conflict");
                var r502 = await HitAsync("/throw/pay502");
                var r500 = await HitAsync("/throw/nesteddb");

                Assert(rVal.Status == HttpStatusCode.BadRequest &&
                       rUnauth.Status == HttpStatusCode.Unauthorized &&
                       rForbid.Status == HttpStatusCode.Forbidden &&
                       rNf.Status == HttpStatusCode.NotFound &&
                       rConf.Status == HttpStatusCode.Conflict &&
                       r502.Status == HttpStatusCode.BadGateway &&
                       !r502.Body.Contains("secret_123", StringComparison.OrdinalIgnoreCase) &&
                       r500.Status == HttpStatusCode.InternalServerError &&
                       !r500.Body.Contains("10.0.0.5", StringComparison.OrdinalIgnoreCase) &&
                       !r500.Body.Contains("Wrapped business op", StringComparison.OrdinalIgnoreCase),
                    "SEC-EX-01: GlobalExceptionHandler maps 400/401/403/404/409/502/500 cleanly and masks nested DB & provider diagnostics in Production",
                    $"502={(int)r502.Status}, 500={(int)r500.Status}");
            }
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FATAL ERROR] Unhandled exception in OrdersPaymentsAndPipelineTestSuite: {ex}");
            Console.ResetColor();
            failed++;
        }
        finally
        {
            if (client != null) client.Dispose();
            if (app != null) await app.DisposeAsync();
            await IsolatedAuditInfrastructure.DropIsolatedDatabaseAsync(mainDbName);
        }

        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"  ORDERS, PAYMENTS & PIPELINE SUITE SUMMARY: {passed} PASSED, {failed} FAILED");
        Console.WriteLine("================================================================================");

        return failed == 0 ? 0 : 1;
    }
}
