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
using Ecommerce.API.Extensions;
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

    public const string SimulatorWebhookSecret = "isolated-audit-webhook-secret-32chars!";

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

        var repoRoot = FindRepoRoot();
        var migrationsDir = Path.Combine(repoRoot, "Database", "Migrations");
        var migrationFiles = Directory.GetFiles(migrationsDir, "*.sql")
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (migrationFiles.Length == 0)
            throw new InvalidOperationException($"No SQL migration scripts found in '{migrationsDir}'.");

        foreach (var path in migrationFiles)
        {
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
            ["PaymentExpiration:BatchSize"] = (expirationOptions?.BatchSize ?? 100).ToString(),
            ["PaymentProvider:UseSimulator"] = "true",
            ["PaymentProvider:WebhookSecret"] = SimulatorWebhookSecret
        });

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        builder.Services.AddApplication(builder.Configuration);
        builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
        builder.Services.RemoveAll<IDbConnectionFactory>();
        builder.Services.AddSingleton<IDbConnectionFactory>(factory);
        builder.Services.AddHealthChecks()
            .AddCheck<Ecommerce.API.Health.SqlConnectionHealthCheck>("database");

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
                    var key = httpContext.User.TryGetAuthenticatedUserId(out var couponUserId)
                        ? $"coupon:user:{couponUserId}"
                        : $"coupon:ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: key,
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
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                var problemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too Many Requests",
                    Detail = "Too many requests. Please try again later.",
                    Instance = context.HttpContext.Request.Path,
                    Type = "https://tools.ietf.org/html/rfc6585#section-4"
                };

                await context.HttpContext.Response.WriteAsJsonAsync(
                    problemDetails,
                    options: null,
                    contentType: "application/problem+json",
                    cancellationToken: token);
            };
        });

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.MapHealthChecks("/health").AllowAnonymous();
        app.MapControllers();

        await app.StartAsync();
        var address = app.Urls.First();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        return (app, client);
    }
}
