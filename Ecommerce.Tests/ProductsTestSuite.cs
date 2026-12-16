using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.API.Controllers;
using Ecommerce.API.Middleware;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Application_BAL_.Services;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Ecommerce.Infrastructure_DAL_.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce.Tests;

internal static class ProductsTestSuite
{
    private const string LocalDbMasterConnectionString =
        @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15;";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<int> RunAsync()
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE PRODUCTS API AUDIT & ISOLATED LOCALDB TEST SUITE                    ");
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

        // ====================================================================
        // PART 1: In-Memory Service Validation, Whitelists & DTO Contract
        // ====================================================================
        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.WriteLine("PART 1: Validation, Sort Whitelist, and ProductCardDto Contract (No DB)");
        Console.WriteLine("--------------------------------------------------------------------------------");

        var stubRepo = new StubProductRepository();
        var stubService = new ProductService(
            stubRepo,
            new StubCategoryRepository(),
            new StubBrandRepository());

        // PRD-VAL-01: Invalid pagination rejected
        {
            var rejectedAll = true;
            var invalidInputs = new[]
            {
                (0, 12),
                (-1, 12),
                (1, 0),
                (1, -5),
                (1, 101)
            };

            foreach (var (page, size) in invalidInputs)
            {
                try
                {
                    await stubService.GetCatalogAsync(pageNumber: page, pageSize: size);
                    rejectedAll = false;
                }
                catch (ArgumentException)
                {
                    // Expected
                }
            }

            var defaultCall = await stubService.GetCatalogAsync();
            var maxCall = await stubService.GetCatalogAsync(pageNumber: 1, pageSize: 100);

            Assert(rejectedAll &&
                   defaultCall.PageNumber == 1 &&
                   defaultCall.PageSize == 12 &&
                   maxCall.PageSize == 100,
                "PRD-VAL-01: Invalid pagination (0, negative, >100) throws ArgumentException; default=1/12 and max=100 succeed");
        }

        // PRD-VAL-02: Invalid filters rejected
        {
            var invalidFiltersRejected = true;

            async Task ExpectArgEx(Func<Task> act)
            {
                try
                {
                    await act();
                    invalidFiltersRejected = false;
                }
                catch (ArgumentException) { }
            }

            await ExpectArgEx(() => stubService.GetCatalogAsync(categoryId: 0));
            await ExpectArgEx(() => stubService.GetCatalogAsync(categoryId: -3));
            await ExpectArgEx(() => stubService.GetCatalogAsync(brandId: 0));
            await ExpectArgEx(() => stubService.GetCatalogAsync(brandId: -2));
            await ExpectArgEx(() => stubService.GetCatalogAsync(minPrice: -1m));
            await ExpectArgEx(() => stubService.GetCatalogAsync(maxPrice: -0.01m));
            await ExpectArgEx(() => stubService.GetCatalogAsync(minPrice: 200m, maxPrice: 100m));
            await ExpectArgEx(() => stubService.GetCatalogAsync(searchTerm: new string('a', 201)));

            Assert(invalidFiltersRejected,
                "PRD-VAL-02: Invalid categoryId, brandId, price range, and >200 searchTerm are rejected");
        }

        // PRD-VAL-03: Strict sort whitelist
        {
            var validSorts = new[] { null, "", "  ", "newest", "NEWEST", "price_asc", "price_desc", "name_asc", "name_desc" };
            var allValidPassed = true;
            foreach (var sort in validSorts)
            {
                try
                {
                    await stubService.GetCatalogAsync(sortBy: sort);
                }
                catch
                {
                    allValidPassed = false;
                }
            }

            var invalidSorts = new[]
            {
                "price_asc; DROP TABLE dbo.Products--",
                "Name DESC, (SELECT 1)",
                "invalid",
                "rating_desc",
                "1=1"
            };
            var allInvalidRejected = true;
            foreach (var sort in invalidSorts)
            {
                try
                {
                    await stubService.GetCatalogAsync(sortBy: sort);
                    allInvalidRejected = false;
                }
                catch (ArgumentException) { }
            }

            Assert(allValidPassed && allInvalidRejected,
                "PRD-VAL-03: Strict sort whitelist accepts valid options and rejects arbitrary/SQLi sort strings");
        }

        // PRD-DTO-01: ProductCardDto & PublicProductDetailsDto omit internal/bloated fields
        {
            var cardProps = typeof(ProductCardDto)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var cardHasRequired = new[]
            {
                "ProductId", "CategoryId", "CategoryName", "BrandId", "BrandName",
                "Name", "Slug", "Price", "InStock", "ImageUrl", "AverageRating", "TotalReviews", "CreatedAt"
            }.All(cardProps.Contains);

            var cardExcludesInternal = new[]
            {
                "RowVersion", "IsActive", "Description", "Sku", "SKU", "WarrantyMonths", "StockQuantity"
            }.All(forbidden => !cardProps.Contains(forbidden));

            var detailProps = typeof(PublicProductDetailsDto)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var detailHasRequired = new[]
            {
                "ProductId", "CategoryId", "CategoryName", "BrandId", "BrandName",
                "Name", "Slug", "SKU", "Description", "Price", "InStock", "WarrantyMonths",
                "ImageUrl", "AverageRating", "TotalReviews", "CreatedAt"
            }.All(detailProps.Contains);

            var detailExcludesInternal = new[]
            {
                "RowVersion", "IsActive", "StockQuantity"
            }.All(forbidden => !detailProps.Contains(forbidden));

            Assert(cardHasRequired && cardExcludesInternal && detailHasRequired && detailExcludesInternal,
                "PRD-DTO-01: ProductCardDto and PublicProductDetailsDto expose storefront fields and exclude internal/admin fields");
        }

        // ====================================================================
        // PART 2: Isolated LocalDB Schema, Migration & Real HTTP Controller Tests
        // ====================================================================
        Console.WriteLine("\n--------------------------------------------------------------------------------");
        Console.WriteLine("PART 2: Isolated LocalDB SQL + Migration + Real ProductsController HTTP Suite");
        Console.WriteLine("--------------------------------------------------------------------------------");

        string testDbName = $"EcommerceProductsTest_{Guid.NewGuid():N}";
        string? testDbConnectionString = null;

        try
        {
            await using (var masterConn = new SqlConnection(LocalDbMasterConnectionString))
            {
                await masterConn.OpenAsync();
                await masterConn.ExecuteAsync($"CREATE DATABASE [{testDbName}];");
            }

            testDbConnectionString =
                $@"Server=(localdb)\MSSQLLocalDB;Database={testDbName};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15;";

            var factory = new IsolatedLocalDbConnectionFactory(testDbConnectionString);
            await using var sqlConn = factory.CreateConnection();
            await sqlConn.OpenAsync();

            var actualDb = await sqlConn.ExecuteScalarAsync<string>("SELECT DB_NAME();");
            if (!string.Equals(actualDb, testDbName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(actualDb, "EcommerceDb", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Safety abort: unexpected database '{actualDb}'.");
            }

            // Create minimal baseline catalog schema matching EcommerceDb
            await sqlConn.ExecuteAsync("""
                CREATE SEQUENCE dbo.ProductSkuSequence AS BIGINT START WITH 1 INCREMENT BY 1;

                CREATE TABLE dbo.Categories (
                    CategoryId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    Name NVARCHAR(100) NOT NULL,
                    Slug NVARCHAR(120) NOT NULL,
                    ParentCategoryId BIGINT NULL,
                    IsActive BIT NOT NULL DEFAULT 1,
                    IsDeleted BIT NOT NULL DEFAULT 0
                );

                CREATE TABLE dbo.Brands (
                    BrandId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    Name NVARCHAR(100) NOT NULL,
                    Slug NVARCHAR(120) NOT NULL,
                    LogoUrl NVARCHAR(1000) NULL,
                    IsActive BIT NOT NULL DEFAULT 1,
                    IsDeleted BIT NOT NULL DEFAULT 0
                );

                CREATE TABLE dbo.Products (
                    ProductId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    BrandId BIGINT NULL FOREIGN KEY REFERENCES dbo.Brands(BrandId),
                    CategoryId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Categories(CategoryId),
                    Name NVARCHAR(200) NOT NULL,
                    Slug NVARCHAR(220) NOT NULL UNIQUE,
                    SKU NVARCHAR(64) NOT NULL UNIQUE,
                    Description NVARCHAR(MAX) NULL,
                    Price DECIMAL(18,2) NOT NULL,
                    StockQuantity INT NOT NULL DEFAULT 0,
                    WarrantyMonths INT NULL,
                    IsActive BIT NOT NULL DEFAULT 1,
                    CreatedAt DATETIME2(7) NOT NULL DEFAULT SYSUTCDATETIME(),
                    RowVersion ROWVERSION NOT NULL
                );

                CREATE TABLE dbo.ProductImages (
                    ProductImageId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId) ON DELETE CASCADE,
                    ImageUrl NVARCHAR(1000) NOT NULL,
                    AltText NVARCHAR(200) NULL,
                    DisplayOrder INT NOT NULL DEFAULT 0,
                    IsPrimary BIT NOT NULL DEFAULT 0
                );

                CREATE TABLE dbo.ProductReviews (
                    ReviewId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId),
                    UserId BIGINT NOT NULL,
                    Rating TINYINT NOT NULL,
                    Comment NVARCHAR(1000) NULL,
                    CreatedAt DATETIME2(7) NOT NULL DEFAULT SYSUTCDATETIME()
                );
                """);

            // PRD-MIG-01: Execute 007_AddProductsCatalogIndexes.sql twice to prove clean creation & idempotency
            var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            var migrationPath = Path.Combine(repoRoot, "Database", "Migrations", "007_AddProductsCatalogIndexes.sql");
            var migrationSql = await File.ReadAllTextAsync(migrationPath);
            var batches = Regex.Split(migrationSql, @"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .ToList();

            foreach (var batch in batches)
                await sqlConn.ExecuteAsync(batch);
            foreach (var batch in batches)
                await sqlConn.ExecuteAsync(batch);

            var createdIndexes = (await sqlConn.QueryAsync<string>("""
                SELECT i.name
                FROM sys.indexes i
                WHERE i.object_id = OBJECT_ID(N'dbo.Products')
                  AND i.name LIKE 'IX_Products_Active_%';
                """)).ToHashSet(StringComparer.Ordinal);

            var priceIndexCols = (await sqlConn.QueryAsync<(string ColName, int IsDescending)>( """
                SELECT c.name AS ColName, CAST(ic.is_descending_key AS INT) AS IsDescending
                FROM sys.indexes i
                JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id AND ic.is_included_column = 0
                JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
                WHERE i.object_id = OBJECT_ID(N'dbo.Products')
                  AND i.name = N'IX_Products_Active_Price'
                ORDER BY ic.key_ordinal ASC;
                """)).ToList();

            var expectedIndexes = new[]
            {
                "IX_Products_Active_CreatedAt",
                "IX_Products_Active_Category_CreatedAt",
                "IX_Products_Active_Price"
            };
            Assert(createdIndexes.SetEquals(expectedIndexes) &&
                   priceIndexCols.Count == 2 &&
                   priceIndexCols[0] == ("Price", 0) &&
                   priceIndexCols[1] == ("ProductId", 0),
                "PRD-MIG-01: 007_AddProductsCatalogIndexes.sql creates the 3 non-redundant filtered catalog indexes idempotently");

            // Seed categories, brands, products, images, reviews
            long catPhones = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Categories (Name, Slug, IsActive, IsDeleted) VALUES ('Phones', 'phones', 1, 0); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");
            long catLaptops = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Categories (Name, Slug, IsActive, IsDeleted) VALUES ('Laptops', 'laptops', 1, 0); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");
            long catInactive = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Categories (Name, Slug, IsActive, IsDeleted) VALUES ('Hidden Cat', 'hidden-cat', 0, 0); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");
            long catDeleted = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Categories (Name, Slug, IsActive, IsDeleted) VALUES ('Deleted Cat', 'deleted-cat', 1, 1); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");

            long brandAcme = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Brands (Name, Slug, IsActive, IsDeleted) VALUES ('Acme', 'acme', 1, 0); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");
            long brandZen = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Brands (Name, Slug, IsActive, IsDeleted) VALUES ('ZenTech', 'zentech', 1, 0); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");
            long brandInactive = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Brands (Name, Slug, IsActive, IsDeleted) VALUES ('Hidden Brand', 'hidden-brand', 0, 0); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");
            long brandDeleted = await sqlConn.ExecuteScalarAsync<long>(
                "INSERT INTO dbo.Brands (Name, Slug, IsActive, IsDeleted) VALUES ('Deleted Brand', 'deleted-brand', 1, 1); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);");

            var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            async Task<long> InsertProductAsync(
                long catId, long? brandId, string name, string slug, string sku,
                decimal price, int stock, bool isActive, int hoursOffset)
            {
                return await sqlConn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Products (CategoryId, BrandId, Name, Slug, SKU, Description, Price, StockQuantity, WarrantyMonths, IsActive, CreatedAt)
                    VALUES (@CatId, @BrandId, @Name, @Slug, @Sku, 'Detailed description omitted from card', @Price, @Stock, 12, @IsActive, @CreatedAt);
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """,
                    new
                    {
                        CatId = catId,
                        BrandId = brandId,
                        Name = name,
                        Slug = slug,
                        Sku = sku,
                        Price = price,
                        Stock = stock,
                        IsActive = isActive,
                        CreatedAt = baseTime.AddHours(hoursOffset)
                    });
            }

            // 16 visible active products across categories, brands, stock states, prices, names, and LIKE metacharacters
            var p1 = await InsertProductAsync(catPhones, brandAcme, "Alpha Phone 100%", "alpha-phone-100", "SKU-001", 499.00m, 10, true, 1);
            var p2 = await InsertProductAsync(catPhones, brandZen, "Beta_Phone [Pro]", "beta-phone-pro", "SKU-002", 899.00m, 0, true, 2);
            var p3 = await InsertProductAsync(catLaptops, brandAcme, "Gamma Laptop", "gamma-laptop", "SKU-003", 1299.00m, 5, true, 3);
            var p4 = await InsertProductAsync(catLaptops, null, "NoBrand Laptop", "nobrand-laptop", "SKU-004", 750.00m, 2, true, 4);
            for (int i = 5; i <= 16; i++)
            {
                await InsertProductAsync(
                    i % 2 == 0 ? catLaptops : catPhones,
                    i % 3 == 0 ? brandZen : brandAcme,
                    $"Catalog Item {i:D2}",
                    $"catalog-item-{i:D2}",
                    $"SKU-{i:D3}",
                    100m + i * 25m,
                    i % 4 == 0 ? 0 : i,
                    true,
                    i);
            }

            // Hidden / invisible products (must NEVER appear publicly)
            long pInactive = await InsertProductAsync(catPhones, brandAcme, "Inactive Phone", "inactive-phone", "SKU-901", 399.00m, 10, false, 20);
            long pHiddenCat = await InsertProductAsync(catInactive, brandAcme, "Inactive Category Item", "inactive-cat-item", "SKU-902", 399.00m, 10, true, 21);
            long pDeletedCat = await InsertProductAsync(catDeleted, brandAcme, "Deleted Category Item", "deleted-cat-item", "SKU-903", 399.00m, 10, true, 22);
            long pHiddenBrand = await InsertProductAsync(catPhones, brandInactive, "Inactive Brand Item", "inactive-brand-item", "SKU-904", 399.00m, 10, true, 23);
            long pDeletedBrand = await InsertProductAsync(catPhones, brandDeleted, "Deleted Brand Item", "deleted-brand-item", "SKU-905", 399.00m, 10, true, 24);

            // Primary + non-primary images on p1 (and multiple primary edge case resilience test on p3)
            await sqlConn.ExecuteAsync("""
                INSERT INTO dbo.ProductImages (ProductId, ImageUrl, DisplayOrder, IsPrimary)
                VALUES
                    (@P1, 'https://cdn.example.com/p1-secondary.jpg', 2, 0),
                    (@P1, 'https://cdn.example.com/p1-primary.jpg', 1, 1),
                    (@P3, 'https://cdn.example.com/p3-primary.jpg', 1, 1);

                INSERT INTO dbo.ProductReviews (ProductId, UserId, Rating, Comment)
                VALUES
                    (@P1, 101, 5, 'Great'),
                    (@P1, 102, 4, 'Good');
                """, new { P1 = p1, P3 = p3 });

            // Build in-process Kestrel host wired with real ProductsController + ProductService + ProductRepository + JWT + GlobalExceptionHandler
            const string jwtKey = "IsolatedProductsSuiteJwtKeyAtLeast32Bytes!!";
            var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var jwtOptions = Options.Create(new JwtSettings
            {
                Key = jwtKey,
                Issuer = "ProductsTestIssuer",
                Audience = "ProductsTestAudience",
                ExpirationMinutes = 60
            });
            var tokenGen = new JwtTokenGenerator(jwtOptions);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            builder.Services.AddSingleton<IDbConnectionFactory>(factory);
            builder.Services.AddScoped<IProductRepository, ProductRepository>();
            builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
            builder.Services.AddScoped<IBrandRepository, BrandRepository>();
            builder.Services.AddScoped<IProductService, ProductService>();

            builder.Services.AddControllers()
                .AddApplicationPart(typeof(ProductsController).Assembly);

            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = signingKey,
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                        ValidateIssuer = true,
                        ValidIssuer = "ProductsTestIssuer",
                        ValidateAudience = true,
                        ValidAudience = "ProductsTestAudience",
                        ValidateLifetime = true,
                        NameClaimType = ClaimTypes.Name,
                        RoleClaimType = ClaimTypes.Role
                    };
                });
            builder.Services.AddAuthorization();

            await using var app = builder.Build();
            app.UseExceptionHandler();
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();

            await app.StartAsync();

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            string adminToken = tokenGen.GenerateToken(new User
            {
                UserId = 1, FullName = "Admin", Email = "admin@example.com", Role = "Admin", IsActive = true
            }, out _);
            string customerToken = tokenGen.GenerateToken(new User
            {
                UserId = 2, FullName = "Customer", Email = "cust@example.com", Role = "Customer", IsActive = true
            }, out _);

            async Task<PagedResult<ProductCardDto>> GetCatalogHttpAsync(string query = "")
            {
                using var resp = await client.GetAsync($"/api/Products{query}");
                resp.EnsureSuccessStatusCode();
                var json = await resp.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<PagedResult<ProductCardDto>>(json, JsonOptions)!;
            }

            // PRD-PAG-01: Default pagination + page 2 + out-of-range page 3 + non-overlapping IDs
            {
                var page1 = await GetCatalogHttpAsync();
                var page2 = await GetCatalogHttpAsync("?pageNumber=2&pageSize=12");
                var page3 = await GetCatalogHttpAsync("?pageNumber=3&pageSize=12");

                var overlap = page1.Items.Select(x => x.ProductId)
                    .Intersect(page2.Items.Select(x => x.ProductId))
                    .Any();

                Assert(page1.PageNumber == 1 && page1.PageSize == 12 &&
                       page1.TotalCount == 16 && page1.TotalPages == 2 &&
                       page1.Items.Count == 12 && !page1.HasPreviousPage && page1.HasNextPage &&
                       page2.Items.Count == 4 && page2.HasPreviousPage && !page2.HasNextPage &&
                       page3.Items.Count == 0 && page3.TotalCount == 16 && page3.TotalPages == 2 &&
                       !overlap,
                    "PRD-PAG-01: OFFSET/FETCH paging defaults (1/12), totalCount/totalPages, HasPrevious/Next, and disjoint pages work");
            }

            // PRD-PAG-02: Invalid pagination HTTP -> 400 ProblemDetails
            {
                using var r0 = await client.GetAsync("/api/Products?pageNumber=0");
                using var rMax = await client.GetAsync("/api/Products?pageSize=101");
                using var rNeg = await client.GetAsync("/api/Products?pageSize=-1");

                Assert(r0.StatusCode == HttpStatusCode.BadRequest &&
                       rMax.StatusCode == HttpStatusCode.BadRequest &&
                       rNeg.StatusCode == HttpStatusCode.BadRequest,
                    "PRD-PAG-02: Invalid HTTP pagination parameters return 400 BadRequest");
            }

            // PRD-FLT-01: Category, Brand, Min/Max Price, InStock filters + identical count/data filtering
            {
                var byCatBrandStock = await GetCatalogHttpAsync(
                    $"?categoryId={catLaptops}&brandId={brandAcme}&minPrice=200&maxPrice=1300&inStock=true");
                var outOfStock = await GetCatalogHttpAsync("?inStock=false");
                var noBrandCheck = await GetCatalogHttpAsync($"?categoryId={catLaptops}&searchTerm=NoBrand");

                Assert(byCatBrandStock.TotalCount == byCatBrandStock.Items.Count &&
                       byCatBrandStock.Items.All(x => x.CategoryId == catLaptops && x.BrandId == brandAcme && x.Price is >= 200m and <= 1300m && x.InStock) &&
                       outOfStock.TotalCount > 0 &&
                       outOfStock.Items.All(x => !x.InStock) &&
                       noBrandCheck.TotalCount == 1 &&
                       noBrandCheck.Items[0].BrandId is null &&
                       noBrandCheck.Items[0].BrandName is null,
                    "PRD-FLT-01: Category, Brand, Price range, InStock, and nullable BrandId filters match SQL count and data identically");
            }

            // PRD-FLT-02: LIKE wildcard escaping & SQL injection resistance in searchTerm
            {
                var pctSearch = await GetCatalogHttpAsync("?searchTerm=" + Uri.EscapeDataString("100%"));
                var underscoreSearch = await GetCatalogHttpAsync("?searchTerm=" + Uri.EscapeDataString("_Phone"));
                var bracketSearch = await GetCatalogHttpAsync("?searchTerm=" + Uri.EscapeDataString("[Pro]"));
                var sqliSearch = await GetCatalogHttpAsync("?searchTerm=" + Uri.EscapeDataString("' OR 1=1 --"));

                var totalActiveStill16 = (await GetCatalogHttpAsync()).TotalCount;

                Assert(pctSearch.TotalCount == 1 && pctSearch.Items[0].ProductId == p1 &&
                       underscoreSearch.TotalCount == 1 && underscoreSearch.Items[0].ProductId == p2 &&
                       bracketSearch.TotalCount == 1 && bracketSearch.Items[0].ProductId == p2 &&
                       sqliSearch.TotalCount == 0 &&
                       totalActiveStill16 == 16,
                    "PRD-FLT-02: searchTerm escapes %, _, [ wildcards literally and blocks SQL injection safely");
            }

            // PRD-SRT-01: All 5 sort options + SQLi rejection in sortBy
            {
                var priceAsc = await GetCatalogHttpAsync("?sortBy=price_asc&pageSize=100");
                var priceDesc = await GetCatalogHttpAsync("?sortBy=price_desc&pageSize=100");
                var nameAsc = await GetCatalogHttpAsync("?sortBy=name_asc&pageSize=100");
                var nameDesc = await GetCatalogHttpAsync("?sortBy=name_desc&pageSize=100");
                var newest = await GetCatalogHttpAsync("?sortBy=newest&pageSize=100");

                static bool IsNonDecreasing<T>(IEnumerable<T> seq, IComparer<T>? cmp = null)
                {
                    cmp ??= Comparer<T>.Default;
                    using var e = seq.GetEnumerator();
                    if (!e.MoveNext()) return true;
                    var prev = e.Current;
                    while (e.MoveNext())
                    {
                        if (cmp.Compare(prev, e.Current) > 0) return false;
                        prev = e.Current;
                    }
                    return true;
                }

                using var badSortResp = await client.GetAsync("/api/Products?sortBy=" + Uri.EscapeDataString("price_asc; DROP TABLE dbo.Products;--"));

                Assert(IsNonDecreasing(priceAsc.Items.Select(x => x.Price)) &&
                       IsNonDecreasing(priceDesc.Items.Select(x => x.Price).Reverse()) &&
                       IsNonDecreasing(nameAsc.Items.Select(x => x.Name), StringComparer.OrdinalIgnoreCase) &&
                       IsNonDecreasing(nameDesc.Items.Select(x => x.Name).Reverse(), StringComparer.OrdinalIgnoreCase) &&
                       IsNonDecreasing(newest.Items.Select(x => x.CreatedAt).Reverse()) &&
                       badSortResp.StatusCode == HttpStatusCode.BadRequest,
                    "PRD-SRT-01: price_asc/desc, name_asc/desc, newest sorting verified; invalid/SQLi sortBy returns 400");
            }

            // PRD-VIS-01: Public visibility across list, GetById, GetBySlug, GetDetailsById
            {
                var hiddenIds = new[] { pInactive, pHiddenCat, pDeletedCat, pHiddenBrand, pDeletedBrand };
                var hiddenSlugs = new[] { "inactive-phone", "inactive-cat-item", "deleted-cat-item", "inactive-brand-item", "deleted-brand-item" };

                var catalog = await GetCatalogHttpAsync("?pageSize=100");
                bool noneInCatalog = hiddenIds.All(id => catalog.Items.All(x => x.ProductId != id));

                bool allById404 = true;
                bool allDetails404 = true;
                bool allSlug404 = true;

                foreach (var hid in hiddenIds)
                {
                    using var rId = await client.GetAsync($"/api/Products/{hid}");
                    using var rDet = await client.GetAsync($"/api/Products/{hid}/details");
                    if (rId.StatusCode != HttpStatusCode.NotFound) allById404 = false;
                    if (rDet.StatusCode != HttpStatusCode.NotFound) allDetails404 = false;
                }
                foreach (var slug in hiddenSlugs)
                {
                    using var rSlug = await client.GetAsync($"/api/Products/slug/{slug}");
                    if (rSlug.StatusCode != HttpStatusCode.NotFound) allSlug404 = false;
                }

                using var activeById = await client.GetAsync($"/api/Products/{p1}");
                using var activeDetails = await client.GetAsync($"/api/Products/{p1}/details");
                using var activeSlug = await client.GetAsync("/api/Products/slug/alpha-phone-100");

                Assert(noneInCatalog && allById404 && allDetails404 && allSlug404 &&
                       activeById.StatusCode == HttpStatusCode.OK &&
                       activeDetails.StatusCode == HttpStatusCode.OK &&
                       activeSlug.StatusCode == HttpStatusCode.OK,
                    "PRD-VIS-01: Inactive/hidden products excluded from list, {id}, slug/{slug}, and {id}/details (404), while visible products return 200");
            }

            // PRD-VIS-02: Admin endpoints access inactive products with Admin JWT; Customer/Anon blocked
            {
                using var anonAll = await client.GetAsync("/api/Products/all");
                using var anonAdminId = await client.GetAsync($"/api/Products/admin/{pInactive}");

                using var custReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Products/admin/{pInactive}/details");
                custReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
                using var custResp = await client.SendAsync(custReq);

                using var adminAllReq = new HttpRequestMessage(HttpMethod.Get, "/api/Products/all");
                adminAllReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var adminAllResp = await client.SendAsync(adminAllReq);
                var adminAllPaged = JsonSerializer.Deserialize<PagedResult<ProductDto>>(
                    await adminAllResp.Content.ReadAsStringAsync(), JsonOptions)!;

                using var adminIdReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Products/admin/{pInactive}");
                adminIdReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var adminIdResp = await client.SendAsync(adminIdReq);

                using var adminDetReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Products/admin/{pInactive}/details");
                adminDetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var adminDetResp = await client.SendAsync(adminDetReq);

                Assert(anonAll.StatusCode == HttpStatusCode.Unauthorized &&
                       anonAdminId.StatusCode == HttpStatusCode.Unauthorized &&
                       custResp.StatusCode == HttpStatusCode.Forbidden &&
                       adminAllResp.StatusCode == HttpStatusCode.OK &&
                       adminAllPaged.Items.Any(x => x.ProductId == pInactive && !x.IsActive) &&
                       adminIdResp.StatusCode == HttpStatusCode.OK &&
                       adminDetResp.StatusCode == HttpStatusCode.OK,
                    "PRD-VIS-02: Admin endpoints require Admin (401/403) and return inactive products via /all (paginated), /admin/{id}, /admin/{id}/details");
            }

            // PRD-DTO-02: Wire JSON shape check for ProductCardDto + Primary image & review summary
            {
                using var resp = await client.GetAsync("/api/Products?searchTerm=SKU-001");
                var rawJson = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(rawJson);
                var firstItem = doc.RootElement.GetProperty("items")[0];
                var jsonKeys = firstItem.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

                var card = JsonSerializer.Deserialize<PagedResult<ProductCardDto>>(rawJson, JsonOptions)!.Items[0];

                Assert(card.CategoryName == "Phones" &&
                       card.BrandName == "Acme" &&
                       card.ImageUrl == "https://cdn.example.com/p1-primary.jpg" &&
                       card.InStock &&
                       card.TotalReviews == 2 &&
                       Math.Abs(card.AverageRating - 4.5) < 0.001 &&
                       !jsonKeys.Contains("rowVersion") &&
                       !jsonKeys.Contains("isActive") &&
                       !jsonKeys.Contains("description") &&
                       !jsonKeys.Contains("sku") &&
                       !jsonKeys.Contains("warrantyMonths") &&
                       !jsonKeys.Contains("stockQuantity"),
                    "PRD-DTO-02: Wire JSON includes card metadata (category/brand/primary image/rating/inStock) and omits internal fields");
            }

            // PRD-DTO-03: Public single-product endpoints ({id}, slug/{slug}, {id}/details) expose storefront fields and omit internal fields; Admin retains internal fields
            {
                var publicUrls = new[]
                {
                    $"/api/Products/{p1}",
                    "/api/Products/slug/alpha-phone-100",
                    $"/api/Products/{p1}/details"
                };

                bool publicPayloadsClean = true;
                foreach (var url in publicUrls)
                {
                    using var resp = await client.GetAsync(url);
                    var json = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    var keys = doc.RootElement.EnumerateObject()
                        .Select(p => p.Name)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    var dto = JsonSerializer.Deserialize<PublicProductDetailsDto>(json, JsonOptions)!;

                    if (resp.StatusCode != HttpStatusCode.OK ||
                        keys.Contains("rowVersion") ||
                        keys.Contains("isActive") ||
                        keys.Contains("stockQuantity") ||
                        dto.CategoryName != "Phones" ||
                        dto.BrandName != "Acme" ||
                        dto.ImageUrl != "https://cdn.example.com/p1-primary.jpg" ||
                        !dto.InStock ||
                        dto.TotalReviews != 2 ||
                        Math.Abs(dto.AverageRating - 4.5) > 0.001 ||
                        dto.Description != "Detailed description omitted from card" ||
                        dto.WarrantyMonths != 12 ||
                        dto.SKU != "SKU-001")
                    {
                        publicPayloadsClean = false;
                    }
                }

                // Out-of-stock active product reports inStock = false on public endpoints
                using var oosResp = await client.GetAsync($"/api/Products/{p2}/details");
                var oosDto = JsonSerializer.Deserialize<PublicProductDetailsDto>(
                    await oosResp.Content.ReadAsStringAsync(), JsonOptions)!;

                // Admin endpoints continue to expose RowVersion, IsActive, StockQuantity
                using var adminDetReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Products/admin/{pInactive}/details");
                adminDetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var adminDetResp = await client.SendAsync(adminDetReq);
                var adminDetJson = await adminDetResp.Content.ReadAsStringAsync();
                using var adminDoc = JsonDocument.Parse(adminDetJson);
                var adminKeys = adminDoc.RootElement.EnumerateObject()
                    .Select(p => p.Name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                Assert(publicPayloadsClean &&
                       oosResp.StatusCode == HttpStatusCode.OK &&
                       !oosDto.InStock &&
                       adminDetResp.StatusCode == HttpStatusCode.OK &&
                       adminKeys.Contains("rowVersion") &&
                       adminKeys.Contains("isActive") &&
                       adminKeys.Contains("stockQuantity"),
                    "PRD-DTO-03: Public {id}, slug/{slug}, and {id}/details return clean PublicProductDetailsDto while Admin endpoints retain RowVersion/IsActive/StockQuantity");
            }

            await app.StopAsync();
        }
        finally
        {
            if (testDbConnectionString is not null)
            {
                try
                {
                    SqlConnection.ClearAllPools();
                    await using var masterConn = new SqlConnection(LocalDbMasterConnectionString);
                    await masterConn.OpenAsync();
                    await masterConn.ExecuteAsync($"""
                        IF DB_ID(N'{testDbName}') IS NOT NULL
                        BEGIN
                            ALTER DATABASE [{testDbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                            DROP DATABASE [{testDbName}];
                        END;
                        """);
                }
                catch (Exception cleanupEx)
                {
                    Console.WriteLine($"[WARN] Cleanup failed for {testDbName}: {cleanupEx.Message}");
                }
            }
        }

        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"PRODUCTS TEST EXECUTION COMPLETED: {passed} PASSED, {failed} FAILED (TOTAL: {passed + failed})");
        Console.WriteLine("================================================================================");

        return failed > 0 ? 1 : 0;
    }

    private sealed class IsolatedLocalDbConnectionFactory : IDbConnectionFactory
    {
        private readonly string _connectionString;
        public IsolatedLocalDbConnectionFactory(string connectionString) => _connectionString = connectionString;
        public SqlConnection CreateConnection() => new(_connectionString);
    }

    private sealed class StubProductRepository : IProductRepository
    {
        public Task<Product?> GetByIdAsync(long productId, CancellationToken cancellationToken = default) => Task.FromResult<Product?>(null);
        public Task<IReadOnlyDictionary<long, Product>> GetByIdsAsync(IEnumerable<long> productIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<long, Product>>(new Dictionary<long, Product>());
        public Task<Product?> GetPublicByIdAsync(long productId, CancellationToken cancellationToken = default) => Task.FromResult<Product?>(null);
        public Task<Product?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult<Product?>(null);
        public Task<IEnumerable<Product>> GetAllAsync(CancellationToken cancellationToken = default) => Task.FromResult<IEnumerable<Product>>(Array.Empty<Product>());
        public Task<(IReadOnlyList<Product> Items, int TotalCount)> GetPagedAllAsync(int pageNumber, int pageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<Product>, int)>((Array.Empty<Product>(), 0));
        public Task<IEnumerable<Product>> GetActiveFilteredAsync(long? categoryId = null, long? brandId = null, string? searchTerm = null, decimal? minPrice = null, decimal? maxPrice = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IEnumerable<Product>>(Array.Empty<Product>());
        public Task<(IReadOnlyList<ProductCatalogItem> Items, int TotalCount)> GetCatalogAsync(long? categoryId = null, long? brandId = null, string? searchTerm = null, decimal? minPrice = null, decimal? maxPrice = null, bool? inStock = null, ProductSortOption sortBy = ProductSortOption.Newest, int pageNumber = 1, int pageSize = 12, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<ProductCatalogItem>, int)>((Array.Empty<ProductCatalogItem>(), 0));
        public Task<bool> ExistsBySlugAsync(string slug, long? excludeProductId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<long> CreateAsync(Product product, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateWithRowVersionAsync(Product product, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> AdjustStockWithTransactionAsync(long productId, int quantityChange, string transactionType, string? notes, byte[] rowVersion, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> SetActiveStatusAsync(long productId, bool isActive, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductDetails?> GetDetailsByIdAsync(long productId, bool includeInactive = false, CancellationToken cancellationToken = default) => Task.FromResult<ProductDetails?>(null);
        public Task<ProductDetails?> GetPublicDetailsBySlugAsync(string slug, CancellationToken cancellationToken = default) => Task.FromResult<ProductDetails?>(null);
    }

    private sealed class StubCategoryRepository : ICategoryRepository
    {
        public Task<IEnumerable<Category>> GetAllActiveAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Category>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Category>> GetRootCategoriesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Category>> GetSubCategoriesAsync(long parentCategoryId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Category?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsBySlugAsync(string slug, long? excludeCategoryId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<long> CreateAsync(Category category, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(Category category, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long categoryId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubBrandRepository : IBrandRepository
    {
        public Task<IEnumerable<Brand>> GetAllActiveAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Brand>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Brand?> GetByIdAsync(long brandId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Brand?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsByNameOrSlugAsync(string name, string slug, long? excludeBrandId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<long> CreateAsync(Brand brand, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(Brand brand, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long brandId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
