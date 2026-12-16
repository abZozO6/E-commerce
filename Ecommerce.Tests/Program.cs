using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.API.Controllers;
using Ecommerce.Application_BAL_;
using Ecommerce.Application_BAL_.DTOs.Orders;
using Ecommerce.Application_BAL_.DTOs.Payments;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Interfaces;
using Ecommerce.Core.Options;
using Ecommerce.Infrastructure;
using Ecommerce.Infrastructure_DAL_.BackgroundServices;
using System.Text.Json;
using Ecommerce.API.Middleware;
using Ecommerce.Core.Exceptions;
using Ecommerce.Infrastructure_DAL_.Data;
using Ecommerce.Infrastructure_DAL_.Providers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Ecommerce.Tests;

sealed class TestLoggerProvider : ILoggerProvider
{
    private readonly List<string> _logs;
    public TestLoggerProvider(List<string> logs) => _logs = logs;
    public ILogger CreateLogger(string categoryName) => new TestLogger(_logs, categoryName);
    public void Dispose() { }
}

sealed class TestLogger : ILogger
{
    private readonly List<string> _logs;
    private readonly string _category;
    public TestLogger(List<string> logs, string category) { _logs = logs; _category = category; }
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_logs)
        {
            _logs.Add($"[{logLevel}] [{_category}] {formatter(state, exception)} {(exception != null ? exception.ToString() : "")}");
        }
    }
}

sealed class SimulatedDbException : System.Data.Common.DbException
{
    public SimulatedDbException(string message) : base(message) { }
}

sealed class FakeHostEnvironment : IHostEnvironment
{
    public string EnvironmentName { get; set; } = Environments.Production;
    public string ApplicationName { get; set; } = "Ecommerce.Api";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
}

sealed class SpyPaymentProvider : IPaymentProvider
{
    public const string TestWebhookSecret = "legacy-test-webhook-secret-32chars!!";

    private readonly SimulatedPaymentProvider _inner = new(
        Options.Create(new SimulatedPaymentOptions
        {
            UseSimulator = true,
            WebhookSecret = TestWebhookSecret
        }));
    public int CreateSessionCallCount { get; private set; }
    public string ProviderName => _inner.ProviderName;

    public Task<ProviderSessionResult> CreateSessionAsync(
        long orderId,
        decimal amount,
        string currency,
        CancellationToken cancellationToken = default)
    {
        CreateSessionCallCount++;
        return _inner.CreateSessionAsync(orderId, amount, currency, cancellationToken);
    }

    public Task<ProviderNotificationResult> VerifyNotificationAsync(
        string payload,
        string signature,
        CancellationToken cancellationToken = default) =>
        _inner.VerifyNotificationAsync(payload, signature, cancellationToken);

    public Task<ProviderRefundResult> RefundAsync(
        string providerReference,
        decimal amount,
        CancellationToken cancellationToken = default) =>
        _inner.RefundAsync(providerReference, amount, cancellationToken);
}

class Program
{
    private const string ConnectionString = "Server=.;Database=EcommerceDb;Trusted_Connection=True;TrustServerCertificate=True;";

    static async Task<int> Main(string[] args)
    {
        if (args.Contains("--cors-only", StringComparer.OrdinalIgnoreCase))
        {
            return await CorsTestSuite.RunAsync();
        }

        if (args.Contains("--jwt-only", StringComparer.OrdinalIgnoreCase))
        {
            return await JwtConfigTestSuite.RunAsync();
        }

        if (args.Contains("--lockout-only", StringComparer.OrdinalIgnoreCase))
        {
            return await LockoutTestSuite.RunAsync();
        }

        if (args.Contains("--products-only", StringComparer.OrdinalIgnoreCase))
        {
            return await ProductsTestSuite.RunAsync();
        }

        if (args.Contains("--users-only", StringComparer.OrdinalIgnoreCase))
        {
            return await UsersTestSuite.RunAsync();
        }

        if (args.Contains("--contract-only", StringComparer.OrdinalIgnoreCase))
        {
            return await ContractTestSuite.RunAsync();
        }

        if (args.Contains("--catalog-only", StringComparer.OrdinalIgnoreCase))
        {
            return await CatalogAndEngagementTestSuite.RunAsync();
        }

        if (args.Contains("--orders-payments-only", StringComparer.OrdinalIgnoreCase))
        {
            return await OrdersPaymentsAndPipelineTestSuite.RunAsync();
        }

        if (args.Contains("--all-isolated", StringComparer.OrdinalIgnoreCase))
        {
            var suites = new (string Name, Func<Task<int>> Run)[]
            {
                ("--cors-only", CorsTestSuite.RunAsync),
                ("--jwt-only", JwtConfigTestSuite.RunAsync),
                ("--lockout-only", LockoutTestSuite.RunAsync),
                ("--products-only", ProductsTestSuite.RunAsync),
                ("--users-only", UsersTestSuite.RunAsync),
                ("--contract-only", ContractTestSuite.RunAsync),
                ("--catalog-only", CatalogAndEngagementTestSuite.RunAsync),
                ("--orders-payments-only", OrdersPaymentsAndPipelineTestSuite.RunAsync)
            };

            var overallExit = 0;
            var results = new List<(string Name, int ExitCode)>();

            foreach (var suite in suites)
            {
                var exit = await suite.Run();
                results.Add((suite.Name, exit));
                if (exit != 0) overallExit = 1;
            }

            Console.WriteLine("\n================================================================================");
            Console.WriteLine("  ALL ISOLATED AUDIT SUITES SUMMARY (EcommerceDb NOT TOUCHED)");
            Console.WriteLine("================================================================================");
            foreach (var (name, exit) in results)
            {
                Console.WriteLine($"  {(exit == 0 ? "[PASS]" : "[FAIL]")} {name}");
            }
            Console.WriteLine($"  Legacy DB-mutating Suites 1-12: [SKIPPED/BLOCKED] (Protected live EcommerceDb)");
            Console.WriteLine("================================================================================");

            return overallExit;
        }

        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE COD & PAYMENT EXPIRATION COMPLETE TEST SUITE (REAL SQL SERVER)      ");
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

        var createdOrderIds = new List<long>();
        var createdProductIds = new List<long>();
        var createdAddressIds = new List<long>();
        var createdCartIds = new List<long>();
        var createdCouponIds = new List<long>();
        var createdUserIds = new List<long>();
        WebApplication? testApp = null;

        using var cleanupConnection = new SqlConnection(ConnectionString);
        await cleanupConnection.OpenAsync();

        try
        {
            var inMemorySettings = new Dictionary<string, string?>
            {
                { "ConnectionStrings:DefaultConnection", ConnectionString },
                { "JwtSettings:Key", "SuperSecretKeyForTestingAtLeast32BytesLong!" },
                { "JwtSettings:Issuer", "TestIssuer" },
                { "JwtSettings:Audience", "TestAudience" },
                { "JwtSettings:ExpirationMinutes", "60" },
                { "PaymentExpiration:CardMinutes", "15" },
                { "PaymentExpiration:WalletMinutes", "15" },
                { "PaymentExpiration:BankTransferHours", "24" },
                { "PaymentExpiration:ScanIntervalSeconds", "30" },
                { "PaymentExpiration:BatchSize", "100" },
                { "PaymentProvider:UseSimulator", "true" },
                { "PaymentProvider:WebhookSecret", SpyPaymentProvider.TestWebhookSecret }
            };

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(inMemorySettings)
                .Build();

            var spyProvider = new SpyPaymentProvider();

            var services = new ServiceCollection();
            services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning));
            services.AddSingleton<IConfiguration>(configuration);
            services.AddInfrastructure(configuration, new FakeHostEnvironment { EnvironmentName = Environments.Development });
            services.AddApplication(configuration);
            // Replace IPaymentProvider with spy decorator wrapping SimulatedPaymentProvider
            services.AddSingleton<IPaymentProvider>(spyProvider);
            services.AddSingleton<PaymentExpirationService>();

            var provider = services.BuildServiceProvider();
            var paymentRepo = provider.GetRequiredService<IPaymentRepository>();
            var orderRepo = provider.GetRequiredService<IOrderRepository>();
            var auditRepo = provider.GetRequiredService<IPaymentStatusAuditRepository>();
            var orderAuditRepo = provider.GetRequiredService<IOrderStatusAuditRepository>();
            var paymentService = provider.GetRequiredService<IPaymentService>();
            var orderService = provider.GetRequiredService<IOrderService>();
            var expirationService = provider.GetRequiredService<PaymentExpirationService>();
            var expirationOptions = provider.GetRequiredService<IOptions<PaymentExpirationOptions>>().Value;

            using var connection = new SqlConnection(ConnectionString);
            await connection.OpenAsync();

            var adminUserId = await connection.ExecuteScalarAsync<long>(
                "SELECT TOP 1 UserId FROM dbo.Users WHERE Role = 'Admin';");
            var customerUserId = await connection.ExecuteScalarAsync<long>(
                "SELECT TOP 1 UserId FROM dbo.Users WHERE Role = 'Customer';");

            Console.WriteLine($"Using Admin UserId: {adminUserId}, Customer UserId: {customerUserId}\n");

            // Helpers
            async Task<long> CreateTestOrderAsync(
                string orderStatus,
                string paymentStatus,
                decimal amount = 100.00m,
                long? userId = null,
                string paymentMethod = "Card")
            {
                const string sql = """
                    INSERT INTO dbo.Orders (
                        UserId, Status, PaymentStatus, PaymentMethod, Subtotal, DiscountAmount,
                        ShippingCost, TotalAmount, ShippingFullName, ShippingPhone,
                        ShippingCity, ShippingStreet
                    )
                    VALUES (
                        @UserId, @Status, @PaymentStatus, @PaymentMethod, @Amount, 0,
                        0, @Amount, 'Test Customer', '1234567890',
                        'Cairo', 'Main St'
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """;

                var orderId = await connection.ExecuteScalarAsync<long>(
                    sql,
                    new
                    {
                        UserId = userId ?? customerUserId,
                        Status = orderStatus,
                        PaymentStatus = paymentStatus,
                        PaymentMethod = paymentMethod,
                        Amount = amount
                    });

                createdOrderIds.Add(orderId);
                return orderId;
            }

            async Task<(long AddressId, long ProductId, long CartId)> PrepareCheckoutCartAsync(
                long userId,
                decimal unitPrice = 50.00m,
                int stock = 20,
                int cartQty = 2)
            {
                var addressId = await connection.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Addresses (UserId, Label, City, Street, Phone, BuildingDetails, IsDefault)
                    VALUES (@UserId, 'TestAddr', 'Cairo', '10 Nile St', '01000000000', 'Floor 2', 0);
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """, new { UserId = userId });
                createdAddressIds.Add(addressId);

                var sku = "COD-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
                var productId = await connection.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Products (CategoryId, Name, Slug, SKU, Price, StockQuantity, IsActive)
                    VALUES (1, @Name, @Slug, @SKU, @Price, @Stock, 1);
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """, new { Name = "Prod " + sku, Slug = "prod-" + sku.ToLowerInvariant(), SKU = sku, Price = unitPrice, Stock = stock });
                createdProductIds.Add(productId);

                var cartId = await connection.QuerySingleOrDefaultAsync<long?>(
                    "SELECT CartId FROM dbo.Carts WHERE UserId = @UserId;", new { UserId = userId });
                if (!cartId.HasValue)
                {
                    cartId = await connection.ExecuteScalarAsync<long>("""
                        INSERT INTO dbo.Carts (UserId) VALUES (@UserId);
                        SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                        """, new { UserId = userId });
                }
                createdCartIds.Add(cartId.Value);

                await connection.ExecuteAsync("DELETE FROM dbo.CartItems WHERE CartId = @CartId;", new { CartId = cartId.Value });
                await connection.ExecuteAsync("""
                    INSERT INTO dbo.CartItems (CartId, ProductId, Quantity)
                    VALUES (@CartId, @ProductId, @Quantity);
                    """, new { CartId = cartId.Value, ProductId = productId, Quantity = cartQty });

                return (addressId, productId, cartId.Value);
            }

            async Task<long> CreateTestCouponAsync(string code, decimal discountValue = 10.00m, int? usageLimit = 5)
            {
                var couponId = await connection.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Coupons (Code, DiscountType, DiscountValue, MinOrderAmount, MaxDiscountAmount, StartsAt, ExpiresAt, UsageLimit, IsActive)
                    VALUES (@Code, 'Fixed', @DiscountValue, 10.00, NULL, DATEADD(DAY, -1, SYSUTCDATETIME()), DATEADD(DAY, 7, SYSUTCDATETIME()), @UsageLimit, 1);
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """, new { Code = code, DiscountValue = discountValue, UsageLimit = usageLimit });
                createdCouponIds.Add(couponId);
                return couponId;
            }

            // ========================================================================
            // SUITE 1: EXISTING REPOSITORY INTEGRATION TESTS (T01 - T18)
            // ========================================================================
            Console.WriteLine("--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 1: Payment Repository Integration Tests (T01 - T18)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 100.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 100.00m, ExpiresAt = DateTime.UtcNow.AddMinutes(15) });
                var payment = await paymentRepo.GetByIdAsync(paymentId);
                Assert(payment != null && payment.Status == "Pending" && payment.PaidAt == null && payment.Amount == 100.00m && payment.ExpiresAt != null,
                    "T01: Payment creation succeeds, Status=Pending, PaidAt=null, ExpiresAt persisted");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 75.00m);
                await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 75.00m, ExpiresAt = DateTime.UtcNow.AddMinutes(15) });
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 75.00m, ExpiresAt = DateTime.UtcNow.AddMinutes(15) }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T02: Duplicate pending payment for same order rejected");
            }
            {
                var orderId = await CreateTestOrderAsync("Cancelled", "Pending", 50.00m);
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 50.00m }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T03: Payment creation rejected if order is Cancelled");
            }
            {
                var orderId = await CreateTestOrderAsync("Processing", "Paid", 50.00m);
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 50.00m }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T04: Payment creation rejected if order is Paid");
            }
            {
                var orderId = await CreateTestOrderAsync("Cancelled", "Refunded", 50.00m);
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 50.00m }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T05: Payment creation rejected if order is Refunded");
            }
            {
                var orderId = await CreateTestOrderAsync("Processing", "PartiallyRefunded", 50.00m);
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 50.00m }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T06: Payment creation rejected if order is PartiallyRefunded");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 50.00m);
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 0m }); }
                catch (ArgumentOutOfRangeException) { rejected = true; }
                Assert(rejected, "T07: Payment creation rejected if amount <= 0");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 150.00m);
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 99.00m }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T08: Payment creation rejected if amount != order.TotalAmount");
            }
            {
                var orderId1 = await CreateTestOrderAsync("Pending", "Pending", 60.00m);
                var orderId2 = await CreateTestOrderAsync("Pending", "Pending", 60.00m);
                var sharedRef = "UNIQUE-REF-" + Guid.NewGuid().ToString("N")[..8];
                await paymentRepo.CreateAsync(new Payment { OrderId = orderId1, Provider = "Simulator", ProviderReference = sharedRef, Amount = 60.00m });
                bool rejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId2, Provider = "Simulator", ProviderReference = sharedRef, Amount = 60.00m }); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T09: Duplicate ProviderReference rejected on create");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 80.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 80.00m });
                var updated = await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded", "TXN-T10-" + Guid.NewGuid().ToString("N")[..6]);
                var payment = await paymentRepo.GetByIdAsync(paymentId);
                var orderPaymentStatus = await connection.ExecuteScalarAsync<string>("SELECT PaymentStatus FROM dbo.Orders WHERE OrderId = @OrderId", new { OrderId = orderId });
                Assert(updated && payment?.Status == "Succeeded" && payment.PaidAt != null && orderPaymentStatus == "Paid",
                    "T10: Pending -> Succeeded sets PaidAt and orders.PaymentStatus=Paid");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 45.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 45.00m });
                var updated = await paymentRepo.UpdateStatusAsync(paymentId, "Failed", "TXN-T11-" + Guid.NewGuid().ToString("N")[..6]);
                var payment = await paymentRepo.GetByIdAsync(paymentId);
                var orderPaymentStatus = await connection.ExecuteScalarAsync<string>("SELECT PaymentStatus FROM dbo.Orders WHERE OrderId = @OrderId", new { OrderId = orderId });
                Assert(updated && payment?.Status == "Failed" && orderPaymentStatus == "Failed",
                    "T11: Pending -> Failed updates orders.PaymentStatus=Failed");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 30.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 30.00m });
                var updated = await paymentRepo.UpdateStatusAsync(paymentId, "Cancelled");
                var payment = await paymentRepo.GetByIdAsync(paymentId);
                var orderPaymentStatus = await connection.ExecuteScalarAsync<string>("SELECT PaymentStatus FROM dbo.Orders WHERE OrderId = @OrderId", new { OrderId = orderId });
                Assert(updated && payment?.Status == "Cancelled" && orderPaymentStatus == "Pending",
                    "T12: Pending -> Cancelled leaves orders.PaymentStatus untouched");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 40.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 40.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Failed");
                var updated = await paymentRepo.UpdateStatusAsync(paymentId, "Cancelled");
                var payment = await paymentRepo.GetByIdAsync(paymentId);
                Assert(updated && payment?.Status == "Cancelled", "T13: Failed -> Cancelled transition is allowed");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 55.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 55.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded");
                bool rejected = false;
                try { await paymentRepo.UpdateStatusAsync(paymentId, "Cancelled"); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T14: Succeeded -> Cancelled transition rejected");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 65.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 65.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Cancelled");
                bool rejected = false;
                try { await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded"); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T15: Cancelled -> Succeeded transition rejected");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 70.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 70.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded");
                await paymentRepo.UpdateStatusAsync(paymentId, "Refunded");
                bool rejected = false;
                try { await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded"); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "T16: Refunded -> Succeeded transition rejected");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 95.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 95.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded");
                var adminResult = await paymentRepo.AdminUpdateStatusAsync(paymentId, "Refunded", null, adminUserId, "Customer requested full refund.");
                var orderPaymentStatus = await connection.ExecuteScalarAsync<string>("SELECT PaymentStatus FROM dbo.Orders WHERE OrderId = @OrderId", new { OrderId = orderId });
                var audits = (await auditRepo.GetByPaymentIdAsync(paymentId)).ToList();
                Assert(adminResult == PaymentStatusUpdateResult.Updated && orderPaymentStatus == "Refunded" && audits.Any(a => a.NewStatus == "Refunded" && a.AdminUserId == adminUserId),
                    "T17: Succeeded -> Refunded updates order.PaymentStatus=Refunded and writes audit log");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 85.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 85.00m });
                var txnRef = "TXN-T18-" + Guid.NewGuid().ToString("N")[..6];
                await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded", txnRef);
                var retryResult = await paymentRepo.AdminUpdateStatusAsync(paymentId, "Succeeded", txnRef, adminUserId, "Redundant update attempt");
                Assert(retryResult == PaymentStatusUpdateResult.NoChange, "T18: Repeating same status update returns NoChange");
            }

            // ========================================================================
            // SUITE 2: EXISTING CONCURRENCY TESTS (C01 - C08)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 2: Payment Concurrency Tests (C01 - C08)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 110.00m);
                int successes = 0, failures = 0;
                var tasks = Enumerable.Range(0, 5).Select(async _ =>
                {
                    try { await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 110.00m }); Interlocked.Increment(ref successes); }
                    catch (InvalidOperationException) { Interlocked.Increment(ref failures); }
                });
                await Task.WhenAll(tasks);
                Assert(successes == 1 && failures == 4, "C01: 5 concurrent creations on same order -> 1 succeeded, 4 rejected");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 120.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 120.00m });
                var settleTask = Task.Run(async () => { try { return await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded", "TXN-C02-" + Guid.NewGuid().ToString("N")[..6]); } catch { return false; } });
                var cancelTask = Task.Run(async () => { try { return await paymentRepo.UpdateStatusAsync(paymentId, "Cancelled"); } catch { return false; } });
                var results = await Task.WhenAll(settleTask, cancelTask);
                var finalPayment = await paymentRepo.GetByIdAsync(paymentId);
                Assert(results.Count(r => r) == 1 && (finalPayment?.Status == "Succeeded" || finalPayment?.Status == "Cancelled"),
                    $"C02: Concurrent Settle vs Cancel serialized cleanly ({finalPayment?.Status})");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 130.00m);
                var p1 = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 130.00m });
                await paymentRepo.UpdateStatusAsync(p1, "Succeeded");
                var p2 = await connection.ExecuteScalarAsync<long>("INSERT INTO dbo.Payments (OrderId, Provider, Amount, Status) VALUES (@OrderId, 'Simulator', 130.00, 'Pending'); SELECT CAST(SCOPE_IDENTITY() AS BIGINT);", new { OrderId = orderId });
                bool blocked = false;
                try { await paymentRepo.UpdateStatusAsync(p2, "Succeeded"); }
                catch (InvalidOperationException) { blocked = true; }
                Assert(blocked, "C03: Defense-in-depth blocks 2nd payment from becoming Succeeded when order already Paid");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 140.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 140.00m });
                var txnRef = "TXN-C04-" + Guid.NewGuid().ToString("N")[..6];
                var tasks = Enumerable.Range(0, 4).Select(async _ => { try { return await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded", txnRef); } catch { return false; } });
                var res = await Task.WhenAll(tasks);
                Assert(res.All(r => r), "C04: 4 concurrent identical webhooks all succeed idempotently");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 150.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", ProviderReference = "REF-C05-" + Guid.NewGuid().ToString("N")[..6], Amount = 150.00m });
                bool blocked = false;
                try { await paymentService.RefundAsync(paymentId, adminUserId, "Premature refund"); }
                catch (InvalidOperationException) { blocked = true; }
                Assert(blocked, "C05: Refund blocked on Pending payment");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 160.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 160.00m, ExpiresAt = DateTime.UtcNow.AddMinutes(-2) });
                var settleTask = Task.Run(async () => { try { return await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded", "TXN-C06-" + Guid.NewGuid().ToString("N")[..6]); } catch { return false; } });
                var expireTask = Task.Run(async () => { try { return await paymentRepo.ExpirePaymentAsync(paymentId, "Expiration race") == PaymentStatusUpdateResult.Updated; } catch { return false; } });
                var res = await Task.WhenAll(settleTask, expireTask);
                var payment = await paymentRepo.GetByIdAsync(paymentId);
                Assert(res.Count(r => r) == 1 && (payment?.Status == "Succeeded" || payment?.Status == "Cancelled"),
                    $"C06: Settle vs Expiration race resolved cleanly ({payment?.Status})");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 170.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 170.00m });
                var t1 = Task.Run(async () => { try { return await paymentRepo.AdminUpdateStatusAsync(paymentId, "Succeeded", "TXN-C07-" + Guid.NewGuid().ToString("N")[..6], adminUserId, "Admin approved") == PaymentStatusUpdateResult.Updated; } catch { return false; } });
                var t2 = Task.Run(async () => { try { return await paymentRepo.AdminUpdateStatusAsync(paymentId, "Cancelled", null, adminUserId, "Cancel request") == PaymentStatusUpdateResult.Updated; } catch { return false; } });
                var res = await Task.WhenAll(t1, t2);
                Assert(res.Count(r => r) == 1, "C07: Concurrent Admin updates serialized cleanly");
            }
            {
                var o1 = await CreateTestOrderAsync("Pending", "Pending", 180.00m);
                var o2 = await CreateTestOrderAsync("Pending", "Pending", 180.00m);
                var sharedRef = "RACE-REF-" + Guid.NewGuid().ToString("N")[..8];
                int ok = 0, dup = 0;
                await Task.WhenAll(
                    Task.Run(async () => { try { await paymentRepo.CreateAsync(new Payment { OrderId = o1, Provider = "Simulator", ProviderReference = sharedRef, Amount = 180.00m }); Interlocked.Increment(ref ok); } catch (InvalidOperationException) { Interlocked.Increment(ref dup); } }),
                    Task.Run(async () => { try { await paymentRepo.CreateAsync(new Payment { OrderId = o2, Provider = "Simulator", ProviderReference = sharedRef, Amount = 180.00m }); Interlocked.Increment(ref ok); } catch (InvalidOperationException) { Interlocked.Increment(ref dup); } })
                );
                Assert(ok == 1 && dup == 1, "C08: Provider reference reuse race -> 1 succeeded, 1 collision blocked");
            }

            // ========================================================================
            // SUITE 3 & 4: WEBHOOK & REFUND TESTS (W01 - W04, R01 - R04)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 3 & 4: Webhook & Refund Regression Tests (W01 - W04, R01 - R04)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 200.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 200.00m });
                var (payload, sig) = SimulatedPaymentProvider.BuildWebhookPayload(
                    paymentId,
                    "Succeeded",
                    SpyPaymentProvider.TestWebhookSecret,
                    "SIM-W01-" + Guid.NewGuid().ToString("N")[..6]);
                var ok = await paymentService.ProcessWebhookAsync(payload, sig);
                var p = await paymentRepo.GetByIdAsync(paymentId);
                Assert(ok && p?.Status == "Succeeded", "W01: Valid webhook + HMAC succeeds");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 210.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", Amount = 210.00m });
                var (payload, _) = SimulatedPaymentProvider.BuildWebhookPayload(paymentId, "Succeeded", SpyPaymentProvider.TestWebhookSecret);
                bool rejected = false;
                try { await paymentService.ProcessWebhookAsync(payload, "sha256=0000000000000000000000000000000000000000000000000000000000000000"); }
                catch (UnauthorizedAccessException) { rejected = true; }
                Assert(rejected, "W02: Invalid HMAC signature rejected");
            }
            {
                bool rejected = false;
                try { await paymentService.ProcessWebhookAsync("paymentId=1&status=Succeeded", ""); }
                catch (ArgumentException) { rejected = true; }
                Assert(rejected, "W03: Missing signature header rejected");
            }
            {
                var (payload, sig) = SimulatedPaymentProvider.BuildWebhookPayload(999999999L, "Succeeded", SpyPaymentProvider.TestWebhookSecret);
                var ok = await paymentService.ProcessWebhookAsync(payload, sig);
                Assert(!ok, "W04: Webhook for non-existent payment returns false safely");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 250.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", ProviderReference = "SIM-R01-" + Guid.NewGuid().ToString("N")[..6], Amount = 250.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded");
                var res = await paymentService.RefundAsync(paymentId, adminUserId, "Customer requested refund.");
                var p = await paymentRepo.GetByIdAsync(paymentId);
                Assert(res == PaymentStatusUpdateResult.Updated && p?.Status == "Refunded", "R01: Full refund transitions Succeeded -> Refunded");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 260.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", ProviderReference = "SIM-R02-" + Guid.NewGuid().ToString("N")[..6], Amount = 260.00m });
                bool rejected = false;
                try { await paymentService.RefundAsync(paymentId, adminUserId, "Invalid"); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "R02: Refund on Pending payment rejected");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 270.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", ProviderReference = "SIM-R03-" + Guid.NewGuid().ToString("N")[..6], Amount = 270.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Failed");
                bool rejected = false;
                try { await paymentService.RefundAsync(paymentId, adminUserId, "Invalid"); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "R03: Refund on Failed payment rejected");
            }
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 280.00m);
                var paymentId = await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "Simulator", ProviderReference = "SIM-R04-" + Guid.NewGuid().ToString("N")[..6], Amount = 280.00m });
                await paymentRepo.UpdateStatusAsync(paymentId, "Succeeded");
                bool rejected = false;
                try { await paymentService.RefundAsync(paymentId, adminUserId, "   "); }
                catch (ArgumentException) { rejected = true; }
                Assert(rejected, "R04: Refund with empty reason rejected");
            }

            // ========================================================================
            // SUITE 5: CHECKOUT TESTS (CHK01 - CHK11)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 5: Checkout Workflow Tests (COD & Online Methods) (CHK01 - CHK11)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // CHK01: Create COD order successfully, atomic Pending payment, no external provider call, ExpiresAt=NULL, stock reserved
            {
                var (addrId, prodId, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 60.00m, stock: 10, cartQty: 2);
                int callsBefore = spyProvider.CreateSessionCallCount;

                var orderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto
                {
                    AddressId = addrId,
                    PaymentMethod = "cashondelivery" // tests normalization
                });
                createdOrderIds.Add(orderId);

                int callsAfter = spyProvider.CreateSessionCallCount;
                var orderDto = await orderService.GetMyOrderByIdAsync(orderId, customerUserId);
                var payments = (await paymentService.GetMyPaymentsByOrderIdAsync(orderId, customerUserId)).ToList();
                var stockLeft = await connection.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId;", new { ProductId = prodId });

                Assert(orderDto != null &&
                       orderDto.PaymentMethod == "CashOnDelivery" &&
                       orderDto.Status == "Pending" &&
                       orderDto.PaymentStatus == "Pending" &&
                       orderDto.TotalAmount == 120.00m &&
                       callsAfter == callsBefore &&
                       payments.Count == 1 &&
                       payments[0].Provider == "CashOnDelivery" &&
                       payments[0].ProviderReference == null &&
                       payments[0].Status == "Pending" &&
                       payments[0].ExpiresAt == null &&
                       payments[0].Amount == 120.00m &&
                       stockLeft == 8,
                    "CHK01: COD checkout creates order + atomic Pending COD payment, 0 provider calls, ExpiresAt=NULL, stock reserved");
            }

            // CHK02: Create Card order successfully (no COD payment created)
            {
                var (addrId, _, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 40.00m, stock: 10, cartQty: 1);
                var orderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto { AddressId = addrId, PaymentMethod = "card" });
                createdOrderIds.Add(orderId);

                var orderDto = await orderService.GetMyOrderByIdAsync(orderId, customerUserId);
                var payments = (await paymentRepo.GetByOrderIdAsync(orderId)).ToList();

                Assert(orderDto?.PaymentMethod == "Card" && payments.Count == 0,
                    "CHK02: Card checkout saves PaymentMethod=Card without creating COD payment record");
            }

            // CHK03: Create Wallet order successfully
            {
                var (addrId, _, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 40.00m, stock: 10, cartQty: 1);
                var orderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto { AddressId = addrId, PaymentMethod = "Wallet" });
                createdOrderIds.Add(orderId);
                var orderDto = await orderService.GetMyOrderByIdAsync(orderId, customerUserId);
                Assert(orderDto?.PaymentMethod == "Wallet", "CHK03: Wallet checkout saves PaymentMethod=Wallet");
            }

            // CHK04: Create BankTransfer order successfully
            {
                var (addrId, _, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 40.00m, stock: 10, cartQty: 1);
                var orderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto { AddressId = addrId, PaymentMethod = "banktransfer" });
                createdOrderIds.Add(orderId);
                var orderDto = await orderService.GetMyOrderByIdAsync(orderId, customerUserId);
                Assert(orderDto?.PaymentMethod == "BankTransfer", "CHK04: BankTransfer checkout saves PaymentMethod=BankTransfer");
            }

            // CHK05: Reject unsupported payment methods
            {
                var (addrId, _, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 40.00m, stock: 10, cartQty: 1);
                bool rejected = false;
                try
                {
                    await orderService.CreateAsync(customerUserId, new CreateOrderDto { AddressId = addrId, PaymentMethod = "Crypto" });
                }
                catch (ArgumentException) { rejected = true; }
                Assert(rejected, "CHK05: Unsupported PaymentMethod rejected with ArgumentException");
            }

            // CHK06: Coupon applied on COD order sets COD payment Amount = discounted TotalAmount
            {
                var couponCode = "COD10-" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
                await CreateTestCouponAsync(couponCode, discountValue: 15.00m, usageLimit: 3);
                var (addrId, _, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 50.00m, stock: 10, cartQty: 2);

                var orderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto
                {
                    AddressId = addrId,
                    CouponCode = couponCode,
                    PaymentMethod = "CashOnDelivery"
                });
                createdOrderIds.Add(orderId);

                var orderDto = await orderService.GetMyOrderByIdAsync(orderId, customerUserId);
                var payments = (await paymentRepo.GetByOrderIdAsync(orderId)).ToList();

                Assert(orderDto?.Subtotal == 100.00m &&
                       orderDto.DiscountAmount == 15.00m &&
                       orderDto.TotalAmount == 85.00m &&
                       payments.Count == 1 &&
                       payments[0].Amount == 85.00m,
                    "CHK06: Coupon discount reflected in Order.TotalAmount and atomic COD Payment.Amount");
            }

            // ========================================================================
            // SUITE 6: ONLINE PAYMENT INITIATION & RETRY TESTS (ONL01 - ONL09)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 6: Online Payment Initiation & Retry Tests (ONL01 - ONL09)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // ONL01: Card, Wallet, BankTransfer get configured ExpiresAt durations
            {
                var cardOrder = await CreateTestOrderAsync("Pending", "Pending", 100.00m, paymentMethod: "Card");
                var walletOrder = await CreateTestOrderAsync("Pending", "Pending", 100.00m, paymentMethod: "Wallet");
                var bankOrder = await CreateTestOrderAsync("Pending", "Pending", 100.00m, paymentMethod: "BankTransfer");

                var nowBefore = DateTime.UtcNow;
                var cardInit = await paymentService.InitiatePaymentAsync(cardOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                var walletInit = await paymentService.InitiatePaymentAsync(walletOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                var bankInit = await paymentService.InitiatePaymentAsync(bankOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" });

                bool cardOk = cardInit.ExpiresAt.HasValue && cardInit.ExpiresAt.Value >= nowBefore.AddMinutes(14) && cardInit.ExpiresAt.Value <= nowBefore.AddMinutes(16);
                bool walletOk = walletInit.ExpiresAt.HasValue && walletInit.ExpiresAt.Value >= nowBefore.AddMinutes(14) && walletInit.ExpiresAt.Value <= nowBefore.AddMinutes(16);
                bool bankOk = bankInit.ExpiresAt.HasValue && bankInit.ExpiresAt.Value >= nowBefore.AddHours(23) && bankInit.ExpiresAt.Value <= nowBefore.AddHours(25);

                Assert(cardOk && walletOk && bankOk,
                    "ONL01: Card (15m), Wallet (15m), BankTransfer (24h) assign configured UTC ExpiresAt timestamps");
            }

            // ONL02: Retry after failure creates new PaymentId and ExpiresAt
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 120.00m, paymentMethod: "Card");
                var init = await paymentService.InitiatePaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                await paymentRepo.UpdateStatusAsync(init.PaymentId, "Failed");

                var retry = await paymentService.RetryPaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                var attempts = (await paymentService.GetMyPaymentsByOrderIdAsync(orderId, customerUserId)).ToList();

                Assert(retry.PaymentId != init.PaymentId && retry.ExpiresAt != null && attempts.Count == 2 && attempts.Any(a => a.PaymentId == retry.PaymentId && a.Status == "Pending"),
                    "ONL02: Retry after Failed creates a new Pending payment attempt with new PaymentId and ExpiresAt");
            }

            // ONL03: Retry after expiration (even if un-swept Pending past ExpiresAt) closes expired attempt and creates new one
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 120.00m, paymentMethod: "Card");
                var init = await paymentService.InitiatePaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });

                // Simulate expired timestamp before worker scan runs
                await connection.ExecuteAsync("UPDATE dbo.Payments SET ExpiresAt = DATEADD(MINUTE, -5, SYSUTCDATETIME()) WHERE PaymentId = @PaymentId;", new { init.PaymentId });

                var retry = await paymentService.RetryPaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                var firstAttempt = await paymentRepo.GetByIdAsync(init.PaymentId);
                var secondAttempt = await paymentRepo.GetByIdAsync(retry.PaymentId);

                Assert(firstAttempt?.Status == "Cancelled" && secondAttempt?.Status == "Pending" && retry.PaymentId != init.PaymentId,
                    "ONL03: Expired Pending attempt does not block retry; closes old attempt and creates new attempt atomically");
            }

            // ONL04: Prevent multiple active (non-expired) Pending attempts on Initiate or Retry
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 120.00m, paymentMethod: "Card");
                await paymentService.InitiatePaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                bool blocked = false;
                try { await paymentService.RetryPaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" }); }
                catch (InvalidOperationException) { blocked = true; }
                Assert(blocked, "ONL04: Active non-expired Pending attempt blocks duplicate RetryPaymentAsync");
            }

            // ONL05: Reject retry for Paid order & Cancelled order
            {
                var paidOrder = await CreateTestOrderAsync("Processing", "Paid", 100.00m, paymentMethod: "Card");
                var cancelledOrder = await CreateTestOrderAsync("Cancelled", "Pending", 100.00m, paymentMethod: "Card");
                bool paidBlocked = false, cancelBlocked = false;
                try { await paymentService.RetryPaymentAsync(paidOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" }); } catch (InvalidOperationException) { paidBlocked = true; }
                try { await paymentService.RetryPaymentAsync(cancelledOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" }); } catch (InvalidOperationException) { cancelBlocked = true; }
                Assert(paidBlocked && cancelBlocked, "ONL05: Retry rejected for Paid and Cancelled orders");
            }

            // ONL06: Reject incompatible provider/method combinations
            {
                var cardOrder = await CreateTestOrderAsync("Pending", "Pending", 100.00m, paymentMethod: "Card");
                var codOrder = await CreateTestOrderAsync("Pending", "Pending", 100.00m, paymentMethod: "CashOnDelivery");

                bool cardWithCodRejected = false, cardWithWalletRejected = false, codWithSimRejected = false;
                try { await paymentService.InitiatePaymentAsync(cardOrder, customerUserId, new CreatePaymentDto { Provider = "CashOnDelivery" }); } catch (InvalidOperationException) { cardWithCodRejected = true; }
                try { await paymentService.InitiatePaymentAsync(cardOrder, customerUserId, new CreatePaymentDto { Provider = "Wallet" }); } catch (InvalidOperationException) { cardWithWalletRejected = true; }
                try { await paymentService.InitiatePaymentAsync(codOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" }); } catch (InvalidOperationException) { codWithSimRejected = true; }

                Assert(cardWithCodRejected && cardWithWalletRejected && codWithSimRejected,
                    "ONL06: Incompatible provider/method combinations rejected");
            }

            // ========================================================================
            // SUITE 7: COD LIFECYCLE & COLLECTION TESTS (COD01 - COD12)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 7: COD Order Lifecycle & Collection Tests (COD01 - COD12)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // COD01..COD06: Full happy lifecycle: Pending -> Confirmed -> Processing -> Shipped (all unpaid!), reject Delivered before collection, Collect COD, then Delivered!
            {
                var (addrId, _, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 75.00m, stock: 10, cartQty: 2);
                var orderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto { AddressId = addrId, PaymentMethod = "CashOnDelivery" });
                createdOrderIds.Add(orderId);

                var rConfirm = await orderService.AdminUpdateStatusAsync(orderId, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Confirmed", Reason = "Confirm COD" });
                var rProcess = await orderService.AdminUpdateStatusAsync(orderId, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Processing", Reason = "Pack COD" });
                var rShip = await orderService.AdminUpdateStatusAsync(orderId, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Shipped", Reason = "Dispatch COD" });
                var rDeliverUnpaid = await orderService.AdminUpdateStatusAsync(orderId, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Delivered", Reason = "Attempt unpaid deliver" });

                Assert(rConfirm == OrderStatusUpdateResult.Updated &&
                       rProcess == OrderStatusUpdateResult.Updated &&
                       rShip == OrderStatusUpdateResult.Updated,
                    "COD01: Unpaid COD order transitions Pending -> Confirmed -> Processing -> Shipped");

                Assert(rDeliverUnpaid == OrderStatusUpdateResult.PaymentRequired,
                    "COD02: Marking unpaid COD order as Delivered rejected with PaymentRequired");

                var collectRes = await paymentService.CollectCodPaymentAsync(orderId, adminUserId, new CollectCodPaymentDto
                {
                    CollectionReference = "COURIER-REC-001",
                    Reason = "Cash collected upon delivery."
                });

                var payment = (await paymentRepo.GetByOrderIdAsync(orderId)).Single();
                var order = await orderRepo.GetByIdAsync(orderId);
                var paymentAudits = (await auditRepo.GetByPaymentIdAsync(payment.PaymentId)).ToList();

                Assert(collectRes == PaymentStatusUpdateResult.Updated &&
                       payment.Status == "Succeeded" &&
                       payment.PaidAt.HasValue &&
                       payment.ProviderReference == null &&
                       order?.PaymentStatus == "Paid" &&
                       paymentAudits.Any(a => a.NewStatus == "Succeeded" && a.AdminUserId == adminUserId && a.TransactionReference == "COURIER-REC-001"),
                    "COD03: CollectCodPaymentAsync sets Payment=Succeeded, Order.PaymentStatus=Paid, PaidAt UTC, ProviderReference=NULL, and writes audit");

                var rDeliverPaid = await orderService.AdminUpdateStatusAsync(orderId, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Delivered", Reason = "Delivered after COD payment" });
                Assert(rDeliverPaid == OrderStatusUpdateResult.Updated,
                    "COD04: COD order transitions Shipped -> Delivered after successful cash collection");

                // COD05: Duplicate collection rejected with AlreadyPaid
                var dupCollect = await paymentService.CollectCodPaymentAsync(orderId, adminUserId, new CollectCodPaymentDto { Reason = "Duplicate attempt" });
                Assert(dupCollect == PaymentStatusUpdateResult.AlreadyPaid,
                    "COD05: Duplicate COD collection returns AlreadyPaid");
            }

            // COD06: Online order retains payment-before-confirmation rule
            {
                var onlineOrder = await CreateTestOrderAsync("Pending", "Pending", 90.00m, paymentMethod: "Card");
                var res = await orderService.AdminUpdateStatusAsync(onlineOrder, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Confirmed", Reason = "Should fail" });
                Assert(res == OrderStatusUpdateResult.PaymentRequired,
                    "COD06: Online Card order still blocked from Confirmed before Paid");
            }

            // COD07: Reject COD collection for non-COD order
            {
                var cardOrder = await CreateTestOrderAsync("Pending", "Pending", 90.00m, paymentMethod: "Card");
                await paymentRepo.CreateAsync(new Payment { OrderId = cardOrder, Provider = "Simulator", Amount = 90.00m });
                var res = await paymentService.CollectCodPaymentAsync(cardOrder, adminUserId, new CollectCodPaymentDto { Reason = "Invalid COD on Card" });
                Assert(res == PaymentStatusUpdateResult.IncompatiblePaymentMethod,
                    "COD07: CollectCodPaymentAsync rejects non-COD order with IncompatiblePaymentMethod");
            }

            // COD08: Reject COD collection for Cancelled order & Returned order
            {
                var (addrId, _, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 50.00m, stock: 10, cartQty: 1);
                var cancelledCodId = await orderService.CreateAsync(customerUserId, new CreateOrderDto { AddressId = addrId, PaymentMethod = "CashOnDelivery" });
                createdOrderIds.Add(cancelledCodId);
                await orderService.CancelMyOrderAsync(cancelledCodId, customerUserId);

                var resCancelled = await paymentService.CollectCodPaymentAsync(cancelledCodId, adminUserId, new CollectCodPaymentDto { Reason = "Cancelled COD" });
                var cancelledCodPay = (await paymentRepo.GetByOrderIdAsync(cancelledCodId)).Single();

                var returnedCodId = await CreateTestOrderAsync("Returned", "Pending", 50.00m, paymentMethod: "CashOnDelivery");
                await paymentRepo.CreateAsync(new Payment { OrderId = returnedCodId, Provider = "CashOnDelivery", Amount = 50.00m });
                var resReturned = await paymentService.CollectCodPaymentAsync(returnedCodId, adminUserId, new CollectCodPaymentDto { Reason = "Returned COD" });

                Assert(resCancelled == PaymentStatusUpdateResult.InvalidState &&
                       cancelledCodPay.Status == "Cancelled" &&
                       resReturned == PaymentStatusUpdateResult.InvalidState,
                    "COD08: COD collection rejected for Cancelled and Returned orders; customer cancel closes pending COD payment");

                // COD09: Repository-level transaction compatibility (bypassing PaymentService)
                var rawCodOrder = await CreateTestOrderAsync("Pending", "Pending", 50.00m, paymentMethod: "CashOnDelivery");
                var rawCardOrder = await CreateTestOrderAsync("Pending", "Pending", 50.00m, paymentMethod: "Card");
                bool repoCodWithOnlineRejected = false, repoCardWithCodRejected = false;
                try { await paymentRepo.CreateAsync(new Payment { OrderId = rawCodOrder, Provider = "Simulator", Amount = 50.00m }); } catch (InvalidOperationException) { repoCodWithOnlineRejected = true; }
                try { await paymentRepo.CreateAsync(new Payment { OrderId = rawCardOrder, Provider = "CashOnDelivery", Amount = 50.00m }); } catch (InvalidOperationException) { repoCardWithCodRejected = true; }
                Assert(repoCodWithOnlineRejected && repoCardWithCodRejected,
                    "COD09: Repository-level transaction enforces PaymentMethod/Provider compatibility");

                // COD10: Admin cancellation closes active Pending payment atomically with audit
                var adminCancelCardOrder = await CreateTestOrderAsync("Pending", "Pending", 75.00m, paymentMethod: "Card");
                var activePayId = await paymentRepo.CreateAsync(new Payment { OrderId = adminCancelCardOrder, Provider = "Simulator", Amount = 75.00m, ExpiresAt = DateTime.UtcNow.AddMinutes(15) });
                var adminCancelRes = await orderService.AdminUpdateStatusAsync(adminCancelCardOrder, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Cancelled", Reason = "Out of stock" });
                var closedPay = await paymentRepo.GetByIdAsync(activePayId);
                var closedPayAudits = (await auditRepo.GetByPaymentIdAsync(activePayId)).ToList();
                Assert(adminCancelRes == OrderStatusUpdateResult.Updated &&
                       closedPay?.Status == "Cancelled" &&
                       closedPayAudits.Any(a => a.OldStatus == "Pending" && a.NewStatus == "Cancelled" && a.AdminUserId == adminUserId),
                    "COD10: Admin order cancellation closes active Pending payment atomically and logs audit");
            }

            // ========================================================================
            // SUITE 8: PAYMENT EXPIRATION WORKER TESTS (EXP01 - EXP06)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 8: Payment Expiration Background Worker Tests (EXP01 - EXP06)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                var couponCode = "EXP5-" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
                var couponId = await CreateTestCouponAsync(couponCode, discountValue: 5.00m, usageLimit: 1);
                var (addrId, prodId, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 50.00m, stock: 10, cartQty: 2);

                // Create Card order with coupon (stock goes 10 -> 8; coupon usage becomes 1/1)
                var cardOrderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto
                {
                    AddressId = addrId,
                    CouponCode = couponCode,
                    PaymentMethod = "Card"
                });
                createdOrderIds.Add(cardOrderId);

                var cardInit = await paymentService.InitiatePaymentAsync(cardOrderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });

                // Also create Wallet and BankTransfer expired payments, plus an old COD payment (must NOT expire!) and a future Card payment
                var walletOrder = await CreateTestOrderAsync("Pending", "Pending", 60.00m, paymentMethod: "Wallet");
                var walletInit = await paymentService.InitiatePaymentAsync(walletOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" });

                var bankOrder = await CreateTestOrderAsync("Pending", "Pending", 60.00m, paymentMethod: "BankTransfer");
                var bankInit = await paymentService.InitiatePaymentAsync(bankOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" });

                var futureOrder = await CreateTestOrderAsync("Pending", "Pending", 60.00m, paymentMethod: "Card");
                var futureInit = await paymentService.InitiatePaymentAsync(futureOrder, customerUserId, new CreatePaymentDto { Provider = "Simulator" });

                var codOrder = await CreateTestOrderAsync("Pending", "Pending", 60.00m, paymentMethod: "CashOnDelivery");
                var codPayId = await paymentRepo.CreateAsync(new Payment { OrderId = codOrder, Provider = "CashOnDelivery", Amount = 60.00m });

                // Age CreatedAt of COD back 48 hours AND make Card/Wallet/BankTransfer ExpiresAt in the past
                await connection.ExecuteAsync("""
                    UPDATE dbo.Payments SET ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME())
                    WHERE PaymentId IN (@P1, @P2, @P3);
                    UPDATE dbo.Payments SET CreatedAt = DATEADD(HOUR, -48, SYSUTCDATETIME())
                    WHERE PaymentId = @CodPayId;
                    """, new { P1 = cardInit.PaymentId, P2 = walletInit.PaymentId, P3 = bankInit.PaymentId, CodPayId = codPayId });

                var expiredCount = await expirationService.ProcessExpiredPaymentsAsync();

                var pCard = await paymentRepo.GetByIdAsync(cardInit.PaymentId);
                var pWallet = await paymentRepo.GetByIdAsync(walletInit.PaymentId);
                var pBank = await paymentRepo.GetByIdAsync(bankInit.PaymentId);
                var pFuture = await paymentRepo.GetByIdAsync(futureInit.PaymentId);
                var pCod = await paymentRepo.GetByIdAsync(codPayId);

                var cardOrderAfter = await orderRepo.GetByIdAsync(cardOrderId);
                var stockAfter = await connection.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId;", new { ProductId = prodId });
                var couponUsedCount = await connection.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM dbo.Orders WHERE CouponId = @CouponId AND Status <> 'Cancelled';", new { CouponId = couponId });

                Assert(expiredCount >= 3 &&
                       pCard?.Status == "Cancelled" &&
                       pWallet?.Status == "Cancelled" &&
                       pBank?.Status == "Cancelled",
                    "EXP01: Worker expires aged Card, Wallet, and BankTransfer Pending attempts");

                Assert(pCod?.Status == "Pending" && pFuture?.Status == "Pending",
                    "EXP02: Worker does NOT expire COD payments or non-expired online attempts");

                Assert(cardOrderAfter?.Status == "Pending" && stockAfter == 8 && couponUsedCount == 1,
                    "EXP03: Payment expiration does NOT cancel order, restore stock, or release coupon usage");

                // Retry succeeds after worker expiration
                var retryAfterWorker = await paymentService.RetryPaymentAsync(cardOrderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                Assert(retryAfterWorker.PaymentId != cardInit.PaymentId && retryAfterWorker.ExpiresAt > DateTime.UtcNow,
                    "EXP04: Customer can retry payment after background worker expiration");

                // Direct ExpirePaymentAsync on COD rejected
                bool codExpireRejected = false;
                try { await paymentRepo.ExpirePaymentAsync(codPayId, "Force COD expire test"); }
                catch (InvalidOperationException) { codExpireRejected = true; }
                Assert(codExpireRejected, "EXP05: Direct ExpirePaymentAsync on COD payment is explicitly rejected");

                // EXP06: Regression test verifying system-generated expiration audit log with NULL AdminUserId
                var cardAuditLogs = (await auditRepo.GetByPaymentIdAsync(cardInit.PaymentId)).ToList();
                var rawAuditRow = await connection.QuerySingleOrDefaultAsync<(long AuditLogId, long? AdminUserId, string OldStatus, string NewStatus, string Reason)>(
                    "SELECT TOP (1) AuditLogId, AdminUserId, OldStatus, NewStatus, Reason FROM dbo.PaymentStatusAuditLogs WHERE PaymentId = @PaymentId ORDER BY AuditLogId DESC;",
                    new { PaymentId = cardInit.PaymentId });

                Assert(cardAuditLogs.Count >= 1 &&
                       rawAuditRow.AuditLogId > 0 &&
                       rawAuditRow.AdminUserId == null &&
                       rawAuditRow.OldStatus == "Pending" &&
                       rawAuditRow.NewStatus == "Cancelled" &&
                       !string.IsNullOrWhiteSpace(rawAuditRow.Reason),
                    "EXP06: System-generated expiration inserts PaymentStatusAuditLogs record with AdminUserId=NULL without constraint violation");
            }

            // ========================================================================
            // SUITE 9: SECURITY & AUTHORIZATION TESTS (SEC01 - SEC06)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 9: Security, IDOR & Webhook Isolation Tests (SEC01 - SEC06)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            {
                // Verify [Authorize(Roles = "Admin")] on CollectCodPayment & AdminUpdateStatus & Refund
                var collectMethod = typeof(PaymentsController).GetMethod(nameof(PaymentsController.CollectCodPayment));
                var collectAuth = collectMethod?.GetCustomAttribute<AuthorizeAttribute>();
                Assert(collectAuth != null && collectAuth.Roles == "Admin",
                    "SEC01: CollectCodPayment endpoint requires [Authorize(Roles = \"Admin\")]");

                // Customer IDOR: Admin user (12) cannot initiate or view Customer (11)'s order payment
                var custOrderId = await CreateTestOrderAsync("Pending", "Pending", 100.00m, userId: customerUserId, paymentMethod: "Card");
                bool idorBlocked = false;
                try { await paymentService.InitiatePaymentAsync(custOrderId, adminUserId, new CreatePaymentDto { Provider = "Simulator" }); }
                catch (UnauthorizedAccessException) { idorBlocked = true; }
                var idorView = await orderService.GetMyOrderByIdAsync(custOrderId, adminUserId);
                Assert(idorBlocked && idorView == null, "SEC02: Customer IDOR prevented on InitiatePayment and GetMyOrderById");

                // Late webhook cannot settle Cancelled order
                var cancelledOnline = await CreateTestOrderAsync("Pending", "Pending", 100.00m, paymentMethod: "Card");
                var pOnline = await paymentRepo.CreateAsync(new Payment { OrderId = cancelledOnline, Provider = "Simulator", Amount = 100.00m });
                await orderService.CancelMyOrderAsync(cancelledOnline, customerUserId);
                var (pLoad, pSig) = SimulatedPaymentProvider.BuildWebhookPayload(
                    pOnline,
                    "Succeeded",
                    SpyPaymentProvider.TestWebhookSecret,
                    "LATE-TXN-" + Guid.NewGuid().ToString("N")[..6]);
                bool lateWebhookRejected = false;
                try { await paymentService.ProcessWebhookAsync(pLoad, pSig); }
                catch (InvalidOperationException) { lateWebhookRejected = true; }
                Assert(lateWebhookRejected, "SEC03: Late online webhook cannot mark a cancelled order Paid");

                // Online webhook cannot settle COD payment
                var codOrder = await CreateTestOrderAsync("Pending", "Pending", 100.00m, paymentMethod: "CashOnDelivery");
                var pCodId = await paymentRepo.CreateAsync(new Payment { OrderId = codOrder, Provider = "CashOnDelivery", Amount = 100.00m });
                var (codLoad, codSig) = SimulatedPaymentProvider.BuildWebhookPayload(pCodId, "Succeeded", SpyPaymentProvider.TestWebhookSecret);
                bool codWebhookRejected = false;
                try { await paymentService.ProcessWebhookAsync(codLoad, codSig); }
                catch (InvalidOperationException) { codWebhookRejected = true; }
                Assert(codWebhookRejected, "SEC04: Online webhook cannot settle a Cash on Delivery payment");
            }

            // ========================================================================
            // SUITE 10: COD & RETRY CONCURRENCY TESTS (CONC01 - CONC05)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 10: COD, Retry, Cancellation & Delivery Concurrency Tests (CONC01 - CONC05)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // CONC01: Two simultaneous COD collection requests
            {
                var orderId = await CreateTestOrderAsync("Shipped", "Pending", 120.00m, paymentMethod: "CashOnDelivery");
                await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "CashOnDelivery", Amount = 120.00m });

                var t1 = Task.Run(() => paymentService.CollectCodPaymentAsync(orderId, adminUserId, new CollectCodPaymentDto { Reason = "Collector 1" }));
                var t2 = Task.Run(() => paymentService.CollectCodPaymentAsync(orderId, adminUserId, new CollectCodPaymentDto { Reason = "Collector 2" }));
                var results = await Task.WhenAll(t1, t2);

                Assert(results.Count(r => r == PaymentStatusUpdateResult.Updated) == 1 &&
                       results.Count(r => r == PaymentStatusUpdateResult.AlreadyPaid) == 1,
                    "CONC01: Simultaneous COD collection requests -> exactly 1 Updated, 1 AlreadyPaid");
            }

            // CONC02: Expiration worker and successful webhook arriving concurrently
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 130.00m, paymentMethod: "Card");
                var init = await paymentService.InitiatePaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                await connection.ExecuteAsync("UPDATE dbo.Payments SET ExpiresAt = DATEADD(SECOND, -5, SYSUTCDATETIME()) WHERE PaymentId = @PaymentId;", new { init.PaymentId });

                var (payload, sig) = SimulatedPaymentProvider.BuildWebhookPayload(
                    init.PaymentId,
                    "Succeeded",
                    SpyPaymentProvider.TestWebhookSecret,
                    "CONC02-" + Guid.NewGuid().ToString("N")[..6]);

                var expireTask = Task.Run(() => expirationService.ProcessExpiredPaymentsAsync());
                var webhookTask = Task.Run(async () =>
                {
                    try { return await paymentService.ProcessWebhookAsync(payload, sig); }
                    catch (InvalidOperationException) { return false; }
                });

                await Task.WhenAll(expireTask, webhookTask);
                var finalPayment = await paymentRepo.GetByIdAsync(init.PaymentId);
                var finalOrder = await orderRepo.GetByIdAsync(orderId);

                bool consistent = (finalPayment?.Status == "Succeeded" && finalOrder?.PaymentStatus == "Paid") ||
                                  (finalPayment?.Status == "Cancelled" && finalOrder?.PaymentStatus == "Pending");
                Assert(consistent, $"CONC02: Expiration worker vs webhook serialized cleanly (Final={finalPayment?.Status}/{finalOrder?.PaymentStatus})");
            }

            // CONC03: Two simultaneous retry requests
            {
                var orderId = await CreateTestOrderAsync("Pending", "Pending", 140.00m, paymentMethod: "Card");
                var init = await paymentService.InitiatePaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" });
                await paymentRepo.UpdateStatusAsync(init.PaymentId, "Failed");

                int retryOk = 0, retryRejected = 0;
                await Task.WhenAll(
                    Task.Run(async () => { try { await paymentService.RetryPaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" }); Interlocked.Increment(ref retryOk); } catch (InvalidOperationException) { Interlocked.Increment(ref retryRejected); } }),
                    Task.Run(async () => { try { await paymentService.RetryPaymentAsync(orderId, customerUserId, new CreatePaymentDto { Provider = "Simulator" }); Interlocked.Increment(ref retryOk); } catch (InvalidOperationException) { Interlocked.Increment(ref retryRejected); } })
                );

                Assert(retryOk == 1 && retryRejected == 1,
                    "CONC03: Simultaneous retry requests -> 1 created, 1 blocked");
            }

            // CONC04: Customer cancellation and COD collection occurring concurrently
            {
                var (addrId, prodId, _) = await PrepareCheckoutCartAsync(customerUserId, unitPrice: 50.00m, stock: 10, cartQty: 2);
                var orderId = await orderService.CreateAsync(customerUserId, new CreateOrderDto { AddressId = addrId, PaymentMethod = "CashOnDelivery" });
                createdOrderIds.Add(orderId);

                var cancelTask = Task.Run(() => orderService.CancelMyOrderAsync(orderId, customerUserId));
                var collectTask = Task.Run(() => paymentService.CollectCodPaymentAsync(orderId, adminUserId, new CollectCodPaymentDto { Reason = "Concurrent collect" }));

                var cancelRes = await cancelTask;
                var collectRes = await collectTask;

                var finalOrder = await orderRepo.GetByIdAsync(orderId);
                var finalPayment = (await paymentRepo.GetByOrderIdAsync(orderId)).Single();
                var stockFinal = await connection.ExecuteScalarAsync<int>("SELECT StockQuantity FROM dbo.Products WHERE ProductId = @ProductId;", new { ProductId = prodId });

                bool consistentOutcome =
                    (cancelRes == OrderCancellationResult.Cancelled && collectRes == PaymentStatusUpdateResult.InvalidState && finalOrder?.Status == "Cancelled" && finalPayment.Status == "Cancelled" && stockFinal == 10) ||
                    (cancelRes == OrderCancellationResult.NotCancellable && collectRes == PaymentStatusUpdateResult.Updated && finalOrder?.Status == "Pending" && finalOrder.PaymentStatus == "Paid" && finalPayment.Status == "Succeeded" && stockFinal == 8);

                Assert(consistentOutcome,
                    $"CONC04: Customer cancel vs COD collection serialized safely (Order={finalOrder?.Status}/{finalOrder?.PaymentStatus}, Stock={stockFinal})");
            }

            // CONC05: Two simultaneous attempts to mark the same COD order Delivered
            {
                var orderId = await CreateTestOrderAsync("Shipped", "Pending", 160.00m, paymentMethod: "CashOnDelivery");
                await paymentRepo.CreateAsync(new Payment { OrderId = orderId, Provider = "CashOnDelivery", Amount = 160.00m });
                await paymentService.CollectCodPaymentAsync(orderId, adminUserId, new CollectCodPaymentDto { Reason = "Collected" });

                var d1 = Task.Run(() => orderService.AdminUpdateStatusAsync(orderId, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Delivered", Reason = "Deliver 1" }));
                var d2 = Task.Run(() => orderService.AdminUpdateStatusAsync(orderId, adminUserId, new AdminUpdateOrderStatusDto { NewStatus = "Delivered", Reason = "Deliver 2" }));
                var deliverResults = await Task.WhenAll(d1, d2);

                var deliverAudits = (await orderAuditRepo.GetByOrderIdAsync(orderId)).Count(a => a.NewStatus == "Delivered");
                Assert(deliverResults.Count(r => r == OrderStatusUpdateResult.Updated) == 1 &&
                       deliverResults.Count(r => r == OrderStatusUpdateResult.NoChange) == 1 &&
                       deliverAudits == 1,
                    "CONC05: Simultaneous Delivered updates -> 1 Updated, 1 NoChange, 1 audit entry");
            }

            // ========================================================================
            // SUITE 11: JWT Role Revalidation (AUTH-01) (AUTH01-01 - AUTH01-08)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 11: JWT Database Role Revalidation Tests (AUTH01-01 - AUTH01-08)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // Spin up an in-process ASP.NET Core test host with Kestrel on dynamic port
            var capturedErrorLogs = new List<string>();
            var apiBuilder = WebApplication.CreateBuilder();
            apiBuilder.Logging.ClearProviders(); // suppress web host logs during test run
            apiBuilder.Logging.AddProvider(new TestLoggerProvider(capturedErrorLogs));
            apiBuilder.WebHost.UseUrls("http://127.0.0.1:0");

            apiBuilder.Configuration["ConnectionStrings:DefaultConnection"] = ConnectionString;
            apiBuilder.Configuration["JwtSettings:Key"] = "SuperSecretKeyForTestingAtLeast32BytesLong!";
            apiBuilder.Configuration["JwtSettings:Issuer"] = "TestIssuer";
            apiBuilder.Configuration["JwtSettings:Audience"] = "TestAudience";
            apiBuilder.Configuration["JwtSettings:ExpirationMinutes"] = "60";
            apiBuilder.Configuration["PaymentProvider:UseSimulator"] = "true";
            apiBuilder.Configuration["PaymentProvider:WebhookSecret"] = SpyPaymentProvider.TestWebhookSecret;

            apiBuilder.Services.AddControllers().AddApplicationPart(typeof(OrdersController).Assembly);
            apiBuilder.Services.AddProblemDetails();
            apiBuilder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            apiBuilder.Services.AddRateLimiter(options =>
            {
                options.AddPolicy("Login", _ => RateLimitPartition.GetNoLimiter("none"));
                options.AddPolicy("Register", _ => RateLimitPartition.GetNoLimiter("none"));
            });
            apiBuilder.Services.AddApplication(apiBuilder.Configuration);
            apiBuilder.Services.AddInfrastructure(apiBuilder.Configuration, apiBuilder.Environment);
            apiBuilder.Services.AddSingleton<IPaymentProvider>(spyProvider);

            var testJwtSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes("SuperSecretKeyForTestingAtLeast32BytesLong!"));

            apiBuilder.Services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = testJwtSigningKey,
                    ValidateIssuer = true,
                    ValidIssuer = "TestIssuer",
                    ValidateAudience = true,
                    ValidAudience = "TestAudience",
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = ClaimTypes.Name,
                    RoleClaimType = ClaimTypes.Role
                };

                // The EXACT OnTokenValidated event logic from Ecommerce.Api/Program.cs:
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var userIdValue = context.Principal?
                            .FindFirst(ClaimTypes.NameIdentifier)?.Value;

                        if (!long.TryParse(userIdValue, out var userId) || userId <= 0)
                        {
                            context.Fail("Invalid user identity.");
                            return;
                        }

                        var userRepo = context.HttpContext.RequestServices
                            .GetRequiredService<IUserRepository>();

                        var logger = context.HttpContext.RequestServices
                            .GetService<ILoggerFactory>()?
                            .CreateLogger("Ecommerce.Security.Authentication");

                        User? user;
                        try
                        {
                            user = await userRepo.GetByIdAsync(userId);
                        }
                        catch (Exception ex)
                        {
                            logger?.LogError(
                                ex,
                                "Database error while validating authentication token for user {UserId}.",
                                userId);
                            context.Fail("An error occurred while validating user credentials.");
                            return;
                        }

                        if (user is null || !user.IsActive || user.IsDeleted)
                        {
                            context.Fail("User account is inactive or unavailable.");
                            return;
                        }

                        var rawRole = user.Role?.Trim();
                        string canonicalRole;

                        if (string.Equals(rawRole, "Admin", StringComparison.OrdinalIgnoreCase))
                        {
                            canonicalRole = "Admin";
                        }
                        else if (string.Equals(rawRole, "Customer", StringComparison.OrdinalIgnoreCase))
                        {
                            canonicalRole = "Customer";
                        }
                        else
                        {
                            logger?.LogWarning(
                                "Authentication rejected for user {UserId}: unrecognized or invalid database role '{Role}'.",
                                userId,
                                user.Role);

                            if (context.Principal?.Identities != null)
                            {
                                foreach (var identity in context.Principal.Identities)
                                {
                                    var roleType = !string.IsNullOrWhiteSpace(identity.RoleClaimType)
                                        ? identity.RoleClaimType
                                        : ClaimTypes.Role;

                                    var toRemove = identity.Claims
                                        .Where(c => c.Type == roleType ||
                                                    c.Type == ClaimTypes.Role ||
                                                    c.Type == "role" ||
                                                    c.Type == "roles" ||
                                                    c.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/role")
                                        .ToList();

                                    foreach (var c in toRemove)
                                    {
                                        identity.RemoveClaim(c);
                                    }
                                }
                            }

                            context.Fail("User account role is invalid.");
                            return;
                        }

                        var identities = context.Principal?.Identities.OfType<ClaimsIdentity>().ToList();
                        if (identities == null || identities.Count == 0)
                        {
                            context.Fail("Invalid user identity.");
                            return;
                        }

                        bool staleRoleDetected = false;

                        foreach (var identity in identities)
                        {
                            var roleClaimType = !string.IsNullOrWhiteSpace(identity.RoleClaimType)
                                ? identity.RoleClaimType
                                : ClaimTypes.Role;

                            var existingRoleClaims = identity.Claims
                                .Where(c => c.Type == roleClaimType ||
                                            c.Type == ClaimTypes.Role ||
                                            c.Type == "role" ||
                                            c.Type == "roles" ||
                                            c.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/role")
                                .ToList();

                            if (existingRoleClaims.Any(c => !string.Equals(c.Value, canonicalRole, StringComparison.Ordinal)))
                            {
                                staleRoleDetected = true;
                            }

                            foreach (var claim in existingRoleClaims)
                            {
                                identity.RemoveClaim(claim);
                            }

                            identity.AddClaim(new Claim(roleClaimType, canonicalRole));
                        }

                        if (staleRoleDetected)
                        {
                            logger?.LogWarning(
                                "Security: Stale role claim replaced for user {UserId}. Fresh database role '{Role}' applied.",
                                userId,
                                canonicalRole);
                        }
                    }
                };
            });

            apiBuilder.Services.AddAuthorization();

            testApp = apiBuilder.Build();
            testApp.UseExceptionHandler();
            testApp.UseRouting();
            testApp.UseRateLimiter();
            testApp.UseAuthentication();
            testApp.UseAuthorization();
            testApp.MapControllers();

            // API-03 Test Endpoints for Global Exception Handling
            testApp.MapGet("/api/test-errors/unexpected", () =>
            {
                throw new InvalidProgramException("Simulated unexpected crash in application logic.");
            });
            testApp.MapGet("/api/test-errors/validation", () =>
            {
                throw new ValidationException("Customer email address is malformed.");
            });
            testApp.MapGet("/api/test-errors/argument-null", () =>
            {
                throw new ArgumentNullException("phoneNumber", "Phone number is required.");
            });
            testApp.MapGet("/api/test-errors/notfound", () =>
            {
                throw new NotFoundException("Product with ID 999 was not found.");
            });
            testApp.MapGet("/api/test-errors/conflict", () =>
            {
                throw new ConflictException("Coupon code 'SAVE20' is already active.");
            });
            testApp.MapGet("/api/test-errors/unauthorized", () =>
            {
                throw new UnauthorizedException("API authentication token has expired.");
            });
            testApp.MapGet("/api/test-errors/forbidden", () =>
            {
                throw new ForbiddenException("You are not allowed to modify orders of other customers.");
            });
            testApp.MapGet("/api/test-errors/generic-unauthorized-access", () =>
            {
                throw new UnauthorizedAccessException("Generic operating system file access denied.");
            });
            testApp.MapGet("/api/test-errors/payment-provider-failure", () =>
            {
                throw new PaymentProviderException(
                    "Payment provider session creation failed.",
                    "Raw Secret Provider Payload Error: card_declined_fraud_risk_score_99");
            });
            testApp.MapGet("/api/test-errors/database", () =>
            {
                throw new SimulatedDbException("SQL Server connection pool exhausted.");
            });
            testApp.MapGet("/api/test-errors/nested-database-in-invalid-op", () =>
            {
                throw new InvalidOperationException("High level service failed.",
                    new Exception("Repository layer wrapper",
                        new SimulatedDbException("Timeout expired contacting SQL Server.")));
            });

            await testApp.StartAsync();

            var serverUri = new Uri(testApp.Urls.First());
            using var authHttpClient = new HttpClient { BaseAddress = serverUri };

            async Task<long> CreateAuthTestUserAsync(string role, bool isActive = true)
            {
                const string sql = """
                    INSERT INTO dbo.Users (
                        FullName, Email, PasswordHash, Role, IsActive, IsDeleted, CreatedAt
                    )
                    VALUES (
                        @FullName, @Email, @PasswordHash, @Role, @IsActive, 0, GETUTCDATE()
                    );
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """;

                var uniqueEmail = $"authtest_{Guid.NewGuid():N}@ecommerce.com";
                var uid = await connection.ExecuteScalarAsync<long>(
                    sql,
                    new
                    {
                        FullName = "Auth Test User",
                        Email = uniqueEmail,
                        PasswordHash = BCrypt.Net.BCrypt.HashPassword("TestPass123!", 4),
                        Role = role,
                        IsActive = isActive
                    });

                createdUserIds.Add(uid);
                return uid;
            }

            string GenerateCustomJwt(long userId, string email, IEnumerable<Claim> claims)
            {
                var credentials = new SigningCredentials(testJwtSigningKey, SecurityAlgorithms.HmacSha256);
                var token = new JwtSecurityToken(
                    issuer: "TestIssuer",
                    audience: "TestAudience",
                    claims: claims,
                    expires: DateTime.UtcNow.AddHours(1),
                    signingCredentials: credentials);
                return new JwtSecurityTokenHandler().WriteToken(token);
            }

            string GenerateToken(long userId, string email, string role)
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, userId.ToString()),
                    new(ClaimTypes.Name, "Auth Test User"),
                    new(ClaimTypes.Email, email),
                    new(ClaimTypes.Role, role)
                };
                return GenerateCustomJwt(userId, email, claims);
            }

            // AUTH01-01: Admin demotion
            {
                var demotedAdminId = await CreateAuthTestUserAsync("Admin", isActive: true);
                var staleAdminToken = GenerateToken(demotedAdminId, "admin@test.com", "Admin");

                // Demote in database to Customer
                await connection.ExecuteAsync(
                    "UPDATE dbo.Users SET Role = 'Customer' WHERE UserId = @UserId;",
                    new { UserId = demotedAdminId });

                // Request to Admin endpoint: /api/orders
                using var req = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleAdminToken);
                var resp = await authHttpClient.SendAsync(req);

                // Verify /api/auth/me returns updated role "Customer"
                using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleAdminToken);
                var meResp = await authHttpClient.SendAsync(meReq);
                var meBody = await meResp.Content.ReadAsStringAsync();

                Assert(resp.StatusCode == HttpStatusCode.Forbidden &&
                       meResp.StatusCode == HttpStatusCode.OK &&
                       meBody.Contains("\"Customer\""),
                    "AUTH01-01: Admin demoted to Customer gets HTTP 403 Forbidden on Admin endpoint and role is updated in principal",
                    $"resp={resp.StatusCode}, meResp={meResp.StatusCode}, meBody={meBody}");
            }

            // AUTH01-02: Customer promotion
            {
                var promotedCustId = await CreateAuthTestUserAsync("Customer", isActive: true);
                var staleCustToken = GenerateToken(promotedCustId, "customer@test.com", "Customer");

                // Promote in database to Admin
                await connection.ExecuteAsync(
                    "UPDATE dbo.Users SET Role = 'Admin' WHERE UserId = @UserId;",
                    new { UserId = promotedCustId });

                // Request to Admin endpoint
                using var req = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleCustToken);
                var resp = await authHttpClient.SendAsync(req);

                // Verify /api/auth/me returns updated role "Admin"
                using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staleCustToken);
                var meResp = await authHttpClient.SendAsync(meReq);
                var meBody = await meResp.Content.ReadAsStringAsync();

                Assert(resp.StatusCode == HttpStatusCode.OK &&
                       meResp.StatusCode == HttpStatusCode.OK &&
                       meBody.Contains("\"Admin\""),
                    "AUTH01-02: Promoted Customer gets HTTP 200 OK on Admin endpoint (reflects current database role)",
                    $"resp={resp.StatusCode}, meResp={meResp.StatusCode}, meBody={meBody}");
            }

            // AUTH01-03: Inactive user
            {
                var inactiveUserId = await CreateAuthTestUserAsync("Customer", isActive: true);
                var token = GenerateToken(inactiveUserId, "inactive@test.com", "Customer");

                await connection.ExecuteAsync(
                    "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @UserId;",
                    new { UserId = inactiveUserId });

                using var req = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var resp = await authHttpClient.SendAsync(req);

                Assert(resp.StatusCode == HttpStatusCode.Unauthorized,
                    "AUTH01-03: Inactive user (IsActive=0) gets HTTP 401 Unauthorized",
                    $"resp={resp.StatusCode}");
            }

            // AUTH01-04: Deleted user
            {
                var deletedUserId = await CreateAuthTestUserAsync("Customer", isActive: true);
                var token = GenerateToken(deletedUserId, "deleted@test.com", "Customer");

                await connection.ExecuteAsync(
                    "UPDATE dbo.Users SET IsDeleted = 1, DeletedAt = GETUTCDATE() WHERE UserId = @UserId;",
                    new { UserId = deletedUserId });

                using var req = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var resp = await authHttpClient.SendAsync(req);

                Assert(resp.StatusCode == HttpStatusCode.Unauthorized,
                    "AUTH01-04: Soft-deleted user (IsDeleted=1) gets HTTP 401 Unauthorized",
                    $"resp={resp.StatusCode}");
            }

            // AUTH01-05: Unknown role
            {
                var unknownRoleUserId = await CreateAuthTestUserAsync("Admin", isActive: true);
                var token = GenerateToken(unknownRoleUserId, "unknown@test.com", "Admin");

                await connection.ExecuteAsync("ALTER TABLE dbo.Users NOCHECK CONSTRAINT CK_Users_Role;");
                try
                {
                    await connection.ExecuteAsync(
                        "UPDATE dbo.Users SET Role = 'UnsupportedRole' WHERE UserId = @UserId;",
                        new { UserId = unknownRoleUserId });

                    using var req = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    var resp = await authHttpClient.SendAsync(req);

                    Assert(resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden,
                        "AUTH01-05: User with unsupported/unknown database role is denied Admin access",
                        $"resp={resp.StatusCode}");
                }
                finally
                {
                    await connection.ExecuteAsync(
                        "UPDATE dbo.Users SET Role = 'Customer' WHERE UserId = @UserId;",
                        new { UserId = unknownRoleUserId });
                    await connection.ExecuteAsync("ALTER TABLE dbo.Users WITH CHECK CHECK CONSTRAINT CK_Users_Role;");
                }
            }

            // AUTH01-06: Normal Customer access
            {
                var normalCustId = await CreateAuthTestUserAsync("Customer", isActive: true);
                var token = GenerateToken(normalCustId, "normalcust@test.com", "Customer");

                using var custReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                custReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var custResp = await authHttpClient.SendAsync(custReq);
                var custBody = await custResp.Content.ReadAsStringAsync();

                using var adminReq = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
                adminReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var adminResp = await authHttpClient.SendAsync(adminReq);

                Assert(custResp.StatusCode == HttpStatusCode.OK &&
                       custBody.Contains("\"Customer\"") &&
                       adminResp.StatusCode == HttpStatusCode.Forbidden,
                    "AUTH01-06: Normal active Customer accesses customer endpoint (200) and is denied Admin endpoint (403)",
                    $"custResp={custResp.StatusCode}, custBody={custBody}, adminResp={adminResp.StatusCode}");
            }

            // AUTH01-07: Normal Admin access
            {
                var normalAdminId = await CreateAuthTestUserAsync("Admin", isActive: true);
                var token = GenerateToken(normalAdminId, "normaladmin@test.com", "Admin");

                using var adminReq = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
                adminReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var adminResp = await authHttpClient.SendAsync(adminReq);

                using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var meResp = await authHttpClient.SendAsync(meReq);
                var meBody = await meResp.Content.ReadAsStringAsync();

                Assert(adminResp.StatusCode == HttpStatusCode.OK &&
                       meResp.StatusCode == HttpStatusCode.OK &&
                       meBody.Contains("\"Admin\""),
                    "AUTH01-07: Normal active Admin accesses Admin endpoint (200) and customer endpoint (200)",
                    $"adminResp={adminResp.StatusCode}, meResp={meResp.StatusCode}, meBody={meBody}");
            }

            // AUTH01-08: Stale Token with Multiple Inbound Role Claims Cleansed
            {
                var multiClaimUserId = await CreateAuthTestUserAsync("Customer", isActive: true);

                // Token intentionally contains multiple stale role claims
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, multiClaimUserId.ToString()),
                    new(ClaimTypes.Name, "Multi Claim User"),
                    new(ClaimTypes.Email, "multiclaim@test.com"),
                    new(ClaimTypes.Role, "Admin"),
                    new("role", "Admin"),
                    new("roles", "SuperAdmin"),
                    new("http://schemas.microsoft.com/ws/2008/06/identity/claims/role", "Admin")
                };
                var pollutedToken = GenerateCustomJwt(multiClaimUserId, "multiclaim@test.com", claims);

                using var req = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pollutedToken);
                var resp = await authHttpClient.SendAsync(req);

                using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
                meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pollutedToken);
                var meResp = await authHttpClient.SendAsync(meReq);
                var meBody = await meResp.Content.ReadAsStringAsync();

                Assert(resp.StatusCode == HttpStatusCode.Forbidden &&
                       meResp.StatusCode == HttpStatusCode.OK &&
                       meBody.Contains("\"Customer\""),
                    "AUTH01-08: Stale token with multiple conflicting role claims is cleansed, denying Admin access (403)",
                    $"resp={resp.StatusCode}, meResp={meResp.StatusCode}, meBody={meBody}");
            }

            // ========================================================================
            // SUITE 12: GLOBAL EXCEPTION HANDLING (API-03) (EX01 - EX18)
            // ========================================================================
            Console.WriteLine("\n--------------------------------------------------------------------------------");
            Console.WriteLine("SUITE 12: Global Exception Handling & RFC 7807 ProblemDetails (EX01 - EX18)");
            Console.WriteLine("--------------------------------------------------------------------------------");

            // Helper to parse and validate RFC 7807 ProblemDetails JSON
            static bool ValidateProblemDetails(
                string json,
                int expectedStatus,
                string? expectedTitle,
                string? expectedDetailSubstring,
                out string? traceId)
            {
                traceId = null;
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;

                    if (!root.TryGetProperty("status", out var s) || s.GetInt32() != expectedStatus) return false;
                    if (expectedTitle != null)
                    {
                        if (!root.TryGetProperty("title", out var t) || !string.Equals(t.GetString(), expectedTitle, StringComparison.OrdinalIgnoreCase)) return false;
                    }
                    if (!root.TryGetProperty("type", out var type) || !type.GetString()!.StartsWith("https://tools.ietf.org/html/rfc9110")) return false;
                    if (expectedDetailSubstring != null)
                    {
                        if (!root.TryGetProperty("detail", out var d) || !d.GetString()!.Contains(expectedDetailSubstring)) return false;
                    }

                    // TraceId check
                    if (root.TryGetProperty("traceId", out var tid)) traceId = tid.GetString();
                    else if (root.TryGetProperty("extensions", out var ext) && ext.TryGetProperty("traceId", out var extTid)) traceId = extTid.GetString();

                    return !string.IsNullOrWhiteSpace(traceId);
                }
                catch
                {
                    return false;
                }
            }

            // EX01: Unexpected exception -> 500 Internal Server Error with RFC 7807 ProblemDetails & traceId
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/unexpected");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.InternalServerError &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 500, "Internal Server Error", null, out var tid);
                Assert(valid, "EX01: Unexpected exception returns HTTP 500 with RFC 7807 ProblemDetails and traceId", $"status={resp.StatusCode}, body={body}");
            }

            // EX02: Validation exception (ValidationException) -> 400 Bad Request
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/validation");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.BadRequest &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 400, "Bad Request", "Customer email address is malformed.", out _);
                Assert(valid, "EX02: ValidationException returns HTTP 400 Bad Request with sanitized message", $"status={resp.StatusCode}, body={body}");
            }

            // EX03: ArgumentNullException -> 400 Bad Request with parameter info
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/argument-null");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.BadRequest &&
                             ValidateProblemDetails(body, 400, "Bad Request", "phoneNumber", out _);
                Assert(valid, "EX03: ArgumentNullException returns HTTP 400 Bad Request with clean parameter info", $"status={resp.StatusCode}, body={body}");
            }

            // EX04: Not Found exception (NotFoundException) -> 404 Not Found
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/notfound");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.NotFound &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 404, "Not Found", "Product with ID 999 was not found.", out _);
                Assert(valid, "EX04: NotFoundException returns HTTP 404 Not Found with RFC 7807 ProblemDetails", $"status={resp.StatusCode}, body={body}");
            }

            // EX05: Conflict exception (ConflictException) -> 409 Conflict
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/conflict");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.Conflict &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 409, "Conflict", "Coupon code 'SAVE20' is already active.", out _);
                Assert(valid, "EX05: ConflictException returns HTTP 409 Conflict with RFC 7807 ProblemDetails", $"status={resp.StatusCode}, body={body}");
            }

            // EX06: Unauthorized exception (UnauthorizedException) -> 401 Unauthorized
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/unauthorized");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.Unauthorized &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 401, "Unauthorized", "API authentication token has expired.", out _);
                Assert(valid, "EX06: UnauthorizedException returns HTTP 401 Unauthorized with RFC 7807 ProblemDetails", $"status={resp.StatusCode}, body={body}");
            }

            // EX07: Forbidden exception (ForbiddenException) -> 403 Forbidden
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/forbidden");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.Forbidden &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 403, "Forbidden", "You are not allowed to modify orders of other customers.", out _);
                Assert(valid, "EX07: ForbiddenException returns HTTP 403 Forbidden with RFC 7807 ProblemDetails", $"status={resp.StatusCode}, body={body}");
            }

            // EX08: Generic UnauthorizedAccessException -> 403 Forbidden (NOT 401) with ProblemDetails
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/generic-unauthorized-access");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.Forbidden &&
                             resp.StatusCode != HttpStatusCode.Unauthorized &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 403, "Forbidden", "Generic operating system file access denied.", out _);
                Assert(valid, "EX08: Generic UnauthorizedAccessException is mapped to HTTP 403 Forbidden (not 401)", $"status={resp.StatusCode}, body={body}");
            }

            // EX09: Payment provider session failure -> 502 Bad Gateway (NOT 409) and hides provider diagnostic details
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/payment-provider-failure");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.BadGateway &&
                             resp.StatusCode != HttpStatusCode.Conflict &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 502, "Bad Gateway", "The payment provider was unable to process the transaction. Please try again later.", out _) &&
                             !body.Contains("card_declined_fraud_risk_score_99"); // Raw provider payload must NOT leak
                Assert(valid, "EX09: PaymentProviderException returns HTTP 502 Bad Gateway (not 409) with safe client message", $"status={resp.StatusCode}, body={body}");
            }

            // EX10: Database/Infrastructure failure is mapped to 500 and NEVER misclassified as 409
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/database");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.InternalServerError &&
                             resp.StatusCode != HttpStatusCode.Conflict &&
                             ValidateProblemDetails(body, 500, "Internal Server Error", null, out _);
                Assert(valid, "EX10: Database/infrastructure exception is mapped to HTTP 500 (never misclassified as 409)", $"status={resp.StatusCode}, body={body}");
            }

            // EX11: Nested SQL exception wrapped in InvalidOperationException -> 500 ProblemDetails (NOT 409)
            {
                using var resp = await authHttpClient.GetAsync("/api/test-errors/nested-database-in-invalid-op");
                var body = await resp.Content.ReadAsStringAsync();
                bool valid = resp.StatusCode == HttpStatusCode.InternalServerError &&
                             resp.StatusCode != HttpStatusCode.Conflict &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 500, "Internal Server Error", null, out _);
                Assert(valid, "EX11: Nested SQL exception wrapped in InvalidOperationException is mapped to HTTP 500 (not 409)", $"status={resp.StatusCode}, body={body}");
            }

            // EX12: AuthController Register with invalid input -> 400 Bad Request with RFC 7807 ProblemDetails
            {
                var invalidDto = new { FullName = "", Email = "invalid-email-format", Password = "123" };
                using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register");
                req.Content = new StringContent(JsonSerializer.Serialize(invalidDto), Encoding.UTF8, "application/json");
                using var resp = await authHttpClient.SendAsync(req);
                var body = await resp.Content.ReadAsStringAsync();

                bool valid = resp.StatusCode == HttpStatusCode.BadRequest &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 400, null, null, out _);
                Assert(valid, "EX12: AuthController Register with invalid input returns HTTP 400 Bad Request with ProblemDetails", $"status={resp.StatusCode}, body={body}");
            }

            // EX13: AuthController Register with duplicate email -> 409 Conflict with RFC 7807 ProblemDetails
            {
                var uniqueEmail = $"audit-dup-{Guid.NewGuid():N}@test.com";
                var validDto = new { FullName = "Duplicate Test User", Email = uniqueEmail, Password = "SecurePassword123!" };

                // First registration succeeds
                using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register");
                req1.Content = new StringContent(JsonSerializer.Serialize(validDto), Encoding.UTF8, "application/json");
                using var resp1 = await authHttpClient.SendAsync(req1);
                var body1 = await resp1.Content.ReadAsStringAsync();
                using var doc1 = JsonDocument.Parse(body1);
                if (doc1.RootElement.TryGetProperty("userId", out var uid))
                {
                    createdUserIds.Add(uid.GetInt64());
                }

                // Second registration with duplicate email -> 409 Conflict
                using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register");
                req2.Content = new StringContent(JsonSerializer.Serialize(validDto), Encoding.UTF8, "application/json");
                using var resp2 = await authHttpClient.SendAsync(req2);
                var body2 = await resp2.Content.ReadAsStringAsync();

                bool valid = resp2.StatusCode == HttpStatusCode.Conflict &&
                             resp2.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body2, 409, "Conflict", "already exists", out _);
                Assert(valid, "EX13: AuthController Register with duplicate email returns HTTP 409 Conflict with ProblemDetails", $"status={resp2.StatusCode}, body={body2}");
            }

            // EX14: AuthController Login failure -> 401 Unauthorized with RFC 7807 ProblemDetails
            {
                var failDto = new { Email = "nonexistent-user@test.com", Password = "WrongPassword123!" };
                using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
                req.Content = new StringContent(JsonSerializer.Serialize(failDto), Encoding.UTF8, "application/json");
                using var resp = await authHttpClient.SendAsync(req);
                var body = await resp.Content.ReadAsStringAsync();

                bool valid = resp.StatusCode == HttpStatusCode.Unauthorized &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 401, "Unauthorized", "Invalid email or password.", out _);
                Assert(valid, "EX14: AuthController Login failure returns HTTP 401 Unauthorized with ProblemDetails", $"status={resp.StatusCode}, body={body}");
            }

            // EX15: PaymentService missing order -> 404 Not Found with RFC 7807 ProblemDetails
            {
                var custToken = GenerateToken(customerUserId, "customer@test.com", "Customer");
                using var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/order/999999999");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
                req.Content = new StringContent(
                    JsonSerializer.Serialize(new CreatePaymentDto { Provider = "Simulator" }),
                    Encoding.UTF8,
                    "application/json");

                using var resp = await authHttpClient.SendAsync(req);
                var body = await resp.Content.ReadAsStringAsync();

                bool valid = resp.StatusCode == HttpStatusCode.NotFound &&
                             resp.StatusCode != HttpStatusCode.Conflict &&
                             resp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                             ValidateProblemDetails(body, 404, "Not Found", "Order 999999999 was not found.", out _);

                Assert(valid, "EX15: PaymentService missing order raises NotFoundException -> HTTP 404 ProblemDetails (not 409)", $"status={resp.StatusCode}, body={body}");
            }

            // EX16: Real Controller Endpoint IDOR triggers ForbiddenException -> 403 ProblemDetails
            {
                // Customer (11) tries to initiate payment on an order belonging to Admin (12)
                var adminOrder = await CreateTestOrderAsync("Pending", "Pending", 150.00m, userId: adminUserId, paymentMethod: "Card");
                createdOrderIds.Add(adminOrder);
                var custToken = GenerateToken(customerUserId, "customer@test.com", "Customer");

                using var idorReq = new HttpRequestMessage(HttpMethod.Post, $"/api/payments/order/{adminOrder}");
                idorReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
                idorReq.Content = new StringContent(
                    JsonSerializer.Serialize(new CreatePaymentDto { Provider = "Simulator" }),
                    Encoding.UTF8,
                    "application/json");

                using var idorResp = await authHttpClient.SendAsync(idorReq);
                var idorBody = await idorResp.Content.ReadAsStringAsync();

                bool validIdor = idorResp.StatusCode == HttpStatusCode.Forbidden &&
                                 idorResp.Content.Headers.ContentType?.MediaType == "application/problem+json" &&
                                 ValidateProblemDetails(idorBody, 403, "Forbidden", "You are not allowed to pay for this order.", out _);

                Assert(validIdor, "EX16: Real PaymentsController IDOR raises ForbiddenException -> HTTP 403 RFC 7807 ProblemDetails", $"status={idorResp.StatusCode}, body={idorBody}");
            }

            // EX17: Production Security - No stack traces or internal secrets exposed in production mode
            {
                var prodEnv = new FakeHostEnvironment { EnvironmentName = Environments.Production };
                var prodHandler = new GlobalExceptionHandler(
                    testApp.Services.GetRequiredService<IProblemDetailsService>(),
                    testApp.Services.GetRequiredService<ILogger<GlobalExceptionHandler>>(),
                    prodEnv);

                var httpCtx = new DefaultHttpContext();
                httpCtx.Request.Path = "/api/secure-test";
                httpCtx.Response.Body = new MemoryStream();

                var secretEx = new Exception("INTERNAL_DB_PASSWORD=Secret_P@ssw0rd!; Server=10.0.0.1; at line 123 in DatabaseManager.cs");
                await prodHandler.TryHandleAsync(httpCtx, secretEx, CancellationToken.None);

                httpCtx.Response.Body.Seek(0, SeekOrigin.Begin);
                using var reader = new StreamReader(httpCtx.Response.Body);
                var prodJson = await reader.ReadToEndAsync();

                bool isSafe = httpCtx.Response.StatusCode == 500 &&
                              prodJson.Contains("An unexpected error occurred. Please try again later.") &&
                              !prodJson.Contains("Secret_P@ssw0rd!") &&
                              !prodJson.Contains("10.0.0.1") &&
                              !prodJson.Contains("line 123") &&
                              !prodJson.Contains("DatabaseManager.cs") &&
                              !prodJson.Contains("stackTrace") &&
                              !prodJson.Contains("StackTrace");

                Assert(isSafe, "EX17: Production mode returns generic safe message; never exposes stack traces or secrets", $"prodJson={prodJson}");
            }

            // EX18: Server-side logging captures unhandled exceptions with TraceId & normal endpoints continue working
            {
                bool logFound = false;
                lock (capturedErrorLogs)
                {
                    logFound = capturedErrorLogs.Any(l =>
                        l.Contains("Unhandled server exception") &&
                        l.Contains("TraceId"));
                }
                var adminToken = GenerateToken(adminUserId, "admin@test.com", "Admin");
                using var validReq = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
                validReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

                using var validResp = await authHttpClient.SendAsync(validReq);

                Assert(logFound && validResp.StatusCode == HttpStatusCode.OK,
                    "EX18: Server-side ILogger captures exception details and existing API endpoints continue functioning normally",
                    $"logFound={logFound}, normalStatus={validResp.StatusCode}");
            }

            // ========================================================================
            // SUMMARY
            // ========================================================================
            Console.WriteLine("\n================================================================================");
            Console.WriteLine($"TEST EXECUTION COMPLETED: {passed} PASSED, {failed} FAILED (TOTAL: {passed + failed})");
            Console.WriteLine("================================================================================");

            return failed > 0 ? 1 : 0;
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\n[FATAL ERROR] {ex}");
            Console.ResetColor();
            return 1;
        }
        finally
        {
            Console.WriteLine("Cleaning up test data...");
            if (testApp != null)
            {
                await testApp.StopAsync();
                await testApp.DisposeAsync();
            }
            if (createdUserIds.Count > 0)
            {
                await cleanupConnection.ExecuteAsync(
                    "DELETE FROM dbo.Users WHERE UserId IN @UserIds;",
                    new { UserIds = createdUserIds });
            }
            if (createdOrderIds.Count > 0)
            {
                await cleanupConnection.ExecuteAsync(
                    "DELETE FROM dbo.PaymentStatusAuditLogs WHERE PaymentId IN (SELECT PaymentId FROM dbo.Payments WHERE OrderId IN @OrderIds);",
                    new { OrderIds = createdOrderIds });
                await cleanupConnection.ExecuteAsync(
                    "DELETE FROM dbo.Payments WHERE OrderId IN @OrderIds;",
                    new { OrderIds = createdOrderIds });
                await cleanupConnection.ExecuteAsync(
                    "DELETE FROM dbo.OrderStatusAuditLogs WHERE OrderId IN @OrderIds;",
                    new { OrderIds = createdOrderIds });
                await cleanupConnection.ExecuteAsync(
                    "DELETE FROM dbo.InventoryTransactions WHERE ReferenceOrderId IN @OrderIds;",
                    new { OrderIds = createdOrderIds });
                await cleanupConnection.ExecuteAsync(
                    "DELETE FROM dbo.OrderItems WHERE OrderId IN @OrderIds;",
                    new { OrderIds = createdOrderIds });
                await cleanupConnection.ExecuteAsync(
                    "DELETE FROM dbo.Orders WHERE OrderId IN @OrderIds;",
                    new { OrderIds = createdOrderIds });
            }

            if (createdCartIds.Count > 0)
            {
                await cleanupConnection.ExecuteAsync("DELETE FROM dbo.CartItems WHERE CartId IN @CartIds;", new { CartIds = createdCartIds });
            }
            if (createdProductIds.Count > 0)
            {
                await cleanupConnection.ExecuteAsync("DELETE FROM dbo.Products WHERE ProductId IN @ProductIds;", new { ProductIds = createdProductIds });
            }
            if (createdAddressIds.Count > 0)
            {
                await cleanupConnection.ExecuteAsync("DELETE FROM dbo.Addresses WHERE AddressId IN @AddressIds;", new { AddressIds = createdAddressIds });
            }
            if (createdCouponIds.Count > 0)
            {
                await cleanupConnection.ExecuteAsync("DELETE FROM dbo.Coupons WHERE CouponId IN @CouponIds;", new { CouponIds = createdCouponIds });
            }
            Console.WriteLine("Cleanup completed.");
        }
    }
}
