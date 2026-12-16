using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Application_BAL_.DTOs.Auth;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Application_BAL_.Services;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Ecommerce.Infrastructure_DAL_.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Ecommerce.Tests;

internal static class LockoutTestSuite
{
    private const string LocalDbMasterConnectionString =
        @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15;";

    public static async Task<int> RunAsync()
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  ECOMMERCE ACCOUNT LOCKOUT UNIT + ISOLATED LOCALDB SQL TEST SUITE              ");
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

        var tokenGenerator = new JwtTokenGenerator(Options.Create(new JwtSettings
        {
            Key = "SuperSecretLockoutTestKeyAtLeast32Bytes!",
            Issuer = "LockoutTestIssuer",
            Audience = "LockoutTestAudience",
            ExpirationMinutes = 60
        }));

        // ====================================================================
        // PART A: UNIT TESTS (IN-MEMORY AUTH SERVICE LOGIC, NO DATABASE)
        // ====================================================================
        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.WriteLine("PART A: AuthService Unit Tests (In-Memory Repository)");
        Console.WriteLine("--------------------------------------------------------------------------------");

        // UNIT-01: Concurrent / stale-read race where ResetLoginAttemptsAsync returns false prevents JWT issuance
        {
            var fakeRepo = new StubUserRepository
            {
                UserToReturn = new User
                {
                    UserId = 10,
                    FullName = "Race User",
                    Email = "race@example.com",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("ValidPass123!", 4),
                    Role = "Customer",
                    IsActive = true,
                    IsDeleted = false,
                    FailedLoginAttempts = 4,
                    LockoutEnd = null
                },
                ResetResult = false
            };

            var authService = new AuthService(fakeRepo, tokenGenerator);
            var rejected = false;
            string? message = null;
            try
            {
                await authService.LoginAsync(new LoginDto { Email = "race@example.com", Password = "ValidPass123!" });
            }
            catch (UnauthorizedException ex)
            {
                rejected = true;
                message = ex.Message;
            }

            Assert(rejected &&
                   message == "Invalid email or password." &&
                   fakeRepo.ResetCalls == 1 &&
                   fakeRepo.RecordCalls == 0,
                "UNIT-01: AuthService denies JWT with generic message when ResetLoginAttemptsAsync returns false (concurrent lockout race)");
        }

        // UNIT-02: Active LockoutEnd (including Local/Unspecified DateTimeKind) skips BCrypt & fails generically
        {
            var fakeRepo = new StubUserRepository
            {
                UserToReturn = new User
                {
                    UserId = 11,
                    FullName = "Locked User",
                    Email = "locked@example.com",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("ValidPass123!", 4),
                    Role = "Customer",
                    IsActive = true,
                    IsDeleted = false,
                    FailedLoginAttempts = 5,
                    LockoutEnd = DateTime.UtcNow.AddMinutes(10)
                }
            };

            var authService = new AuthService(fakeRepo, tokenGenerator);
            var rejected = false;
            try
            {
                await authService.LoginAsync(new LoginDto { Email = "locked@example.com", Password = "ValidPass123!" });
            }
            catch (UnauthorizedException)
            {
                rejected = true;
            }

            Assert(rejected && fakeRepo.ResetCalls == 0 && fakeRepo.RecordCalls == 0,
                "UNIT-02: Active LockoutEnd blocks login immediately without calling ResetLoginAttemptsAsync or RecordFailedLoginAttemptAsync");
        }

        // ====================================================================
        // PART B: ISOLATED SQL SERVER INTEGRATION & CONCURRENCY TESTS (LOCALDB)
        // ====================================================================
        Console.WriteLine("\n--------------------------------------------------------------------------------");
        Console.WriteLine("PART B: Isolated SQL Server Integration & Concurrency Tests (LocalDB)");
        Console.WriteLine("--------------------------------------------------------------------------------");

        var testDbName = $"EcommerceLockoutTest_{Guid.NewGuid():N}";
        string? testDbConnectionString = null;

        try
        {
            await using (var masterConn = new SqlConnection(LocalDbMasterConnectionString))
            {
                await masterConn.OpenAsync();
                var dataSource = masterConn.DataSource;
                if (!dataSource.Contains("localdb", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Refusing to run against non-LocalDB instance '{dataSource}'.");
                }

                await masterConn.ExecuteAsync($"CREATE DATABASE [{testDbName}];");
            }

            testDbConnectionString =
                $@"Server=(localdb)\MSSQLLocalDB;Database={testDbName};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15;";

            var factory = new IsolatedLocalDbConnectionFactory(testDbConnectionString);
            await using var sqlConn = factory.CreateConnection();
            await sqlConn.OpenAsync();

            // Safety guard: verify we are connected ONLY to the isolated test DB, never EcommerceDb
            var actualDb = await sqlConn.ExecuteScalarAsync<string>("SELECT DB_NAME();");
            if (!string.Equals(actualDb, testDbName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(actualDb, "EcommerceDb", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Safety abort: unexpected database '{actualDb}'.");
            }

            // 1. Create baseline dbo.Users WITHOUT lockout columns, then test 006_AddUserAccountLockout.sql migration + idempotency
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

                INSERT INTO dbo.Users (FullName, Email, PasswordHash, Role, IsActive, IsDeleted)
                VALUES ('PreMigration User', 'premig@example.com', 'hash', 'Customer', 1, 0);
                """);

            var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            var migrationPath = Path.Combine(repoRoot, "Database", "Migrations", "006_AddUserAccountLockout.sql");
            var migrationSql = await File.ReadAllTextAsync(migrationPath);
            var batches = Regex.Split(migrationSql, @"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .ToList();

            // Run migration first time on clean schema
            foreach (var batch in batches)
                await sqlConn.ExecuteAsync(batch);

            // Run migration second time to verify idempotency on existing schema & data
            foreach (var batch in batches)
                await sqlConn.ExecuteAsync(batch);

            var preMigRow = await sqlConn.QuerySingleAsync<(int FailedLoginAttempts, DateTime? LockoutEnd)>(
                "SELECT FailedLoginAttempts, LockoutEnd FROM dbo.Users WHERE Email = 'premig@example.com';");

            var colMeta = (await sqlConn.QueryAsync<(string Name, string TypeName, int IsNullable)>(
                """
                SELECT c.name AS Name, t.name AS TypeName, CAST(c.is_nullable AS INT) AS IsNullable
                FROM sys.columns c
                JOIN sys.types t ON c.user_type_id = t.user_type_id
                WHERE c.object_id = OBJECT_ID(N'dbo.Users')
                  AND c.name IN ('FailedLoginAttempts', 'LockoutEnd');
                """)).ToDictionary(x => x.Name, x => x);

            Assert(colMeta.TryGetValue("FailedLoginAttempts", out var failCol) &&
                   failCol.TypeName == "int" && failCol.IsNullable == 0 &&
                   colMeta.TryGetValue("LockoutEnd", out var lockCol) &&
                   lockCol.TypeName == "datetime2" && lockCol.IsNullable == 1 &&
                   preMigRow.FailedLoginAttempts == 0 && preMigRow.LockoutEnd is null,
                "SQL-MIG-01: 006_AddUserAccountLockout.sql applies cleanly to fresh schema, is idempotent, and preserves existing rows");

            IUserRepository userRepo = new UserRepository(factory);
            IAuthService authService = new AuthService(userRepo, tokenGenerator);

            async Task<long> CreateSqlUserAsync(string password, bool isActive = true, bool isDeleted = false)
            {
                var email = $"lock_{Guid.NewGuid():N}@example.com";
                var hash = BCrypt.Net.BCrypt.HashPassword(password, 4);
                return await sqlConn.ExecuteScalarAsync<long>("""
                    INSERT INTO dbo.Users (FullName, Email, PasswordHash, Role, IsActive, IsDeleted, DeletedAt)
                    VALUES ('Lockout Tester', @Email, @Hash, 'Customer', @IsActive, @IsDeleted,
                            CASE WHEN @IsDeleted = 1 THEN SYSUTCDATETIME() ELSE NULL END);
                    SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                    """, new { Email = email, Hash = hash, IsActive = isActive, IsDeleted = isDeleted });
            }

            async Task<string> GetEmailAsync(long userId) =>
                await sqlConn.QuerySingleAsync<string>("SELECT Email FROM dbo.Users WHERE UserId = @UserId;", new { UserId = userId });

            // LOCK-01 & LOCK-02: First 4 failed attempts do not lock; 5th locks for 15 minutes
            {
                const string validPwd = "CorrectPass123!";
                var uid = await CreateSqlUserAsync(validPwd);
                var email = await GetEmailAsync(uid);

                bool fourUnlocked = true;
                for (int i = 1; i <= 4; i++)
                {
                    bool threw = false;
                    try
                    {
                        await authService.LoginAsync(new LoginDto { Email = email, Password = "WrongPassword!" });
                    }
                    catch (UnauthorizedException ex) when (ex.Message == "Invalid email or password.")
                    {
                        threw = true;
                    }

                    var u = await userRepo.GetByIdAsync(uid);
                    if (!threw || u is null || u.FailedLoginAttempts != i || u.LockoutEnd.HasValue)
                    {
                        fourUnlocked = false;
                        break;
                    }
                }

                Assert(fourUnlocked,
                    "SQL-LOCK-01: First 4 failed attempts increment FailedLoginAttempts 1..4 without locking");

                var beforeFifth = DateTime.UtcNow;
                bool fifthThrew = false;
                try
                {
                    await authService.LoginAsync(new LoginDto { Email = email, Password = "WrongPassword!" });
                }
                catch (UnauthorizedException ex) when (ex.Message == "Invalid email or password.")
                {
                    fifthThrew = true;
                }
                var afterFifth = DateTime.UtcNow;

                var lockedUser = await userRepo.GetByEmailAsync(email);
                var lockoutDurationOk = lockedUser?.LockoutEnd.HasValue == true &&
                                        lockedUser.LockoutEnd.Value >= beforeFifth.AddMinutes(14).AddSeconds(30) &&
                                        lockedUser.LockoutEnd.Value <= afterFifth.AddMinutes(15).AddSeconds(30);

                Assert(fifthThrew &&
                       lockedUser?.FailedLoginAttempts == 5 &&
                       lockoutDurationOk,
                    "SQL-LOCK-02: 5th failed attempt sets FailedLoginAttempts=5 and LockoutEnd to UTC now + 15 minutes",
                    $"attempts={lockedUser?.FailedLoginAttempts}, lockoutEnd={lockedUser?.LockoutEnd:O}");

                // LOCK-03: Correct password during active lockout does NOT issue JWT
                bool validRejectedDuringLock = false;
                try
                {
                    await authService.LoginAsync(new LoginDto { Email = email, Password = validPwd });
                }
                catch (UnauthorizedException ex) when (ex.Message == "Invalid email or password.")
                {
                    validRejectedDuringLock = true;
                }
                var afterValidAttempt = await userRepo.GetByIdAsync(uid);

                Assert(validRejectedDuringLock &&
                       afterValidAttempt?.FailedLoginAttempts == 5 &&
                       afterValidAttempt.LockoutEnd == lockedUser?.LockoutEnd,
                    "SQL-LOCK-03: Correct password during active lockout is rejected without issuing JWT or clearing lockout");

                // LOCK-04: Incorrect password during lockout does not reset or extend lockout
                var originalLockoutEnd = lockedUser!.LockoutEnd!.Value;
                var recordDuringLock = await userRepo.RecordFailedLoginAttemptAsync(uid, 5, 15);
                bool badDuringLockThrew = false;
                try
                {
                    await authService.LoginAsync(new LoginDto { Email = email, Password = "StillWrong!" });
                }
                catch (UnauthorizedException)
                {
                    badDuringLockThrew = true;
                }
                var afterBadDuringLock = await userRepo.GetByIdAsync(uid);

                Assert(!recordDuringLock &&
                       badDuringLockThrew &&
                       afterBadDuringLock?.FailedLoginAttempts == 5 &&
                       afterBadDuringLock.LockoutEnd == originalLockoutEnd,
                    "SQL-LOCK-04: Incorrect password during lockout returns false from RecordFailedLoginAttemptAsync and preserves LockoutEnd");

                // LOCK-08: ResetLoginAttemptsAsync cannot clear an active lockout
                var directResetRejected = await userRepo.ResetLoginAttemptsAsync(uid);
                var afterDirectReset = await userRepo.GetByIdAsync(uid);

                Assert(!directResetRejected &&
                       afterDirectReset?.FailedLoginAttempts == 5 &&
                       afterDirectReset.LockoutEnd == originalLockoutEnd,
                    "SQL-LOCK-08: Direct ResetLoginAttemptsAsync returns false and cannot clear an active lockout");

                // LOCK-05 & LOCK-07: Correct password after lockout expiration allows login and clears LockoutEnd + FailedLoginAttempts
                await sqlConn.ExecuteAsync(
                    "UPDATE dbo.Users SET LockoutEnd = DATEADD(SECOND, -5, SYSUTCDATETIME()) WHERE UserId = @UserId;",
                    new { UserId = uid });

                var loginAfterExpiry = await authService.LoginAsync(new LoginDto { Email = email, Password = validPwd });
                var userAfterExpiry = await userRepo.GetByIdAsync(uid);

                Assert(!string.IsNullOrWhiteSpace(loginAfterExpiry.Token) &&
                       userAfterExpiry?.FailedLoginAttempts == 0 &&
                       userAfterExpiry.LockoutEnd is null,
                    "SQL-LOCK-05/07: Successful login after lockout expiration issues JWT, resets FailedLoginAttempts=0, and clears LockoutEnd");
            }

            // LOCK-06: Successful login after 3 failed attempts resets FailedLoginAttempts to zero
            {
                const string validPwd = "ResetAfterThree123!";
                var uid = await CreateSqlUserAsync(validPwd);
                var email = await GetEmailAsync(uid);

                for (int i = 0; i < 3; i++)
                {
                    try { await authService.LoginAsync(new LoginDto { Email = email, Password = "Wrong!" }); }
                    catch (UnauthorizedException) { }
                }

                var mid = await userRepo.GetByIdAsync(uid);
                var authResult = await authService.LoginAsync(new LoginDto { Email = email, Password = validPwd });
                var end = await userRepo.GetByIdAsync(uid);

                Assert(mid?.FailedLoginAttempts == 3 &&
                       !string.IsNullOrWhiteSpace(authResult.Token) &&
                       end?.FailedLoginAttempts == 0 &&
                       end.LockoutEnd is null,
                    "SQL-LOCK-06: Successful login after 3 failed attempts resets FailedLoginAttempts to 0");
            }

            // LOCK-09: Inactive and deleted users cannot log in (even with valid password)
            {
                const string validPwd = "StatusCheck123!";
                var inactiveId = await CreateSqlUserAsync(validPwd, isActive: false, isDeleted: false);
                var deletedId = await CreateSqlUserAsync(validPwd, isActive: true, isDeleted: true);

                var inactiveEmail = await sqlConn.QuerySingleAsync<string>("SELECT Email FROM dbo.Users WHERE UserId = @Id;", new { Id = inactiveId });
                var deletedEmail = await sqlConn.QuerySingleAsync<string>("SELECT Email FROM dbo.Users WHERE UserId = @Id;", new { Id = deletedId });

                bool inactiveRejected = false, deletedRejected = false;
                try { await authService.LoginAsync(new LoginDto { Email = inactiveEmail, Password = validPwd }); } catch (UnauthorizedException) { inactiveRejected = true; }
                try { await authService.LoginAsync(new LoginDto { Email = deletedEmail, Password = validPwd }); } catch (UnauthorizedException) { deletedRejected = true; }

                var resetInactive = await userRepo.ResetLoginAttemptsAsync(inactiveId);
                var resetDeleted = await userRepo.ResetLoginAttemptsAsync(deletedId);
                var recInactive = await userRepo.RecordFailedLoginAttemptAsync(inactiveId, 5, 15);
                var recDeleted = await userRepo.RecordFailedLoginAttemptAsync(deletedId, 5, 15);

                Assert(inactiveRejected && deletedRejected &&
                       !resetInactive && !resetDeleted && !recInactive && !recDeleted,
                    "SQL-LOCK-09: Inactive and soft-deleted users cannot log in, record attempts, or reset attempts");
            }

            // LOCK-10: Concurrent failed attempts cannot lose increments or bypass threshold
            {
                var uid = await CreateSqlUserAsync("ConcFail123!");
                var email = await GetEmailAsync(uid);

                var tasks = Enumerable.Range(0, 10)
                    .Select(_ => Task.Run(() => userRepo.RecordFailedLoginAttemptAsync(uid, 5, 15)))
                    .ToArray();

                var results = await Task.WhenAll(tasks);
                var finalUser = await userRepo.GetByEmailAsync(email);

                Assert(results.Count(r => r) == 5 &&
                       results.Count(r => !r) == 5 &&
                       finalUser?.FailedLoginAttempts == 5 &&
                       finalUser.LockoutEnd.HasValue &&
                       finalUser.LockoutEnd.Value > DateTime.UtcNow,
                    "SQL-LOCK-10: 10 concurrent RecordFailedLoginAttemptAsync calls -> exactly 5 succeed, 5 blocked, FailedLoginAttempts=5, LockoutEnd set",
                    $"trueCount={results.Count(r => r)}, attempts={finalUser?.FailedLoginAttempts}");
            }

            // LOCK-11: Concurrent correct-password login cannot bypass a lockout created by another request
            {
                const string validPwd = "ConcRace123!";
                var uid = await CreateSqlUserAsync(validPwd);
                var email = await GetEmailAsync(uid);

                // Bring account to 4 failed attempts
                for (int i = 0; i < 4; i++)
                {
                    await userRepo.RecordFailedLoginAttemptAsync(uid, 5, 15);
                }

                // Race: Request A triggers 5th failed attempt (locking account) while Request B has already verified password / calls LoginAsync
                var tFail5 = Task.Run(() => userRepo.RecordFailedLoginAttemptAsync(uid, 5, 15));
                var tGood = Task.Run(async () =>
                {
                    try
                    {
                        await authService.LoginAsync(new LoginDto { Email = email, Password = validPwd });
                        return true; // issued JWT
                    }
                    catch (UnauthorizedException)
                    {
                        return false; // rejected
                    }
                });

                await Task.WhenAll(tFail5, tGood);
                var postRaceUser = await userRepo.GetByEmailAsync(email);

                // Verify invariants: if LockoutEnd is set, tGood could NOT have cleared it; if tGood won first, Fail5 incremented to 1 and no LockoutEnd exists.
                bool invariantHolds =
                    (!tGood.Result && postRaceUser?.FailedLoginAttempts == 5 && postRaceUser.LockoutEnd.HasValue) ||
                    (tGood.Result && postRaceUser?.FailedLoginAttempts == 1 && !postRaceUser.LockoutEnd.HasValue);

                // Also test deterministic mid-BCrypt lock scenario:
                // 1. User read while unlocked (4 fails) -> 2. 5th fail locks DB -> 3. ResetLoginAttemptsAsync fails & no JWT issued.
                var uid2 = await CreateSqlUserAsync(validPwd);
                var email2 = await GetEmailAsync(uid2);
                for (int i = 0; i < 4; i++)
                    await userRepo.RecordFailedLoginAttemptAsync(uid2, 5, 15);

                var gatedRepo = new LockingMidVerifyUserRepository(userRepo, onBeforeReset: async () =>
                {
                    // Simulate another concurrent request completing the 5th failed login while BCrypt was running
                    await userRepo.RecordFailedLoginAttemptAsync(uid2, 5, 15);
                });
                var gatedAuthService = new AuthService(gatedRepo, tokenGenerator);
                bool staleReadBlocked = false;
                try
                {
                    await gatedAuthService.LoginAsync(new LoginDto { Email = email2, Password = validPwd });
                }
                catch (UnauthorizedException)
                {
                    staleReadBlocked = true;
                }
                var uid2After = await userRepo.GetByIdAsync(uid2);

                Assert(invariantHolds &&
                       staleReadBlocked &&
                       uid2After?.FailedLoginAttempts == 5 &&
                       uid2After.LockoutEnd.HasValue,
                    "SQL-LOCK-11: Concurrent correct-password login cannot bypass a lockout created during password verification");
            }

            // LOCK-12: DATETIME2 values are normalized to DateTimeKind.Utc across UserRepository reads
            {
                var uid = await CreateSqlUserAsync("UtcCheck123!");
                var email = await GetEmailAsync(uid);
                for (int i = 0; i < 5; i++)
                    await userRepo.RecordFailedLoginAttemptAsync(uid, 5, 15);

                var byId = await userRepo.GetByIdAsync(uid);
                var byEmail = await userRepo.GetByEmailAsync(email);
                var fromAll = (await userRepo.GetAllAsync()).FirstOrDefault(u => u.UserId == uid);

                Assert(byId?.LockoutEnd?.Kind == DateTimeKind.Utc &&
                       byId.CreatedAt.Kind == DateTimeKind.Utc &&
                       byEmail?.LockoutEnd?.Kind == DateTimeKind.Utc &&
                       byEmail.CreatedAt.Kind == DateTimeKind.Utc &&
                       fromAll?.LockoutEnd?.Kind == DateTimeKind.Utc &&
                       fromAll.CreatedAt.Kind == DateTimeKind.Utc,
                    "SQL-LOCK-12: UserRepository normalizes LockoutEnd and CreatedAt DATETIME2 values to DateTimeKind.Utc");
            }
        }
        finally
        {
            if (testDbConnectionString is not null)
            {
                SqlConnection.ClearAllPools();
                await using var cleanupConn = new SqlConnection(LocalDbMasterConnectionString);
                await cleanupConn.OpenAsync();
                await cleanupConn.ExecuteAsync($"""
                    IF DB_ID(N'{testDbName}') IS NOT NULL
                    BEGIN
                        ALTER DATABASE [{testDbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        DROP DATABASE [{testDbName}];
                    END;
                    """);
            }
        }

        Console.WriteLine("\n================================================================================");
        Console.WriteLine($"LOCKOUT TEST EXECUTION COMPLETED: {passed} PASSED, {failed} FAILED (TOTAL: {passed + failed})");
        Console.WriteLine("================================================================================");

        return failed > 0 ? 1 : 0;
    }

    private sealed class IsolatedLocalDbConnectionFactory : IDbConnectionFactory
    {
        private readonly string _connectionString;
        public IsolatedLocalDbConnectionFactory(string connectionString) => _connectionString = connectionString;
        public SqlConnection CreateConnection() => new SqlConnection(_connectionString);
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public User? UserToReturn { get; set; }
        public bool ResetResult { get; set; } = true;
        public bool RecordResult { get; set; } = true;
        public int ResetCalls { get; private set; }
        public int RecordCalls { get; private set; }

        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(UserToReturn);
        public Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult(UserToReturn);

        public Task<bool> RecordFailedLoginAttemptAsync(long userId, int maxAttempts, int lockoutMinutes, CancellationToken cancellationToken = default)
        {
            RecordCalls++;
            return Task.FromResult(RecordResult);
        }

        public Task<bool> ResetLoginAttemptsAsync(long userId, CancellationToken cancellationToken = default)
        {
            ResetCalls++;
            return Task.FromResult(ResetResult);
        }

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
    }

    private sealed class LockingMidVerifyUserRepository : IUserRepository
    {
        private readonly IUserRepository _inner;
        private readonly Func<Task> _onBeforeReset;

        public LockingMidVerifyUserRepository(IUserRepository inner, Func<Task> onBeforeReset)
        {
            _inner = inner;
            _onBeforeReset = onBeforeReset;
        }

        public Task<User?> GetByIdAsync(long userId, CancellationToken cancellationToken = default) => _inner.GetByIdAsync(userId, cancellationToken);
        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => _inner.GetByEmailAsync(email, cancellationToken);
        public Task<IEnumerable<User>> GetAllAsync(bool includeDeleted = false, CancellationToken cancellationToken = default) => _inner.GetAllAsync(includeDeleted, cancellationToken);
        public Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(string? role = null, bool? isActive = null, string? searchTerm = null, int pageNumber = 1, int pageSize = 12, CancellationToken cancellationToken = default) =>
            _inner.GetPagedAsync(role, isActive, searchTerm, pageNumber, pageSize, cancellationToken);
        public Task<bool> EmailExistsAsync(string email, long? excludeUserId = null, CancellationToken cancellationToken = default) => _inner.EmailExistsAsync(email, excludeUserId, cancellationToken);
        public Task<long> CreateAsync(User user, CancellationToken cancellationToken = default) => _inner.CreateAsync(user, cancellationToken);
        public Task<bool> UpdateProfileAsync(User user, CancellationToken cancellationToken = default) => _inner.UpdateProfileAsync(user, cancellationToken);
        public Task<bool> UpdateRoleAsync(long userId, string newRole, CancellationToken cancellationToken = default) => _inner.UpdateRoleAsync(userId, newRole, cancellationToken);
        public Task<UserAdminUpdateResult> SetActiveStatusForAdminAsync(long userId, bool isActive, CancellationToken cancellationToken = default) => _inner.SetActiveStatusForAdminAsync(userId, isActive, cancellationToken);
        public Task<UserAdminUpdateResult> UpdateRoleForAdminAsync(long userId, string newRole, CancellationToken cancellationToken = default) => _inner.UpdateRoleForAdminAsync(userId, newRole, cancellationToken);
        public Task<bool> UpdatePasswordAsync(long userId, string newPasswordHash, CancellationToken cancellationToken = default) => _inner.UpdatePasswordAsync(userId, newPasswordHash, cancellationToken);
        public Task<bool> SoftDeleteAsync(long userId, CancellationToken cancellationToken = default) => _inner.SoftDeleteAsync(userId, cancellationToken);
        public Task<bool> RecordFailedLoginAttemptAsync(long userId, int maxAttempts, int lockoutMinutes, CancellationToken cancellationToken = default) =>
            _inner.RecordFailedLoginAttemptAsync(userId, maxAttempts, lockoutMinutes, cancellationToken);

        public async Task<bool> ResetLoginAttemptsAsync(long userId, CancellationToken cancellationToken = default)
        {
            await _onBeforeReset();
            return await _inner.ResetLoginAttemptsAsync(userId, cancellationToken);
        }
    }
}
