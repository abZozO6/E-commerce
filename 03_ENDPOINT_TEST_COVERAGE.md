# Audit Step 3 — API Runtime & Complete Endpoint Coverage

**Audit Scope:** Real `Ecommerce.Api` Kestrel process (`Ecommerce.Api.dll`) startup behavior, configuration binding, User Secrets / environment overrides, CORS preflight, Swagger/OpenAPI, JWT & `AUTH-01` DB revalidation, rate limiting, UTC/decimal JSON serialization, ProblemDetails error mapping, and live HTTP execution across all **15 controllers**.  
**Mode:** Audit-only (zero repository source edits applied; live `EcommerceDb` never connected or mutated).  
**Test Environment:** Standalone Kestrel instances of `Ecommerce.Api` backed by an ephemeral isolated `(localdb)\MSSQLLocalDB` database migrated chronologically with `Database/Migrations/000`–`009`, dropped immediately after execution (`0` residual databases).

---

## 1. Runtime Configuration & Frontend-Readiness Checklist

| Area | Status | Verified Runtime Evidence & Findings |
| --- | --- | --- |
| **Startup & Fail-Closed Production Guards** | **PASS** | Launching `Ecommerce.Api` in `Production` without `Cors:AllowedOrigins` or without a real `IPaymentProvider` fails fast at startup (non-zero exit `-532462766`). |
| **Local Development Config Onboarding** | **DEFECT (High)** | Local `UserSecrets` (`6d57c7c0-3de8-4d85-a931-77a2c88d4045`) contains `JwtSettings:Key`, and untracked `appsettings.Development.json` contains `Logging` and `Cors`, **but neither contains `PaymentProvider:UseSimulator` / `PaymentProvider:WebhookSecret`**. Launching `Ecommerce.Api` directly in `Development` without overriding `PaymentProvider__*` fails at startup (`Exit=-532462766`, missing `IPaymentProvider`). See [appsettings.Development.example.json](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/appsettings.Development.example.json). |
| **CORS Preflight & Response Headers** | **PASS** | `OPTIONS /api/Products` with `Origin: http://localhost:5173`, `Access-Control-Request-Method: POST`, and `Access-Control-Request-Headers: Authorization, Content-Type, Accept` returns `204 NoContent` with `Access-Control-Allow-Origin: http://localhost:5173` and exposed `Retry-After`. Disallowed origin (`https://evil.example.com`) omits `ACAO`. Single `Vary: Origin` header verified on `404` responses ([CorsServiceCollectionExtensions.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Extensions/CorsServiceCollectionExtensions.cs)). |
| **HTTPS Redirection Under `https` Profile** | **WARN (Informational)** | [launchSettings.json](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Properties/launchSettings.json) `https` profile listens on `https://localhost:7272;http://localhost:5000`, and [Program.cs:357](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L357) places `app.UseHttpsRedirection()` before `UseCors(...)`. React/Vite clients must target `https://localhost:7272` directly under the `https` profile (or `http://localhost:5000` under the `http` profile) so preflight `OPTIONS` does not receive a `307` redirect. |
| **Swagger / OpenAPI Setup** | **PARTIAL (Medium)** | `GET /swagger/v1/swagger.json` (`200 OK`, `80` paths) and `GET /swagger/index.html` (`200 OK`) expose `Bearer` JWT authorization (`SecuritySchemeType.Http`, `bearer`) and `AuthorizeOperationFilter` `401`/`403` annotations ([SwaggerServiceCollectionExtensions.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Extensions/SwaggerServiceCollectionExtensions.cs)). **Gap:** `10 / 15` controllers lack XML `<summary>` docs and `10 / 15` lack `[ProducesResponseType]` attributes (`CS1591` suppressed in [Ecommerce.Api.csproj:9](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Ecommerce.Api.csproj#L9)). |
| **JWT Authentication & `AUTH-01`** | **PASS** | `HmacSha256`, issuer/audience/lifetime validation (`ClockSkew = 30s`), and per-request DB revalidation (`OnTokenValidated`) confirmed over live HTTP: deactivated users fail `401`, and live role promotions/demotions take immediate effect on existing JWTs without re-login ([Program.cs:204-338](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L204-L338)). |
| **ProblemDetails & Exception Mapping** | **PASS (with Low note)** | Model-state `400` validation returns RFC 7807 `ValidationProblemDetails` (`errors` dictionary); thrown exceptions map via [GlobalExceptionHandler.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Middleware/GlobalExceptionHandler.cs) (`400`/`401`/`403`/`404`/`409`/`502`/`500`) without leaking stack traces or DB secrets. **Note:** Rate-limiter `429` responses in [Program.cs:136-142](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L136-L142) emit `{ status, message }` JSON rather than `ProblemDetails`, though they correctly include `Retry-After`. |
| **Rate Limiting (`429` + `Retry-After`)** | **PASS** | Verified live over HTTP: `Register` (`3 / 10 min` per IP, `429` on 4th request), `Login` (`5 / min` per IP, `429` on 6th request), `CouponValidation` (`10 / min` per authenticated user — User 1 throttled at `429` + `Retry-After` on request 11 while User 2 from the same IP continues receiving `200`), and `GlobalLimiter` (`100 / min` per IP, observed tripping at request 101). |
| **JSON Serialization (`Decimal` & UTC `DateTime`)** | **PASS** | [UtcDateTimeJsonConverter.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Serialization/UtcDateTimeJsonConverter.cs) serializes timestamps with trailing `Z` (`expiresAt`, `createdAt`, `updatedAt`, `startsAt`, `expiresAt`); decimals serialize cleanly as JSON numbers (`499.95`, `100.00`) without float rounding drift. |

---

## 2. Complete Endpoint Coverage Matrix (All 15 Controllers)

All controller actions below were exercised against live Kestrel HTTP endpoints backed by the isolated DB (`34 PASSED, 0 FAILED` aggregate runtime checks across split Kestrel hosts so `GlobalLimiter` did not mask later controllers).

### 2.1 AuthController (`/api/Auth`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `POST` | `/api/Auth/register` | `AllowAnonymous` (`Register` RL) | `201` (hashes password in DB, ignores `"Role":"Admin"` mass assignment -> `"Customer"`), `400` (`ValidationProblemDetails`), `409` (duplicate email), `429` (4th request) | **PASS** | `Register` 3/10min IP limiter counts `400`/`409` calls before validation. |
| `POST` | `/api/Auth/login` | `AllowAnonymous` (`Login` RL) | `200` (`token` + UTC `...Z` `expiresAt`), `400` (bad DTO), `401` (wrong password), `429` (6th request) | **PASS** | None. |
| `GET` | `/api/Auth/me` | `Authorize` | `401` (anon), `200` (`userId`, `fullName`, `email`, `role`) | **PASS** | `userId` serialized as JSON string (`"1"`), whereas other DTOs return integer `long`. |

### 2.2 UsersController (`/api/Users`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/Users/me` | `Authorize` | `401` (anon), `200` (`UserProfileDto`, omits `passwordHash`) | **PASS** | None. |
| `PUT` | `/api/Users/me` | `Authorize` | `401` (anon), `400` (bad email), `409` (duplicate email), `200` (DB updated) | **PASS** | None. |
| `PUT` | `/api/Users/me/password` | `Authorize` | `400` (wrong current password via `ValidationException`), `204` (BCrypt hash updated; verified subsequent login with new password) | **PASS** | None. |
| `GET` | `/api/Users` | `Admin` | `401` (anon), `403` (customer), `400` (`pageSize=999`), `200` (`PagedResult<AdminUserDto>`, omits `passwordHash`) | **PASS** | None. |
| `GET` | `/api/Users/{id:long}` | `Admin` | `403` (customer), `404` (missing), `200` (`AdminUserDto`) | **PASS** | None. |
| `PUT` / `PATCH` | `/api/Users/{id:long}/status` | `Admin` | `403` (customer), `404` (missing), `409` (self/last-admin lockout), `204` (`PUT` off -> target token rejected `401`; `PATCH` on -> restored) | **PASS** | None. |
| `PUT` / `PATCH` | `/api/Users/{id:long}/role` | `Admin` | `403` (customer), `400` (unsupported role), `204` (`PATCH` to `Admin` -> immediate `200` on Admin route; `PUT` back to `Customer`) | **PASS** | None. |

### 2.3 CategoriesController (`/api/Categories`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/Categories` | Public | `200` (non-deleted categories) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Categories/active` | Public | `200` (active non-deleted) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Categories/root` | Public | `200` (root categories) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Categories/{parentCategoryId:long}/subcategories` | Public | `200` (child categories) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Categories/{id:long}` | Public | `200` (found), `404` (missing) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Categories/slug/{slug}` | Public | `200` (found) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `POST` | `/api/Categories` | `Admin` | `403` (customer), `400` (empty name), `409` (duplicate slug), `201` (DB created) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PUT` | `/api/Categories/{id:long}` | `Admin` | `409` (self-parent `InvalidOperationException`), `204` (DB updated) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `DELETE` | `/api/Categories/{id:long}` | `Admin` | `404` (missing), `204` (`IsDeleted=1, IsActive=0`) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |

### 2.4 BrandsController (`/api/Brands`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/Brands` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Brands/active` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Brands/{id:long}` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Brands/slug/{slug}` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `POST` | `/api/Brands` | `Admin` | `400` (non-HTTP `LogoUrl`), `409` (duplicate), `201` (DB created) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PUT` | `/api/Brands/{id:long}` | `Admin` | `204` (DB updated) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `DELETE` | `/api/Brands/{id:long}` | `Admin` | `204` (verified `IsDeleted=1` & `IsActive=0` in DB) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |

### 2.5 ProductsController (`/api/Products`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/Products` | `AllowAnonymous` | `400` (`pageNumber=0`), `200` (`PagedResult<ProductCardDto>`, `price_asc`) | **PASS** | None. |
| `GET` | `/api/Products/all` | `Admin` | `200` (`ProductDto` list) | **PASS** | None. |
| `GET` | `/api/Products/admin/{id:long}` | `Admin` | `200` (`ProductDto` with `RowVersion`) | **PASS** | None. |
| `GET` | `/api/Products/{id:long}` | `AllowAnonymous` | `200` (`PublicProductDetailsDto`), `404` (when product deactivated) | **PASS** | None. |
| `GET` | `/api/Products/slug/{slug}` | `AllowAnonymous` | `200` (`PublicProductDetailsDto`) | **PASS** | None. |
| `GET` | `/api/Products/admin/{id:long}/details` | `Admin` | `200` (`ProductDetailsDto`) | **PASS** | None. |
| `GET` | `/api/Products/{id:long}/details` | `AllowAnonymous` | `200` (`PublicProductDetailsDto`) | **PASS** | None. |
| `POST` | `/api/Products` | `Admin` | `201` (`499.95` decimal, `...Z` UTC `createdAt`, opening stock logged) | **PASS** | None. |
| `PUT` | `/api/Products/{id:long}` | `Admin` | `204` (updated), `409` (stale `RowVersion`) | **PASS** | None. |
| `PATCH` / `PUT` | `/api/Products/{id:long}/stock` | `Admin` | `204` (`PATCH` adjusted stock + `InventoryTransactions` row) | **PASS** | Dual `PATCH`/`PUT` verbs share action. |
| `PATCH` / `PUT` | `/api/Products/{id:long}/status` | `Admin` | `204` (`PATCH false` hides public reads `404`; `PUT true` restores) | **PASS** | Dual `PATCH`/`PUT` verbs share action. |

### 2.6 ProductImagesController (`/api/products/{productId:long}/images`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/products/{productId:long}/images` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/products/{productId:long}/images/main` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/products/{productId:long}/images/{imageId:long}` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `POST` | `/api/products/{productId:long}/images` | `Admin` | `201` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PUT` | `/api/products/{productId:long}/images/{imageId:long}` | `Admin` | `204` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PATCH` / `PUT` | `/api/products/{productId:long}/images/{imageId:long}/main` | `Admin` | `204` (`PATCH` promotes primary image) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `DELETE` | `/api/products/{productId:long}/images/{imageId:long}` | `Admin` | `204` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |

### 2.7 ProductReviewsController (`/api/products/{productId:long}/reviews` & `/api/reviews/my`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/products/{productId:long}/reviews` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/products/{productId:long}/reviews/details` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/products/{productId:long}/reviews/summary` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/products/{productId:long}/reviews/{reviewId:long}` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `POST` | `/api/products/{productId:long}/reviews` | `Authorize` | `400` (`Rating=6`), `409` (duplicate review), `201` (created) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PUT` | `/api/products/{productId:long}/reviews/{reviewId:long}` | `Authorize` (Owner) | `404` (cross-user IDOR), `204` (owner updated) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `DELETE` | `/api/products/{productId:long}/reviews/{reviewId:long}` | `Authorize` (Owner/Admin) | `204` (owner deleted) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/reviews/my` | `Authorize` | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |

### 2.8 ProductSpecificationsController (`/api/products/{productId:long}/specifications`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/products/{productId:long}/specifications` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/products/{productId:long}/specifications/{specId:long}` | Public | `200` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `POST` | `/api/products/{productId:long}/specifications` | `Admin` | `201` (`SpecId` returned) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PUT` | `/api/products/{productId:long}/specifications` | `Admin` | `204` (atomic bulk replace) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PUT` | `/api/products/{productId:long}/specifications/{specId:long}` | `Admin` | `204` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `DELETE` | `/api/products/{productId:long}/specifications/{specId:long}` | `Admin` | `204` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |

### 2.9 AddressesController (`/api/Addresses`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/Addresses` | `Authorize` | `200` (user-scoped list) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `GET` | `/api/Addresses/{id:long}` | `Authorize` | `404` (cross-user IDOR), `200` (owner) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `POST` | `/api/Addresses` | `Authorize` | `201` (auto-default handled atomically) | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PUT` | `/api/Addresses/{id:long}` | `Authorize` | `204` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `PATCH` / `PUT` | `/api/Addresses/{id:long}/default` | `Authorize` | `204` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |
| `DELETE` | `/api/Addresses/{id:long}` | `Authorize` | `204` | **PASS** | Lacks XML summary / `[ProducesResponseType]`. |

### 2.10 CartsController (`/api/cart` & `/api/Carts`) & 2.11 CartItemsController (`/api/cart/items`, `/api/CartItems`, `/api/cart/details`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/cart` (`/api/Carts`) | `Authorize` | `200` (`CartDto`) | **PASS** | Dual route exposes duplicate paths in Swagger; no XML docs. |
| `POST` | `/api/cart/touch` (`/api/Carts/touch`) | `Authorize` | `204` | **PASS** | No XML docs / `[ProducesResponseType]`. |
| `DELETE` | `/api/cart` (`/api/Carts`) | `Authorize` | `204` | **PASS** | No XML docs / `[ProducesResponseType]`. |
| `GET` | `/api/cart/items` (`/api/CartItems`) | `Authorize` | `200` | **PASS** | No XML docs / `[ProducesResponseType]`. |
| `GET` | `/api/cart/items/details` & `/api/cart/details` | `Authorize` | `200` (DB price, primary image) | **PASS** | No XML docs / `[ProducesResponseType]`. |
| `POST` | `/api/cart/items` (`/api/CartItems`) | `Authorize` | `200` (`CartItemDto`) | **PASS** | No XML docs / `[ProducesResponseType]`. |
| `PUT` | `/api/cart/items/{cartItemId:long}` | `Authorize` | `409` (over stock), `204` (updated) | **PASS** | No XML docs / `[ProducesResponseType]`. |
| `DELETE` | `/api/cart/items/{cartItemId:long}` | `Authorize` | `204` | **PASS** | No XML docs / `[ProducesResponseType]`. |
| `DELETE` | `/api/cart/items` | `Authorize` | `204` | **PASS** | No XML docs / `[ProducesResponseType]`. |

### 2.12 CouponsController (`/api/Coupons`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `POST` | `/api/Coupons/validate` | `Authorize` (`CouponValidation` RL) | `200` (valid coupon; 10 calls ok for user 1), `429` + `Retry-After` on 11th call for user 1 while user 2 from same IP succeeds (`200`) | **PASS** | None. |
| `GET` | `/api/Coupons` | `Admin` | `200` | **PASS** | Missing `[ProducesResponseType]` on admin endpoints. |
| `GET` | `/api/Coupons/{id:long}` | `Admin` | `200` | **PASS** | Missing `[ProducesResponseType]`. |
| `GET` | `/api/Coupons/code/{code}` | `Admin` | `200` | **PASS** | Missing `[ProducesResponseType]`. |
| `POST` | `/api/Coupons` | `Admin` | `201` (`CreatedAtAction`) | **PASS** | Missing `[ProducesResponseType]`. |
| `PUT` | `/api/Coupons/{id:long}` | `Admin` | `204` | **PASS** | Missing `[ProducesResponseType]`. |
| `DELETE` | `/api/Coupons/{id:long}` | `Admin` | `204` (unused deleted) | **PASS** | Missing `[ProducesResponseType]`. |

### 2.13 OrdersController (`/api/Orders`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/Orders/my` | `Authorize` | `200` | **PASS** | Missing XML `<summary>` & `[ProducesResponseType]`. |
| `GET` | `/api/Orders/my/{id:long}` | `Authorize` | `404` (cross-user IDOR), `200` (owner) | **PASS** | Missing XML `<summary>` & `[ProducesResponseType]`. |
| `POST` | `/api/Orders` | `Authorize` | `201` (Card & COD, deducts stock, clears cart, writes `'Sale'` transaction) | **PASS** | Missing XML `<summary>` & `[ProducesResponseType]`. |
| `POST` / `PUT` | `/api/Orders/my/{id:long}/cancel` | `Authorize` | `204` (cancels unpaid order, restores stock, writes customer audit log) | **PASS** | Missing XML `<summary>` & `[ProducesResponseType]`. |
| `GET` | `/api/Orders` | `Admin` | `200` (`?status=Pending`) | **PASS** | Missing XML `<summary>` & `[ProducesResponseType]`. |
| `GET` | `/api/Orders/{id:long}` | `Admin` | `200` | **PASS** | Missing XML `<summary>` & `[ProducesResponseType]`. |
| `PUT` | `/api/Orders/{id:long}/status` | `Admin` | `409` (payment gate before `Confirmed`), `204` (`Confirmed` after `Paid`) | **PASS** | Has `[ProducesResponseType]` but lacks XML `<summary>`. |
| `POST` / `PUT` | `/api/Orders/{id:long}/cancel` | `Admin` | `204` (admin cancelled) | **PASS** | Has `[ProducesResponseType]` but lacks XML `<summary>`. |
| `GET` | `/api/Orders/{id:long}/audit-logs` | `Admin` | `200` | **PASS** | Missing XML `<summary>` & `[ProducesResponseType]`. |

### 2.14 PaymentsController (`/api/Payments`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `POST` | `/api/Payments/order/{orderId:long}` | `Authorize` | `201` (`InitiatePaymentResult`) | **PASS** | Lacks `[ProducesResponseType]` across all 10 actions; 5 lack XML `<summary>`. |
| `POST` | `/api/Payments/order/{orderId:long}/retry` | `Authorize` | `201` (replaces expired `Pending` payment attempt) | **PASS** | Same Swagger metadata gap. |
| `GET` | `/api/Payments/{id:long}` | `Authorize` | `404` (cross-user IDOR), `200` (owner) | **PASS** | Same Swagger metadata gap. |
| `GET` | `/api/Payments/order/{orderId:long}` | `Authorize` | `200` (owner), `200 []` (cross-user orderId!) | **PASS** | **Cross-user order ID returns `200 []`** instead of `404` (see Low defect). |
| `GET` | `/api/Payments` | `Admin` | `200` | **PASS** | Same Swagger metadata gap. |
| `PUT` | `/api/Payments/{id:long}/status` | `Admin` | `204` (transitioned `Pending` -> `Failed`) | **PASS** | Same Swagger metadata gap. |
| `POST` | `/api/Payments/order/{orderId:long}/collect-cod` | `Admin` | `200` (marks COD payment `Succeeded` + order `Paid`) | **PASS** | Same Swagger metadata gap. |
| `POST` | `/api/Payments/{id:long}/refund` | `Admin` | `204` (`Succeeded` -> `Refunded`) | **PASS** | Same Swagger metadata gap. |
| `GET` | `/api/Payments/{id:long}/audit-logs` | `Admin` | `200` | **PASS** | Same Swagger metadata gap. |
| `POST` | `/api/Payments/webhook` | `AllowAnonymous` | `400` (missing signature), `401` (invalid HMAC), `200` (valid HMAC settles payment + order) | **PASS** | Same Swagger metadata gap. |

### 2.15 InventoryTransactionsController (`/api/inventory-transactions` & `/api/InventoryTransactions`)

| Method | Route | Auth / Role | Verified Status Codes & Behavior | Status | Defect / Observation |
| --- | --- | --- | --- | --- | --- |
| `GET` | `/api/inventory-transactions/{id:long}` | `Admin` | `403` (customer), `200` (admin) | **PASS** | Dual route in Swagger; lacks XML docs & `[ProducesResponseType]`. |
| `GET` | `/api/inventory-transactions/product/{productId:long}` | `Admin` | `200` | **PASS** | Same Swagger metadata gap. |
| `GET` | `/api/inventory-transactions/order/{orderId:long}` | `Admin` | `200` | **PASS** | Same Swagger metadata gap. |

---

## 3. Defects & Readiness Observations by Severity

### Critical
*None observed.*

### High
- **HIGH-01 — Out-of-the-Box Local `Development` Launch Fails Without `PaymentProvider` Configuration:**
  - **Evidence:** Local `Ecommerce.Api/appsettings.Development.json` defines only `Logging` and `Cors`, and `UserSecrets` defines only `JwtSettings:Key`. Running `Ecommerce.Api.dll` directly in `Development` without manually copying `PaymentProvider` settings from [appsettings.Development.example.json](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/appsettings.Development.example.json) fails immediately on startup (`Exit=-532462766`, no `IPaymentProvider` registered).
  - **Recommendation:** Copy `PaymentProvider` dev simulator settings (`UseSimulator: true` + `WebhookSecret` >= 16 chars) into local `appsettings.Development.json` or User Secrets before launching `Ecommerce.Api` locally.

### Medium
- **MED-01 — Incomplete Swagger Documentation Across 10 of 15 Controllers:**
  - **Evidence:** While JWT Bearer security and XML loading are enabled in [SwaggerServiceCollectionExtensions.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Extensions/SwaggerServiceCollectionExtensions.cs), `10 / 15` controllers (`Addresses`, `Brands`, `CartItems`, `Carts`, `Categories`, `InventoryTransactions`, `Orders` (customer & GETs), `ProductImages`, `ProductReviews`, `ProductSpecifications`) have `0` XML `<summary>` comments, and `10 / 15` controllers (plus most of `CouponsController`) lack `[ProducesResponseType]` attributes (`CS1591` is suppressed in [Ecommerce.Api.csproj:9](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Ecommerce.Api.csproj#L9)). Frontend code generators (OpenAPI/TypeScript clients) cannot infer exact error/success schemas for those endpoints.

### Low
- **LOW-01 — Cross-User Order IDOR Inconsistency on `GET /api/Payments/order/{orderId}`:**
  - **Evidence:** Requesting `GET /api/Payments/order/{otherUserOrderId}` returns **`200 OK` with `[]`** ([PaymentService.cs:81-84](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/PaymentService.cs#L81-L84)), whereas `GET /api/Payments/{id}` and `GET /api/Orders/my/{id}` return **`404 NotFound`**.
- **LOW-02 — `AuthController.Me` (`GET /api/Auth/me`) Returns `userId` as String vs. Numeric `long` Elsewhere:**
  - **Evidence:** [AuthController.cs:67](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/AuthController.cs#L67) serializes `UserId = userId.ToString()`, whereas `AuthResponseDto` and `UserProfileDto` serialize `userId` as a JSON number.
- **LOW-03 — `429 TooManyRequests` Response Uses Custom JSON Shape Instead of `ProblemDetails`:**
  - **Evidence:** [Program.cs:136-142](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L136-L142) writes `{ status, message }` rather than RFC 7807 `ProblemDetails` (`type`, `title`, `detail`, `instance`), unlike [GlobalExceptionHandler.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Middleware/GlobalExceptionHandler.cs).

### Informational
- **INFO-01 — Dual Route & Dual Verb Aliases Inflate Swagger Path Surface:**
  - `CartsController` (`/api/cart` + `/api/Carts`), `CartItemsController` (`/api/cart/items` + `/api/CartItems`), `InventoryTransactionsController` (`/api/inventory-transactions` + `/api/InventoryTransactions`), and `PUT`/`PATCH` aliases produce `80` paths in `/swagger/v1/swagger.json`. Keeping them preserves backwards compatibility, though frontend clients should standardize on one canonical path per resource.
- **INFO-02 — `UseHttpsRedirection()` Requires Matching `https://` Origin Under `https` Profile:**
  - Confirmed via `launchSettings.json` and [Program.cs:357](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L357): browser apps must connect to `https://localhost:7272` when the `https` launch profile is active.
