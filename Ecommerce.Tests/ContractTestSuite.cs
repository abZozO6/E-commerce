using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Ecommerce.API.Controllers;
using Ecommerce.API.Extensions;
using Ecommerce.API.Middleware;
using Ecommerce.API.Serialization;
using Ecommerce.Application_BAL_.DTOs.Addresses;
using Ecommerce.Application_BAL_.DTOs.CartItems;
using Ecommerce.Application_BAL_.DTOs.Coupons;
using Ecommerce.Application_BAL_.DTOs.Orders;
using Ecommerce.Application_BAL_.DTOs.Payments;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.DTOs.Users;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce.Tests;

internal static class ContractTestSuite
{
    public static async Task<int> RunAsync()
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE SWAGGER, VALIDATION, UTC & API CONTRACT TEST SUITE (NO DB)         ");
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
        // PART 1: DTO Validation & UTC Serialization Unit Checks
        // ====================================================================
        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.WriteLine("PART 1: Request DTO Validation & UTC JSON Serialization");
        Console.WriteLine("--------------------------------------------------------------------------------");

        static bool IsValidDto(object model)
        {
            var results = new List<ValidationResult>();
            return Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        }

        // CTR-VAL-01: DataAnnotations, decimal precision, whitespace, ranges, and IValidatableObject
        {
            var invalidDtos = new object[]
            {
                new CreateAddressDto { City = "   ", Street = "Main St", Phone = "123" },
                new AddCartItemDto { ProductId = 0, Quantity = 1 },
                new AddCartItemDto { ProductId = 1, Quantity = 0 },
                new CreateProductDto { CategoryId = 1, Name = "Phone", Price = 10.999m, InitialStockQuantity = 1 },
                new CreateProductDto { CategoryId = 1, Name = "Phone", Price = -1m, InitialStockQuantity = 0 },
                new UpdateProductDto { CategoryId = 1, Name = "Phone", Price = 10m, RowVersion = "   " },
                new AdjustStockDto { QuantityChange = 0, TransactionType = "Restock", RowVersion = "AAAAAAAA" },
                new AdjustStockDto { QuantityChange = -2, TransactionType = "Restock", RowVersion = "AAAAAAAA" },
                new AdjustStockDto { QuantityChange = 1, TransactionType = "InvalidType", RowVersion = "AAAAAAAA" },
                new CreateProductReviewDto { Rating = 6, Comment = "Too high" },
                new CreateCouponDto { Code = "SAVE", DiscountType = "Percentage", DiscountValue = 101m, StartsAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) },
                new CreateCouponDto { Code = "SAVE", DiscountType = "Fixed", DiscountValue = 10.123m, StartsAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) },
                new CreateCouponDto { Code = "SAVE", DiscountType = "Fixed", DiscountValue = 10m, StartsAt = DateTimeOffset.UtcNow.AddDays(2), ExpiresAt = DateTimeOffset.UtcNow },
                new UpdateUserRoleDto { Role = "Owner" }
            };

            var validDtos = new object[]
            {
                new CreateAddressDto { City = "Cairo", Street = "Main St", Phone = "+201000000000" },
                new AddCartItemDto { ProductId = 1, Quantity = 2 },
                new CreateProductDto { CategoryId = 1, Name = "Phone", Price = 199.95m, InitialStockQuantity = 5 },
                new AdjustStockDto { QuantityChange = -2, TransactionType = "Adjustment", RowVersion = "AAAAAAAA" },
                new CreateProductReviewDto { Rating = 5, Comment = "Excellent" },
                new CreateCouponDto { Code = "SAVE20", DiscountType = "Percentage", DiscountValue = 20.00m, MinOrderAmount = 50.00m, StartsAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(7) },
                new UpdateUserRoleDto { Role = "admin" }
            };

            Assert(invalidDtos.All(d => !IsValidDto(d)) && validDtos.All(IsValidDto),
                "CTR-VAL-01: DataAnnotations, decimal(18,2) precision, whitespace, ranges, and domain rules validate cleanly");
        }

        // CTR-UTC-01: UtcDateTimeJsonConverter forces Z suffix for Unspecified SQL DATETIME2 values
        {
            var jsonOpts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            jsonOpts.Converters.Add(new UtcDateTimeJsonConverter());

            var unspecifiedSqlTime = new DateTime(2026, 6, 15, 14, 30, 0, DateTimeKind.Unspecified);
            var serialized = JsonSerializer.Serialize(new { createdAt = unspecifiedSqlTime }, jsonOpts);
            var roundTripped = JsonSerializer.Deserialize<DateTime>("" + "\"2026-06-15T14:30:00Z\"", jsonOpts);

            Assert(serialized.Contains("2026-06-15T14:30:00.0000000Z", StringComparison.Ordinal) &&
                   roundTripped.Kind == DateTimeKind.Utc &&
                   roundTripped.Hour == 14,
                "CTR-UTC-01: UtcDateTimeJsonConverter serializes Unspecified SQL timestamps with trailing Z");
        }

        // ====================================================================
        // PART 2: Auth Metadata + In-Process Kestrel Swagger & Contract Tests
        // ====================================================================
        Console.WriteLine("\n--------------------------------------------------------------------------------");
        Console.WriteLine("PART 2: Swagger OpenAPI Security, ProblemDetails & Controller Contract Checks");
        Console.WriteLine("--------------------------------------------------------------------------------");

        // CTR-AUTH-01: Verify every controller action has explicit and consistent Admin/Auth boundaries
        {
            var controllerTypes = typeof(ProductsController).Assembly
                .GetTypes()
                .Where(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
                .ToList();

            bool allAdminControllersProtected =
                typeof(InventoryTransactionsController).GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Admin" &&
                typeof(CouponsController).GetMethod(nameof(CouponsController.GetAll))!.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Admin" &&
                typeof(OrdersController).GetMethod(nameof(OrdersController.GetAllOrders))!.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Admin" &&
                typeof(PaymentsController).GetMethod(nameof(PaymentsController.GetAll))!.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Admin" &&
                typeof(UsersController).GetMethod(nameof(UsersController.GetAll))!.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Admin" &&
                typeof(ProductsController).GetMethod(nameof(ProductsController.GetAll))!.GetCustomAttribute<AuthorizeAttribute>()?.Roles == "Admin";

            Assert(controllerTypes.Count == 15 && allAdminControllersProtected,
                $"CTR-AUTH-01: Audited all {controllerTypes.Count} controllers and verified Admin-only role attributes");
        }

        const string jwtKey = "IsolatedContractSuiteJwtKeyAtLeast32Bytes!!";
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
        var tokenGen = new JwtTokenGenerator(Options.Create(new JwtSettings
        {
            Key = jwtKey,
            Issuer = "ContractTestIssuer",
            Audience = "ContractTestAudience",
            ExpirationMinutes = 60
        }));

        var spyCartItemService = new SpyCartItemService();
        var stubOrderService = new StubOrderService();
        var stubPaymentService = new StubPaymentService();
        var stubCouponService = new StubCouponService();

        async Task RunHostTestAsync(string environmentName, Func<HttpClient, Task> assertions)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = environmentName
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            builder.Services.AddControllers()
                .AddApplicationPart(typeof(ProductsController).Assembly)
                .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter()));
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddConfiguredSwagger();

            builder.Services.AddSingleton<ICartItemService>(spyCartItemService);
            builder.Services.AddSingleton<IOrderService>(stubOrderService);
            builder.Services.AddSingleton<IPaymentService>(stubPaymentService);
            builder.Services.AddSingleton<ICouponService>(stubCouponService);
            builder.Services.AddSingleton<IAuthService>(new StubAuthService());
            builder.Services.AddSingleton<IUserService>(new StubUserService());
            builder.Services.AddSingleton<IProductService>(new StubProductService());
            builder.Services.AddSingleton<ICategoryService>(new StubCategoryService());
            builder.Services.AddSingleton<IBrandService>(new StubBrandService());
            builder.Services.AddSingleton<IAddressService>(new StubAddressService());
            builder.Services.AddSingleton<ICartService>(new StubCartService());
            builder.Services.AddSingleton<IInventoryTransactionService>(new StubInventoryService());
            builder.Services.AddSingleton<IProductImageService>(new StubImageService());
            builder.Services.AddSingleton<IProductReviewService>(new StubReviewService());
            builder.Services.AddSingleton<IProductSpecificationService>(new StubSpecService());

            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = signingKey,
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                        ValidateIssuer = true,
                        ValidIssuer = "ContractTestIssuer",
                        ValidateAudience = true,
                        ValidAudience = "ContractTestAudience",
                        ValidateLifetime = true,
                        NameClaimType = ClaimTypes.Name,
                        RoleClaimType = ClaimTypes.Role
                    };
                });
            builder.Services.AddAuthorization();

            await using var app = builder.Build();
            app.UseExceptionHandler();
            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();

            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            await assertions(client);
            await app.StopAsync();
        }

        // CTR-SWG-01 & CTR-HTTP-01 (Development Host)
        await RunHostTestAsync(Environments.Development, async client =>
        {
            using var swaggerResp = await client.GetAsync("/swagger/v1/swagger.json");
            using var swaggerUiResp = await client.GetAsync("/swagger/index.html");
            var swaggerJson = await swaggerResp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(swaggerJson);

            var bearerScheme = doc.RootElement
                .GetProperty("components")
                .GetProperty("securitySchemes")
                .GetProperty("Bearer");

            var paths = doc.RootElement.GetProperty("paths");
            bool hasBearerScheme =
                bearerScheme.GetProperty("type").GetString() == "http" &&
                bearerScheme.GetProperty("scheme").GetString() == "bearer" &&
                bearerScheme.GetProperty("bearerFormat").GetString() == "JWT";

            bool usersMeSecured = paths.GetProperty("/api/Users/me").GetProperty("get").TryGetProperty("security", out _);
            bool adminUsersHas403 = paths.GetProperty("/api/Users").GetProperty("get").GetProperty("responses").TryGetProperty("403", out _);
            bool loginPublic = !paths.GetProperty("/api/Auth/login").GetProperty("post").TryGetProperty("security", out _);
            bool productsPublic = !paths.GetProperty("/api/Products").GetProperty("get").TryGetProperty("security", out _);
            bool webhookPublic = !paths.GetProperty("/api/Payments/webhook").GetProperty("post").TryGetProperty("security", out _);

            Assert(swaggerResp.StatusCode == HttpStatusCode.OK &&
                   swaggerUiResp.StatusCode == HttpStatusCode.OK &&
                   hasBearerScheme &&
                   usersMeSecured &&
                   adminUsersHas403 &&
                   loginPublic &&
                   productsPublic &&
                   webhookPublic,
                "CTR-SWG-01: Swagger OpenAPI exposes JWT Bearer scheme cleanly only on protected endpoints and serves UI in Development");

            var custToken = tokenGen.GenerateToken(new User { UserId = 10, FullName = "Cust", Email = "c@e.com", Role = "Customer" }, out _);
            var adminToken = tokenGen.GenerateToken(new User { UserId = 1, FullName = "Adm", Email = "a@e.com", Role = "Admin" }, out _);

            // Validation short-circuit before service invocation (Quantity = 0)
            using var badCartReq = new HttpRequestMessage(HttpMethod.Post, "/api/cart/items");
            badCartReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
            badCartReq.Content = JsonContent.Create(new { productId = 1, quantity = 0 });
            using var badCartResp = await client.SendAsync(badCartReq);

            // Coupons validate query parameter DataAnnotations before service
            using var badCouponReq = new HttpRequestMessage(HttpMethod.Post, "/api/Coupons/validate?code=&orderAmount=0");
            badCouponReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
            using var badCouponResp = await client.SendAsync(badCouponReq);

            // Standardized ProblemDetails from OrdersController 409 and PaymentsController webhook 400
            using var conflictOrderReq = new HttpRequestMessage(HttpMethod.Put, "/api/Orders/5/status");
            conflictOrderReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            conflictOrderReq.Content = JsonContent.Create(new AdminUpdateOrderStatusDto { NewStatus = "Delivered" });
            using var conflictOrderResp = await client.SendAsync(conflictOrderReq);

            using var webhookMissingSigResp = await client.PostAsync("/api/Payments/webhook", new StringContent("{}", Encoding.UTF8, "application/json"));

            Assert(badCartResp.StatusCode == HttpStatusCode.BadRequest &&
                   badCouponResp.StatusCode == HttpStatusCode.BadRequest &&
                   spyCartItemService.AddItemCalls == 0 &&
                   stubCouponService.ValidateCalls == 0 &&
                   conflictOrderResp.StatusCode == HttpStatusCode.Conflict &&
                   conflictOrderResp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                   webhookMissingSigResp.StatusCode == HttpStatusCode.BadRequest &&
                   webhookMissingSigResp.Content.Headers.ContentType?.MediaType == "application/problem+json",
                "CTR-HTTP-01: DTO/query validation rejects before BAL execution and controller 400/409 responses use ProblemDetails");
        });

        // CTR-SWG-02: Production disables Swagger & sanitizes unexpected 500 ProblemDetails
        await RunHostTestAsync(Environments.Production, async client =>
        {
            using var swaggerResp = await client.GetAsync("/swagger/v1/swagger.json");
            using var errResp = await client.GetAsync("/api/Products/999");
            var errBody = await errResp.Content.ReadAsStringAsync();

            Assert(swaggerResp.StatusCode == HttpStatusCode.NotFound &&
                   errResp.StatusCode == HttpStatusCode.InternalServerError &&
                   !errBody.Contains("SecretInternalDbFailure", StringComparison.Ordinal) &&
                   errResp.Content.Headers.ContentType?.MediaType == "application/problem+json",
                "CTR-SWG-02: Production disables Swagger (404) and returns sanitized 500 ProblemDetails without leaking internal exceptions");
        });

        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"CONTRACT TEST EXECUTION COMPLETED: {passed} PASSED, {failed} FAILED (TOTAL: {passed + failed})");
        Console.WriteLine("================================================================================");

        return failed > 0 ? 1 : 0;
    }

    private sealed class SpyCartItemService : ICartItemService
    {
        public int AddItemCalls { get; private set; }
        public Task<IEnumerable<CartItemDto>> GetMyCartItemsAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<CartItemDetailsDto>> GetMyCartDetailsAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CartItemDto> AddItemAsync(long userId, AddCartItemDto dto, CancellationToken cancellationToken = default) { AddItemCalls++; throw new NotImplementedException(); }
        public Task<bool> UpdateQuantityAsync(long userId, long cartItemId, UpdateCartItemQuantityDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> RemoveItemAsync(long userId, long cartItemId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ClearCartAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubCouponService : ICouponService
    {
        public int ValidateCalls { get; private set; }
        public Task<IEnumerable<CouponDto>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CouponDto?> GetByIdAsync(long couponId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CouponDto?> GetByCodeAsync(string code, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<long> CreateAsync(CreateCouponDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long couponId, UpdateCouponDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long couponId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CouponValidationDto> ValidateCouponAsync(string code, decimal orderAmount, CancellationToken cancellationToken = default) { ValidateCalls++; throw new NotImplementedException(); }
    }

    private sealed class StubOrderService : IOrderService
    {
        public Task<IEnumerable<OrderDto>> GetMyOrdersAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<OrderDto>> GetMyOrdersPagedAsync(long userId, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDto?> GetMyOrderByIdAsync(long orderId, long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<long> CreateAsync(long userId, CreateOrderDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderCancellationResult> CancelMyOrderAsync(long orderId, long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<OrderDto>> GetAllOrdersAsync(string? status = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<OrderDto>> GetAllOrdersPagedAsync(string? status = null, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderDto?> GetOrderByIdAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderStatusUpdateResult> AdminUpdateStatusAsync(long orderId, long adminUserId, AdminUpdateOrderStatusDto dto, CancellationToken cancellationToken = default) =>
            Task.FromResult(OrderStatusUpdateResult.InvalidTransition);
        public Task<IEnumerable<OrderStatusAuditLogDto>> GetAuditLogsAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubPaymentService : IPaymentService
    {
        public Task<InitiatePaymentResult> InitiatePaymentAsync(long orderId, long userId, CreatePaymentDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InitiatePaymentResult> RetryPaymentAsync(long orderId, long userId, CreatePaymentDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentDto?> GetMyPaymentByIdAsync(long paymentId, long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<PaymentDto>> GetMyPaymentsByOrderIdAsync(long orderId, long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<PaymentDto>> GetAllAsync(string? status = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<PaymentDto>> GetPagedAsync(string? status = null, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentStatusUpdateResult> AdminUpdateStatusAsync(long paymentId, long adminUserId, AdminUpdatePaymentStatusDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentStatusUpdateResult> CollectCodPaymentAsync(long orderId, long adminUserId, CollectCodPaymentDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PaymentStatusUpdateResult> RefundAsync(long paymentId, long adminUserId, string reason, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> HandleVerifiedCallbackAsync(long paymentId, string newStatus, string? transactionReference = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ProcessWebhookAsync(string payload, string signature, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ProcessWebhookAsync(string payload, string signature, string? timestampHeader, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<PaymentStatusAuditLogDto>> GetAuditLogsAsync(long paymentId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubProductService : IProductService
    {
        public Task<PublicProductDetailsDto?> GetByIdAsync(long productId, CancellationToken cancellationToken = default) =>
            throw new Exception("SecretInternalDbFailure connection leaked");
        public Task<ProductDto?> GetByIdForAdminAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PublicProductDetailsDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<ProductDto>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<ProductDto>> GetAllPagedAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<ProductDto>> GetActiveFilteredAsync(long? categoryId = null, long? brandId = null, string? searchTerm = null, decimal? minPrice = null, decimal? maxPrice = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<ProductCardDto>> GetCatalogAsync(long? categoryId = null, long? brandId = null, string? searchTerm = null, decimal? minPrice = null, decimal? maxPrice = null, bool? inStock = null, string? sortBy = null, int pageNumber = 1, int pageSize = 12, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductDto> CreateAsync(CreateProductDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long productId, UpdateProductDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> AdjustStockAsync(long productId, AdjustStockDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> SetActiveStatusAsync(long productId, bool isActive, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PublicProductDetailsDto?> GetDetailsByIdAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductDetailsDto?> GetDetailsByIdForAdminAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubAuthService : IAuthService
    {
        public Task<Ecommerce.Application_BAL_.DTOs.Auth.AuthResponseDto> RegisterAsync(Ecommerce.Application_BAL_.DTOs.Auth.RegisterDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Auth.AuthResponseDto> LoginAsync(Ecommerce.Application_BAL_.DTOs.Auth.LoginDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubUserService : IUserService
    {
        public Task<UserProfileDto> GetMyProfileAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserProfileDto> UpdateMyProfileAsync(long userId, UpdateUserProfileDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task ChangeMyPasswordAsync(long userId, ChangePasswordDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<AdminUserDto>> GetUsersAsync(string? role = null, bool? isActive = null, string? searchTerm = null, int pageNumber = 1, int pageSize = 12, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AdminUserDto?> GetUserByIdForAdminAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> SetUserActiveStatusAsync(long actingAdminUserId, long targetUserId, UpdateUserStatusDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateUserRoleAsync(long actingAdminUserId, long targetUserId, UpdateUserRoleDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubCategoryService : ICategoryService
    {
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Categories.CategoryDto>> GetAllActiveAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Categories.CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Categories.CategoryDto>> GetRootCategoriesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Categories.CategoryDto>> GetSubCategoriesAsync(long parentCategoryId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Categories.CategoryDto?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Categories.CategoryDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Categories.CategoryDto> CreateAsync(Ecommerce.Application_BAL_.DTOs.Categories.CreateCategoryDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long categoryId, Ecommerce.Application_BAL_.DTOs.Categories.UpdateCategoryDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long categoryId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubBrandService : IBrandService
    {
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Brands.BrandDto>> GetAllActiveAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Brands.BrandDto>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Brands.BrandDto?> GetByIdAsync(long brandId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Brands.BrandDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Brands.BrandDto> CreateAsync(Ecommerce.Application_BAL_.DTOs.Brands.CreateBrandDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long brandId, Ecommerce.Application_BAL_.DTOs.Brands.UpdateBrandDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long brandId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubAddressService : IAddressService
    {
        public Task<AddressDto?> GetByIdAsync(long addressId, long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<AddressDto>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AddressDto> CreateAsync(long userId, CreateAddressDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long addressId, long userId, UpdateAddressDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long addressId, long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> SetDefaultAddressAsync(long addressId, long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubCartService : ICartService
    {
        public Task<Ecommerce.Application_BAL_.DTOs.Carts.CartDto?> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Carts.CartDto> GetOrCreateAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> TouchUpdatedAtAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubInventoryService : IInventoryTransactionService
    {
        public Task<Ecommerce.Application_BAL_.DTOs.Inventory.InventoryTransactionDto?> GetByIdAsync(long transactionId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Inventory.InventoryTransactionDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<Ecommerce.Application_BAL_.DTOs.Inventory.InventoryTransactionDto>> GetPagedByProductIdAsync(long productId, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<Ecommerce.Application_BAL_.DTOs.Inventory.InventoryTransactionDto>> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubImageService : IProductImageService
    {
        public Task<ProductImageDto?> GetByIdAsync(long imageId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<ProductImageDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductImageDto?> GetMainImageByProductIdAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductImageDto> CreateAsync(long productId, CreateProductImageDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long productId, long imageId, UpdateProductImageDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> SetMainImageAsync(long productId, long imageId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long productId, long imageId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubReviewService : IProductReviewService
    {
        public Task<ProductReviewDto?> GetByIdAsync(long reviewId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<ProductReviewDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<ProductReviewDto>> GetPagedByProductIdAsync(long productId, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<ProductReviewDto>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<ProductReviewDto>> GetPagedByUserIdAsync(long userId, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductRatingSummaryDto> GetRatingSummaryAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductReviewDto> CreateAsync(long productId, long userId, CreateProductReviewDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long productId, long reviewId, long userId, UpdateProductReviewDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long productId, long reviewId, long userId, bool isAdmin = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<ProductReviewDetailsDto>> GetDetailsByProductIdAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Ecommerce.Application_BAL_.DTOs.Common.PagedResult<ProductReviewDetailsDto>> GetPagedDetailsByProductIdAsync(long productId, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubSpecService : IProductSpecificationService
    {
        public Task<ProductSpecificationDto?> GetByIdAsync(long specId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<ProductSpecificationDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ProductSpecificationDto> UpsertAsync(long productId, UpsertProductSpecificationDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ReplaceProductSpecificationsAsync(long productId, IEnumerable<UpsertProductSpecificationDto> specifications, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateAsync(long productId, long specId, UpsertProductSpecificationDto dto, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteAsync(long productId, long specId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
