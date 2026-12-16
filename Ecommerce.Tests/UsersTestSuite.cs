using System;
using System.Collections.Generic;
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
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.API.Controllers;
using Ecommerce.API.Middleware;
using Ecommerce.Application_BAL_.DTOs.Auth;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Users;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Application_BAL_.Services;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Exceptions;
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

internal static class UsersTestSuite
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
        Console.WriteLine("  ECOMMERCE USERS & PROFILE API ISOLATED SECURITY + LOCALDB TEST SUITE          ");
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
        // PART 1: Validation, Pagination Guards, and DTO Security Contract
        // ====================================================================
        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.WriteLine("PART 1: Input Validation & DTO Sensitive-Field Exclusion (No DB)");
        Console.WriteLine("--------------------------------------------------------------------------------");

        var stubRepo = new StubUserRepo();
        var stubService = new UserService(stubRepo);

        // USR-VAL-01: Validation checks for pagination, role filters, searchTerm, names, emails, passwords
        {
            bool rejected = true;

            async Task ExpectEx<TEx>(Func<Task> act) where TEx : Exception
            {
                try
                {
                    await act();
                    rejected = false;
                }
                catch (TEx) { }
            }

            await ExpectEx<ArgumentException>(() => stubService.GetUsersAsync(pageNumber: 0));
            await ExpectEx<ArgumentException>(() => stubService.GetUsersAsync(pageNumber: -1));
            await ExpectEx<ArgumentException>(() => stubService.GetUsersAsync(pageSize: 0));
            await ExpectEx<ArgumentException>(() => stubService.GetUsersAsync(pageSize: 101));
            await ExpectEx<ArgumentException>(() => stubService.GetUsersAsync(role: "SuperAdmin"));
            await ExpectEx<ArgumentException>(() => stubService.GetUsersAsync(searchTerm: new string('x', 201)));
            await ExpectEx<ArgumentException>(() => stubService.UpdateMyProfileAsync(1, new UpdateUserProfileDto { FullName = "Al", Email = "a@b.com" }));
            await ExpectEx<ArgumentException>(() => stubService.UpdateMyProfileAsync(1, new UpdateUserProfileDto { FullName = new string('a', 151), Email = "a@b.com" }));
            await ExpectEx<ArgumentException>(() => stubService.UpdateMyProfileAsync(1, new UpdateUserProfileDto { FullName = "Alice", Email = "bad-email" }));
            await ExpectEx<ArgumentException>(() => stubService.ChangeMyPasswordAsync(1, new ChangePasswordDto { CurrentPassword = "", NewPassword = "Password123!" }));
            await ExpectEx<ArgumentException>(() => stubService.ChangeMyPasswordAsync(1, new ChangePasswordDto { CurrentPassword = "OldPassword1!", NewPassword = "short" }));
            await ExpectEx<ArgumentException>(() => stubService.ChangeMyPasswordAsync(1, new ChangePasswordDto { CurrentPassword = "OldPassword1!", NewPassword = new string('a', 73) }));
            await ExpectEx<ArgumentException>(() => stubService.ChangeMyPasswordAsync(1, new ChangePasswordDto { CurrentPassword = "SamePassword1!", NewPassword = "SamePassword1!" }));
            await ExpectEx<ArgumentException>(() => stubService.SetUserActiveStatusAsync(1, 2, new UpdateUserStatusDto { IsActive = null }));
            await ExpectEx<ArgumentException>(() => stubService.UpdateUserRoleAsync(1, 2, new UpdateUserRoleDto { Role = "Owner" }));

            var okPage = await stubService.GetUsersAsync(pageNumber: 1, pageSize: 100);

            Assert(rejected && okPage.PageSize == 100,
                "USR-VAL-01: Invalid pagination, roles, names, emails, passwords, and null IsActive are rejected cleanly");
        }

        // USR-DTO-01: UserProfileDto and AdminUserDto omit PasswordHash and sensitive internals
        {
            var forbidden = new[]
            {
                "PasswordHash", "IsDeleted", "DeletedAt", "FailedLoginAttempts", "LockoutEnd"
            };

            var profileProps = typeof(UserProfileDto)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var adminProps = typeof(AdminUserDto)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert(forbidden.All(f => !profileProps.Contains(f)) &&
                   !profileProps.Contains("IsActive") &&
                   forbidden.All(f => !adminProps.Contains(f)) &&
                   adminProps.Contains("IsActive") &&
                   adminProps.Contains("IsLockedOut"),
                "USR-DTO-01: UserProfileDto and AdminUserDto exclude PasswordHash and sensitive internal fields");
        }

        // ====================================================================
        // PART 2: Isolated LocalDB SQL + Migration 008 + HTTP UsersController Tests
        // ====================================================================
        Console.WriteLine("\n--------------------------------------------------------------------------------");
        Console.WriteLine("PART 2: Isolated LocalDB + Migration 008 + Real HTTP Users/Auth Controller Tests");
        Console.WriteLine("--------------------------------------------------------------------------------");

        string testDbName = $"EcommerceUsersTest_{Guid.NewGuid():N}";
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

            // Create Users schema matching EcommerceDb
            await sqlConn.ExecuteAsync("""
                CREATE TABLE dbo.Users (
                    UserId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    FullName NVARCHAR(150) NOT NULL,
                    Email NVARCHAR(256) NOT NULL,
                    PasswordHash NVARCHAR(500) NOT NULL,
                    Role NVARCHAR(20) NOT NULL DEFAULT 'Customer',
                    IsActive BIT NOT NULL DEFAULT 1,
                    IsDeleted BIT NOT NULL DEFAULT 0,
                    DeletedAt DATETIME2(7) NULL,
                    CreatedAt DATETIME2(7) NOT NULL DEFAULT SYSUTCDATETIME()
                );

                CREATE UNIQUE NONCLUSTERED INDEX UX_Users_Email_NotDeleted
                    ON dbo.Users (Email)
                    WHERE IsDeleted = 0;

                CREATE TABLE dbo.Carts (
                    CartId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    UserId BIGINT NOT NULL
                );

                CREATE TABLE dbo.Addresses (
                    AddressId BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    UserId BIGINT NOT NULL
                );
                """);

            var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

            async Task RunMigrationAsync(string fileName)
            {
                var path = Path.Combine(repoRoot, "Database", "Migrations", fileName);
                var sql = await File.ReadAllTextAsync(path);
                var batches = Regex.Split(sql, @"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                    .Where(b => !string.IsNullOrWhiteSpace(b));
                foreach (var batch in batches)
                    await sqlConn.ExecuteAsync(batch);
            }

            // Apply 006 (lockout columns) and 008 (directory index, twice for idempotency)
            await RunMigrationAsync("006_AddUserAccountLockout.sql");
            await RunMigrationAsync("008_AddUsersDirectoryIndex.sql");
            await RunMigrationAsync("008_AddUsersDirectoryIndex.sql");

            var dirIndexExists = await sqlConn.ExecuteScalarAsync<int>("""
                SELECT COUNT(*)
                FROM sys.indexes
                WHERE object_id = OBJECT_ID(N'dbo.Users')
                  AND name = N'IX_Users_NotDeleted_CreatedAt';
                """);
            Assert(dirIndexExists == 1,
                "USR-MIG-01: 008_AddUsersDirectoryIndex.sql creates IX_Users_NotDeleted_CreatedAt cleanly and idempotently");

            // Seed users: 1 initial Admin, 14 Customers (including LIKE metacharacters), 1 locked Customer, 1 soft-deleted Customer
            var userRepo = new UserRepository(factory);
            const string sharedPassword = "Password123!";
            string sharedHash = BCrypt.Net.BCrypt.HashPassword(sharedPassword, 4);

            async Task<long> InsertUserAsync(string fullName, string email, string role, bool isActive = true, bool isDeleted = false, DateTime? lockoutEnd = null)
            {
                return await sqlConn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Users (FullName, Email, PasswordHash, Role, IsActive, IsDeleted, DeletedAt, LockoutEnd)
                    VALUES (@FullName, @Email, @Hash, @Role, @IsActive, @IsDeleted,
                            CASE WHEN @IsDeleted = 1 THEN SYSUTCDATETIME() ELSE NULL END,
                            @LockoutEnd);
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """,
                    new
                    {
                        FullName = fullName,
                        Email = email,
                        Hash = sharedHash,
                        Role = role,
                        IsActive = isActive,
                        IsDeleted = isDeleted,
                        LockoutEnd = lockoutEnd
                    });
            }

            long primaryAdminId = await InsertUserAsync("Primary Admin", "admin1@example.com", "Admin");
            long customer1Id = await InsertUserAsync("Alice Customer", "alice@example.com", "Customer");
            long customer2Id = await InsertUserAsync("Bob 100%_Special", "bob_special@example.com", "Customer");
            long lockedCustomerId = await InsertUserAsync("Locked User", "locked@example.com", "Customer", isActive: true, isDeleted: false, lockoutEnd: DateTime.UtcNow.AddMinutes(10));
            long deletedCustomerId = await InsertUserAsync("Deleted User", "deleted@example.com", "Customer", isActive: false, isDeleted: true);

            for (int i = 1; i <= 11; i++)
            {
                await InsertUserAsync($"Customer {i:D2}", $"cust{i:D2}@example.com", "Customer", isActive: i != 11);
            }

            // Build Kestrel host wired with AUTH-01 JWT revalidation + AuthController + UsersController + GlobalExceptionHandler
            const string jwtKey = "IsolatedUsersSuiteJwtKeyAtLeast32Bytes!!";
            var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var jwtSettings = new JwtSettings
            {
                Key = jwtKey,
                Issuer = "UsersTestIssuer",
                Audience = "UsersTestAudience",
                ExpirationMinutes = 60
            };

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            builder.Services.AddSingleton<IDbConnectionFactory>(factory);
            builder.Services.AddScoped<IUserRepository, UserRepository>();
            builder.Services.AddSingleton<IOptions<JwtSettings>>(Options.Create(jwtSettings));
            builder.Services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
            builder.Services.AddScoped<IAuthService, AuthService>();
            builder.Services.AddScoped<IUserService, UserService>();

            builder.Services.AddControllers()
                .AddApplicationPart(typeof(UsersController).Assembly)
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
                        ValidIssuer = jwtSettings.Issuer,
                        ValidateAudience = true,
                        ValidAudience = jwtSettings.Audience,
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
                                foreach (var c in existing) identity.RemoveClaim(c);
                                identity.AddClaim(new Claim(identity.RoleClaimType, canonicalRole));
                            }
                        }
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

            async Task<string> LoginTokenAsync(string email, string password)
            {
                using var resp = await client.PostAsJsonAsync("/api/Auth/login", new LoginDto
                {
                    Email = email,
                    Password = password
                });
                resp.EnsureSuccessStatusCode();
                var auth = JsonSerializer.Deserialize<AuthResponseDto>(
                    await resp.Content.ReadAsStringAsync(), JsonOptions)!;
                return auth.Token;
            }

            string adminToken = await LoginTokenAsync("admin1@example.com", sharedPassword);
            string cust1Token = await LoginTokenAsync("alice@example.com", sharedPassword);

            // USR-PROF-01: Customer GET/PUT /api/Users/me enforces ownership, prevents IDOR & role escalation, handles email conflict
            {
                using var getMeReq = new HttpRequestMessage(HttpMethod.Get, "/api/Users/me");
                getMeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var getMeResp = await client.SendAsync(getMeReq);
                var getMeJson = await getMeResp.Content.ReadAsStringAsync();
                using var getMeDoc = JsonDocument.Parse(getMeJson);
                var profileKeys = getMeDoc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var profile = JsonSerializer.Deserialize<UserProfileDto>(getMeJson, JsonOptions)!;

                // Attempt mass assignment (userId/role/isActive) in PUT /api/Users/me body
                using var updMeReq = new HttpRequestMessage(HttpMethod.Put, "/api/Users/me");
                updMeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                updMeReq.Content = new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        userId = primaryAdminId,
                        fullName = "Alice Updated",
                        email = "Alice.Updated@Example.com",
                        role = "Admin",
                        isActive = false
                    }),
                    Encoding.UTF8,
                    "application/json");
                using var updMeResp = await client.SendAsync(updMeReq);
                var updatedProfile = JsonSerializer.Deserialize<UserProfileDto>(
                    await updMeResp.Content.ReadAsStringAsync(), JsonOptions)!;

                // Duplicate email conflict (409)
                using var dupEmailReq = new HttpRequestMessage(HttpMethod.Put, "/api/Users/me");
                dupEmailReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                dupEmailReq.Content = JsonContent.Create(new UpdateUserProfileDto
                {
                    FullName = "Alice Updated",
                    Email = "bob_special@example.com"
                });
                using var dupEmailResp = await client.SendAsync(dupEmailReq);

                var dbAdminStillUntouched = await userRepo.GetByIdAsync(primaryAdminId);

                Assert(getMeResp.StatusCode == HttpStatusCode.OK &&
                       profile.UserId == customer1Id &&
                       !profileKeys.Contains("passwordHash") &&
                       !profileKeys.Contains("isDeleted") &&
                       !profileKeys.Contains("failedLoginAttempts") &&
                       !profileKeys.Contains("lockoutEnd") &&
                       updMeResp.StatusCode == HttpStatusCode.OK &&
                       updatedProfile.UserId == customer1Id &&
                       updatedProfile.FullName == "Alice Updated" &&
                       updatedProfile.Email == "alice.updated@example.com" &&
                       updatedProfile.Role == "Customer" &&
                       dbAdminStillUntouched!.FullName == "Primary Admin" &&
                       dupEmailResp.StatusCode == HttpStatusCode.Conflict,
                    "USR-PROF-01: GET/PUT /api/Users/me updates only permitted profile fields for JWT owner, blocks IDOR/role escalation, returns 409 on duplicate email");
            }

            // USR-PROF-02: Anonymous rejected with 401
            {
                using var r1 = await client.GetAsync("/api/Users/me");
                using var r2 = await client.PutAsJsonAsync("/api/Users/me", new UpdateUserProfileDto { FullName = "Anon", Email = "anon@example.com" });
                using var r3 = await client.PutAsJsonAsync("/api/Users/me/password", new ChangePasswordDto { CurrentPassword = "a", NewPassword = "Password123!" });

                Assert(r1.StatusCode == HttpStatusCode.Unauthorized &&
                       r2.StatusCode == HttpStatusCode.Unauthorized &&
                       r3.StatusCode == HttpStatusCode.Unauthorized,
                    "USR-PROF-02: Unauthenticated self-service requests return 401 Unauthorized");
            }

            // USR-PWD-01: Password change checks CurrentPassword, uses BCrypt, preserves lockout, never leaks hash
            {
                using var wrongPwdReq = new HttpRequestMessage(HttpMethod.Put, "/api/Users/me/password");
                wrongPwdReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                wrongPwdReq.Content = JsonContent.Create(new ChangePasswordDto
                {
                    CurrentPassword = "WrongPassword!",
                    NewPassword = "NewStrongPassword1!"
                });
                using var wrongPwdResp = await client.SendAsync(wrongPwdReq);

                using var okPwdReq = new HttpRequestMessage(HttpMethod.Put, "/api/Users/me/password");
                okPwdReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                okPwdReq.Content = JsonContent.Create(new ChangePasswordDto
                {
                    CurrentPassword = sharedPassword,
                    NewPassword = "NewStrongPassword1!"
                });
                using var okPwdResp = await client.SendAsync(okPwdReq);
                var okPwdBody = await okPwdResp.Content.ReadAsStringAsync();

                // Old password fails login, new password succeeds
                using var oldLoginResp = await client.PostAsJsonAsync("/api/Auth/login", new LoginDto
                {
                    Email = "alice.updated@example.com",
                    Password = sharedPassword
                });
                using var newLoginResp = await client.PostAsJsonAsync("/api/Auth/login", new LoginDto
                {
                    Email = "alice.updated@example.com",
                    Password = "NewStrongPassword1!"
                });

                var updatedUser = await userRepo.GetByIdAsync(customer1Id);

                Assert(wrongPwdResp.StatusCode == HttpStatusCode.BadRequest &&
                       okPwdResp.StatusCode == HttpStatusCode.NoContent &&
                       string.IsNullOrEmpty(okPwdBody) &&
                       oldLoginResp.StatusCode == HttpStatusCode.Unauthorized &&
                       newLoginResp.StatusCode == HttpStatusCode.OK &&
                       updatedUser!.PasswordHash.StartsWith("$2", StringComparison.Ordinal) &&
                       updatedUser.PasswordHash != "NewStrongPassword1!",
                    "USR-PWD-01: PUT /api/Users/me/password enforces current password, hashes via BCrypt, returns 204 without leaking hash");
            }

            // USR-ADM-01: Admin endpoints strictly reject Anonymous (401) and Customer (403)
            {
                using var anonList = await client.GetAsync("/api/Users");
                using var anonById = await client.GetAsync($"/api/Users/{customer1Id}");

                using var custListReq = new HttpRequestMessage(HttpMethod.Get, "/api/Users");
                custListReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var custListResp = await client.SendAsync(custListReq);

                using var custStatusReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer2Id}/status");
                custStatusReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                custStatusReq.Content = JsonContent.Create(new UpdateUserStatusDto { IsActive = false });
                using var custStatusResp = await client.SendAsync(custStatusReq);

                using var custRoleReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer2Id}/role");
                custRoleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                custRoleReq.Content = JsonContent.Create(new UpdateUserRoleDto { Role = "Admin" });
                using var custRoleResp = await client.SendAsync(custRoleReq);

                Assert(anonList.StatusCode == HttpStatusCode.Unauthorized &&
                       anonById.StatusCode == HttpStatusCode.Unauthorized &&
                       custListResp.StatusCode == HttpStatusCode.Forbidden &&
                       custStatusResp.StatusCode == HttpStatusCode.Forbidden &&
                       custRoleResp.StatusCode == HttpStatusCode.Forbidden,
                    "USR-ADM-01: Admin endpoints reject unauthenticated callers (401) and Customers (403)");
            }

            // USR-ADM-02: Admin paginated listing, filtering, LIKE/SQLi resistance, soft-delete exclusion, and clean wire JSON
            {
                using var p1Req = new HttpRequestMessage(HttpMethod.Get, "/api/Users?pageNumber=1&pageSize=12");
                p1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var p1Resp = await client.SendAsync(p1Req);
                var p1Json = await p1Resp.Content.ReadAsStringAsync();
                using var p1Doc = JsonDocument.Parse(p1Json);
                var firstItemKeys = p1Doc.RootElement.GetProperty("items")[0]
                    .EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

                var page1 = JsonSerializer.Deserialize<PagedResult<AdminUserDto>>(p1Json, JsonOptions)!;

                using var p2Req = new HttpRequestMessage(HttpMethod.Get, "/api/Users?pageNumber=2&pageSize=12");
                p2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var p2Resp = await client.SendAsync(p2Req);
                var page2 = JsonSerializer.Deserialize<PagedResult<AdminUserDto>>(
                    await p2Resp.Content.ReadAsStringAsync(), JsonOptions)!;

                // Soft-deleted user lookup -> 404
                using var delReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Users/{deletedCustomerId}");
                delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var delResp = await client.SendAsync(delReq);

                // Special LIKE wildcard search + SQLi probe
                using var likeReq = new HttpRequestMessage(HttpMethod.Get, "/api/Users?searchTerm=" + Uri.EscapeDataString("100%_"));
                likeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var likeResp = await client.SendAsync(likeReq);
                var likePage = JsonSerializer.Deserialize<PagedResult<AdminUserDto>>(
                    await likeResp.Content.ReadAsStringAsync(), JsonOptions)!;

                using var sqliReq = new HttpRequestMessage(HttpMethod.Get, "/api/Users?searchTerm=" + Uri.EscapeDataString("' OR 1=1 --"));
                sqliReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var sqliResp = await client.SendAsync(sqliReq);
                var sqliPage = JsonSerializer.Deserialize<PagedResult<AdminUserDto>>(
                    await sqliResp.Content.ReadAsStringAsync(), JsonOptions)!;

                // Locked customer displays IsLockedOut = true
                using var lockedReq = new HttpRequestMessage(HttpMethod.Get, $"/api/Users/{lockedCustomerId}");
                lockedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                using var lockedResp = await client.SendAsync(lockedReq);
                var lockedDto = JsonSerializer.Deserialize<AdminUserDto>(
                    await lockedResp.Content.ReadAsStringAsync(), JsonOptions)!;

                // Total non-deleted seeded users = 15 (1 admin + alice + bob + locked + 11 numbered)
                Assert(p1Resp.StatusCode == HttpStatusCode.OK &&
                       page1.TotalCount == 15 &&
                       page1.TotalPages == 2 &&
                       page1.Items.Count == 12 &&
                       page2.Items.Count == 3 &&
                       !page1.Items.Concat(page2.Items).Any(u => u.UserId == deletedCustomerId) &&
                       !firstItemKeys.Contains("passwordHash") &&
                       !firstItemKeys.Contains("isDeleted") &&
                       !firstItemKeys.Contains("deletedAt") &&
                       !firstItemKeys.Contains("failedLoginAttempts") &&
                       !firstItemKeys.Contains("lockoutEnd") &&
                       delResp.StatusCode == HttpStatusCode.NotFound &&
                       likePage.TotalCount == 1 && likePage.Items[0].UserId == customer2Id &&
                       sqliPage.TotalCount == 0 &&
                       lockedDto.IsLockedOut,
                    "USR-ADM-02: Admin pagination (15 total), soft-delete exclusion, LIKE/SQLi resistance, IsLockedOut, and zero sensitive fields in JSON verified");
            }

            // USR-ADM-03: Self-deactivation, last-admin protection, role promotion/demotion & AUTH-01 enforcement
            {
                // Missing isActive in body -> 400 validation error (no accidental bool default = false!)
                using var emptyBodyReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer2Id}/status");
                emptyBodyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                emptyBodyReq.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                using var emptyBodyResp = await client.SendAsync(emptyBodyReq);

                // Admin cannot deactivate self (also last admin) -> 409 Conflict
                using var selfDeactReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{primaryAdminId}/status");
                selfDeactReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                selfDeactReq.Content = JsonContent.Create(new UpdateUserStatusDto { IsActive = false });
                using var selfDeactResp = await client.SendAsync(selfDeactReq);

                // Admin cannot demote self (last admin) -> 409 Conflict
                using var selfDemoteReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{primaryAdminId}/role");
                selfDemoteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                selfDemoteReq.Content = JsonContent.Create(new UpdateUserRoleDto { Role = "Customer" });
                using var selfDemoteResp = await client.SendAsync(selfDemoteReq);

                // Direct repository guard check against deactivating/demoting the last active Admin
                var directLastDeact = await userRepo.SetActiveStatusForAdminAsync(primaryAdminId, false);
                var directLastDemote = await userRepo.UpdateRoleForAdminAsync(primaryAdminId, "Customer");

                // Promote Customer 2 to Admin -> now 2 Admins exist -> Admin 1 CAN deactivate Admin 2, or Admin 2 CAN act, then restore
                using var promoteReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer2Id}/role");
                promoteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                promoteReq.Content = JsonContent.Create(new UpdateUserRoleDto { Role = "Admin" });
                using var promoteResp = await client.SendAsync(promoteReq);

                // Deactivate Customer 1 -> their existing JWT immediately fails AUTH-01 on GET /api/Users/me
                using var deactCustReq = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer1Id}/status");
                deactCustReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                deactCustReq.Content = JsonContent.Create(new UpdateUserStatusDto { IsActive = false });
                using var deactCustResp = await client.SendAsync(deactCustReq);

                using var deactivatedMeReq = new HttpRequestMessage(HttpMethod.Get, "/api/Users/me");
                deactivatedMeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cust1Token);
                using var deactivatedMeResp = await client.SendAsync(deactivatedMeReq);

                // Deactivate promoted Customer 2 while Primary Admin remains active -> 204
                using var deactCust2Req = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer2Id}/status");
                deactCust2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                deactCust2Req.Content = JsonContent.Create(new UpdateUserStatusDto { IsActive = false });
                using var deactCust2Resp = await client.SendAsync(deactCust2Req);

                // Now Primary Admin is once again the LAST active Admin -> demotion/deactivation must still be blocked
                var lastAdminAgainAfterDeact = await userRepo.SetActiveStatusForAdminAsync(primaryAdminId, false);

                // B-01: Concurrent mutual admin deactivation (two active admins deactivating each other simultaneously)
                // Direct repository check guarantees deterministic 1x Success + 1x LastAdminProtected via sp_getapplock (zero SQL deadlock 1205)
                using var reactivateC2Req = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer2Id}/status");
                reactivateC2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                reactivateC2Req.Content = JsonContent.Create(new UpdateUserStatusDto { IsActive = true });
                using var reactivateC2Resp = await client.SendAsync(reactivateC2Req);

                using var repoGate = new ManualResetEventSlim(false);
                var repoMutual1 = Task.Run(async () => { repoGate.Wait(); return await userRepo.SetActiveStatusForAdminAsync(customer2Id, false); });
                var repoMutual2 = Task.Run(async () => { repoGate.Wait(); return await userRepo.SetActiveStatusForAdminAsync(primaryAdminId, false); });
                repoGate.Set();
                var repoMutualResults = await Task.WhenAll(repoMutual1, repoMutual2);

                // Ensure primaryAdminId stays active and reactivate customer2Id for concurrent HTTP check
                await userRepo.SetActiveStatusForAdminAsync(primaryAdminId, true);
                await userRepo.SetActiveStatusForAdminAsync(customer2Id, true);
                string admin2Token = await LoginTokenAsync("bob_special@example.com", sharedPassword);

                using var mutualGate = new ManualResetEventSlim(false);
                var mutualTask1 = Task.Run(async () =>
                {
                    mutualGate.Wait();
                    using var req = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{customer2Id}/status");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
                    req.Content = JsonContent.Create(new UpdateUserStatusDto { IsActive = false });
                    using var resp = await client.SendAsync(req);
                    return resp.StatusCode;
                });
                var mutualTask2 = Task.Run(async () =>
                {
                    mutualGate.Wait();
                    using var req = new HttpRequestMessage(HttpMethod.Put, $"/api/Users/{primaryAdminId}/status");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin2Token);
                    req.Content = JsonContent.Create(new UpdateUserStatusDto { IsActive = false });
                    using var resp = await client.SendAsync(req);
                    return resp.StatusCode;
                });
                mutualGate.Set();
                var mutualStatuses = await Task.WhenAll(mutualTask1, mutualTask2);

                Assert(emptyBodyResp.StatusCode == HttpStatusCode.BadRequest &&
                       selfDeactResp.StatusCode == HttpStatusCode.Conflict &&
                       selfDemoteResp.StatusCode == HttpStatusCode.Conflict &&
                       directLastDeact == UserAdminUpdateResult.LastAdminProtected &&
                       directLastDemote == UserAdminUpdateResult.LastAdminProtected &&
                       promoteResp.StatusCode == HttpStatusCode.NoContent &&
                       deactCustResp.StatusCode == HttpStatusCode.NoContent &&
                       deactivatedMeResp.StatusCode == HttpStatusCode.Unauthorized &&
                       deactCust2Resp.StatusCode == HttpStatusCode.NoContent &&
                       lastAdminAgainAfterDeact == UserAdminUpdateResult.LastAdminProtected &&
                       reactivateC2Resp.StatusCode == HttpStatusCode.NoContent &&
                       repoMutualResults.Count(r => r == UserAdminUpdateResult.Success) == 1 &&
                       repoMutualResults.Count(r => r == UserAdminUpdateResult.LastAdminProtected) == 1 &&
                       mutualStatuses.Count(s => s == HttpStatusCode.NoContent) == 1 &&
                       mutualStatuses.Count(s => s is HttpStatusCode.Conflict or HttpStatusCode.Unauthorized) == 1 &&
                       mutualStatuses.All(s => (int)s < 500),
                    "USR-ADM-03: Self/last-admin protection, concurrent mutual deactivation (B-01 Success/LastAdminProtected & 204/(409|401) no 500), role/status updates & AUTH-01 revocation",
                    $"repo={string.Join(",", repoMutualResults)}, http={string.Join(",", mutualStatuses)}");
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
        Console.WriteLine($"USERS TEST EXECUTION COMPLETED: {passed} PASSED, {failed} FAILED (TOTAL: {passed + failed})");
        Console.WriteLine("================================================================================");

        return failed > 0 ? 1 : 0;
    }

    private sealed class IsolatedLocalDbConnectionFactory : IDbConnectionFactory
    {
        private readonly string _connectionString;
        public IsolatedLocalDbConnectionFactory(string connectionString) => _connectionString = connectionString;
        public SqlConnection CreateConnection() => new(_connectionString);
    }

    private sealed class StubUserRepo : IUserRepository
    {
        public Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult<User?>(null);
        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult<User?>(null);
        public Task<IEnumerable<User>> GetAllAsync(bool includeDeleted = false, CancellationToken cancellationToken = default) => Task.FromResult<IEnumerable<User>>(Array.Empty<User>());
        public Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(string? role = null, bool? isActive = null, string? searchTerm = null, int pageNumber = 1, int pageSize = 12, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<User>, int)>((Array.Empty<User>(), 0));
        public Task<bool> EmailExistsAsync(string email, long? excludeUserId = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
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
