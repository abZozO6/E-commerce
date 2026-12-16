# Audit Step 4 — End-to-End Business Workflows & Concurrency Verification

**Date:** 2026-12-16  
**Scope:** End-to-end verification of Workflows **A–H** across `Ecommerce.Core`, `Ecommerce.Application(BAL)`, `Ecommerce.Infrastructure(DAL)`, and `Ecommerce.Api`  
**Audit Type:** **Audit-Only** (no application source edits made; all checks executed against disposable isolated `(localdb)\MSSQLLocalDB` databases; live `EcommerceDb` was **never** touched)

---

## 1. Verification Evidence & Execution Summary

| Verification Run | Database | Result | Coverage |
|---|---|---|---|
| `dotnet run --project Ecommerce.Tests --no-build -- --all-isolated` | Ephemeral LocalDB (dropped after each suite) | **8/8 Suites Passed (113 Passed, 0 Failed)** | `--cors-only` (29), `--jwt-only` (14), `--lockout-only` (14), `--products-only` (14), `--users-only` (9), `--contract-only` (6), `--catalog-only` (16), `--orders-payments-only` (11) |
| Live Isolated Workflow & Concurrency Probes (`AuditStep4Db_*`) | Ephemeral LocalDB (dropped in `finally`) | **14/14 Live Probes Executed** | Expired/malformed JWT, concurrent mutual admin deactivation, empty search, inactive `/reviews/details` leak, soft-deleted user review consistency, deactivated-in-cart item behavior, coupon UTC offset & hold/release across expiration vs cancellation, checkout DB price snapshot, full lifecycle + `Returned` stock/payment behavior, double cancel, webhook replay after expiration, unpurchased review creation, concurrent stock `RowVersion` race |

Post-execution check on `(localdb)\MSSQLLocalDB` confirmed **0** leftover temporary audit databases (`AuditStep4*` / `Ecommerce*`).

---

## 2. Workflows A–H Pass / Fail Matrix

> **Legend:**  
> - **PASS** = Verified enforced both in code and via isolated execution.  
> - **PARTIAL** = Core invariant holds, but edge-case error handling, status code, or consistency gap exists.  
> - **FAIL / MISSING** = Expected rule/behavior is missing or fails under verification (reproduction steps & severity in Section 3).

### Workflow A: Authentication

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Register (`POST /api/Auth/register`), default `Customer` role | **PASS** | `AuthService.RegisterAsync` | `CAT-AUTH-01` (mass-assignment of role/isActive/userId ignored) |
| Duplicate email (sequential & concurrent race) | **PASS** | `AuthService.RegisterAsync`, `UserRepository.CreateAsync`, `UQ_Users_Email` | `CAT-AUTH-03` (4 concurrent -> 1x `201`, 3x `409`, 0x `500`) |
| Invalid input (bad email, short/>72-byte password, empty name) | **PASS** | `RegisterDto`, `UserInputValidator` | `CAT-AUTH-02` (>72 UTF-8 bytes -> `400`), Probe `A` (`400`) |
| Login (`POST /api/Auth/login`) | **PASS** | `AuthService.LoginAsync` | `SQL-LOCK-05/06/07`, `JWT-AUTH-01` |
| Wrong password (`401` generic message) | **PASS** | `AuthService.LoginAsync` | `SQL-LOCK-01`, `SEC-RL-01` |
| Account lockout trigger (5 failed attempts -> 15 min UTC) & expiration reset | **PASS** | `UserRepository.RecordFailedLoginAttemptAsync` | `SQL-LOCK-01/02/05/07`, `SQL-LOCK-10` (10 concurrent -> 5 locked) |
| Correct password blocked during active lockout | **PASS** | `AuthService.LoginAsync`, `ResetLoginAttemptsAsync` | `SQL-LOCK-03/11`, `UNIT-01/02` |
| Inactive / soft-deleted user blocked from login & token reset | **PASS** | `AuthService.LoginAsync`, `UserRepository.GetByEmailAsync` | `SQL-LOCK-09` (`IsActive=0` and `IsDeleted=1` blocked) |
| JWT signing (HS256), wrong key/issuer/audience/alg (`401`), expiration (`401`), malformed (`401`) | **PASS** | `Program.cs` (`AddJwtBearer`) | `JWT-AUTH-03/04`, Probe `A` (`exp=-2m` -> `401`, `not.a.valid.jwt` -> `401`) |
| Role change takes effect immediately on existing JWTs | **PASS** | `Program.cs` (`JwtBearerEvents.OnTokenValidated`) | `JWT-AUTH-02` |
| Deactivation invalidates next request immediately | **PASS** | `Program.cs` (`OnTokenValidated`) | `JWT-AUTH-02` |

### Workflow B: User Management

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Own profile read/update (`GET/PUT /api/Users/me`) | **PASS** | `UsersController`, `UserService` | `USR-PROF-01/02` |
| Cross-user profile update blocked (no `{id}` self-service route; uses JWT `NameIdentifier`) | **PASS** | `UsersController.UpdateMe`, `TryGetAuthenticatedUserId` | `USR-PROF-01` (body extra fields cannot target another user) |
| Password change (valid/invalid current, different new password) | **PASS** | `UserService.ChangeMyPasswordAsync` | `USR-PWD-01` (`204` valid, `400` invalid current) |
| No password hash leakage in profile, admin, or response DTOs | **PASS** | `UserProfileDto`, `AdminUserDto`, `UserRepository.GetPagedAsync` | `USR-DTO-01`, `USR-ADM-02`, `USR-PWD-01` |
| Duplicate email conflict (`409`) | **PASS** | `UserService.UpdateMyProfileAsync`, `UserRepository.UpdateProfileAsync` | `USR-PROF-01` |
| Admin list, role/isActive/search filters, activate/deactivate, role change | **PASS** | `UsersController`, `UserService.GetUsersAsync` | `USR-ADM-01/02/03` |
| Last active admin protection | **PARTIAL** | `UserRepository.ExecuteGuardedAdminUpdateAsync` | `USR-ADM-03` passes sequentially; **Finding B-01 (`Medium`)**: concurrent mutual deactivation/demotion prevents last-admin loss (`activeAdminsAfter=1`), but losing request hits SQL deadlock -> `500` instead of `409` |
| Prevent self-deactivation & self-demotion | **PASS** | `UserService.SetUserActiveStatusAsync`, `UpdateUserRoleAsync` | `USR-ADM-03` (`409 Conflict`) |

### Workflow C: Product Catalog

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Pagination (`pageNumber`, `pageSize`, `totalCount`, `totalPages`, `HasPrevious/Next`) | **PASS** | `ProductService.GetCatalogAsync`, `ProductRepository.GetCatalogAsync` | `PRD-PAG-01` |
| All 5 sorting modes (`newest`, `price_asc`, `price_desc`, `name_asc`, `name_desc`) + SQLi rejection | **PASS** | `ProductService.ParseSortOption`, `ProductRepository.GetOrderByClause` | `PRD-SRT-01` |
| Category, brand (incl. nullable), price range, search, `inStock` filters | **PASS** | `ProductRepository.CatalogFilterWhere` | `PRD-FLT-01` |
| Empty / whitespace search (`searchTerm=""` / `"  "`) | **PASS** | `ProductService.ValidateAndNormalizeCatalogFilters`, `NormalizeSearchTerm` | Probe `C` (`GET /api/Products?searchTerm=%20%20` -> `200`) |
| Invalid pagination (`pageNumber<1`, `pageSize<1` or `>100`) | **PASS** | `ProductService.GetCatalogAsync` | `PRD-VAL-01`, `PRD-PAG-02` (`400 BadRequest`) |
| Inactive product/category/brand visibility exclusion on public endpoints | **PARTIAL** | `ProductRepository.PublicVisibilityCondition`, `ProductReviewService` | `PRD-VIS-01` passes for `ProductsController`, **but Finding C-01 (`Medium`)**: `GET /api/products/{id}/reviews/details` & `GET /api/products/{id}/reviews/{reviewId}` omit public product visibility check (Probe `C`: returns `200` on inactive product) |
| Slug lookup (`GET /api/Products/slug/{slug}`) | **PASS** | `ProductService.GetBySlugAsync`, `GetPublicDetailsBySlugAsync` | `PRD-VIS-01`, `PRD-DTO-03` |
| Admin access to inactive products (`/all`, `/admin/{id}`, `/admin/{id}/details`) | **PASS** | `ProductsController` | `PRD-VIS-02` (`401`/`403` for anon/customer; `200` for Admin) |
| Image (`IsPrimary`) & review aggregation (`AverageRating`, `TotalReviews`) | **PASS** | `ProductRepository.GetCatalogAsync`, `ProductDetailsSelectFrom` | `PRD-DTO-02`, `PRD-DTO-03`, `CAT-IMG-01`, `CAT-REV-01` |
| `LIKE` wildcard escaping (`%`, `_`, `[`, `\`) | **PASS** | `ProductRepository.EscapeLikePattern` | `PRD-FLT-02` |
| Internal/Admin field exclusion from public DTOs (`RowVersion`, `IsActive`, `StockQuantity`) | **PASS** | `ProductCardDto`, `PublicProductDetailsDto` | `PRD-DTO-01/02/03` |

### Workflow D: Cart & Addresses

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Address CRUD (`GET/POST/PUT/DELETE`, `set-default`), ownership isolation | **PASS** | `AddressesController`, `AddressService`, `AddressRepository` | `CAT-ADR-01` (auto-default, atomic switch, IDOR `404`) |
| Cart item add/update/remove & clear cart | **PASS** | `CartItemsController`, `CartsController`, `CartItemService` | `CAT-CRT-01` |
| Invalid quantities (`<= 0`) rejected | **PASS** | `AddCartItemDto`, `UpdateCartItemQuantityDto`, `CartItemService` | `CTR-VAL-01`, `CartItemService` lines `70, 127` |
| Inactive / unavailable product, category, or brand rejected on add/update/checkout | **PASS** | `CartItemService.AddItemAsync`/`UpdateQuantityAsync`, `OrderRepository` | `CAT-CRT-01`, `ORD-CHK-01`, Probe `D` |
| Stock validation on add & update | **PASS** | `CartItemService.AddItemAsync`/`UpdateQuantityAsync` | `CAT-CRT-01` (`409` on exceeding `StockQuantity`) |
| Cross-user cart isolation | **PASS** | `CartItemService`, `CartsController`, JWT `UserId` partition | `CAT-CRT-01` (cross-user `cartItemId` update/delete -> `404`) |
| Product becoming inactive after being added to cart | **PARTIAL** | `CartItemService.GetMyCartDetailsAsync`, `UpdateQuantityAsync`, `OrderRepository` | Probe `D`: `PUT /api/cart/items/{id}` (`409`) and `POST /api/Orders` (`409`) reject it cleanly; **Finding D-01 (`Low`)**: `GET /api/cart/items/details` still returns `200` containing the inactive item with no `isAvailable`/`isActive` indicator |

### Workflow E: Coupons

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Valid/invalid coupon check | **PASS** | `CouponService.ValidateCouponAsync` | `ORD-CPN-01` |
| Start/expiry window & explicit UTC offset (`DateTimeOffset`) | **PASS** | `CouponService.CreateAsync` (`.UtcDateTime`), `CouponDiscountCalculator.IsWithinValidityWindow` | Probe `E` (`+03:00` / `-05:00` offsets stored as UTC, window bounds enforced) |
| Min order amount enforcement | **PASS** | `CouponService.ValidateCouponAsync`, `OrderRepository.CreateOrderWithTransactionAsync` | `ORD-CPN-01` |
| Max discount cap (including `0m` cap guard) | **PASS** | `CouponDiscountCalculator.CalculateDiscount` | `ORD-CPN-01` |
| Percentage & Fixed discount types | **PASS** | `CouponService.NormalizeDiscountType`, `CouponDiscountCalculator` | `ORD-CPN-01` |
| Usage limit enforcement | **PASS** | `CouponRepository.GetUsageCountAsync`, `OrderRepository` | `ORD-CON-02` |
| Concurrent coupon usage under `UsageLimit=1` | **PASS** | `OrderRepository` (`WITH (UPDLOCK, HOLDLOCK)` on `dbo.Coupons`) | `ORD-CON-02` (concurrent checkout -> 1x `201`, 1x `409`) |
| Cancelled order releases coupon usage | **PASS** | `CouponRepository.GetUsageCountAsync` & `OrderRepository` (`Status <> 'Cancelled'`) | Probe `E` (Order 1 blocked Order 2 `409` -> Cancel 1 `204` -> Order 2 `201`) |
| Payment expiration preserves coupon usage (Order stays `Pending`) | **PASS** | `PaymentExpirationService`, `PaymentRepository.ExpirePaymentAsync` | Probe `E` (expired payment on Order 1 still blocked Order 2 with `409`) |
| Decimal rounding (`MidpointRounding.AwayFromZero` to 2 decimals) | **PASS** | `CouponDiscountCalculator.CalculateDiscount` | `ORD-CPN-01` (`33.35 * 15% = 5.0025 -> 5.00`; `100.05 * 10% = 10.005 -> 10.01`) |
| Coupon enumeration protection | **PARTIAL** | `CouponsController.ValidateCoupon`, `OrderService.CreateAsync`, `OrderRepository` | `POST /api/Coupons/validate` returns uniform generic message & has `10/min` user limiter (`ORD-CPN-01`); **Finding E-01 (`Low`)**: `POST /api/Orders` returns 5 distinct failure messages revealing existence/active-state/window/minimum/limit, without `CouponValidation` rate limiter |

### Workflow F: Orders & Inventory

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Full lifecycle (`Pending -> Confirmed -> Processing -> Shipped -> Delivered`) | **PASS** | `OrderRepository.AdminUpdateStatusAsync` | Probe `F` (all transitions returned `204`, final `Delivered`) |
| Cancellation & return transitions (`-> Cancelled`, `Shipped/Delivered -> Returned`) | **FAIL** | `OrderRepository.AdminUpdateStatusAsync` | **Finding F-01 (`High`)**: `Shipped/Delivered -> Returned` leaves `StockQuantity` unchanged (`8 -> 8`), logs `0` `InventoryTransactions` `'Return'` rows, and does not trigger or require refund (`PaymentStatus=Paid`) |
| Invalid state transitions rejected (`409 Conflict`) | **PASS** | `OrderRepository.AllowedTransitions`, `OrdersController.UpdateOrderStatus` | Probe `F` (`Pending -> Shipped` -> `409`), `ORD-COD-01` |
| Customer ownership vs Admin permissions | **PARTIAL** | `OrdersController`, `OrderService.GetMyOrderByIdAsync`, `CancelMyOrderAsync` | Ownership enforced (`401`/`403`/`404`); **Finding F-02 (`Medium`)**: Customer cancelling their own `Confirmed` or `Pending`+`Paid` order returns `404 NotFound` instead of `409 Conflict` (Probe `F`: `custCancelPaid=404`) |
| DB-sourced prices (never trusts client price input) | **PASS** | `CreateOrderDto`, `OrderRepository.CreateOrderWithTransactionAsync` | Probe `F` (price updated `100 -> 150` between cart-add & checkout -> `UnitPrice=150.00`, `Subtotal=300.00`) |
| Atomic stock decrement & `InventoryTransactions` `'Sale'` log | **PASS** | `OrderRepository.CreateOrderWithTransactionAsync` (`UPDATE ... WHERE StockQuantity >= @Quantity AND RowVersion = @RowVersion`) | `ORD-PAY-01`, `ORD-CON-01` |
| Cancellation restores stock & `'Return'` log **exactly once** | **PASS** | `OrderRepository.CancelOrderWithTransactionAsync`, `AdminUpdateStatusAsync` | Probe `F` (`c1=204`, `c2=404`, `stockBefore=7 -> stockAfter=8`, `returnRows=1`) |
| Concurrent checkout overselling prevention | **PASS** | `OrderRepository.CreateOrderWithTransactionAsync` (ascending `ProductId` locking + `UPDLOCK, HOLDLOCK` + `RowVersion`) | `ORD-CON-01` (2 simultaneous buyers for final 1 unit -> 1x `201`, 1x `409`, stock `= 0`, no orphans) |
| Online payment requirement (`Confirmed..Delivered` require `Paid`) | **PASS** | `OrderRepository.AdminUpdateStatusAsync` (`PaymentRequiredTargets`) | `ORD-COD-01`, `ORD-PAY-01` |
| `OrderStatusAuditLogs` actor/old/new/reason accuracy | **PASS** | `OrderRepository` + `CK_OrderStatusAuditLogs_Actor` | `ORD-PAY-01`, Probe `F` |

### Workflow G: Payments & COD

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Online payment initiation (`POST /api/Payments/order/{orderId}`) | **PASS** | `PaymentService.InitiatePaymentAsync`, `PaymentRepository.CreateAsync` | `ORD-PAY-01` (`201 Created`) |
| Duplicate active pending payment rejected (`409` + unique filtered index) | **PASS** | `PaymentRepository.CreateInternalAsync`, `UX_Payments_OneActivePaymentPerOrder` | `ORD-PAY-01` (`409 Conflict`) |
| External provider failure returns sanitized `502 Bad Gateway` | **PASS** | `PaymentService.CreateOnlinePaymentAttemptAsync`/`RefundAsync`, `GlobalExceptionHandler` | `SEC-EX-01` (`PaymentProviderException` -> `502`, provider diagnostics masked) |
| Valid HMAC webhook settles payment & syncs `Orders.PaymentStatus = 'Paid'` | **PASS** | `SimulatedPaymentProvider.VerifyNotificationAsync`, `PaymentRepository.ApplyStatusUpdateAsync` | `ORD-PAY-01` (`200 OK`); Note (`F-03`, Informational): `Orders.Status` remains `'Pending'` until Admin confirms |
| Invalid HMAC & tampered payload rejected (`401 Unauthorized`) | **PASS** | `SimulatedPaymentProvider.VerifyHmac`, `PaymentService.ProcessWebhookAsync` | `ORD-PAY-01` (`401`) |
| Malformed hex signature rejected cleanly (`401`, never `500`) | **PASS** | `SimulatedPaymentProvider.VerifyHmac` (`catch (FormatException)`) | `ORD-PAY-01` (`DEF-01` regression -> `401`) |
| Webhook replay attack prevention | **PARTIAL / MISSING** | `SimulatedPaymentProvider`, `PaymentRepository.ApplyStatusUpdateAsync` | Probe `G`: Replay after `Cancelled`/terminal state is blocked (`409`), duplicate `Succeeded` is idempotent (`200 NoChange`); **Finding G-01 (`Medium`)**: no timestamp tolerance window or delivery/event-ID deduplication store exists |
| Duplicate webhook delivery idempotency | **PASS** | `PaymentRepository.ApplyStatusUpdateAsync` | `ORD-PAY-01` (`200 OK`, no duplicate state change) |
| Payment expiration (`PaymentExpirationService`) & retry flow | **PASS** | `PaymentExpirationService`, `PaymentService.RetryPaymentAsync`, `CreateRetryAsync` | `ORD-EXP-01` (expired online payment -> `Cancelled`; retry creates new `Pending` attempt) |
| Full refund (`204`) & double-refund prevention (`409`) | **PASS** | `PaymentService.RefundAsync`, `PaymentRepository.AdminUpdateStatusAsync` | `ORD-PAY-01` (`204`, duplicate `409`); **Finding G-02 (`Low`)**: Partial refunds unimplemented |
| COD checkout (`Pending` COD payment, `ExpiresAt = NULL`), online pay blocked (`409`) | **PASS** | `OrderRepository`, `PaymentService`, `PaymentRepository` | `ORD-COD-01` (`409` on online pay/webhook/expiration) |
| COD collection auth (`Admin` only), idempotency (`AlreadyPaid` -> `409`), delivery gate (`Delivered` requires `Paid`) | **PASS** | `PaymentsController.CollectCodPayment`, `PaymentRepository.CollectCodPaymentAsync`, `OrderRepository` | `ORD-COD-01` (`Delivered` blocked `409` before collection, allowed after; double collect `409`) |
| Payment audit logs (`GET /api/Payments/{id}/audit-logs`) | **PARTIAL** | `PaymentsController.GetAuditLogs`, `PaymentService.GetAuditLogsAsync` | Populated on state changes (`ORD-PAY-01`); **Finding G-03 (`Low`)**: returns `200 []` instead of `404` for non-existent payment ID (Probe `G`) |

### Workflow H: Reviews & Inventory

| Rule / Scenario | Status | Verified Code Path | Execution Evidence |
|---|---|---|---|
| Review create/update/delete | **PASS** | `ProductReviewsController`, `ProductReviewService` | `CAT-REV-01` |
| Review ownership enforcement (edit owner-only; delete owner or Admin) | **PASS** | `ProductReviewService.UpdateAsync`/`DeleteAsync` | `CAT-REV-01` (IDOR -> `404`; Admin delete -> `204`) |
| Verified purchase check on review creation | **MISSING** | `ProductReviewService.CreateAsync` | **Finding H-01 (`Medium`)**: No order/purchase check exists; Probe `H` confirmed customer with `0` orders received `201 Created` |
| Duplicate review prevention (1 review per product per user) | **PASS** | `ProductReviewService.CreateAsync`, `UQ_ProductReviews_Product_User` | `CAT-REV-01` (concurrent duplicate -> `409 Conflict`) |
| Rating validation (`1..5`) & comment max length (`1000`) | **PASS** | `CreateProductReviewDto`, `ProductReviewService.ValidateRating` | `CAT-REV-01` (`0` and `6` -> `400 BadRequest`) |
| Inventory adjustment auth (`Admin` only) | **PASS** | `ProductsController.AdjustStock`, `InventoryTransactionsController` | Probe `H` (`401` anon, `403` customer), `ORD-PAY-01` |
| Negative stock prevention & `Restock` >= 0 guard | **PASS** | `AdjustStockDto`, `ProductService.AdjustStockAsync`, `ProductRepository.AdjustStockWithTransactionAsync`, `CK_Products_Stock` | `CAT-PRD-03`, Probe `H` |
| Inventory movement audit trail (`Restock`, `Sale`, `Return`, `Adjustment`) | **PASS** | `InventoryTransactions`, `InventoryTransactionsController` | `CAT-PRD-01`, `ORD-PAY-01`, Probe `F` (except missing `'Return'` on Order `Returned` status — see `F-01`) |
| Concurrent inventory updates (`RowVersion` optimistic concurrency) | **PASS** | `ProductRepository.AdjustStockWithTransactionAsync` (`WHERE ProductId = @ProductId AND RowVersion = @RowVersion`) | Probe `H` (2 concurrent Admin adjustments with same `RowVersion` -> 1x `204`, 1x `409`) |

---

## 3. Detailed Findings Register (Failed, Partial, or Missing Rules)

### `HIGH` Findings

#### [F-01] Order `Returned` Transition Does Not Restore Stock, Write Inventory Return Log, or Check/Process Refund
- **Severity:** `High`
- **Workflow:** F (Orders & Inventory)
- **Location:** `Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs` — `AdminUpdateStatusAsync` (lines `735-872`, specifically lines `818-834`)
- **Code Behavior:** `AllowedTransitions` permits `Shipped -> Returned` and `Delivered -> Returned`. However, lines `823-833` only invoke `RestoreStockForCancelledOrderAsync(...)` when `normalizedNew == "Cancelled"`. No inventory restoration (`StockQuantity + qty`), no `InventoryTransactions` `'Return'` record, and no payment/refund check or update execute when an order transitions to `Returned`.
- **Reproduction:**
  1. Create a Card order for 2 units (stock drops `10 -> 8`), settle payment via webhook (`Paid`), and advance status `Pending -> Confirmed -> Processing -> Shipped -> Delivered`.
  2. Call `PUT /api/Orders/{orderId}/status` as Admin with `{ "newStatus": "Returned", "reason": "Customer return" }`.
  3. Inspect `Products.StockQuantity`, `InventoryTransactions`, and `Orders.PaymentStatus`.
- **Observed Result:** HTTP `204 NoContent`; `StockQuantity` stayed `8` (not restored to `10`), `InventoryTransactions` had `0` `'Return'` rows, and `Orders.PaymentStatus` remained `'Paid'`.

---

### `MEDIUM` Findings

#### [H-01] No Verified Purchase Check Before Posting Product Reviews
- **Severity:** `Medium`
- **Workflow:** H (Reviews & Inventory)
- **Location:** `Ecommerce.Application(BAL)/Services/ProductReviewService.cs` — `CreateAsync` (lines `80-121`)
- **Code Behavior:** `ProductReviewService` injects only `IProductReviewRepository` and `IProductRepository`. `CreateAsync` verifies only that the product is publicly visible (`EnsurePublicProductExistsAsync`) and that the user has not already reviewed it (`GetByProductAndUserAsync`). It never queries `dbo.Orders` / `dbo.OrderItems` for a delivered/paid purchase by `userId`.
- **Reproduction:**
  1. Register a brand-new Customer (`cust3@audit.local`) with zero carts and zero orders.
  2. Call `POST /api/products/{productId}/reviews` with `{ "rating": 5, "comment": "I never bought this!" }`.
- **Observed Result:** HTTP `201 Created` (`unpurchasedReviewStatus=201`), inflating `AverageRating` and `TotalReviews`.

#### [C-01] Inactive Product / Category / Brand Review Details Leak via `/reviews/details` & Single-Review Lookup
- **Severity:** `Medium`
- **Workflow:** C (Product Catalog) & H (Reviews)
- **Location:** `Ecommerce.Application(BAL)/Services/ProductReviewService.cs` — `GetDetailsByProductIdAsync` (lines `183-202`) and `GetByIdAsync` (lines `29-39`)
- **Code Behavior:** `GetByProductIdAsync` and `GetRatingSummaryAsync` call `EnsurePublicProductExistsAsync(productId)` (returning `404` when product, category, or brand is inactive/deleted). `GetDetailsByProductIdAsync` and `GetByIdAsync` omit `EnsurePublicProductExistsAsync`.
- **Reproduction:**
  1. Add a review to an active product, then deactivate the product via `PATCH /api/Products/{id}/status` (`false`).
  2. Call `GET /api/products/{id}/reviews` and `GET /api/products/{id}/reviews/details` anonymously.
- **Observed Result:** `/reviews` returned `404 NotFound`, while `/reviews/details` returned `200 OK` with full review array (`[{"reviewId":1,"productId":3,...}]`).

#### [F-02] Customer Cancelling a Paid or Non-Pending Order Returns `404 NotFound` Instead of `409 Conflict`
- **Severity:** `Medium`
- **Workflow:** F (Orders & Inventory)
- **Location:** `Ecommerce.Api/Controllers/OrdersController.cs` — `CancelMyOrder` (lines `71-82`); `Ecommerce.Application(BAL)/Services/OrderService.cs` — `CancelMyOrderAsync` (lines `232-250`); `Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs` — `CancelOrderWithTransactionAsync` (lines `486-503`)
- **Code Behavior:** `CancelMyOrderAsync` returns `false` both when the order does not exist / belongs to another user AND when the order is owned by the user but is `Confirmed`..`Delivered` or has `PaymentStatus = 'Paid'`. `CancelMyOrder` maps all `false` returns to `NotFound()` (`404`).
- **Reproduction:**
  1. Create a Card order, complete webhook payment (`Orders.PaymentStatus = 'Paid'`), and while `Order.Status` is still `'Pending'` (or after moving to `'Confirmed'`), call `POST /api/Orders/my/{orderId}/cancel` as the owning customer.
- **Observed Result:** HTTP `404 NotFound` (`custCancelPaid=404`), misleading clients into thinking the order does not exist instead of `409 Conflict`.

#### [B-01] Concurrent Mutual Admin Deactivation / Demotion Triggers SQL Deadlock `500` Under `Serializable` Isolation
- **Severity:** `Medium`
- **Workflow:** B (User Management)
- **Location:** `Ecommerce.Infrastructure(DAL)/Repositories/UserRepository.cs` — `ExecuteGuardedAdminUpdateAsync` (lines `567-620`)
- **Code Behavior:** Running `IsolationLevel.Serializable` with two separate queries (`SELECT Role, IsActive FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @UserId`, then `SELECT COUNT(*) FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Role='Admin'...`, followed by `UPDATE dbo.Users`) allows two concurrent admins deactivating each other to hold incompatible lock modes/ranges across `Users` and collide in a SQL Server deadlock victim error (`SqlException` 1205 -> caught by `GlobalExceptionHandler.IsInfrastructureFailure` -> HTTP `500`).
- **Reproduction:**
  1. With exactly 2 active Admins (`admin1`, `admin2`), dispatch `PUT /api/Users/{admin2Id}/status` (`IsActive=false`) as `admin1` and `PUT /api/Users/{admin1Id}/status` (`IsActive=false`) as `admin2` concurrently via `Task.WhenAll`.
- **Observed Result:** HTTP statuses `204, 500`; DB invariant **held** (`activeAdminsAfter=1`), but the losing call failed with unhandled `500 Internal Server Error` instead of serializing cleanly or returning `409 Conflict`.

#### [G-01] Payment Provider Simulator Only (No Production Gateway Adapter, No Webhook Timestamp / Nonce Replay Protection)
- **Severity:** `Medium`
- **Workflow:** G (Payments & COD)
- **Location:** `Ecommerce.Infrastructure(DAL)/Providers/SimulatedPaymentProvider.cs` — `VerifyNotificationAsync` (lines `63-99`) & `DependencyInjection.cs`
- **Code Behavior:** `VerifyNotificationAsync` validates `HMAC-SHA256(payload)` with `CryptographicOperations.FixedTimeEquals`, but does not require a signed timestamp (`t=`) tolerance window or maintain an inbound webhook event/delivery ID deduplication table. Protection against replay currently relies strictly on the `Payments` state machine rejecting transitions out of terminal states (`Cancelled -> Succeeded` = `409`) and returning `200 NoChange` on duplicate `Succeeded`.
- **Reproduction / Gap:**
  1. Capture a valid webhook request `{ payload, X-Signature }`.
  2. Resending it after expiration (`Cancelled`) yields `409` (`replayExpired=409`); resending it after `Succeeded` yields `200` (`NoChange`); no timestamp expiration rejection exists for an indefinitely delayed in-flight/Pending callback or `Failed` vs `Succeeded` ordering in real gateways.

---

### `LOW` / `INFORMATIONAL` Findings

#### [E-01] Checkout Reveals Distinct Coupon Failure Reasons (`POST /api/Orders` vs Generic `/api/Coupons/validate`)
- **Severity:** `Low`
- **Workflow:** E (Coupons)
- **Location:** `Ecommerce.Application(BAL)/Services/OrderService.cs` (lines `185-194`) and `Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs` (lines `286-313`)
- **Code Behavior:** While `POST /api/Coupons/validate` enforces per-user `10/min` rate limiting and returns a single generic string (`"This coupon is invalid or cannot be applied."`), `POST /api/Orders` throws distinct messages mapped to `409 Conflict`: `"Coupon code is invalid."`, `"Coupon is inactive."`, `"Coupon is outside its validity period."`, `"Order amount does not meet the coupon minimum."`, and `"Coupon usage limit has been reached."`.
- **Reproduction:** Submit `POST /api/Orders` with `CouponCode: "OFFSETC1"` after `UsageLimit=1` is reached -> returns HTTP `409` with `"detail": "Coupon usage limit has been reached."`.

#### [C-02] Soft-Deleted User Reviews Remain Visible on `GET /api/products/{id}/reviews` While Excluded from `/summary` & `/details`
- **Severity:** `Low`
- **Workflow:** C (Product Catalog) & H (Reviews)
- **Location:** `Ecommerce.Infrastructure(DAL)/Repositories/ProductReviewRepository.cs` — `GetByProductIdAsync` (lines `41-57`) vs `GetRatingSummaryAsync` (`99-123`) and `GetDetailsByProductIdAsync` (`207-233`)
- **Observed Result:** When the sole reviewer on `ProductId=1` is soft-deleted (`IsDeleted=1`), `GET /api/products/1/reviews/summary` returns `{"totalReviews":0,"averageRating":0}`, while `GET /api/products/1/reviews` still returns the review array (`1` item).

#### [D-01] Cart Details (`GET /api/cart/items/details`) Do Not Indicate Inactive/Unavailable Cart Items
- **Severity:** `Low`
- **Workflow:** D (Cart & Addresses)
- **Location:** `Ecommerce.Infrastructure(DAL)/Repositories/CartItemRepository.cs` — `GetDetailsByCartIdAsync` (lines `239-268`)
- **Observed Result:** If an item is added to cart and later deactivated (`IsActive = 0`), `PUT /api/cart/items/{id}` (`409`) and checkout `POST /api/Orders` (`409`) block it properly, whereas `GET /api/cart/items/details` returns `200 OK` including the unavailable product without an `isAvailable` field so the UI cannot warn before checkout.

#### [G-02] Partial Refunds Not Implemented Despite Schema / Enum Support
- **Severity:** `Low`
- **Workflow:** G (Payments & COD)
- **Location:** `Ecommerce.Application(BAL)/Services/PaymentService.cs` — `RefundAsync` (lines `412-469`) and `Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs` (`AllowedTransitions`, lines `29-35`)
- **Code Behavior:** `Orders.PaymentStatus` schema and `OrderRepository` reference `'PartiallyRefunded'`, but `PaymentService.RefundAsync` always passes `payment.Amount` (full amount) to `_paymentProvider.RefundAsync` and `PaymentRepository` only allows `Succeeded -> Refunded`.

#### [G-03] Non-Existent Payment Audit Log Lookup Returns `200 []` Instead of `404 NotFound`
- **Severity:** `Low`
- **Workflow:** G (Payments & COD)
- **Location:** `Ecommerce.Api/Controllers/PaymentsController.cs` — `GetAuditLogs` (lines `205-217`)
- **Observed Result:** `GET /api/Payments/999999/audit-logs` returns HTTP `200 OK` with `[]`, whereas `GET /api/Orders/999999/audit-logs` checks existence first and returns `404 NotFound`.

#### [F-03] Online Webhook `Succeeded` Sets `Orders.PaymentStatus = 'Paid'` Without Advancing `Orders.Status` to `'Confirmed'` (Design Separation) & COD Refund Uses `PUT /status`
- **Severity:** `Informational`
- **Workflow:** F (Orders) & G (Payments & COD)
- **Locations:** `PaymentRepository.ApplyStatusUpdateAsync` (`727-752`), `PaymentService.RefundAsync` (`437-439`)
- **Observed Behavior:**
  - Webhook `Succeeded` sets `Orders.PaymentStatus = 'Paid'` while `Orders.Status` stays `'Pending'` until an Admin advances `Pending -> Confirmed`.
  - Calling `POST /api/Payments/{id}/refund` on a collected COD payment (`ProviderReference = NULL`) returns `409 Conflict` (`"Payment has no provider reference"`), whereas an offline COD refund can be recorded by Admin via `PUT /api/Payments/{id}/status` (`NewStatus = "Refunded"`).

---

## 4. Workflow G Separation: Implemented Protections vs. Missing Production Gateway Features

| Category | Status | Details |
|---|---|---|
| **Implemented Protections** | Active | 1. Fail-closed DI startup gating (`UseSimulator` disallowed outside `Development`/`Testing`, `WebhookSecret` min-length validation).<br>2. Constant-time HMAC-SHA256 signature verification (`CryptographicOperations.FixedTimeEquals`) & malformed hex catching (`401`, zero `500` crashes).<br>3. Atomic `UPDLOCK, HOLDLOCK` + SQL unique filtered indexes (`UX_Payments_OneActivePaymentPerOrder`, `UX_Payments_Provider_ProviderReference`).<br>4. Background `PaymentExpirationService` expiring stale online attempts while preserving orders & coupon reservations.<br>5. Strict COD vs. online method separation, Admin COD collection idempotency, and `Delivered` payment enforcement. |
| **Missing Production Features** | Not Implemented | 1. Real external PSP integration (`Stripe`, `PayPal`, etc.) replacing `SimulatedPaymentProvider`.<br>2. Webhook timestamp tolerance header (`t=` replay window) & persisted provider event-ID deduplication store.<br>3. Partial refund endpoint/ledger tracking (`PartiallyRefunded` workflow).<br>4. Automated/gateway-initiated refund flow on `Delivered/Shipped -> Returned` orders. |
