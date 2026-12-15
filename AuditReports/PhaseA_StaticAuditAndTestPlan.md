# Phase A — Static Audit Report & QA Execution Plan

**Scope:** Complete static inspection of `Ecommerce.Core`, `Ecommerce.Application(BAL)`, `Ecommerce.Infrastructure(DAL)`, `Ecommerce.Api`, `Ecommerce.Tests`, `Database/Migrations` (`001`–`008`), and read-only SQL Server metadata on `EcommerceDb`.

---

## 1. Architecture & Configuration Summary
- **Layered Architecture:** Strictly preserved (`Ecommerce.Core` ← `Ecommerce.Application(BAL)` ← `Ecommerce.Infrastructure(DAL)` ← `Ecommerce.Api`), using Dapper + raw parameterized T-SQL and `Microsoft.Data.SqlClient`. Zero EF Core usage.
- **Auth & Security Baseline:**
  - JWT Bearer (`HS256` explicitly enforced via `ValidAlgorithms = [SecurityAlgorithms.HmacSha256]`) with `JwtSettings` validation (`>= 32`-byte key, no hardcoded production fallback).
  - `AUTH-01` database revalidation in `OnTokenValidated` (re-checks `IsActive`, `IsDeleted`, and canonical DB `Role` on every request).
  - BCrypt work factor `12` with 72 UTF-8 byte boundary validation.
  - Rate limiting configured (`GlobalLimiter` 100/min, `Login` 5/min, `Register` 3/10min, `CouponValidation` 10/min), CORS fail-closed (`Cors:AllowedOrigins` validated strictly, no `*`, no `AllowCredentials()`, `Retry-After` exposed).
  - `GlobalExceptionHandler` (`IExceptionHandler`) maps exceptions to RFC 7807 `ProblemDetails` with infrastructure/SQL leak sanitization.

---

## 2. Database Schema & Migration Integrity Findings

### Verified `EcommerceDb` Schema (16 Domain Tables + `sysdiagrams` + `ProductSkuSequence`)
- **Tables:** `Users`, `Addresses`, `Categories`, `Brands`, `Products`, `ProductImages`, `ProductReviews`, `ProductSpecifications`, `Carts`, `CartItems`, `Coupons`, `Orders`, `OrderItems`, `OrderStatusAuditLogs`, `Payments`, `PaymentStatusAuditLogs`, `InventoryTransactions`.
- **Migrations Inventory (`Database/Migrations/`):**
  - `001_FixSoftDeleteUniqueIndexes.sql` (applied to `EcommerceDb`): filtered unique indexes on `Categories(Slug)` and `Brands(Name, Slug)` `WHERE IsDeleted = 0`.
  - `002_CreatePaymentStatusAuditLogs.sql`, `003_CreateOrderStatusAuditLogs.sql`, `004_HardenPaymentsSchema.sql`, `005_AddCodAndPaymentExpiration.sql` (applied to `EcommerceDb`).
  - `006_AddUserAccountLockout.sql` (columns `FailedLoginAttempts` and `LockoutEnd` already exist in `EcommerceDb`).
  - `007_AddProductsCatalogIndexes.sql` (**pending deployment** — adds 3 non-redundant filtered catalog indexes on `dbo.Products`).
  - `008_AddUsersDirectoryIndex.sql` (**pending deployment** — adds filtered index `IX_Users_NotDeleted_CreatedAt` on `dbo.Users`).

### Existing Schema Anomalies (Non-Destructive Findings)
1. **Duplicate Unique Indexes on `EcommerceDb`:**
   - `Payments`: both `UX_Payments_ProviderReference` and `UX_Payments_Provider_ProviderReference` (`Provider, ProviderReference WHERE ProviderReference IS NOT NULL`).
   - `ProductImages`: both `UX_ProductImages_Primary` and `UX_ProductImages_OnePrimaryPerProduct`.
   - `ProductReviews`: both `UQ_ProductReviews_User_Product` and `UX_ProductReviews_ProductId_UserId`.
   - `ProductSpecifications`: both `UQ_ProductSpecifications_Product_Spec` and `UX_ProductSpecifications_ProductId_SpecName`.
2. **`Users` Soft-Delete & Profile Schema:** `dbo.Users` has `FullName` + `Email` (no `FirstName`, `LastName`, `PhoneNumber`, or `TokenVersion`); `dbo.Products` uses `IsActive` (no `IsDeleted`).

---

## 3. Initial Defect Register (Found During Phase A Inspection)

| ID | Severity | Affected Module & Method | Finding / Expected vs Actual | Recommended Action |
|---|---|---|---|---|
| **DEF-01** | **High** | `SimulatedPaymentProvider.VerifyHmac` | Passing non-hex or malformed hex in `X-Signature: sha256=<bad>` causes `Convert.FromHexString` to throw `FormatException`, returning **HTTP 500** instead of **401 Unauthorized**. | Fix safely (return `false` on `FormatException` / length mismatch) + add regression test. |
| **DEF-02** | **High** | `DependencyInjection.cs` & `SimulatedPaymentProvider` | `SimulatedPaymentProvider` uses hardcoded `SimulatorWebhookSecret = "simulator-webhook-secret-dev-only"` and is registered unconditionally even when `ASPNETCORE_ENVIRONMENT=Production`. | Document as Production blocker (`Production` deployment must replace `IPaymentProvider` with a real gateway and remove simulator registration / reject simulator in Production if approved). |
| **DEF-03** | **High** | `OrderRepository.CreateOrderWithTransactionAsync` & `CartItemService` | Public Products API hides products whose Category or Brand is inactive/soft-deleted (`c.IsActive=1 AND c.IsDeleted=0`, `b.IsActive=1 AND b.IsDeleted=0`), but `CartItemService` and `OrderRepository` only check `p.IsActive = 1`, permitting cart additions / checkout of products in deactivated or deleted categories/brands. | Enforce Category/Brand active & non-deleted checks on cart add/update and checkout transaction + add regression tests. |
| **DEF-04** | **Medium** | `UserRepository.CreateAsync`, `ProductRepository.CreateAsync`, `ProductReviewRepository.CreateAsync` | Concurrent duplicate registration (`UX_Users_Email_NotDeleted`), duplicate product slug (`UQ_Products_Slug`), or duplicate review (`UQ_ProductReviews_User_Product`) raises SQL `2601`/`2627`, which `GlobalExceptionHandler` turns into **500** instead of **409 Conflict**. | Catch `SqlException` (`2601`/`2627`) in those `CreateAsync` methods and throw `ConflictException` (`409`) + add concurrency regression tests. |
| **DEF-05** | **Medium** | `ProductImageService`, `ProductReviewService`, `ProductSpecificationService` | `EnsureProductExistsAsync` calls `GetByIdAsync` (not checking `IsActive`), and `ProductReviewService.GetDetailsByProductIdAsync` omits `EnsureProductExistsAsync`; public requests can read or review inactive products via sub-resource endpoints. | Document & clarify behavior (or restrict public reads/reviews on inactive products safely if unambiguous). |
| **DEF-06** | **Medium** | `CategoriesController.GetAll` / `GetById`, `BrandsController.GetAll` / `GetById` | Both return inactive records (`IsActive = 0`) publicly without `[Authorize(Roles = "Admin")]`. | Preserved to avoid silent breaking change; documented as storefront rule (`Use /active`). |
| **DEF-07** | **Medium** | `CartService.EnsureUserExistsAsync`, `CartItemService.EnsureUserExistsAsync`, `AddressService.CreateAsync` | Check `user is null` instead of `user is null || !user.IsActive || user.IsDeleted` at service level (`AUTH-01` blocks at HTTP layer). | Harden `EnsureUserExistsAsync` / `AddressService.CreateAsync` to reject inactive/deleted users + add unit test. |
| **DEF-08** | **Low** | `Program.cs` RateLimiter `OnRejected` & Legacy Test Harness | `OnRejected` returns custom JSON `{ status = 429, message = ... }` (`application/json`) instead of `ProblemDetails`; `Ecommerce.Tests/Program.cs` default execution (no CLI flag) runs Suites 1–12 against live `EcommerceDb`. | Keep `OnRejected` backward-compatible; add explicit `--all-isolated` CLI switch and isolated feature suites (`--catalog-only`, `--orders-payments-only`) while never running live DB suites. |

---

## 4. Existing `Ecommerce.Tests` Harness Audit
- **Unsafe Legacy Suites (`Program.cs` Suites 1–12, default invocation):** Hardcodes `Server=.;Database=EcommerceDb;...`, requires pre-seeded Admin/Customer rows, inserts/deletes records in `EcommerceDb`. **Must NOT be executed.**
- **Existing Safe Isolated Suites (`86` passing tests):**
  - `--cors-only` (`29` tests, Kestrel no-DB)
  - `--jwt-only` (`14` tests, Kestrel no-DB)
  - `--lockout-only` (`14` tests, unit + ephemeral LocalDB)
  - `--products-only` (`14` tests, unit + ephemeral LocalDB + Kestrel)
  - `--users-only` (`9` tests, unit + ephemeral LocalDB + Kestrel)
  - `--contract-only` (`6` tests, Kestrel no-DB)
- **Coverage Gaps Identified:** No isolated suites yet for `Auth` registration concurrency & edge cases, `Categories`/`Brands`, `ProductImages`/`Reviews`/`Specifications`, `Addresses`, `Cart`/`CartItems`, `Coupons` reservation & rounding, `InventoryTransactions`, `Orders` checkout/cancellation/transitions/concurrency, `Payments`/`Webhooks`/`COD`/`Expiration`/`Refunds`, `GlobalExceptionHandler`, `RateLimiting`, or `Performance` latency benchmarks.

---

## 5. Phased QA & Remediation Execution Plan
1. **Fixes First (Confirmed Non-Ambiguous Defects):**
   - Fix `DEF-01` (`SimulatedPaymentProvider` malformed hex `FormatException` → safe rejection).
   - Fix `DEF-03` (`CartItemService` + `OrderRepository` inactive/deleted Category & Brand checkout/cart guard).
   - Fix `DEF-04` (SQL `2601`/`2627` → `ConflictException` in `UserRepository.CreateAsync`, `ProductRepository.CreateAsync`, `ProductReviewRepository.CreateAsync`).
   - Fix `DEF-07` (`CartService`, `CartItemService`, `AddressService` inactive/deleted user check).
2. **Phase B–F Isolated Test Suites (`Ecommerce.Tests`):**
   - Create [`CatalogAndEngagementTestSuite.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/CatalogAndEngagementTestSuite.cs) (`--catalog-only`): Auth registration/concurrency, Categories, Brands, Cross-module visibility, ProductImages, ProductReviews, ProductSpecifications, Addresses, Cart & CartItems (unit, LocalDB, HTTP, IDOR, mass assignment, concurrency).
   - Create [`OrdersPaymentsAndPipelineTestSuite.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/OrdersPaymentsAndPipelineTestSuite.cs) (`--orders-payments-only`): Coupons (rounding, limits, rate-limit enumeration), InventoryTransactions, Checkout + oversell/coupon concurrency + rollback, Order transitions + cancellation + audit logs, Payments (`Initiate`/`Retry`), `SimulatedPaymentProvider` + malformed hex + replay/regression, `PaymentExpirationService`, COD collection & double-collection, Refunds & double-refund, end-to-end Order/Payment lifecycles 1–12, RateLimiter + `X-Forwarded-For` test, GlobalExceptionHandler (`EX01`–`EX18`), and measured query latency on seeded LocalDB catalog/orders.
   - Add `--all-isolated` switch to [`Ecommerce.Tests/Program.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/Program.cs) running all isolated suites cleanly with `PASS`/`FAIL`/`SKIP`/`BLOCKED` summary and zero access to `EcommerceDb`.
3. **Phase G — Build, Full Isolated Execution & Deliverables:**
   - Run `dotnet build EcommerceSystem.sln`, `dotnet build EcommerceSystem.sln -c Release`, and `dotnet run --project Ecommerce.Tests --no-build -- --all-isolated`.
   - Produce complete final deliverables (`AuditReports/ComprehensiveQAReport.md`) with Executive Report, Feature Matrix, Endpoint Matrix, Security Report, Database Report, Performance Report, Defect Register, Test Execution Report, Modified Files, Remaining Limitations, and evidence-based Final Verdict.
