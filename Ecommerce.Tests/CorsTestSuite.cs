using System;
using System.Collections.Generic;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Ecommerce.API.Extensions;
using Ecommerce.API.Middleware;
using Ecommerce.API.Options;
using Ecommerce.Core.Exceptions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce.Tests;

internal static class CorsTestSuite
{
    public static async Task<int> RunAsync()
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE API CORS ISOLATED TEST SUITE (NO DATABASE REQUIRED)                 ");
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

        // --------------------------------------------------------------------
        // 1. Startup Validation & Configuration Tests
        // --------------------------------------------------------------------
        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.WriteLine("PART 1: CORS Configuration, Normalization & Startup Validation Tests");
        Console.WriteLine("--------------------------------------------------------------------------------");

        static bool RejectsOrigins(string[]? origins, bool omitSection = false)
        {
            var data = new Dictionary<string, string?>();
            if (!omitSection && origins is not null)
            {
                for (var i = 0; i < origins.Length; i++)
                {
                    data[$"{CorsSettings.SectionName}:AllowedOrigins:{i}"] = origins[i];
                }
            }

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(data)
                .Build();

            var services = new ServiceCollection();
            try
            {
                services.AddConfiguredCors(config);
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        Assert(RejectsOrigins(null, omitSection: true),
            "CORS-VAL-01: Missing Cors section is rejected at startup");

        Assert(RejectsOrigins([]),
            "CORS-VAL-02: Empty Cors:AllowedOrigins array is rejected at startup");

        Assert(RejectsOrigins(["", "   "]),
            "CORS-VAL-03: Blank/whitespace origin entries are rejected");

        Assert(RejectsOrigins([" http://localhost:5173"]),
            "CORS-VAL-04: Origin with leading/trailing whitespace is rejected");

        Assert(RejectsOrigins(["*"]),
            "CORS-VAL-05: Wildcard '*' origin is rejected");

        Assert(RejectsOrigins(["https://*.example.com"]),
            "CORS-VAL-06: Wildcard subdomain origin is rejected");

        Assert(RejectsOrigins(["localhost:5173"]),
            "CORS-VAL-07: Scheme-less origin is rejected");

        Assert(RejectsOrigins(["ftp://localhost:5173"]),
            "CORS-VAL-08: Non-HTTP/HTTPS scheme is rejected");

        Assert(RejectsOrigins(["http://user:pass@localhost:5173"]),
            "CORS-VAL-09: Origin with userinfo is rejected");

        Assert(RejectsOrigins(["http://localhost:5173/"]),
            "CORS-VAL-10: Origin with trailing slash is rejected");

        Assert(RejectsOrigins(["http://localhost:5173/app"]),
            "CORS-VAL-11: Origin with path component is rejected");

        Assert(RejectsOrigins(["http://localhost:5173?foo=bar"]),
            "CORS-VAL-12: Origin with query string is rejected");

        Assert(RejectsOrigins(["http://localhost:5173#section"]),
            "CORS-VAL-13: Origin with fragment is rejected");

        var apiProjectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Ecommerce.Api"));
        var baseSettingsPath = Path.Combine(apiProjectDir, "appsettings.json");
        var devExampleSettingsPath = Path.Combine(apiProjectDir, "appsettings.Development.example.json");
        var devSettingsPath = Path.Combine(apiProjectDir, "appsettings.Development.json");

        var baseConfig = new ConfigurationBuilder()
            .AddJsonFile(baseSettingsPath, optional: false)
            .Build();

        var baseRejected = false;
        try
        {
            new ServiceCollection().AddConfiguredCors(baseConfig);
        }
        catch (InvalidOperationException)
        {
            baseRejected = true;
        }
        Assert(baseRejected,
            "CORS-VAL-14: Production appsettings.json has no default origins and requires explicit config");

        var devConfigBuilder = new ConfigurationBuilder()
            .AddJsonFile(baseSettingsPath, optional: false)
            .AddJsonFile(devExampleSettingsPath, optional: false);
        if (File.Exists(devSettingsPath))
        {
            devConfigBuilder.AddJsonFile(devSettingsPath, optional: false);
        }
        var devConfig = devConfigBuilder.Build();

        var devAccepted = false;
        try
        {
            new ServiceCollection().AddConfiguredCors(devConfig);
            devAccepted = true;
        }
        catch (Exception ex)
        {
            devAccepted = false;
            Console.WriteLine($"    Detail: {ex.Message}");
        }
        Assert(devAccepted,
            "CORS-VAL-15: Development appsettings.Development.example.json (and local override) passes AddConfiguredCors validation");

        Assert(RejectsOrigins(["http://localhost:0"]) &&
               RejectsOrigins(["https://example.com:0"]) &&
               RejectsOrigins(["http://localhost:65536"]) &&
               RejectsOrigins(["http://localhost:-1"]),
            "CORS-VAL-16: Port 0 and invalid ports are rejected");

        {
            var settings = new CorsSettings
            {
                AllowedOrigins =
                [
                    "http://example.com:80",
                    "https://example.com:443",
                    "https://app.example.com:8443",
                    "http://127.0.0.1:5173",
                    "http://[::1]:5173",
                    "HTTP://EXAMPLE.COM"
                ]
            };

            var normalized = settings.Validate();
            Assert(normalized.Length == 5 &&
                   normalized[0] == "http://example.com" &&
                   normalized[1] == "https://example.com" &&
                   normalized[2] == "https://app.example.com:8443" &&
                   normalized[3] == "http://127.0.0.1:5173" &&
                   normalized[4] == "http://[::1]:5173",
                "CORS-VAL-17: Explicit default ports normalize to browser Origin format while custom ports, IPv4, and IPv6 are preserved",
                $"normalized=[{string.Join(", ", normalized)}]");
        }

        // Environment variable binding test (Cors__AllowedOrigins__0 / __1)
        {
            Environment.SetEnvironmentVariable("Cors__AllowedOrigins__0", "https://shop.example.com");
            Environment.SetEnvironmentVariable("Cors__AllowedOrigins__1", "https://admin.example.com");
            try
            {
                var envConfig = new ConfigurationBuilder()
                    .AddJsonFile(baseSettingsPath, optional: false)
                    .AddEnvironmentVariables()
                    .Build();

                var bound = envConfig.GetSection(CorsSettings.SectionName).Get<CorsSettings>() ?? new CorsSettings();
                var validated = bound.Validate();
                new ServiceCollection().AddConfiguredCors(envConfig);

                Assert(validated.Length == 2 &&
                       validated[0] == "https://shop.example.com" &&
                       validated[1] == "https://admin.example.com",
                    "CORS-VAL-18: Environment variables Cors__AllowedOrigins__0 and __1 bind and pass AddConfiguredCors validation",
                    $"validated=[{string.Join(", ", validated)}]");
            }
            finally
            {
                Environment.SetEnvironmentVariable("Cors__AllowedOrigins__0", null);
                Environment.SetEnvironmentVariable("Cors__AllowedOrigins__1", null);
            }
        }

        // --------------------------------------------------------------------
        // 2. Live In-Process Kestrel CORS, Rate Limit, Exception & JWT Tests
        // --------------------------------------------------------------------
        Console.WriteLine("\n--------------------------------------------------------------------------------");
        Console.WriteLine("PART 2: Live In-Process Kestrel CORS, Preflight, Exception, Rate Limit & JWT Tests");
        Console.WriteLine("--------------------------------------------------------------------------------");

        const string jwtKey = "SuperSecretCorsTestKeyAtLeast32BytesLong!";
        const string jwtIssuer = "CorsTestIssuer";
        const string jwtAudience = "CorsTestAudience";
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Configuration.AddJsonFile(baseSettingsPath, optional: false);
        builder.Configuration.AddJsonFile(devExampleSettingsPath, optional: false);

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddConfiguredCors(builder.Configuration);

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy("StrictCorsTest", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 2,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.OnRejected = async (context, cancellationToken) =>
            {
                var response = context.HttpContext.Response;

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    response.Headers.RetryAfter = "60";
                }

                await response.WriteAsJsonAsync(
                    new
                    {
                        status = StatusCodes.Status429TooManyRequests,
                        message = "Too many requests. Please try again later."
                    },
                    cancellationToken);
            };
        });

        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = signingKey,
                ValidateIssuer = true,
                ValidIssuer = jwtIssuer,
                ValidateAudience = true,
                ValidAudience = jwtAudience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = ClaimTypes.Name,
                RoleClaimType = ClaimTypes.Role
            };
        });

        builder.Services.AddAuthorization();

        await using var app = builder.Build();

        // Mirror Ecommerce.Api/Program.cs middleware order (omitting HttpsRedirection in HTTP-only test host)
        app.UseExceptionHandler();
        app.UseRouting();
        app.UseCors(CorsSettings.PolicyName);
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/api/cors-test/public", () => Results.Ok(new { ok = true }))
            .AllowAnonymous();

        app.MapPost("/api/cors-test/echo", () => Results.Ok(new { echoed = true }))
            .AllowAnonymous();

        app.MapGet("/api/cors-test/protected", [Authorize] () => Results.Ok(new { authorized = true }));

        app.MapGet("/api/cors-test/admin", [Authorize(Roles = "Admin")] () => Results.Ok(new { admin = true }));

        app.MapGet("/api/cors-test/rate-limited", () => Results.Ok(new { limited = false }))
            .AllowAnonymous()
            .RequireRateLimiting("StrictCorsTest");

        app.MapGet("/api/cors-test/errors/validation", () =>
        {
            throw new ValidationException("Invalid test payload.");
        }).AllowAnonymous();

        app.MapGet("/api/cors-test/errors/notfound", () =>
        {
            throw new NotFoundException("Resource was not found.");
        }).AllowAnonymous();

        app.MapGet("/api/cors-test/errors/conflict", () =>
        {
            throw new ConflictException("Test conflict occurred.");
        }).AllowAnonymous();

        app.MapGet("/api/cors-test/errors/provider", () =>
        {
            throw new PaymentProviderException("Provider failed.", "secret-diagnostic");
        }).AllowAnonymous();

        app.MapGet("/api/cors-test/errors/unhandled", () =>
        {
            throw new InvalidProgramException("Internal unexpected error.");
        }).AllowAnonymous();

        await app.StartAsync();

        var serverUri = new Uri(app.Urls.First());
        using var client = new HttpClient { BaseAddress = serverUri };

        string CreateJwt(string role)
        {
            var creds = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, "42"),
                new(ClaimTypes.Name, "CORS Test User"),
                new(ClaimTypes.Email, "corstest@example.com"),
                new(ClaimTypes.Role, role)
            };
            var token = new JwtSecurityToken(
                issuer: jwtIssuer,
                audience: jwtAudience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(30),
                signingCredentials: creds);
            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        static string? GetHeader(HttpResponseMessage resp, string name)
        {
            if (resp.Headers.TryGetValues(name, out var values))
                return string.Join(", ", values);
            if (resp.Content.Headers.TryGetValues(name, out var contentValues))
                return string.Join(", ", contentValues);
            return null;
        }

        static int GetHeaderValueCount(HttpResponseMessage resp, string name) =>
            resp.Headers.TryGetValues(name, out var values) ? values.Count() : 0;

        static bool HasSingleVaryOrigin(HttpResponseMessage resp) =>
            resp.Headers.TryGetValues("Vary", out var values) &&
            values.ToList() is { Count: 1 } list &&
            string.Equals(list[0], "Origin", StringComparison.OrdinalIgnoreCase);

        // Test 1: http://localhost:5173 allowed, no AllowCredentials, single Vary: Origin
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/public");
            req.Headers.Add("Origin", "http://localhost:5173");
            using var resp = await client.SendAsync(req);

            var allowOrigin = GetHeader(resp, "Access-Control-Allow-Origin");
            var allowCreds = GetHeader(resp, "Access-Control-Allow-Credentials");
            var exposeHeaders = GetHeader(resp, "Access-Control-Expose-Headers");

            Assert(resp.StatusCode == HttpStatusCode.OK &&
                   allowOrigin == "http://localhost:5173" &&
                   GetHeaderValueCount(resp, "Access-Control-Allow-Origin") == 1 &&
                   allowCreds is null &&
                   HasSingleVaryOrigin(resp) &&
                   exposeHeaders is not null &&
                   exposeHeaders.Contains("Retry-After", StringComparison.OrdinalIgnoreCase),
                "CORS-HTTP-01: http://localhost:5173 receives ACAO, single Vary: Origin, exposes Retry-After, and omits ACAC",
                $"status={resp.StatusCode}, ACAO={allowOrigin}, VaryCount={GetHeaderValueCount(resp, "Vary")}, ACAC={allowCreds}, Expose={exposeHeaders}");
        }

        // Test 2: http://localhost:3000 allowed
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/public");
            req.Headers.Add("Origin", "http://localhost:3000");
            using var resp = await client.SendAsync(req);

            var allowOrigin = GetHeader(resp, "Access-Control-Allow-Origin");
            var allowCreds = GetHeader(resp, "Access-Control-Allow-Credentials");

            Assert(resp.StatusCode == HttpStatusCode.OK &&
                   allowOrigin == "http://localhost:3000" &&
                   allowCreds is null &&
                   HasSingleVaryOrigin(resp),
                "CORS-HTTP-02: http://localhost:3000 receives ACAO, single Vary: Origin, and omits ACAC",
                $"status={resp.StatusCode}, ACAO={allowOrigin}, ACAC={allowCreds}");
        }

        // Test 3: Unconfigured origin receives no ACAO header (not custom 403)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/public");
            req.Headers.Add("Origin", "https://evil.example.com");
            using var resp = await client.SendAsync(req);

            var allowOrigin = GetHeader(resp, "Access-Control-Allow-Origin");
            Assert(resp.StatusCode == HttpStatusCode.OK && allowOrigin is null,
                "CORS-HTTP-03: Unconfigured origin omits Access-Control-Allow-Origin",
                $"status={resp.StatusCode}, ACAO={allowOrigin}");
        }

        // Test 4: Missing Origin header on successful and error responses returns normal non-CORS responses
        {
            using var okResp = await client.GetAsync("/api/cors-test/public");
            using var errResp = await client.GetAsync("/api/cors-test/errors/notfound");

            Assert(okResp.StatusCode == HttpStatusCode.OK &&
                   GetHeader(okResp, "Access-Control-Allow-Origin") is null &&
                   GetHeader(okResp, "Access-Control-Expose-Headers") is null &&
                   errResp.StatusCode == HttpStatusCode.NotFound &&
                   GetHeader(errResp, "Access-Control-Allow-Origin") is null &&
                   GetHeader(errResp, "Access-Control-Expose-Headers") is null,
                "CORS-HTTP-04: Missing Origin header on 200 and 404 returns normal non-CORS responses without CORS headers");
        }

        // Test 5: OPTIONS preflight succeeds (204) for GET, POST, PUT, PATCH, DELETE with Authorization, Content-Type, and Accept
        {
            var methods = new[] { "GET", "POST", "PUT", "PATCH", "DELETE" };
            var allMethodsPassed = true;
            var failureDetail = string.Empty;

            foreach (var method in methods)
            {
                using var req = new HttpRequestMessage(HttpMethod.Options, "/api/cors-test/protected");
                req.Headers.Add("Origin", "http://localhost:5173");
                req.Headers.Add("Access-Control-Request-Method", method);
                req.Headers.Add("Access-Control-Request-Headers", "Authorization, Content-Type, Accept");
                using var resp = await client.SendAsync(req);

                var allowOrigin = GetHeader(resp, "Access-Control-Allow-Origin");
                var allowMethods = GetHeader(resp, "Access-Control-Allow-Methods");
                var allowHeaders = GetHeader(resp, "Access-Control-Allow-Headers");
                var allowCreds = GetHeader(resp, "Access-Control-Allow-Credentials");

                var ok = resp.StatusCode == HttpStatusCode.NoContent &&
                         allowOrigin == "http://localhost:5173" &&
                         allowCreds is null &&
                         allowMethods is not null &&
                         allowMethods.Contains(method, StringComparison.OrdinalIgnoreCase) &&
                         allowHeaders is not null &&
                         allowHeaders.Contains("Authorization", StringComparison.OrdinalIgnoreCase) &&
                         allowHeaders.Contains("Content-Type", StringComparison.OrdinalIgnoreCase) &&
                         allowHeaders.Contains("Accept", StringComparison.OrdinalIgnoreCase);

                if (!ok)
                {
                    allMethodsPassed = false;
                    failureDetail = $"method={method}, status={resp.StatusCode}, ACAO={allowOrigin}, Methods={allowMethods}, Headers={allowHeaders}";
                    break;
                }
            }

            Assert(allMethodsPassed,
                "CORS-HTTP-05: OPTIONS preflight returns 204 for GET/POST/PUT/PATCH/DELETE with Authorization, Content-Type, and Accept allowed without JWT",
                failureDetail);
        }

        // Test 6: Preflight rejects webhook-only header X-Signature and unconfigured origin
        {
            using var reqSig = new HttpRequestMessage(HttpMethod.Options, "/api/cors-test/echo");
            reqSig.Headers.Add("Origin", "http://localhost:5173");
            reqSig.Headers.Add("Access-Control-Request-Method", "POST");
            reqSig.Headers.Add("Access-Control-Request-Headers", "X-Signature");
            using var respSig = await client.SendAsync(reqSig);

            using var reqEvil = new HttpRequestMessage(HttpMethod.Options, "/api/cors-test/echo");
            reqEvil.Headers.Add("Origin", "https://evil.example.com");
            reqEvil.Headers.Add("Access-Control-Request-Method", "POST");
            reqEvil.Headers.Add("Access-Control-Request-Headers", "Content-Type");
            using var respEvil = await client.SendAsync(reqEvil);

            var sigAllowHeaders = GetHeader(respSig, "Access-Control-Allow-Headers");
            var evilAcao = GetHeader(respEvil, "Access-Control-Allow-Origin");

            Assert((sigAllowHeaders is null || !sigAllowHeaders.Contains("X-Signature", StringComparison.OrdinalIgnoreCase)) &&
                   evilAcao is null,
                "CORS-HTTP-06: Preflight does not allow disallowed X-Signature header and omits ACAO for unconfigured origin",
                $"sigAllowHeaders={sigAllowHeaders}, evilACAO={evilAcao}");
        }

        // Test 7: GlobalExceptionHandler ProblemDetails 400/404/409/500/502 preserve ACAO & single Vary: Origin for allowed origins and omit for disallowed origins
        {
            var errorRoutes = new (string Path, HttpStatusCode ExpectedStatus)[]
            {
                ("/api/cors-test/errors/validation", HttpStatusCode.BadRequest),
                ("/api/cors-test/errors/notfound", HttpStatusCode.NotFound),
                ("/api/cors-test/errors/conflict", HttpStatusCode.Conflict),
                ("/api/cors-test/errors/unhandled", HttpStatusCode.InternalServerError),
                ("/api/cors-test/errors/provider", HttpStatusCode.BadGateway)
            };

            var allowedOk = true;
            var allowedDetail = string.Empty;
            foreach (var (path, expectedStatus) in errorRoutes)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, path);
                req.Headers.Add("Origin", "http://localhost:5173");
                using var resp = await client.SendAsync(req);

                if (resp.StatusCode != expectedStatus ||
                    resp.Content.Headers.ContentType?.MediaType != "application/problem+json" ||
                    GetHeader(resp, "Access-Control-Allow-Origin") != "http://localhost:5173" ||
                    GetHeaderValueCount(resp, "Access-Control-Allow-Origin") != 1 ||
                    !HasSingleVaryOrigin(resp))
                {
                    allowedOk = false;
                    allowedDetail = $"path={path}, status={resp.StatusCode}, ACAO={GetHeader(resp, "Access-Control-Allow-Origin")}, Vary={GetHeader(resp, "Vary")} (count={GetHeaderValueCount(resp, "Vary")})";
                    break;
                }
            }

            using var reqEvilErr = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/errors/notfound");
            reqEvilErr.Headers.Add("Origin", "https://evil.example.com");
            using var respEvilErr = await client.SendAsync(reqEvilErr);

            Assert(allowedOk &&
                   respEvilErr.StatusCode == HttpStatusCode.NotFound &&
                   GetHeader(respEvilErr, "Access-Control-Allow-Origin") is null,
                "CORS-HTTP-07: GlobalExceptionHandler 400/404/409/500/502 ProblemDetails preserve ACAO with single Vary: Origin for allowed origins and omit ACAO for disallowed origins",
                string.IsNullOrEmpty(allowedDetail) ? $"evilACAO={GetHeader(respEvilErr, "Access-Control-Allow-Origin")}" : allowedDetail);
        }

        // Test 8: OPTIONS does not consume rate-limit quota; 429 includes Retry-After + ACAO + Expose-Headers; post-limit OPTIONS still succeeds
        {
            var preQuotaOptionsOk = true;
            for (var i = 0; i < 5; i++)
            {
                using var preOpt = new HttpRequestMessage(HttpMethod.Options, "/api/cors-test/rate-limited");
                preOpt.Headers.Add("Origin", "http://localhost:5173");
                preOpt.Headers.Add("Access-Control-Request-Method", "GET");
                preOpt.Headers.Add("Access-Control-Request-Headers", "Authorization");
                using var preOptResp = await client.SendAsync(preOpt);
                if (preOptResp.StatusCode != HttpStatusCode.NoContent)
                    preQuotaOptionsOk = false;
            }

            var okCount = 0;
            for (var i = 0; i < 2; i++)
            {
                using var okReq = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/rate-limited");
                okReq.Headers.Add("Origin", "http://localhost:5173");
                using var okResp = await client.SendAsync(okReq);
                if (okResp.StatusCode == HttpStatusCode.OK)
                    okCount++;
            }

            using var throttledReq = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/rate-limited");
            throttledReq.Headers.Add("Origin", "http://localhost:5173");
            using var throttledResp = await client.SendAsync(throttledReq);

            var retryAfter = GetHeader(throttledResp, "Retry-After");
            var allowOrigin = GetHeader(throttledResp, "Access-Control-Allow-Origin");
            var exposeHeaders = GetHeader(throttledResp, "Access-Control-Expose-Headers");

            using var postOpt = new HttpRequestMessage(HttpMethod.Options, "/api/cors-test/rate-limited");
            postOpt.Headers.Add("Origin", "http://localhost:5173");
            postOpt.Headers.Add("Access-Control-Request-Method", "GET");
            postOpt.Headers.Add("Access-Control-Request-Headers", "Authorization");
            using var postOptResp = await client.SendAsync(postOpt);

            Assert(preQuotaOptionsOk &&
                   okCount == 2 &&
                   throttledResp.StatusCode == HttpStatusCode.TooManyRequests &&
                   !string.IsNullOrWhiteSpace(retryAfter) &&
                   allowOrigin == "http://localhost:5173" &&
                   HasSingleVaryOrigin(throttledResp) &&
                   exposeHeaders is not null &&
                   exposeHeaders.Contains("Retry-After", StringComparison.OrdinalIgnoreCase) &&
                   postOptResp.StatusCode == HttpStatusCode.NoContent &&
                   GetHeader(postOptResp, "Access-Control-Allow-Origin") == "http://localhost:5173",
                "CORS-HTTP-08: OPTIONS does not consume rate-limit quota; 429 includes Retry-After + ACAO + Expose-Headers; post-limit OPTIONS returns 204",
                $"preOpt={preQuotaOptionsOk}, okCount={okCount}, 429={throttledResp.StatusCode}, RetryAfter={retryAfter}, ACAO={allowOrigin}, Expose={exposeHeaders}");
        }

        // Test 9: JWT authentication & role authorization unchanged with CORS headers intact
        {
            var customerJwt = CreateJwt("Customer");
            var adminJwt = CreateJwt("Admin");

            using var unauthReq = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/protected");
            unauthReq.Headers.Add("Origin", "http://localhost:5173");
            using var unauthResp = await client.SendAsync(unauthReq);

            using var custReq = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/protected");
            custReq.Headers.Add("Origin", "http://localhost:5173");
            custReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
            using var custResp = await client.SendAsync(custReq);

            using var forbiddenReq = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/admin");
            forbiddenReq.Headers.Add("Origin", "http://localhost:5173");
            forbiddenReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", customerJwt);
            using var forbiddenResp = await client.SendAsync(forbiddenReq);

            using var adminReq = new HttpRequestMessage(HttpMethod.Get, "/api/cors-test/admin");
            adminReq.Headers.Add("Origin", "http://localhost:5173");
            adminReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
            using var adminResp = await client.SendAsync(adminReq);

            Assert(unauthResp.StatusCode == HttpStatusCode.Unauthorized &&
                   GetHeader(unauthResp, "Access-Control-Allow-Origin") == "http://localhost:5173" &&
                   HasSingleVaryOrigin(unauthResp) &&
                   custResp.StatusCode == HttpStatusCode.OK &&
                   GetHeader(custResp, "Access-Control-Allow-Origin") == "http://localhost:5173" &&
                   forbiddenResp.StatusCode == HttpStatusCode.Forbidden &&
                   GetHeader(forbiddenResp, "Access-Control-Allow-Origin") == "http://localhost:5173" &&
                   HasSingleVaryOrigin(forbiddenResp) &&
                   adminResp.StatusCode == HttpStatusCode.OK &&
                   GetHeader(adminResp, "Access-Control-Allow-Origin") == "http://localhost:5173",
                "CORS-HTTP-09: JWT 401/200/403/200 responses remain unchanged with ACAO and single Vary: Origin",
                $"401={unauthResp.StatusCode}, 200={custResp.StatusCode}, 403={forbiddenResp.StatusCode}, admin={adminResp.StatusCode}");
        }

        await app.StopAsync();

        // Test 10: Explicit default ports (:80 / :443) match browser Origin headers on live host
        {
            var defaultPortBuilder = WebApplication.CreateBuilder();
            defaultPortBuilder.Logging.ClearProviders();
            defaultPortBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            defaultPortBuilder.Configuration["Cors:AllowedOrigins:0"] = "http://example.com:80";
            defaultPortBuilder.Configuration["Cors:AllowedOrigins:1"] = "https://example.com:443";
            defaultPortBuilder.Services.AddConfiguredCors(defaultPortBuilder.Configuration);

            await using var defaultPortApp = defaultPortBuilder.Build();
            defaultPortApp.UseRouting();
            defaultPortApp.UseCors(CorsSettings.PolicyName);
            defaultPortApp.MapGet("/ok", () => Results.Ok(new { ok = true }));
            await defaultPortApp.StartAsync();

            using var dpClient = new HttpClient { BaseAddress = new Uri(defaultPortApp.Urls.First()) };

            using var httpReq = new HttpRequestMessage(HttpMethod.Get, "/ok");
            httpReq.Headers.Add("Origin", "http://example.com");
            using var httpResp = await dpClient.SendAsync(httpReq);

            using var httpsReq = new HttpRequestMessage(HttpMethod.Get, "/ok");
            httpsReq.Headers.Add("Origin", "https://example.com");
            using var httpsResp = await dpClient.SendAsync(httpsReq);

            Assert(GetHeader(httpResp, "Access-Control-Allow-Origin") == "http://example.com" &&
                   GetHeader(httpsResp, "Access-Control-Allow-Origin") == "https://example.com",
                "CORS-HTTP-10: Explicit default ports (:80/:443) normalize and match browser Origin headers",
                $"http={GetHeader(httpResp, "Access-Control-Allow-Origin")}, https={GetHeader(httpsResp, "Access-Control-Allow-Origin")}");

            await defaultPortApp.StopAsync();
        }

        // Test 11: HTTPS redirection behavior on HTTP OPTIONS preflight (confirms HTTPS profile clients must use https://localhost:7272)
        {
            var httpsRedirBuilder = WebApplication.CreateBuilder();
            httpsRedirBuilder.Logging.ClearProviders();
            httpsRedirBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            httpsRedirBuilder.Configuration["Cors:AllowedOrigins:0"] = "http://localhost:5173";
            httpsRedirBuilder.Services.AddHttpsRedirection(o => o.HttpsPort = 7272);
            httpsRedirBuilder.Services.AddConfiguredCors(httpsRedirBuilder.Configuration);

            await using var httpsRedirApp = httpsRedirBuilder.Build();
            httpsRedirApp.UseHttpsRedirection();
            httpsRedirApp.UseRouting();
            httpsRedirApp.UseCors(CorsSettings.PolicyName);
            httpsRedirApp.MapGet("/ok", () => Results.Ok(new { ok = true }));
            await httpsRedirApp.StartAsync();

            using var noRedirectHandler = new HttpClientHandler { AllowAutoRedirect = false };
            using var hrClient = new HttpClient(noRedirectHandler) { BaseAddress = new Uri(httpsRedirApp.Urls.First()) };

            using var optReq = new HttpRequestMessage(HttpMethod.Options, "/ok");
            optReq.Headers.Add("Origin", "http://localhost:5173");
            optReq.Headers.Add("Access-Control-Request-Method", "GET");
            using var optResp = await hrClient.SendAsync(optReq);

            Assert(optResp.StatusCode == HttpStatusCode.TemporaryRedirect &&
                   optResp.Headers.Location?.Port == 7272 &&
                   GetHeader(optResp, "Access-Control-Allow-Origin") is null,
                "CORS-HTTP-11: UseHttpsRedirection redirects HTTP OPTIONS preflight (307 to HTTPS port) before CORS, confirming HTTPS URL requirement under https profile",
                $"status={optResp.StatusCode}, location={optResp.Headers.Location}, ACAO={GetHeader(optResp, "Access-Control-Allow-Origin")}");

            await httpsRedirApp.StopAsync();
        }

        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"CORS TEST EXECUTION COMPLETED: {passed} PASSED, {failed} FAILED (TOTAL: {passed + failed})");
        Console.WriteLine("================================================================================");

        return failed > 0 ? 1 : 0;
    }
}
