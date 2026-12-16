# Audit Step 5 — Security & Performance / Reliability Audit

**Date:** 2026-12-16  
**Scope:** Application Security Review + SQL Server Query Plan, Performance & Reliability Audit across `EcommerceSystem.sln`  
**Audit Type:** **Audit-Only** (no application source edits made; all runtime and SQL plan probes executed against an isolated temporary `(localdb)\MSSQLLocalDB` database `AuditStep5Db_*`, which was dropped after completion; live `EcommerceDb` was **never** touched).

---

## Executive Summary

Following hardening across Steps 1–4, the codebase has **zero confirmed Critical vulnerabilities**: parameterized Dapper SQL prevents SQL injection, JWT authentication strictly pins `HS256` and revalidates DB `IsActive`/`IsDeleted`/`Role` per request (`OnTokenValidated`), BCrypt (`workFactor = 12`) enforces a 72-byte UTF-8 ceiling, CORS rejects wildcards and invalid origins, ownership/admin checks enforce access control, and no plaintext JWT keys or payment webhook secrets are committed in tracked configuration files.

The principal remaining risks are:
- **1 High Security / Concurrency Finding:** External payment refund race (`PaymentService.RefundAsync`) can call `_paymentProvider.RefundAsync` twice on concurrent admin clicks.
- **3 Medium Security Findings:** Login email-enumeration timing side-channel (`~2.4 ms` vs `~366 ms`), unbound optional `X-Webhook-Timestamp` header in `SimulatedPaymentProvider`, and missing `UseForwardedHeaders` configuration for reverse-proxy rate limiting.
- **1 High + 3 Medium Performance / Scalability Findings:** Unbounded `GetAll*` endpoints (`Orders`, `Payments`, `Products/all`, `InventoryTransactions`), `Clustered Index Scan` + `Sort` plans on parameterized `(@Status IS NULL OR Status = @Status)` / `OrderItems (ProductId)` / `InventoryTransactions`, `Categories` PK loop reads on Catalog `COUNT(*)`, and sequential `4 * N` SQL round-trips inside checkout transactions.

---

## Part 1 — Security Audit

### Confirmed Security Findings

#### [SEC-01] Double External Refund Race Condition Outside Database Lock (`High`)
- **Exact File & Method:** `Ecommerce.Application(BAL)/Services/PaymentService.cs` — `RefundAsync` (lines `412-469`)
- **Code & Runtime Evidence:**
  `RefundAsync` reads `await _paymentRepository.GetByIdAsync(paymentId)` without locking (lines `428-435`), checks `payment.Status == "Succeeded"`, calls the external provider `await _paymentProvider.RefundAsync(payment.ProviderReference, payment.Amount)` **outside any database transaction** (lines `441-445`), and only afterward updates the DB row via `AdminUpdateStatusAsync` (line `462`).
  - **Live Isolated Probe Result (`AuditStep5Runner`):** Two concurrent `RefundAsync` calls against a single `Succeeded` payment executed `_paymentProvider.RefundAsync` **twice** (`externalProviderRefundCalls=2`, results `Updated, NoChange`).
- **Reproduction Scenario:**
  1. Two admins (or an accidental double-submit / retry) send `POST /api/Payments/{id}/refund` simultaneously for the same `Succeeded` payment.
  2. Both read `Status = 'Succeeded'` before either updates the row, and both call the external PSP refund API.
- **Actual Impact:** Under a real payment gateway that lacks idempotency keys or permits multiple partial/full refunds, customers can be refunded twice while the DB records only one transition (`Updated`, second `NoChange`).
- **Recommended Fix:** Acquire a short-lived transitional claim inside an atomic SQL transaction first (e.g., `Refunding` state or idempotency key generated per payment and stored prior to invoking `_paymentProvider.RefundAsync`), or serialize per payment ID (`sp_getapplock` / idempotency key passed to PSP).
- **Suggested Regression Test:** Mock `IPaymentProvider` with a `50 ms` delay and invoke `Task.WhenAll` on two concurrent `POST /api/Payments/{id}/refund` calls; assert `RefundCalls == 1` and second response returns `409 Conflict`.

---

#### [SEC-02] Account Enumeration Timing Side-Channel in `AuthService.LoginAsync` (`Medium`)
- **Exact File & Method:** `Ecommerce.Application(BAL)/Services/AuthService.cs` — `LoginAsync` (lines `68-129`)
- **Code & Runtime Evidence:**
  `LoginAsync` returns immediately at lines `83-86` (`user is null || user.IsDeleted || !user.IsActive`) and `94-97` (`lockoutEndUtc > DateTime.UtcNow`) before invoking `BCrypt.Net.BCrypt.Verify` at line `103` (cost factor `12`).
  - **Live Isolated Probe Result (`AuditStep5Runner`):**
    - Non-existent email (`POST /api/Auth/login`): **`2.4–2.5 ms`** average
    - Existing active email with wrong password: **`366.0–368.4 ms`** average (**~150x latency delta**)
- **Reproduction Scenario:**
  1. Send `POST /api/Auth/login` for `unknown@example.com` and `victim@example.com` (using distributed/rotated client IPs if outside proxy).
  2. Observe `< 10 ms` response for unknown/inactive/locked emails vs `~350+ ms` for active unlocked accounts.
- **Actual Impact:** Allows attackers to distinguish valid registered, active, unlocked email addresses from unregistered or locked accounts via response timing, even though both return identical `401` JSON payloads.
- **Recommended Fix:** Perform a dummy constant-cost `BCrypt.Net.BCrypt.Verify(dto.Password, DummyBcryptWork12Hash)` when `user is null || user.IsDeleted || !user.IsActive || lockedOut` so all failed login paths take uniform CPU time.
- **Suggested Regression Test:** Measure average elapsed time over N attempts in an isolated login test for non-existent vs existing-wrong-password accounts and verify the ratio falls below e.g. `1.5x`.

---

#### [SEC-03] Unbound & Optional `X-Webhook-Timestamp` Allows Header Stripping/Re-Stamping in Simulator (`Medium`)
- **Exact File & Method:** `Ecommerce.Infrastructure(DAL)/Providers/SimulatedPaymentProvider.cs` — `VerifyNotificationAsync` (lines `63-112`)
- **Code & Runtime Evidence:**
  `VerifyNotificationAsync` checks `X-Webhook-Timestamp` against a ±5-minute tolerance **only when provided** (`if (!string.IsNullOrWhiteSpace(timestampHeader))`), and `VerifyHmac` (line `110`) signs/verifies **only `payload`**, excluding `timestampHeader` from the HMAC digest. Furthermore, no inbound webhook event/delivery ID store exists.
  - **Live Isolated Probe Result (`AuditStep5Runner`):** Submitting a captured signed `{payload, X-Signature}` with a newly forged current `X-Webhook-Timestamp` (not covered by HMAC) returned **`200 OK`**.
- **Reproduction Scenario:**
  1. Intercept a valid `{ payload, X-Signature }` webhook request while its target payment is still `Pending`.
  2. Strip `X-Webhook-Timestamp` completely OR overwrite `X-Webhook-Timestamp` with current Unix seconds hours later; replay the request to `POST /api/Payments/webhook`.
- **Actual Impact:** *Limited to Development/Testing* because `DependencyInjection.RegisterPaymentProvider` blocks `SimulatedPaymentProvider` in Staging/Production (`UseSimulator` throws at startup). However, the simulator's replay timestamp control can be trivially bypassed unless the timestamp is cryptographically bound into the HMAC payload (`HMAC(timestamp + "." + payload)`) and made mandatory.
- **Recommended Fix:** For real production gateway adapters (and optionally `SimulatedPaymentProvider`), sign `{unixTimestamp}.{payload}`, require `X-Webhook-Timestamp` unconditionally, and persist processed provider event IDs for replay deduplication.
- **Suggested Regression Test:** Verify that altering `X-Webhook-Timestamp` without recomputing `X-Signature`, or omitting `X-Webhook-Timestamp` when enabled, returns `401 Unauthorized`.

---

#### [SEC-04] Missing `ForwardedHeaders` Configuration Collapses Rate-Limiter Partitions Behind Reverse Proxies (`Medium`)
- **Exact File & Method:** `Ecommerce.Api/Program.cs` — `AddRateLimiter` (lines `66-166`) & middleware pipeline (lines `352-380`)
- **Code Evidence:**
  `Program.cs` partitions `GlobalLimiter` (`100/min`), `Login` (`5/min`), `Register` (`3/10min`), and anonymous `CouponValidation` using `httpContext.Connection.RemoteIpAddress`. No `app.UseForwardedHeaders(...)` middleware is configured, and `appsettings.json` sets `"AllowedHosts": "*"`.
  - When directly exposed (no proxy), ignoring `X-Forwarded-For` prevents IP-spoofing bypasses (`SEC-RL-01` verified).
  - When deployed behind an API gateway / reverse proxy / load balancer (Nginx, YARP, Azure App Service, Cloudflare), `RemoteIpAddress` for **all** external users resolves to the proxy's private IP.
- **Reproduction Scenario:**
  1. Place the API behind a reverse proxy terminating TLS and forwarding traffic from a single internal subnet IP.
  2. Have a single client send `5` failed logins (`/api/Auth/login`) or `100` requests in 1 minute.
- **Actual Impact:** Every user across the entire site shares a single IP rate-limit bucket, allowing trivial cross-user rate-limit exhaustion / DoS. (`AllowedHosts: "*"` also disables ASP.NET Core Host-header filtering if not enforced at the ingress proxy.)
- **Recommended Fix:** Configure `ForwardedHeadersOptions` (`ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto`) paired strictly with explicit `KnownProxies`/`KnownNetworks` from configuration, and restrict `AllowedHosts` in production configuration.
- **Suggested Regression Test:** Configure a test `ForwardedHeadersOptions` with a trusted proxy IP (`10.0.0.10`) and assert different `X-Forwarded-For` client IPs maintain independent `Login`/`Register` quotas while untrusted senders cannot spoof `X-Forwarded-For`.

---

#### [SEC-05] Anonymous `GET /api/Categories` & `/api/Brands` Return Inactive Records (`Low`)
- **Exact File & Method:** `Ecommerce.Api/Controllers/CategoriesController.cs` (`GetAll`, line `23`; `GetById`, line `75`) & `BrandsController.cs` (`GetAll`, line `23`; `GetById`, line `45`)
- **Code Evidence:** Both actions are `[AllowAnonymous]` and call `GetAllAsync()` / `GetByIdAsync()` (returning `IsActive = false` records where `IsDeleted = 0`), whereas `/active`, `/root`, `/slug/{slug}`, and `ProductsController` exclude `IsActive = 0`.
- **Actual Impact:** Exposes disabled/unpublished category & brand metadata names anonymously even when hidden from storefront browsing.
- **Recommended Fix:** Restrict full (including inactive) listings to `[Authorize(Roles = "Admin")]` (mirroring `GET /api/Products/all` and `/admin/{id}`), or filter `IsActive = 1` on public `GET` routes.

---

### Security Controls Verified Clean (No Vulnerability Found)

| Area | Verification Basis | Result |
|---|---|---|
| **SQL Injection** | Audited all DAL repositories + `PRD-FLT-02` / `USR-ADM-02`; all parameters bound via Dapper `@Param`, `ProductSortOption` switch whitelist, escaped `LIKE ... ESCAPE '\'`. | **Pass** |
| **IDOR & Broken Access Control** | Checked `Addresses`, `CartItems`, `Orders/my`, `Payments/order`, `Users/me`, `ProductReviews`, and Admin `[Authorize(Roles = "Admin")]` across all 15 controllers (`CTR-AUTH-01`, `CAT-*`, `ORD-*`, `USR-*`). | **Pass** |
| **JWT Signing & Revocation** | `Program.cs` enforces `ValidAlgorithms = [HS256]`, key >= 32 bytes, issuer/audience/lifetime + DB `OnTokenValidated` checking `IsActive`, `IsDeleted`, and current DB `Role`. | **Pass** |
| **Password Policy & Storage** | `BCrypt` work factor `12`, min length 8, strict `<= 72` UTF-8 byte enforcement (`UserInputValidator.ValidatePassword`, `CAT-AUTH-02`). Never serialized in DTOs (`USR-DTO-01`). | **Pass** |
| **Exception & Secret Exposure** | `GlobalExceptionHandler` masks `SqlException`, `DbException`, `TimeoutException`, `PaymentProviderException`, and scrubs SQL/connection tokens (`SEC-EX-01`). `git ls-files *appsettings*` and tracked configs (`appsettings.json`, `appsettings.Development.example.json`, `launchSettings.json`) contain **no secrets or production keys**. | **Pass** |
| **CORS & Coupon Enumeration** | Strict origin validation (`CORS-VAL-01..18`); `POST /api/Coupons/validate` & checkout `POST /api/Orders` return identical generic coupon failure text (`ORD-CPN-01`, `E-01`). | **Pass** |

---

## Part 2 — Performance & Reliability Audit

> **Test Environment Note:** Isolated benchmarks and execution-plan captures ran on `(localdb)\MSSQLLocalDB` with **500 products, 500 reviews, 500 primary images, 500 inventory transactions, 100 users, 200 orders, and 200 payments**. LocalDB logical reads and plan operators reliably reveal structural indexing/join bottlenecks; absolute millisecond timings on a local developer SSD are **not** production latency guarantees.

### Confirmed Performance & Reliability Findings

#### [PERF-01] Unbounded List Endpoints Load Entire Tables into Memory (`High`)
- **Exact Files & Methods:**
  - `Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs` — `GetAllAsync` (lines `69-96`) & `GetByUserIdAsync` (lines `47-67`), called by `OrdersController.GetAllOrders` & `GetMyOrders` (also fetches matching `OrderItems` across every returned order via `OrderItemRepository.GetByOrderIdsAsync`).
  - `Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs` — `GetAllAsync` (lines `114-137`), called by `PaymentsController.GetAll`.
  - `Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs` — `GetAllAsync` (lines `116-130`), called by `ProductsController.GetAll` (`/api/Products/all`).
  - `Ecommerce.Infrastructure(DAL)/Repositories/InventoryTransactionRepository.cs` — `GetByProductIdAsync` (lines `37-52`).
  - `Ecommerce.Infrastructure(DAL)/Repositories/ProductReviewRepository.cs` — `GetByProductIdAsync`, `GetByUserIdAsync`, `GetDetailsByProductIdAsync`.
- **Actual Impact:** Only `GET /api/Products` and `GET /api/Users` implement `OFFSET/FETCH` pagination (`maxPageSize = 100`). As order, payment, inventory ledger, and review tables grow into tens of thousands of rows, `GET /api/Orders`, `GET /api/Payments`, `GET /api/Products/all`, and per-product ledger/review reads will serialize unbounded megabytes of JSON per request, risking timeouts and memory pressure (`OOM`/LOH allocations).
- **Recommended Fix:** Add paginated `PagedResult<T>` overloads (`pageNumber`, `pageSize <= 100`) to `Orders`, `Payments`, `Products/all`, `InventoryTransactions`, and `ProductReviews`.

---

#### [PERF-02] Missing Indexes Cause `Clustered Index Scan`, Key Lookups, and In-Memory `Sort` Operators (`Medium`)
- **Runtime Evidence (`SET STATISTICS PROFILE ON` + `STATISTICS IO` on isolated 500-product / 200-order DB):**

| Query | Observed Execution Plan Operators (`STATISTICS PROFILE`) | Observed IO (Seeded Test DB) | Root Cause |
|---|---|---|---|
| **Catalog `COUNT(*)` (`GetCatalogAsync`)** | `Index Scan (IX_Products_Active_CreatedAt)` -> `Nested Loops` -> `Clustered Index Seek (PK_Categories)` + `Hash Match (PK_Brands)` | `Categories`: **`1,000` logical reads** for `500` active products (`2` reads/product) | Evaluating `c.IsActive=1 AND c.IsDeleted=0` row-by-row for all active products during `COUNT(*)`. |
| **Catalog Page `OUTER APPLY` Images & Reviews** | `Clustered Index Scan (PK_ProductImages)` + `Sort (TOP 1)` + `Clustered Index Scan (PK_ProductReviews)` | `ProductImages`: **`12` scans, `96` reads**; `ProductReviews`: **`12` scans, `84` reads** | `UX_ProductImages_OnePrimaryPerProduct` lacks `INCLUDE (ImageUrl, DisplayOrder)` and `IX_ProductReviews_ProductId` lacks `INCLUDE (Rating)`. |
| **`HasUserPurchasedProductAsync`** | **`Clustered Index Scan (PK_OrderItems)`** -> `Nested Loops (PK_Orders Seek)` | `OrderItems`: **`Scan count 1, 5 reads`** (full table scan of all 200 items) | `dbo.OrderItems` has `IX_OrderItems_OrderId`, **zero index on `ProductId`**. Scans every `OrderItem` across all users on each review submit! |
| **`Orders.GetAllAsync` (`@Status = NULL`)** | **`Sort (CreatedAt DESC)`** + **`Clustered Index Scan (PK_Orders)`** | `Orders`: **`Scan count 1, 7 reads`** | Catch-all `WHERE (@Status IS NULL OR Status = @Status)` defeats filtered seek on `IX_Orders_Status_CreatedAt` / `IX_Orders_CreatedAt`. |
| **`Payments.GetAllAsync` (`@Status = 'Succeeded'`)** | **`Sort (CreatedAt DESC, PaymentId DESC)`** + **`Clustered Index Scan (PK_Payments)`** | `Payments`: **`Scan count 1, 6 reads`** | No index on `(Status, CreatedAt DESC, PaymentId DESC)` / `(CreatedAt DESC, PaymentId DESC)` AND catch-all `@Status IS NULL OR ...` predicate. |
| **`InventoryTransactions.GetByProductIdAsync`** | **`Sort (CreatedAt DESC, InventoryTransactionId DESC)`** + `Key Lookup (PK)` + `Index Seek (IX_InventoryTransactions_ProductId)` | `InventoryTransactions`: `Scan count 1, 4 reads` (per-row key lookup + sort) | `IX_InventoryTransactions_ProductId` omits `(CreatedAt DESC, InventoryTransactionId DESC)` and ledger columns. |

- **Recommended Index & Query Fixes:**
  1. Add `IX_OrderItems_ProductId ON dbo.OrderItems (ProductId) INCLUDE (OrderId)` (critical before table scales).
  2. Upgrade `IX_InventoryTransactions_ProductId` to `(ProductId, CreatedAt DESC, InventoryTransactionId DESC) INCLUDE (QuantityChange, TransactionType, ReferenceOrderId, Notes)`.
  3. Add `IX_Payments_Status_CreatedAt ON dbo.Payments (Status, CreatedAt DESC, PaymentId DESC) INCLUDE (OrderId, Provider, ProviderReference, Amount, PaidAt, ExpiresAt)` and split `@Status IS NULL` vs `@Status IS NOT NULL` queries (or `OPTION (RECOMPILE)`) in `Orders`/`Payments` `GetAllAsync`.
  4. Upgrade `IX_ProductReviews_ProductId` to `(ProductId) INCLUDE (Rating)` and consider denormalized/covering primary image lookup `(ProductId, DisplayOrder, ProductImageId) INCLUDE (ImageUrl) WHERE IsPrimary = 1`.

---

#### [PERF-03] Sequential `4 * N` SQL Round-Trips Inside Locked Checkout Transaction (`Medium`)
- **Exact File & Method:** `Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs` — `CreateOrderWithTransactionAsync` (lines `205-253` & `350-429`); also `OrderService.CreateAsync` (lines `154-181`)
- **Code Evidence:**
  For an `N`-item cart, `OrderService.CreateAsync` runs `N` `GetByIdAsync` product reads before entering the transaction, and then `CreateOrderWithTransactionAsync` holds `UPDLOCK, HOLDLOCK` row locks on `Carts`, `CartItems`, and `Products` across `4 * N` sequential per-item SQL round-trips (`SELECT product` loop + `INSERT OrderItems`, `UPDATE Products`, `INSERT InventoryTransactions` loop). `RestoreStockForOrderAsync` (lines `626-634`) and `CancelPendingPaymentsForOrderAsync` (lines `696-709`) also run `N` updates/inserts in loops.
- **Actual Impact:** Lock duration grows linearly (`O(N)`) with cart size, increasing lock contention/blocking timeouts on popular SKUs during flash sales.
- **Recommended Fix:** Batch product snapshot reads (`WHERE ProductId IN @ProductIds`), table-valued/multi-row inserts for `OrderItems` and `InventoryTransactions`, and a single set-based stock update when cart item count `> 1`.

---

#### [REL-01] `OnTokenValidated` Drops Request `CancellationToken` & Missing `/health` / Telemetry Middleware (`Low`)
- **Exact Files & Methods:**
  - `Ecommerce.Api/Program.cs` — `OnTokenValidated` (line `236`): calls `await userRepository.GetByIdAsync(userId)` without forwarding `context.HttpContext.RequestAborted` (so disconnected client connections still await DB auth queries).
  - `Ecommerce.Api/Program.cs` — Health & observability: `builder.Services.AddHealthChecks()` / `MapHealthChecks("/health")` is absent (no SQL connectivity readiness endpoint for load balancers/orchestrators), and there is no structured request-duration/correlation-ID logging middleware outside unhandled exceptions (`GlobalExceptionHandler`).
- **Reliability Verified Clean:**
  - **Connection Management:** `DbConnectionFactory` creates short-lived `SqlConnection` instances disposed via `using`/`await using`, leveraging `Microsoft.Data.SqlClient` connection pooling cleanly.
  - **Transaction Rollback Safety:** `DbTransactionHelper.ExecuteAsync` rolls back safely using `CancellationToken.None` inside `catch` without masking original exceptions.
  - **Background Worker Resilience:** `PaymentExpirationService` processes bounded batches (`BatchSize = 100`), catches transient DB and `InvalidOperationException` concurrency races per payment without terminating the `BackgroundService`, and exits gracefully on host shutdown (`OperationCanceledException`).
