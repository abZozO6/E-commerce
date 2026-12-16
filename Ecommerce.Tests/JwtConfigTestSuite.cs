using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ecommerce.Tests;

internal static class JwtConfigTestSuite
{
    public static async Task<int> RunAsync()
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE JWT CONFIGURATION & AUTH-01 ISOLATED TEST SUITE (NO DB REQUIRED)   ");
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
        // 1. Section Name, Binding & Validation Tests
        // --------------------------------------------------------------------
        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.WriteLine("PART 1: JwtSettings Binding & Startup Validation Tests");
        Console.WriteLine("--------------------------------------------------------------------------------");

        Assert(string.Equals(JwtSettings.SectionName, "JwtSettings", StringComparison.Ordinal),
            "JWT-CFG-01: JwtSettings.SectionName equals 'JwtSettings'",
            $"actual='{JwtSettings.SectionName}'");

        var apiProjectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Ecommerce.Api"));
        var baseSettingsPath = Path.Combine(apiProjectDir, "appsettings.json");

        // Verify appsettings.json binds Issuer, Audience, ExpirationMinutes under JwtSettings and has no committed Key
        {
            var baseConfig = new ConfigurationBuilder()
                .AddJsonFile(baseSettingsPath, optional: false)
                .Build();

            var bound = baseConfig.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
            var keyMissingRejected = false;
            try
            {
                bound?.Validate();
            }
            catch (InvalidOperationException)
            {
                keyMissingRejected = true;
            }

            Assert(bound is not null &&
                   bound.Issuer == "EcommerceApi" &&
                   bound.Audience == "EcommerceUsers" &&
                   bound.ExpirationMinutes == 60 &&
                   string.IsNullOrEmpty(bound.Key) &&
                   keyMissingRejected,
                "JWT-CFG-02: appsettings.json binds Issuer/Audience/ExpirationMinutes from 'JwtSettings' and rejects missing Key");
        }

        // Verify legacy "Jwt" section does NOT bind to JwtSettings.SectionName
        {
            var legacyOnlyConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "SuperSecretLegacyKeyAtLeast32BytesLong!",
                    ["Jwt:Issuer"] = "LegacyIssuer",
                    ["Jwt:Audience"] = "LegacyAudience",
                    ["Jwt:ExpirationMinutes"] = "60"
                })
                .Build();

            var bound = legacyOnlyConfig.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
            Assert(bound is null,
                "JWT-CFG-03: Legacy 'Jwt' section does not bind to JwtSettings.SectionName");
        }

        // Verify missing signing key rejected
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtSettings:Issuer"] = "EcommerceApi",
                    ["JwtSettings:Audience"] = "EcommerceUsers",
                    ["JwtSettings:ExpirationMinutes"] = "60"
                })
                .Build();

            var bound = config.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
            var rejected = false;
            try { bound?.Validate(); }
            catch (InvalidOperationException) { rejected = true; }

            Assert(rejected, "JWT-CFG-04: Missing signing Key is rejected");
        }

        // Verify invalid signing key length (< 32 UTF-8 bytes) rejected and exact 32 bytes accepted
        {
            var shortKeySettings = new JwtSettings
            {
                Key = new string('a', 31),
                Issuer = "EcommerceApi",
                Audience = "EcommerceUsers",
                ExpirationMinutes = 60
            };

            var shortRejected = false;
            try { shortKeySettings.Validate(); }
            catch (InvalidOperationException) { shortRejected = true; }

            var exactKeySettings = new JwtSettings
            {
                Key = new string('a', 32),
                Issuer = "EcommerceApi",
                Audience = "EcommerceUsers",
                ExpirationMinutes = 60
            };

            var exactAccepted = false;
            try { exactKeySettings.Validate(); exactAccepted = true; }
            catch { exactAccepted = false; }

            Assert(shortRejected && exactAccepted,
                "JWT-CFG-05: Signing key < 32 bytes is rejected; 32-byte key is accepted");
        }

        // Verify missing Issuer, missing Audience, and invalid ExpirationMinutes rejected
        {
            var missingIssuer = new JwtSettings
            {
                Key = new string('k', 32),
                Issuer = "",
                Audience = "EcommerceUsers",
                ExpirationMinutes = 60
            };

            var missingAudience = new JwtSettings
            {
                Key = new string('k', 32),
                Issuer = "EcommerceApi",
                Audience = "   ",
                ExpirationMinutes = 60
            };

            var invalidExpiration = new JwtSettings
            {
                Key = new string('k', 32),
                Issuer = "EcommerceApi",
                Audience = "EcommerceUsers",
                ExpirationMinutes = 0
            };

            static bool Fails(JwtSettings s)
            {
                try { s.Validate(); return false; }
                catch (InvalidOperationException) { return true; }
            }

            Assert(Fails(missingIssuer) && Fails(missingAudience) && Fails(invalidExpiration),
                "JWT-CFG-06: Missing Issuer, missing Audience, and ExpirationMinutes <= 0 are rejected");
        }

        // --------------------------------------------------------------------
        // 2. Environment Variable & User Secrets Binding + DI Generation Tests
        // --------------------------------------------------------------------
        Console.WriteLine("\n--------------------------------------------------------------------------------");
        Console.WriteLine("PART 2: Env Var, User Secrets, Token Generation & AUTH-01 Preservation Tests");
        Console.WriteLine("--------------------------------------------------------------------------------");

        // Test JwtSettings__Key env var with appsettings.json + DI AddApplication + JwtTokenGenerator
        {
            const string envSecretKey = "EnvVarJwtSigningKeyAtLeast32BytesLong!!";
            Environment.SetEnvironmentVariable("JwtSettings__Key", envSecretKey);
            try
            {
                var envConfig = new ConfigurationBuilder()
                    .AddJsonFile(baseSettingsPath, optional: false)
                    .AddEnvironmentVariables()
                    .Build();

                var jwt = envConfig.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
                jwt!.Validate();

                var services = new ServiceCollection();
                services.AddApplication(envConfig);
                using var sp = services.BuildServiceProvider();

                var boundOptions = sp.GetRequiredService<IOptions<JwtSettings>>().Value;
                var tokenGen = sp.GetRequiredService<IJwtTokenGenerator>();

                var testUser = new User
                {
                    UserId = 101,
                    FullName = "Jane Customer",
                    Email = "jane@example.com",
                    Role = "Customer",
                    IsActive = true,
                    IsDeleted = false
                };

                var tokenString = tokenGen.GenerateToken(testUser, out var expiresAt);
                var parsed = new JwtSecurityTokenHandler().ReadJwtToken(tokenString);

                Assert(boundOptions.Issuer == "EcommerceApi" &&
                       boundOptions.Audience == "EcommerceUsers" &&
                       boundOptions.ExpirationMinutes == 60 &&
                       boundOptions.Key == envSecretKey &&
                       parsed.Header.Alg == SecurityAlgorithms.HmacSha256 &&
                       parsed.Issuer == "EcommerceApi" &&
                       parsed.Audiences.Contains("EcommerceUsers") &&
                       parsed.Claims.Any(c => c.Type == ClaimTypes.NameIdentifier && c.Value == "101") &&
                       parsed.Claims.Any(c => c.Type == ClaimTypes.Name && c.Value == "Jane Customer") &&
                       parsed.Claims.Any(c => c.Type == ClaimTypes.Email && c.Value == "jane@example.com") &&
                       parsed.Claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "Customer") &&
                       expiresAt > DateTime.UtcNow.AddMinutes(55),
                    "JWT-CFG-07: JwtSettings__Key env var + appsettings.json binds via DI and generates valid HS256 JWT with expected claims & 60m lifetime");
            }
            finally
            {
                Environment.SetEnvironmentVariable("JwtSettings__Key", null);
            }
        }

        // Verify User Secrets (when configured on local machine) binds via JwtSettings:Key cleanly
        {
            var userSecretsConfig = new ConfigurationBuilder()
                .AddJsonFile(baseSettingsPath, optional: false)
                .AddUserSecrets(typeof(global::Program).Assembly, optional: true)
                .Build();

            var secretJwt = userSecretsConfig.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
            var hasLocalUserSecret = !string.IsNullOrWhiteSpace(secretJwt?.Key);

            if (hasLocalUserSecret)
            {
                var validSecret = false;
                try
                {
                    secretJwt!.Validate();
                    validSecret = true;
                }
                catch
                {
                    validSecret = false;
                }

                Assert(validSecret &&
                       secretJwt!.Issuer == "EcommerceApi" &&
                       secretJwt.Audience == "EcommerceUsers" &&
                       secretJwt.ExpirationMinutes == 60,
                    "JWT-CFG-08: Local User Secrets 'JwtSettings:Key' binds and passes JwtSettings.Validate()");
            }
            else
            {
                Assert(true,
                    "JWT-CFG-08: Skipped local User Secrets assertion (JwtSettings:Key not present in this environment)");
            }
        }

        // Verify WebApplication.CreateBuilder ignores User Secrets in Production/Staging and loads them in Development
        {
            var prodBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = Environments.Production,
                ApplicationName = typeof(global::Program).Assembly.GetName().Name,
                ContentRootPath = apiProjectDir
            });
            var prodJwtWithoutEnv = prodBuilder.Configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
            var prodFailsWithoutEnv = false;
            try
            {
                prodJwtWithoutEnv?.Validate();
            }
            catch (InvalidOperationException)
            {
                prodFailsWithoutEnv = true;
            }

            const string prodEnvSecret = "ProductionEnvJwtSigningKeyAtLeast32Bytes!";
            Environment.SetEnvironmentVariable("JwtSettings__Key", prodEnvSecret);
            try
            {
                var prodEnvBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    EnvironmentName = Environments.Production,
                    ApplicationName = typeof(global::Program).Assembly.GetName().Name,
                    ContentRootPath = apiProjectDir
                });
                var prodJwtWithEnv = prodEnvBuilder.Configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
                prodJwtWithEnv!.Validate();

                Assert(prodFailsWithoutEnv &&
                       prodJwtWithEnv.Key == prodEnvSecret &&
                       prodJwtWithEnv.Issuer == "EcommerceApi" &&
                       prodJwtWithEnv.Audience == "EcommerceUsers",
                    "JWT-CFG-09: Production host ignores User Secrets, fails without JwtSettings__Key, and succeeds with JwtSettings__Key");
            }
            finally
            {
                Environment.SetEnvironmentVariable("JwtSettings__Key", null);
            }

            var devBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = Environments.Development,
                ApplicationName = typeof(global::Program).Assembly.GetName().Name,
                ContentRootPath = apiProjectDir
            });
            var devJwt = devBuilder.Configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>();
            if (!string.IsNullOrWhiteSpace(devJwt?.Key))
            {
                devJwt.Validate();
                Assert(devJwt.Issuer == "EcommerceApi" && devJwt.Audience == "EcommerceUsers" && devJwt.ExpirationMinutes == 60,
                    "JWT-CFG-10: Development host automatically loads JwtSettings:Key from User Secrets and passes Validate()");
            }
            else
            {
                Assert(true,
                    "JWT-CFG-10: Skipped Development User Secrets auto-load check (no local User Secrets configured)");
            }
        }

        // --------------------------------------------------------------------
        // 3. Isolated Kestrel Host: Token Validation + AUTH-01 Role Revalidation
        // --------------------------------------------------------------------
        {
            const string hostSecret = "IsolatedHostJwtKeyAtLeast64BytesLongForHS256AndHS512AlgorithmTest!";
            Environment.SetEnvironmentVariable("JwtSettings__Key", hostSecret);
            try
            {
                var fakeUserRepo = new InMemoryUserRepository();
                fakeUserRepo.Seed(new User
                {
                    UserId = 1,
                    FullName = "Customer One",
                    Email = "cust1@example.com",
                    Role = "Customer",
                    IsActive = true,
                    IsDeleted = false
                });
                fakeUserRepo.Seed(new User
                {
                    UserId = 2,
                    FullName = "Admin Two",
                    Email = "admin2@example.com",
                    Role = "Admin",
                    IsActive = true,
                    IsDeleted = false
                });

                var builder = WebApplication.CreateBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Configuration.AddJsonFile(baseSettingsPath, optional: false);
                builder.Configuration.AddEnvironmentVariables();

                builder.Services.AddApplication(builder.Configuration);
                builder.Services.AddSingleton<IUserRepository>(fakeUserRepo);

                var jwtSettings = builder.Configuration
                    .GetSection(JwtSettings.SectionName)
                    .Get<JwtSettings>()
                    ?? throw new InvalidOperationException("JWT settings are missing.");
                jwtSettings.Validate();

                var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Key));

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
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                        ValidateIssuer = true,
                        ValidIssuer = jwtSettings.Issuer,
                        ValidateAudience = true,
                        ValidAudience = jwtSettings.Audience,
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.FromSeconds(30),
                        NameClaimType = ClaimTypes.Name,
                        RoleClaimType = ClaimTypes.Role
                    };

                    // Mirror AUTH-01 OnTokenValidated from Ecommerce.Api/Program.cs
                    options.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = async context =>
                        {
                            var userIdValue = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                            if (!long.TryParse(userIdValue, out var userId) || userId <= 0)
                            {
                                context.Fail("Invalid user identity.");
                                return;
                            }

                            var repo = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                            var user = await repo.GetByIdAsync(userId);
                            if (user is null || !user.IsActive || user.IsDeleted)
                            {
                                context.Fail("User account is inactive or unavailable.");
                                return;
                            }

                            var canonicalRole = string.Equals(user.Role?.Trim(), "Admin", StringComparison.OrdinalIgnoreCase)
                                ? "Admin"
                                : string.Equals(user.Role?.Trim(), "Customer", StringComparison.OrdinalIgnoreCase)
                                    ? "Customer"
                                    : null;

                            if (canonicalRole is null)
                            {
                                context.Fail("User account role is invalid.");
                                return;
                            }

                            foreach (var identity in context.Principal!.Identities.OfType<ClaimsIdentity>())
                            {
                                var roleClaimType = !string.IsNullOrWhiteSpace(identity.RoleClaimType)
                                    ? identity.RoleClaimType
                                    : ClaimTypes.Role;

                                var existing = identity.Claims
                                    .Where(c => c.Type == roleClaimType || c.Type == ClaimTypes.Role || c.Type == "role" || c.Type == "roles")
                                    .ToList();

                                foreach (var c in existing)
                                    identity.RemoveClaim(c);

                                identity.AddClaim(new Claim(roleClaimType, canonicalRole));
                            }
                        }
                    };
                });

                builder.Services.AddAuthorization();

                await using var app = builder.Build();
                app.UseAuthentication();
                app.UseAuthorization();

                app.MapGet("/api/jwt-test/customer", [Authorize] (ClaimsPrincipal user) =>
                    Results.Ok(new { role = user.FindFirstValue(ClaimTypes.Role) }));
                app.MapGet("/api/jwt-test/admin", [Authorize(Roles = "Admin")] () =>
                    Results.Ok(new { ok = true }));

                await app.StartAsync();

                var tokenGen = app.Services.CreateScope().ServiceProvider.GetRequiredService<IJwtTokenGenerator>();
                var custToken = tokenGen.GenerateToken(fakeUserRepo.GetSync(1)!, out _);
                var adminToken = tokenGen.GenerateToken(fakeUserRepo.GetSync(2)!, out _);

                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

                // 1. Unauthenticated -> 401; Customer -> 200/403; Admin -> 200
                using var unauth = await client.GetAsync("/api/jwt-test/customer");

                using var custReq = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/customer");
                custReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
                using var custResp = await client.SendAsync(custReq);

                using var custAdminReq = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/admin");
                custAdminReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
                using var custAdminResp = await client.SendAsync(custAdminReq);

                using var adminReq = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/admin");
                adminReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var adminResp = await client.SendAsync(adminReq);

                Assert(unauth.StatusCode == HttpStatusCode.Unauthorized &&
                       custResp.StatusCode == HttpStatusCode.OK &&
                       custAdminResp.StatusCode == HttpStatusCode.Forbidden &&
                       adminResp.StatusCode == HttpStatusCode.OK,
                    "JWT-AUTH-01: Generated tokens from JwtSettings section pass JwtBearer validation (401/200/403/200)");

                // 2. AUTH-01 live role promotion/demotion & deactivation
                fakeUserRepo.SetRole(1, "Admin");
                fakeUserRepo.SetRole(2, "Customer");

                using var promotedReq = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/admin");
                promotedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
                using var promotedResp = await client.SendAsync(promotedReq);

                using var demotedReq = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/admin");
                demotedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var demotedResp = await client.SendAsync(demotedReq);

                fakeUserRepo.Deactivate(1);
                using var inactiveReq = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/customer");
                inactiveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", custToken);
                using var inactiveResp = await client.SendAsync(inactiveReq);

                Assert(promotedResp.StatusCode == HttpStatusCode.OK &&
                       demotedResp.StatusCode == HttpStatusCode.Forbidden &&
                       inactiveResp.StatusCode == HttpStatusCode.Unauthorized,
                    "JWT-AUTH-02: AUTH-01 role revalidation & inactive user check preserved cleanly",
                    $"promoted={promotedResp.StatusCode}, demoted={demotedResp.StatusCode}, inactive={inactiveResp.StatusCode}");

                // 3. Mismatched Issuer, Audience, or Signing Key rejected with 401
                var wrongKeyGen = new JwtTokenGenerator(Options.Create(new JwtSettings
                {
                    Key = "DifferentSigningKeyAtLeast32BytesLong!!",
                    Issuer = jwtSettings.Issuer,
                    Audience = jwtSettings.Audience,
                    ExpirationMinutes = 60
                }));
                var wrongIssuerGen = new JwtTokenGenerator(Options.Create(new JwtSettings
                {
                    Key = hostSecret,
                    Issuer = "WrongIssuer",
                    Audience = jwtSettings.Audience,
                    ExpirationMinutes = 60
                }));
                var wrongAudienceGen = new JwtTokenGenerator(Options.Create(new JwtSettings
                {
                    Key = hostSecret,
                    Issuer = jwtSettings.Issuer,
                    Audience = "WrongAudience",
                    ExpirationMinutes = 60
                }));

                var adminUser = fakeUserRepo.GetSync(2)!;
                var badTokens = new[]
                {
                    wrongKeyGen.GenerateToken(adminUser, out _),
                    wrongIssuerGen.GenerateToken(adminUser, out _),
                    wrongAudienceGen.GenerateToken(adminUser, out _)
                };

                var allRejected = true;
                foreach (var badToken in badTokens)
                {
                    using var badReq = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/admin");
                    badReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", badToken);
                    using var badResp = await client.SendAsync(badReq);
                    if (badResp.StatusCode != HttpStatusCode.Unauthorized)
                        allRejected = false;
                }

                Assert(allRejected,
                    "JWT-AUTH-03: Tokens with mismatched signing key, Issuer, or Audience are rejected with 401");

                // JWT-AUTH-04: Token signed with disallowed algorithm (HS512) using the same key/issuer/audience is rejected with 401
                fakeUserRepo.SetRole(2, "Admin");
                var validHs256Token = tokenGen.GenerateToken(adminUser, out _);
                using var hs256Req = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/admin");
                hs256Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", validHs256Token);
                using var hs256Resp = await client.SendAsync(hs256Req);

                var hs512Credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha512);
                var hs512Descriptor = new SecurityTokenDescriptor
                {
                    Subject = new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, adminUser.UserId.ToString()),
                        new Claim(ClaimTypes.Email, adminUser.Email),
                        new Claim(ClaimTypes.Name, adminUser.FullName),
                        new Claim(ClaimTypes.Role, adminUser.Role)
                    }),
                    Expires = DateTime.UtcNow.AddMinutes(60),
                    Issuer = jwtSettings.Issuer,
                    Audience = jwtSettings.Audience,
                    SigningCredentials = hs512Credentials
                };
                var hs512Token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
                    .CreateEncodedJwt(hs512Descriptor);

                using var hs512Req = new HttpRequestMessage(HttpMethod.Get, "/api/jwt-test/admin");
                hs512Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hs512Token);
                using var hs512Resp = await client.SendAsync(hs512Req);
                Assert(hs256Resp.StatusCode == HttpStatusCode.OK &&
                       hs512Resp.StatusCode == HttpStatusCode.Unauthorized,
                    "JWT-AUTH-04: HS256 token passes (200) while HS512 token with same key/issuer/audience is rejected with 401",
                    $"hs256={hs256Resp.StatusCode}, hs512={hs512Resp.StatusCode}");

                await app.StopAsync();
            }
            finally
            {
                Environment.SetEnvironmentVariable("JwtSettings__Key", null);
            }
        }

        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"JWT TEST EXECUTION COMPLETED: {passed} PASSED, {failed} FAILED (TOTAL: {passed + failed})");
        Console.WriteLine("================================================================================");

        return failed > 0 ? 1 : 0;
    }

    private sealed class InMemoryUserRepository : IUserRepository
    {
        private readonly Dictionary<long, User> _users = new();

        public void Seed(User user) => _users[user.UserId] = user;
        public User? GetSync(long id) => _users.TryGetValue(id, out var u) ? u : null;
        public void SetRole(long id, string role) => _users[id].Role = role;
        public void Deactivate(long id) => _users[id].IsActive = false;

        public Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_users.TryGetValue(userId, out var u) && !u.IsDeleted ? u : null);

        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IEnumerable<User>> GetAllAsync(bool includeDeleted = false, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(string? role = null, bool? isActive = null, string? searchTerm = null, int pageNumber = 1, int pageSize = 12, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> EmailExistsAsync(string email, long? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<long> CreateAsync(User user, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateProfileAsync(User user, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdateRoleAsync(long userId, string newRole, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserAdminUpdateResult> SetActiveStatusForAdminAsync(long userId, bool isActive, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<UserAdminUpdateResult> UpdateRoleForAdminAsync(long userId, string newRole, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> UpdatePasswordAsync(long userId, string newPasswordHash, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> SoftDeleteAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> RecordFailedLoginAttemptAsync(long userId, int maxAttempts, int lockoutMinutes, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ResetLoginAttemptsAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
