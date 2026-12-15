using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.API.Controllers;
using Ecommerce.API.Middleware;
using Ecommerce.Application_BAL_;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Core.Interfaces;
using Ecommerce.Core.Options;
using Ecommerce.Infrastructure;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce.Tests;

internal sealed class IsolatedAuditConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    public IsolatedAuditConnectionFactory(string connectionString)
    {
        _connectionString = connectionString;
    }

    public SqlConnection CreateConnection() => new SqlConnection(_connectionString);
}

internal static class IsolatedAuditInfrastructure
{
    public const string LocalDbMasterConnectionString =
        @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15;";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "EcommerceSystem.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate EcommerceSystem.sln above AppContext.BaseDirectory.");
    }

    public static async Task<(string DbName, string ConnectionString, IsolatedAuditConnectionFactory Factory)>
        CreateFullSchemaDatabaseAsync(string prefix)
    {
        var dbName = $"{prefix}_{Guid.NewGuid():N}";
        await using (var masterConn = new SqlConnection(LocalDbMasterConnectionString))
        {
            await masterConn.OpenAsync();
            await masterConn.ExecuteAsync($"CREATE DATABASE [{dbName}];");
        }

        var connString =
            $@"Server=(localdb)\MSSQLLocalDB;Database={dbName};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15;";
        var factory = new IsolatedAuditConnectionFactory(connString);

        await using var conn = factory.CreateConnection();
        await conn.OpenAsync();

        var actualDb = await conn.ExecuteScalarAsync<string>("SELECT DB_NAME();");
        if (!string.Equals(actualDb, dbName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(actualDb, "EcommerceDb", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Safety abort: unexpected database '{actualDb}'.");
        }

        await conn.ExecuteAsync("""
            CREATE SEQUENCE dbo.ProductSkuSequence AS BIGINT START WITH 1 INCREMENT BY 1;

            CREATE TABLE dbo.Users (
                UserId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                FullName NVARCHAR(150) NOT NULL,
                Email NVARCHAR(256) NOT NULL,
                PasswordHash NVARCHAR(500) NOT NULL,
                Role NVARCHAR(20) NOT NULL DEFAULT ('Customer'),
                IsActive BIT NOT NULL DEFAULT (1),
                IsDeleted BIT NOT NULL DEFAULT (0),
                DeletedAt DATETIME2(7) NULL,
                CreatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                FailedLoginAttempts INT NOT NULL DEFAULT (0),
                LockoutEnd DATETIME2(7) NULL,
                CONSTRAINT CK_Users_Role CHECK (Role IN ('Admin', 'Customer')),
                CONSTRAINT CK_Users_DeletionState CHECK ((IsDeleted = 0 AND DeletedAt IS NULL) OR (IsDeleted = 1 AND DeletedAt IS NOT NULL))
            );
            CREATE UNIQUE INDEX UX_Users_Email_NotDeleted ON dbo.Users(Email) WHERE IsDeleted = 0;

            CREATE TABLE dbo.Categories (
                CategoryId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                Name NVARCHAR(100) NOT NULL,
                Slug NVARCHAR(120) NOT NULL,
                ParentCategoryId BIGINT NULL FOREIGN KEY REFERENCES dbo.Categories(CategoryId),
                IsActive BIT NOT NULL DEFAULT (1),
                IsDeleted BIT NOT NULL DEFAULT (0),
                CONSTRAINT CK_Categories_NoSelfParent CHECK (ParentCategoryId IS NULL OR ParentCategoryId <> CategoryId)
            );
            CREATE UNIQUE INDEX UX_Categories_Slug_Active ON dbo.Categories(Slug) WHERE IsDeleted = 0;

            CREATE TABLE dbo.Brands (
                BrandId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                Name NVARCHAR(100) NOT NULL,
                Slug NVARCHAR(120) NOT NULL,
                LogoUrl NVARCHAR(1000) NULL,
                IsActive BIT NOT NULL DEFAULT (1),
                IsDeleted BIT NOT NULL DEFAULT (0)
            );
            CREATE UNIQUE INDEX UX_Brands_Name_Active ON dbo.Brands(Name) WHERE IsDeleted = 0;
            CREATE UNIQUE INDEX UX_Brands_Slug_Active ON dbo.Brands(Slug) WHERE IsDeleted = 0;

            CREATE TABLE dbo.Products (
                ProductId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                BrandId BIGINT NULL FOREIGN KEY REFERENCES dbo.Brands(BrandId),
                CategoryId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Categories(CategoryId),
                Name NVARCHAR(200) NOT NULL,
                Slug NVARCHAR(220) NOT NULL CONSTRAINT UQ_Products_Slug UNIQUE,
                SKU NVARCHAR(64) NOT NULL CONSTRAINT UQ_Products_SKU UNIQUE,
                Description NVARCHAR(MAX) NULL,
                Price DECIMAL(18,2) NOT NULL,
                StockQuantity INT NOT NULL DEFAULT (0),
                WarrantyMonths INT NULL,
                IsActive BIT NOT NULL DEFAULT (1),
                CreatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                RowVersion ROWVERSION NOT NULL,
                CONSTRAINT CK_Products_Price CHECK (Price >= 0),
                CONSTRAINT CK_Products_Stock CHECK (StockQuantity >= 0),
                CONSTRAINT CK_Products_Warranty CHECK (WarrantyMonths IS NULL OR WarrantyMonths >= 0)
            );

            CREATE TABLE dbo.ProductImages (
                ProductImageId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId) ON DELETE CASCADE,
                ImageUrl NVARCHAR(1000) NOT NULL,
                AltText NVARCHAR(200) NULL,
                DisplayOrder INT NOT NULL DEFAULT (0),
                IsPrimary BIT NOT NULL DEFAULT (0),
                CONSTRAINT CK_ProductImages_DisplayOrder CHECK (DisplayOrder >= 0)
            );
            CREATE UNIQUE INDEX UX_ProductImages_OnePrimaryPerProduct ON dbo.ProductImages(ProductId) WHERE IsPrimary = 1;

            CREATE TABLE dbo.ProductReviews (
                ReviewId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId),
                UserId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
                Rating TINYINT NOT NULL,
                Comment NVARCHAR(1000) NULL,
                CreatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                CONSTRAINT CK_ProductReviews_Rating CHECK (Rating BETWEEN 1 AND 5),
                CONSTRAINT UQ_ProductReviews_User_Product UNIQUE (UserId, ProductId)
            );

            CREATE TABLE dbo.ProductSpecifications (
                SpecificationId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId) ON DELETE CASCADE,
                SpecName NVARCHAR(100) NOT NULL,
                SpecValue NVARCHAR(500) NOT NULL,
                DisplayOrder INT NOT NULL DEFAULT (0),
                CONSTRAINT UQ_ProductSpecifications_Product_Spec UNIQUE (ProductId, SpecName)
            );

            CREATE TABLE dbo.Addresses (
                AddressId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                UserId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
                Label NVARCHAR(50) NULL,
                City NVARCHAR(100) NOT NULL,
                Street NVARCHAR(200) NOT NULL,
                Phone NVARCHAR(30) NOT NULL,
                BuildingDetails NVARCHAR(200) NULL,
                IsDefault BIT NOT NULL DEFAULT (0)
            );
            CREATE UNIQUE INDEX UX_Addresses_Default ON dbo.Addresses(UserId) WHERE IsDefault = 1;

            CREATE TABLE dbo.Carts (
                CartId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                UserId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
                CreatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                UpdatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                CONSTRAINT UQ_Carts_UserId UNIQUE (UserId)
            );

            CREATE TABLE dbo.CartItems (
                CartItemId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                CartId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Carts(CartId) ON DELETE CASCADE,
                ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId),
                Quantity INT NOT NULL,
                AddedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                CONSTRAINT CK_CartItems_Quantity CHECK (Quantity > 0),
                CONSTRAINT UQ_CartItems_Cart_Product UNIQUE (CartId, ProductId)
            );

            CREATE TABLE dbo.Coupons (
                CouponId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                Code NVARCHAR(50) NOT NULL CONSTRAINT UQ_Coupons_Code UNIQUE,
                DiscountType NVARCHAR(20) NOT NULL,
                DiscountValue DECIMAL(18,2) NOT NULL,
                MinOrderAmount DECIMAL(18,2) NOT NULL DEFAULT (0),
                MaxDiscountAmount DECIMAL(18,2) NULL,
                StartsAt DATETIME2(7) NOT NULL,
                ExpiresAt DATETIME2(7) NOT NULL,
                UsageLimit INT NULL,
                IsActive BIT NOT NULL DEFAULT (1),
                CONSTRAINT CK_Coupons_Type CHECK (DiscountType IN ('Fixed', 'Percentage')),
                CONSTRAINT CK_Coupons_MinOrder CHECK (MinOrderAmount >= 0),
                CONSTRAINT CK_Coupons_MaxDiscount CHECK (MaxDiscountAmount IS NULL OR MaxDiscountAmount >= 0),
                CONSTRAINT CK_Coupons_Usage CHECK (UsageLimit IS NULL OR UsageLimit > 0),
                CONSTRAINT CK_Coupons_Dates CHECK (ExpiresAt > StartsAt),
                CONSTRAINT CK_Coupons_Value CHECK (DiscountValue > 0 AND (DiscountType <> 'Percentage' OR DiscountValue <= 100))
            );

            CREATE TABLE dbo.Orders (
                OrderId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                OrderNumber UNIQUEIDENTIFIER NOT NULL CONSTRAINT UQ_Orders_OrderNumber UNIQUE DEFAULT (NEWID()),
                UserId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
                CouponId BIGINT NULL FOREIGN KEY REFERENCES dbo.Coupons(CouponId),
                Status NVARCHAR(30) NOT NULL DEFAULT ('Pending'),
                PaymentStatus NVARCHAR(30) NOT NULL DEFAULT ('Pending'),
                Subtotal DECIMAL(18,2) NOT NULL,
                DiscountAmount DECIMAL(18,2) NOT NULL DEFAULT (0),
                ShippingCost DECIMAL(18,2) NOT NULL DEFAULT (0),
                TotalAmount DECIMAL(18,2) NOT NULL,
                ShippingFullName NVARCHAR(150) NOT NULL,
                ShippingPhone NVARCHAR(30) NOT NULL,
                ShippingCity NVARCHAR(100) NOT NULL,
                ShippingStreet NVARCHAR(200) NOT NULL,
                ShippingBuildingDetails NVARCHAR(200) NULL,
                CreatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                PaymentMethod NVARCHAR(30) NOT NULL DEFAULT ('Card'),
                CONSTRAINT CK_Orders_Status CHECK (Status IN ('Pending', 'Confirmed', 'Processing', 'Shipped', 'Delivered', 'Cancelled', 'Returned')),
                CONSTRAINT CK_Orders_PaymentStatus CHECK (PaymentStatus IN ('Pending', 'Paid', 'Failed', 'Refunded', 'PartiallyRefunded')),
                CONSTRAINT CK_Orders_PaymentMethod CHECK (PaymentMethod IN ('Card', 'Wallet', 'BankTransfer', 'CashOnDelivery')),
                CONSTRAINT CK_Orders_Amounts CHECK (Subtotal >= 0 AND DiscountAmount >= 0 AND ShippingCost >= 0 AND TotalAmount >= 0 AND DiscountAmount <= Subtotal AND TotalAmount = (Subtotal - DiscountAmount) + ShippingCost)
            );

            CREATE TABLE dbo.OrderItems (
                OrderItemId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                OrderId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Orders(OrderId),
                ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId),
                ProductName NVARCHAR(200) NOT NULL,
                SKU NVARCHAR(64) NOT NULL,
                UnitPrice DECIMAL(18,2) NOT NULL,
                Quantity INT NOT NULL,
                LineTotal DECIMAL(18,2) NOT NULL,
                CONSTRAINT CK_OrderItems_Values CHECK (UnitPrice >= 0 AND Quantity > 0 AND LineTotal = UnitPrice * Quantity)
            );

            CREATE TABLE dbo.OrderStatusAuditLogs (
                AuditLogId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                OrderId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Orders(OrderId),
                AdminUserId BIGINT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
                CustomerUserId BIGINT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
                OldStatus NVARCHAR(60) NOT NULL,
                NewStatus NVARCHAR(60) NOT NULL,
                Reason NVARCHAR(500) NOT NULL,
                ChangedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                CONSTRAINT CK_OrderStatusAuditLogs_Actor CHECK (
                    (AdminUserId IS NOT NULL AND CustomerUserId IS NULL) OR
                    (AdminUserId IS NULL AND CustomerUserId IS NOT NULL))
            );

            CREATE TABLE dbo.Payments (
                PaymentId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                OrderId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Orders(OrderId),
                Provider NVARCHAR(50) NOT NULL,
                ProviderReference NVARCHAR(200) NULL,
                Amount DECIMAL(18,2) NOT NULL,
                Status NVARCHAR(30) NOT NULL DEFAULT ('Pending'),
                PaidAt DATETIME2(7) NULL,
                CreatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                ExpiresAt DATETIME2(7) NULL,
                CONSTRAINT CK_Payments_Amount CHECK (Amount > 0),
                CONSTRAINT CK_Payments_Status CHECK (Status IN ('Pending', 'Succeeded', 'Failed', 'Cancelled', 'Refunded'))
            );
            CREATE UNIQUE INDEX UX_Payments_OneActivePaymentPerOrder ON dbo.Payments(OrderId) WHERE Status = 'Pending';
            CREATE UNIQUE INDEX UX_Payments_Provider_ProviderReference ON dbo.Payments(Provider, ProviderReference) WHERE ProviderReference IS NOT NULL;

            CREATE TABLE dbo.PaymentStatusAuditLogs (
                AuditLogId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                PaymentId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Payments(PaymentId),
                AdminUserId BIGINT NULL FOREIGN KEY REFERENCES dbo.Users(UserId),
                OldStatus NVARCHAR(30) NOT NULL,
                NewStatus NVARCHAR(30) NOT NULL,
                TransactionReference NVARCHAR(200) NULL,
                Reason NVARCHAR(500) NOT NULL,
                ChangedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME())
            );

            CREATE TABLE dbo.InventoryTransactions (
                InventoryTransactionId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                ProductId BIGINT NOT NULL FOREIGN KEY REFERENCES dbo.Products(ProductId),
                QuantityChange INT NOT NULL,
                TransactionType NVARCHAR(30) NOT NULL,
                ReferenceOrderId BIGINT NULL FOREIGN KEY REFERENCES dbo.Orders(OrderId),
                CreatedAt DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
                Notes NVARCHAR(500) NULL,
                CONSTRAINT CK_Inventory_Quantity CHECK (QuantityChange <> 0),
                CONSTRAINT CK_Inventory_Type CHECK (TransactionType IN ('Sale', 'Return', 'Restock', 'Adjustment'))
            );
            """);

        var repoRoot = FindRepoRoot();
        foreach (var migrationFile in new[] { "007_AddProductsCatalogIndexes.sql", "008_AddUsersDirectoryIndex.sql" })
        {
            var path = Path.Combine(repoRoot, "Database", "Migrations", migrationFile);
            var sql = await File.ReadAllTextAsync(path);
            var batches = Regex.Split(sql, @"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                .Where(b => !string.IsNullOrWhiteSpace(b));
            foreach (var batch in batches)
            {
                await conn.ExecuteAsync(batch);
            }
        }

        return (dbName, connString, factory);
    }

    public static async Task DropIsolatedDatabaseAsync(string? dbName)
    {
        if (string.IsNullOrWhiteSpace(dbName) ||
            string.Equals(dbName, "EcommerceDb", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            SqlConnection.ClearAllPools();
            await using var masterConn = new SqlConnection(LocalDbMasterConnectionString);
            await masterConn.OpenAsync();
            await masterConn.ExecuteAsync($"""
                IF DB_ID(N'{dbName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{dbName}];
                END
                """);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WARN] Cleanup failed for isolated DB '{dbName}': {ex.Message}");
        }
    }

    public static async Task<(WebApplication App, HttpClient Client)> StartIsolatedApiHostAsync(
        IDbConnectionFactory factory,
        string environmentName = "Development",
        bool enableRateLimiter = true,
        PaymentExpirationOptions? expirationOptions = null)
    {
        const string jwtKey = "IsolatedAuditSuiteJwtKeyAtLeast32Bytes!!";
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environmentName
        });

        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = factory.CreateConnection().ConnectionString,
            ["JwtSettings:Key"] = jwtKey,
            ["JwtSettings:Issuer"] = "IsolatedAuditIssuer",
            ["JwtSettings:Audience"] = "IsolatedAuditAudience",
            ["JwtSettings:ExpirationMinutes"] = "60",
            ["PaymentExpiration:CardMinutes"] = (expirationOptions?.CardMinutes ?? 15).ToString(),
            ["PaymentExpiration:WalletMinutes"] = (expirationOptions?.WalletMinutes ?? 15).ToString(),
            ["PaymentExpiration:BankTransferHours"] = (expirationOptions?.BankTransferHours ?? 24).ToString(),
            ["PaymentExpiration:ScanIntervalSeconds"] = (expirationOptions?.ScanIntervalSeconds ?? 30).ToString(),
            ["PaymentExpiration:BatchSize"] = (expirationOptions?.BatchSize ?? 100).ToString()
        });

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        builder.Services.AddApplication(builder.Configuration);
        builder.Services.AddInfrastructure();
        builder.Services.RemoveAll<IDbConnectionFactory>();
        builder.Services.AddSingleton<IDbConnectionFactory>(factory);

        builder.Services.Configure<JwtSettings>(options =>
        {
            options.Key = jwtKey;
            options.Issuer = "IsolatedAuditIssuer";
            options.Audience = "IsolatedAuditAudience";
            options.ExpirationMinutes = 60;
        });

        builder.Services.Configure<PaymentExpirationOptions>(options =>
        {
            options.CardMinutes = expirationOptions?.CardMinutes ?? 15;
            options.WalletMinutes = expirationOptions?.WalletMinutes ?? 15;
            options.BankTransferHours = expirationOptions?.BankTransferHours ?? 24;
            options.ScanIntervalSeconds = expirationOptions?.ScanIntervalSeconds ?? 30;
            options.BatchSize = expirationOptions?.BatchSize ?? 100;
        });

        builder.Services.AddControllers()
            .AddApplicationPart(typeof(AuthController).Assembly);

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateIssuer = true,
                    ValidIssuer = "IsolatedAuditIssuer",
                    ValidateAudience = true,
                    ValidAudience = "IsolatedAuditAudience",
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = ClaimTypes.Name,
                    RoleClaimType = ClaimTypes.Role
                };

                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var userIdValue = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                        if (!long.TryParse(userIdValue, out var uid) || uid <= 0)
                        {
                            context.Fail("Invalid user identity.");
                            return;
                        }

                        var repo = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                        var user = await repo.GetByIdAsync(uid);
                        if (user is null || !user.IsActive || user.IsDeleted)
                        {
                            context.Fail("User account is inactive or unavailable.");
                            return;
                        }

                        var canonicalRole = string.Equals(user.Role?.Trim(), "Admin", StringComparison.OrdinalIgnoreCase)
                            ? "Admin"
                            : "Customer";

                        foreach (var identity in context.Principal!.Identities.OfType<ClaimsIdentity>())
                        {
                            var existing = identity.Claims
                                .Where(c => c.Type == identity.RoleClaimType || c.Type == ClaimTypes.Role)
                                .ToList();
                            foreach (var c in existing)
                                identity.RemoveClaim(c);
                            identity.AddClaim(new Claim(identity.RoleClaimType, canonicalRole));
                        }
                    }
                };
            });

        builder.Services.AddAuthorization();

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            if (enableRateLimiter)
            {
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                {
                    var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: key,
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 100,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        });
                });

                options.AddPolicy("Login", httpContext =>
                {
                    var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"login:{key}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 5,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        });
                });

                options.AddPolicy("Register", httpContext =>
                {
                    var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"register:{key}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 3,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        });
                });

                options.AddPolicy("CouponValidation", httpContext =>
                {
                    var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                                 ?? httpContext.Connection.RemoteIpAddress?.ToString()
                                 ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"coupon:{userId}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 10,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        });
                });
            }
            else
            {
                options.AddPolicy("Login", _ => RateLimitPartition.GetNoLimiter("none"));
                options.AddPolicy("Register", _ => RateLimitPartition.GetNoLimiter("none"));
                options.AddPolicy("CouponValidation", _ => RateLimitPartition.GetNoLimiter("none"));
            }

            options.OnRejected = async (context, token) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.HttpContext.Response.WriteAsync(
                    "Too many requests. Please try again later.",
                    token);
            };
        });

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();

        await app.StartAsync();
        var address = app.Urls.First();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        return (app, client);
    }
}
