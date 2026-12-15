# Comprehensive Backend QA, Security, Database, Performance & Integration Readiness Report — EcommerceSystem

**Target Workspace:** `EcommerceSystem` (.NET 8.0 / ASP.NET Core Web API / Dapper / Raw SQL / SQL Server)
**Audit Execution Date:** 2026-12-15
**Live Database Protection:** Verified untouched (`EcommerceDb` was read-only schema-inspected only; all write/mutation/concurrency/API tests ran against isolated ephemeral `(localdb)\MSSQLLocalDB` databases torn down cleanly in `finally` blocks — `0` residual temporary databases remaining).

---

## A. Executive QA Summary & Readiness Verdict

### Build & Isolated Suite Verification Summary
| Check | Scope | Result | Warnings / Errors |
| :--- | :--- | :--- | :--- |
| Debug Build (`dotnet build EcommerceSystem.sln`) | All 5 projects (`Core`, `Application(BAL)`, `Infrastructure(DAL)`, `Api`, `Tests`) | **PASS** | `0 Warning(s)`, `0 Error(s)` (`15.99s`) |
| Release Build (`dotnet build EcommerceSystem.sln -c Release`) | All 5 projects (`Core`, `Application(BAL)`, `Infrastructure(DAL)`, `Api`, `Tests`) | **PASS** | `0 Warning(s)`, `0 Error(s)` (`16.08s`) |
| `--cors-only` (`CorsTestSuite`) | CORS config, origin normalization, preflight, `GlobalExceptionHandler`, JWT & `429` headers (No DB) | **29 PASS / 0 FAIL** | Isolated in-process Kestrel |
| `--jwt-only` (`JwtConfigTestSuite`) | `JwtSettings` binding, key length >= 32B, User Secrets vs env vars, `HS256` lock, `AUTH-01` role revalidation | **14 PASS / 0 FAIL** | Isolated in-process Kestrel |
| `--lockout-only` (`LockoutTestSuite`) | `AuthService` lockout unit tests + `006` migration + 10-thread concurrent failed attempt & race tests | **14 PASS / 0 FAIL** | Isolated LocalDB |
| `--products-only` (`ProductsTestSuite`) | Public catalog pagination, sorting whitelist, wildcard/SQLi escaping, `007` indexes, admin vs public DTOs | **14 PASS / 0 FAIL** | Isolated LocalDB + Kestrel |
| `--users-only` (`UsersTestSuite`) | `GET/PUT /api/Users/me`, password change, `008` index, admin search/paging, self/last-admin guard | **9 PASS / 0 FAIL** | Isolated LocalDB + Kestrel |
| `--contract-only` (`ContractTestSuite`) | DTO DataAnnotations validation, UTC `Z` DateTime serialization, OpenAPI Bearer security, Prod Swagger off | **6 PASS / 0 FAIL** | Isolated Kestrel |
| `--catalog-only` (`CatalogAndEngagementTestSuite`) | Concurrent Register (`DEF-04`), UTF-8 72B limit, Role injection, Categories/Brands/001, Products RowVersion, Images, Reviews (`DEF-04`), Specs, Addresses (`DEF-07`), Cart (`DEF-03`, `DEF-07`) | **15 PASS / 0 FAIL** | Isolated LocalDB + Kestrel |
| `--orders-payments-only` (`OrdersPaymentsAndPipelineTestSuite`) | Coupons (`AwayFromZero`, `429`), Orders Checkout (`DEF-03`), final-stock race, coupon `UsageLimit=1` race, Card webhook (`DEF-01`), `PaymentExpirationService`, Refunds, COD delivery gate, RateLimit spoof resistance, 200-product latency, Prod Exception masking | **10 PASS / 0 FAIL** | Isolated LocalDB + Kestrel |
| **Total Isolated Execution (`--all-isolated`)** | **8 Isolated Suites Combined** | **111 PASS / 0 FAIL** | **0 Warnings / 0 Skipped within isolated suites** |
| Legacy `Program.cs` Suites 1–12 | Legacy direct-DB integration tests targeting `EcommerceDb` | **SKIPPED / BLOCKED** | Intentionally not executed to protect live `EcommerceDb` from mutation |

### Overall Readiness Verdict
- **Frontend Integration Readiness:** **READY FOR FRONTEND INTEGRATION** (API contracts, CORS, JWT Bearer + role revalidation, ProblemDetails error envelope, pagination/filtering, UTC timestamps, cart/checkout/payment/COD workflows, and concurrency safety all verified end-to-end against isolated SQL Server + Kestrel).
- **Production Deployment Readiness:** **NOT PRODUCTION READY YET (Environment & Infrastructure Blockers Only):**
  1. `SimulatedPaymentProvider` is registered in DI and uses a hardcoded simulation secret (`DEF` architectural blocker — must be replaced with a real gateway adapter and secret management before live Production traffic).
  2. Migrations `007_AddProductsCatalogIndexes.sql` and `008_AddUsersDirectoryIndex.sql` must be applied to the target staging/production database (and verified against live `EcommerceDb`).
  3. Webhook replay protection (`timestamp` + nonce/replay cache) is not implemented (`SimulatedPaymentProvider` signs plain `paymentId=&status=&ref=` without timestamp/nonce).
  4. Rate limiting is single-instance in-memory (`PartitionedRateLimiter` without `UseForwardedHeaders`); horizontal scaling behind a reverse proxy requires Redis/distributed rate limiting or configured `ForwardedHeadersOptions` + trusted proxy list.

---

## B. Feature Verification Matrix

| Module | Tested Capabilities | Isolated Coverage Status |
| :--- | :--- | :--- |
| **CORS & HTTPS Pipeline** | Origin strict validation (no wildcards/paths/ports `:0`), `:80/:443` normalization, env var binding, `OPTIONS` preflight (GET/POST/PUT/PATCH/DELETE), `Retry-After` exposure, single `Vary: Origin`, `UseHttpsRedirection` preflight interaction | **PASS** (29/29) |
| **JWT & Auth (`AUTH-01`)** | `JwtSettings` binding/validation, >= 32-byte key enforcement, `HS256` algorithm enforcement, live DB active/deleted/role revalidation per request, User Secrets vs Prod failure without env var, Register mass-assignment defense, concurrent registration `409`, UTF-8 >72B BCrypt guard | **PASS** (`--jwt-only` 14/14 + `CAT-AUTH-01..04`) |
| **Account Lockout** | 5-attempt threshold, 15-min UTC `LockoutEnd`, concurrent attempt race (10 threads -> exactly 5 succeed), lockout cannot be cleared by concurrent valid login, inactive/deleted lock | **PASS** (`--lockout-only` 14/14) |
| **Users & Profile** | `GET/PUT /api/Users/me` (IDOR & mass-assignment safe), `PUT /api/Users/me/password` (BCrypt + current password check), Admin list/filter pagination (`008` index), self/last-admin guard | **PASS** (`--users-only` 9/9) |
| **Categories & Brands** | Admin CRUD enforcement (`401`/`403`), hierarchy self-parenting `409` block, soft-delete exclusion & slug/name reuse (`001` filtered unique indexes), Unicode/Arabic + SQLi literal storage | **PASS** (`CAT-CAT-01..02`, `CAT-BRD-01`) |
| **Products & Stock** | Public pagination (`1..100`), sort whitelist, `LIKE` wildcard & SQLi resistance, `007` indexes, Admin SKU sequence, concurrent duplicate slug `409` (`DEF-04`), optimistic `RowVersion` `409`, stock adjustment + negative underflow guard | **PASS** (`--products-only` 14/14 + `CAT-PRD-01..03`) |
| **Product Images, Reviews & Specs** | Primary image single-invariant & auto-promotion, cross-product IDOR block (`404`), 1-review-per-user concurrent `409` (`DEF-04`), owner edit / owner-or-admin delete, rating summary calculation, bulk spec replace & Arabic specs | **PASS** (`CAT-IMG-01`, `CAT-REV-01`, `CAT-SPEC-01`) |
| **Addresses** | Cross-user ownership IDOR (`404`), first-address auto-default, single `IsDefault = 1` invariant on switch/delete, deleted (`KeyNotFoundException`) & inactive (`InvalidOperationException`, `DEF-07`) rejection | **PASS** (`CAT-ADR-01`) |
| **Cart & CartItems** | DB-authoritative pricing (`UnitPrice`), stock bound enforcement, cross-user IDOR (`404`), hidden/inactive category product rejection (`DEF-03`, `400`), inactive/deleted user rejection (`DEF-07`) | **PASS** (`CAT-CRT-01`) |
| **Coupons** | Percentage & fixed math (`MidpointRounding.AwayFromZero`), `MinOrderAmount`, `MaxDiscountAmount`, UTC validity window, safe generic rejection message, `10/min` user-scoped `429` rate limit | **PASS** (`ORD-CPN-01`) |
| **Orders & Inventory** | Empty cart block, foreign `AddressId` IDOR block, hidden category checkout block (`DEF-03`, `409`), atomic final-unit stock race (0 oversell), atomic `UsageLimit=1` coupon race, `InventoryTransactions` Admin-only (`403` customer) & restore on cancel, Admin state graph & forbidden transitions (`409`), paid-order refund guard | **PASS** (`ORD-CHK-01`, `ORD-CON-01..02`, `ORD-PAY-01`, `ORD-COD-01`) |
| **Payments, Webhooks, Expiration & COD** | `Simulator` Card initiation (`201`), active pending uniqueness (`409`), malformed hex HMAC (`DEF-01` -> `401` not `500`), tampered payload `401`, idempotent duplicate webhook, full refund (`204`) + duplicate refund (`409`), `PaymentExpirationService` batch expiry + retry, COD flow (`Delivery` blocked until collected, Admin-only collection, duplicate `409`, COD refund block) | **PASS** (`ORD-PAY-01`, `ORD-EXP-01`, `ORD-COD-01`) |
| **Rate Limiting & Global Exception Handling** | `Register` (`3/10min` -> `429`), `Login` (`5/min` -> `429`), `CouponValidation` (`10/min` -> `429`), `Retry-After` header, `X-Forwarded-For` spoof resistance, `GlobalExceptionHandler` `400/401/403/404/409/502/500` mapping + Production sanitization of nested `DbException` and `PaymentProviderException` internals | **PASS** (`SEC-RL-01`, `SEC-EX-01`, `--contract-only` 6/6) |

---

## C. Endpoint & Authorization Contract Inventory (Verified Controllers)

All 15 controllers were verified statically and via HTTP/reflection tests (`CTR-AUTH-01` and isolated HTTP calls):

| Controller | Base Route | Auth / Role Protection | Verified Status / Response Behavior |
| :--- | :--- | :--- | :--- |
| `AuthController` | `api/Auth` | Anonymous: `register` (`Register` limit), `login` (`Login` limit); `[Authorize]`: `me` | `201 Created` (`register`), `200 OK` (`login`, `me`), `401`/`409`/`429` |
| `UsersController` | `api/Users` | `[Authorize]` on controller (`me`, `me`, `me/password`); `[Authorize(Roles="Admin")]` on list/get/status/role | `200`, `204`, `400`, `401`, `403`, `409` |
| `CategoriesController` | `api/Categories` | Public GETs; `[Authorize(Roles="Admin")]` POST/PUT/DELETE | `200`, `201`, `204`, `401`, `403`, `404`, `409` |
| `BrandsController` | `api/Brands` | Public GETs; `[Authorize(Roles="Admin")]` POST/PUT/DELETE | `200`, `201`, `204`, `401`, `403`, `404` |
| `ProductsController` | `api/Products` | `[AllowAnonymous]` public catalog/details; `[Authorize(Roles="Admin")]` `/all`, `/admin/*`, POST/PUT/stock/status | `200`, `201`, `204`, `400`, `401`, `403`, `404`, `409` |
| `ProductImagesController` | `api/products/{productId}/images` | Public GETs; `[Authorize(Roles="Admin")]` POST/PUT/PATCH/DELETE | `200`, `201`, `204`, `401`, `403`, `404` |
| `ProductReviewsController` | `api/products/{productId}/reviews` (+ `/api/reviews/my`) | Public GETs; `[Authorize]` POST/PUT/DELETE/`/api/reviews/my` | `200`, `201`, `204`, `400`, `401`, `403`/`404`, `409` |
| `ProductSpecificationsController` | `api/products/{productId}/specifications` | Public GETs; `[Authorize(Roles="Admin")]` POST/PUT/DELETE | `200`, `204`, `401`, `403`, `404` |
| `AddressesController` | `api/Addresses` | `[Authorize]` (owner-scoped queries by JWT UserId) | `200`, `201`, `204`, `401`, `404` (IDOR returns `404`) |
| `CartsController` | `api/cart`, `api/Carts` | `[Authorize]` (owner-scoped) | `200`, `204`, `401` |
| `CartItemsController` | `api/cart/items`, `api/CartItems` (+ `/api/cart/details`) | `[Authorize]` (owner-scoped) | `200`, `204`, `400`, `401`, `404`, `409` |
| `CouponsController` | `api/Coupons` | `[Authorize]` + `[EnableRateLimiting("CouponValidation")]` on `validate`; `[Authorize(Roles="Admin")]` CRUD & lookup | `200`, `201`, `401`, `403`, `429` |
| `InventoryTransactionsController` | `api/inventory-transactions`, `api/InventoryTransactions` | `[Authorize(Roles="Admin")]` class-level | `200`, `401`, `403` |
| `OrdersController` | `api/Orders` | `[Authorize]` customer endpoints (`/my*`, `POST /`); `[Authorize(Roles="Admin")]` global list/get/status/cancel/audit-logs | `200`, `201`, `204`, `401`, `403`, `404`, `409` |
| `PaymentsController` | `api/Payments` | `[Authorize]` customer init/retry/view; `[Authorize(Roles="Admin")]` list/status/collect-cod/refund/audit-logs; `[AllowAnonymous]` `webhook` (HMAC verified) | `200`, `201`, `204`, `400`, `401`, `403`, `409` |

---

## D. Security Audit Results

- **Authentication & Role Elevation (`CAT-AUTH-01`, `USR-PROF-01`, `JWT-AUTH-02`):** Mass-assignment attempts injecting `"role": "Admin"`, `"isActive": false`, or `"userId": 1` into register/profile payloads are ignored; `AUTH-01` re-reads DB user state and canonical role on every authenticated HTTP request; tokens signed with non-HS256 algorithms (e.g., `HS512`) are rejected (`401`).
- **Brute Force & Rate Limiting (`--lockout-only`, `SEC-RL-01`, `ORD-CPN-01`):** Account lockout locks after 5 consecutive failures for 15 minutes and blocks concurrent logins safely. HTTP IP rate limiters (`Login` 5/min, `Register` 3/10min) and user-scoped `CouponValidation` (10/min) return `429` with `Retry-After` and ignore spoofed `X-Forwarded-For` headers (because `UseForwardedHeaders` is not enabled).
- **IDOR Isolation (`CAT-ADR-01`, `CAT-CRT-01`, `CAT-IMG-01`, `CAT-REV-01`, `ORD-CHK-01`):** Cross-user reads/mutations on Addresses, CartItems, Reviews, and checkout `AddressId` are blocked cleanly. Cross-product image mutations are rejected (`404`).
- **Injection & Error Disclosure (`PRD-FLT-02`, `CAT-BRD-01`, `CAT-REV-01`, `SEC-EX-01`, `CTR-SWG-02`):** Parameterized Dapper SQL + `LIKE` wildcard escaping (`%`, `_`, `[`) treat SQLi payloads as inert literal strings. Production environment disables Swagger (`404`) and `GlobalExceptionHandler` masks nested `DbException`/`SqlException` details (`500`) and internal `PaymentProviderException.ProviderErrorMessage` diagnostics (`502`).
- **Webhook Integrity (`DEF-01` Fixed & Verified in `ORD-PAY-01`):** Missing signature returns `400`, tampered payloads and malformed non-hex signatures (`sha256=not-hex-zzz!`) return `401 Unauthorized` without triggering `FormatException` `500` errors.

---

## E. Database Integrity Report (`EcommerceDb` Read-Only Inspection & LocalDB Verification)

Schema metadata inspected directly from `EcommerceDb` (`sys.check_constraints`, `INFORMATION_SCHEMA.COLUMNS`, `sys.indexes`, `sys.foreign_keys`):
- **Total Verified User Tables:** 17 domain tables (`Users`, `Categories`, `Brands`, `Products`, `ProductImages`, `ProductReviews`, `ProductSpecifications`, `Addresses`, `Carts`, `CartItems`, `Coupons`, `Orders`, `OrderItems`, `OrderStatusAuditLogs`, `Payments`, `PaymentStatusAuditLogs`, `InventoryTransactions`) plus `dbo.ProductSkuSequence`.
- **Verified Constraints & Indexes:** All 25 `CHECK` constraints, 23 `FOREIGN KEY` relationships (cascading only on `CartItems -> Carts`, `ProductImages -> Products`, `ProductSpecifications -> Products`; `NO ACTION` elsewhere to preserve audit history), and unique constraints/filtered unique indexes (`UX_Users_Email_NotDeleted`, `UX_Categories_Slug_Active`, `UX_Brands_Name_Active`, `UX_Brands_Slug_Active`, `UX_Addresses_Default`, `UX_ProductImages_OnePrimaryPerProduct`, `UX_Payments_OneActivePaymentPerOrder`, `UX_Payments_Provider_ProviderReference`).
- **Noted Schema Debt on Live `EcommerceDb` (Non-breaking, Documented):** Three legacy duplicate unique indexes remain alongside migration-created ones on `EcommerceDb`: `Payments` (`UX_Payments_ProviderReference` vs `UX_Payments_Provider_ProviderReference`), `ProductImages` (`UX_ProductImages_Primary` vs `UX_ProductImages_OnePrimaryPerProduct`), `ProductReviews` (`UQ_ProductReviews_User_Product` vs `UX_ProductReviews_ProductId_UserId`), and `ProductSpecifications` (`UQ_ProductSpecifications_Product_Spec` vs `UX_ProductSpecifications_ProductId_SpecName`).
- **Migrations Tested on Isolated LocalDB:** `001`–`006` baseline constraints, `007_AddProductsCatalogIndexes.sql`, and `008_AddUsersDirectoryIndex.sql` all executed cleanly without errors and idempotently in isolated runs.

---

## F. Performance & Concurrency Latency Measurements (Isolated LocalDB)

Measured in `OrdersPaymentsAndPipelineTestSuite` (`PERF-01`) against an isolated `(localdb)\MSSQLLocalDB` instance seeded with **200 active products** (warmed up before timing):

| Operation | HTTP Endpoint | Observed Latency | Budget Check |
| :--- | :--- | :--- | :--- |
| Public Catalog Page 1 (12 items) | `GET /api/Products?pageNumber=1&pageSize=12` | **1.8 ms** | PASS (< 2000 ms) |
| Filtered & Price-Sorted Catalog | `GET /api/Products?categoryId=...&minPrice=50&maxPrice=300&sortBy=price_asc&pageNumber=1&pageSize=12` | **31.8 ms** | PASS (< 2000 ms) |
| Public Product Details | `GET /api/Products/{id}/details` | **2.1 ms** | PASS (< 2000 ms) |
| 3-Item Transactional Checkout | `POST /api/Orders` | **6.3 ms** | PASS (< 2000 ms) |
| Customer Order History | `GET /api/Orders/my` | **16.3 ms** | PASS (< 2000 ms) |

> **Scope Caveat:** These timings reflect warm single-client local Kestrel + `(localdb)\MSSQLLocalDB` loopback latency on a 200-product dataset; multi-node production throughput and high-concurrency DB contention under 10k+ SKUs were not load-tested here.

---

## G. Defect Register & Verified Fixes

| Defect ID | Severity | Area | Root Cause | Resolution Applied | Verification |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **DEF-01** | High | `SimulatedPaymentProvider.VerifyHmac` | `Convert.FromHexString` threw unhandled `FormatException` (`500` instead of `401`) on odd/non-hex webhook signatures | Validated exact 64-char hex length (`expectedBytes.Length * 2`) and caught `FormatException` returning `false` | **VERIFIED FIXED** (`ORD-PAY-01`: `sha256=not-hex-zzz!` -> `401 Unauthorized`) |
| **DEF-03** | High | `CartItemService` & `OrderRepository` | Cart/checkout only checked `Product.IsActive = 1`, allowing checkout/cart-add for products under inactive/deleted Category or Brand | Enforced `GetPublicByIdAsync` checks in `CartItemService.AddItemAsync` & `UpdateQuantityAsync`; added active/non-deleted `Categories` & `Brands` joins under `UPDLOCK, HOLDLOCK` in `OrderRepository.CreateOrderWithTransactionAsync` | **VERIFIED FIXED** (`CAT-CRT-01` `400`, `ORD-CHK-01` `409`) |
| **DEF-04** | Medium | `UserRepository`, `ProductRepository`, `ProductReviewRepository` | Concurrent inserts racing past pre-checks hit SQL unique index `2601/2627` as unhandled `SqlException` (`500` instead of `409 Conflict`) | Caught `SqlException` (`2601` / `2627`) in `CreateAsync` and translated cleanly to `ConflictException` (`409`) | **VERIFIED FIXED** (`CAT-AUTH-03`, `CAT-PRD-02`, `CAT-REV-01` under parallel race) |
| **DEF-07** | Medium | `AddressService`, `CartService`, `CartItemService` | `EnsureUserExistsAsync` checked `user is null` only without checking `user.IsDeleted || !user.IsActive` | Added `IsDeleted || !IsActive` checks throwing `InvalidOperationException` | **VERIFIED FIXED** (`CAT-ADR-01`, `CAT-CRT-01`) |

---

## H. Modified & Added Files Register

### Application / Infrastructure Fixes
- [SimulatedPaymentProvider.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Providers/SimulatedPaymentProvider.cs) (`DEF-01` malformed hex signature guard)
- [CartItemService.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/CartItemService.cs) (`DEF-03` & `DEF-07`)
- [CartService.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/CartService.cs) (`DEF-07`)
- [AddressService.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/AddressService.cs) (`DEF-07`)
- [OrderRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs) (`DEF-03` Category/Brand active/non-deleted enforcement in transaction)
- [UserRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/UserRepository.cs) (`DEF-04` unique index `2601/2627` -> `ConflictException`)
- [ProductRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs) (`DEF-04` unique index `2601/2627` -> `ConflictException`)
- [ProductReviewRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductReviewRepository.cs) (`DEF-04` unique index `2601/2627` -> `ConflictException`)

### Isolated Audit Test Harness & Suites
- [IsolatedAuditInfrastructure.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/IsolatedAuditInfrastructure.cs) (Full 17-table ephemeral LocalDB schema provisioning, `007`/`008` migrations, safe cleanup, Kestrel host factory)
- [CatalogAndEngagementTestSuite.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/CatalogAndEngagementTestSuite.cs) (`--catalog-only`, 15 isolated tests)
- [OrdersPaymentsAndPipelineTestSuite.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/OrdersPaymentsAndPipelineTestSuite.cs) (`--orders-payments-only`, 10 isolated tests including races, rate limit, exception masking & 200-product latency)
- [Program.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/Program.cs) (Added `--catalog-only`, `--orders-payments-only`, and `--all-isolated` runner)

### Deliverable Report
- [ComprehensiveQAReport.md](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/AuditReports/ComprehensiveQAReport.md) (This report)

---

## I. Remaining Known Limitations & Next Actions

1. **Legacy `Ecommerce.Tests` Suites 1–12 Intentionally Excluded (`SKIPPED/BLOCKED`):** Legacy default suites in `Program.cs` mutate live `EcommerceDb` directly and were intentionally not executed.
2. **Payment Provider Simulation Blocker (Pre-Production):** Replace `SimulatedPaymentProvider` with a real gateway adapter (Stripe/Paymob/etc.) and add replay protection (`timestamp` + nonce validation) on inbound webhooks before Production launch.
3. **Unapplied Migrations on Target Live DBs:** Run `007_AddProductsCatalogIndexes.sql` and `008_AddUsersDirectoryIndex.sql` against staging/live `EcommerceDb`, and optionally drop the 4 redundant duplicate unique indexes noted in Section E during a planned maintenance window.
4. **Architectural Unsupported Features (Intentional / Out-of-Scope):** No partial refunds (full refund only), no COD refunds (`ProviderReference` is `NULL`), no self-service password-reset email flow, no JWT `TokenVersion` invalidation on password change, and `GET /api/Categories` / `GET /api/Brands` expose inactive records alongside `/active`.
5. **Code Coverage Percentage:** No coverage collector (e.g., Coverlet) was run, so numeric line/branch coverage % is not claimed.
