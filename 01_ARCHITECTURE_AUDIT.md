# 01 — Solution, Architecture & Build Verification Audit

**Scope:** Audit-only inspection of `EcommerceSystem.sln` (no source code changes made).  
**Architecture Constraints Verified:** ASP.NET Core 8.0 layered architecture (`Core` / `Application (BAL)` / `Infrastructure (DAL)` / `API`), Dapper `2.1.89`, `Microsoft.Data.SqlClient` `7.1.1`, raw SQL, SQL Server, zero Entity Framework Core references.

---

## 1. Build Verification Results

Both solution configurations were built against `EcommerceSystem.sln` covering all 5 projects (`Ecommerce.Core`, `Ecommerce.Application(BAL)`, `Ecommerce.Infrastructure(DAL)`, `Ecommerce.Api`, `Ecommerce.Tests`):

| Configuration | Command | Result | Warnings | Errors | Elapsed Time |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Debug** | `dotnet build EcommerceSystem.sln` | **Succeeded** | `0 Warning(s)` | `0 Error(s)` | `00:00:20.58` |
| **Release** | `dotnet build EcommerceSystem.sln -c Release` | **Succeeded** | `0 Warning(s)` | `0 Error(s)` | `00:00:21.88` |

> **Note on Suppressed Compiler Warnings:** Both [Ecommerce.Api.csproj](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Ecommerce.Api.csproj) and [Ecommerce.Application(BAL).csproj](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Ecommerce.Application(BAL).csproj) configure `<GenerateDocumentationFile>true</GenerateDocumentationFile>` alongside `<NoWarn>$(NoWarn);CS1591</NoWarn>`, suppressing missing XML comment warnings.

---

## 2. Project Dependency Graph & Layer Boundary Verification

Inspected all `.csproj` files in `EcommerceSystem.sln`:

| Project | Target Framework | Project References | Direct NuGet / Framework Packages | Layer Compliance |
| :--- | :--- | :--- | :--- | :--- |
| [Ecommerce.Core.csproj](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Core/Ecommerce.Core.csproj) | `net8.0` | None | None | Strict domain core (Entities, Enums, Exceptions, Core Interfaces, Options) |
| [Ecommerce.Application(BAL).csproj](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Ecommerce.Application(BAL).csproj) | `net8.0` | `Ecommerce.Core` | `BCrypt.Net-Next`, `System.IdentityModel.Tokens.Jwt`, `Microsoft.Extensions.*` abstractions/DI/Options | Strict BAL boundary; zero references to Infrastructure, Dapper, or SqlClient |
| [Ecommerce.Infrastructure(DAL).csproj](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Ecommerce.Infrastructure(DAL).csproj) | `net8.0` | `Ecommerce.Core` | `Dapper` `2.1.89`, `Microsoft.Data.SqlClient` `7.1.1`, `Microsoft.Extensions.*` | Strict DAL boundary; zero references to Application(BAL) or API |
| [Ecommerce.Api.csproj](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Ecommerce.Api.csproj) | `net8.0` | `Ecommerce.Application(BAL)`, `Ecommerce.Infrastructure(DAL)` | `Microsoft.AspNetCore.Authentication.JwtBearer` `8.0.13`, `Swashbuckle.AspNetCore` `6.6.2` | Composition root + Controllers + Middleware |
| [Ecommerce.Tests.csproj](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/Ecommerce.Tests.csproj) | `net8.0` | `Core`, `Application(BAL)`, `Infrastructure(DAL)`, `Api` | `Dapper`, `Microsoft.Data.SqlClient`, `Microsoft.AspNetCore.App` | Isolated test executable |

- **Circular Dependencies:** Zero (`Core` ← `Application(BAL)` / `Infrastructure(DAL)` ← `Api` ← `Tests` forms a strict DAG).
- **Entity Framework Core:** Zero packages, `DbContext`, `DbSet<>`, or EF namespaces present anywhere in production code.

---

## 3. Complete Inventory of Inspected Components

### 3.1 Controllers (15 / 15 Inspected)
Every controller injects strictly its single BAL service interface (zero `IDbConnectionFactory`, `SqlConnection`, `I*Repository`, or `Ecommerce.Infrastructure` references):

1. [AddressesController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/AddressesController.cs) (`IAddressService`)
2. [AuthController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/AuthController.cs) (`IAuthService`)
3. [BrandsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/BrandsController.cs) (`IBrandService`)
4. [CartItemsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/CartItemsController.cs) (`ICartItemService`)
5. [CartsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/CartsController.cs) (`ICartService`)
6. [CategoriesController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/CategoriesController.cs) (`ICategoryService`)
7. [CouponsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/CouponsController.cs) (`ICouponService`)
8. [InventoryTransactionsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/InventoryTransactionsController.cs) (`IInventoryTransactionService`)
9. [OrdersController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/OrdersController.cs) (`IOrderService`)
10. [PaymentsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/PaymentsController.cs) (`IPaymentService`)
11. [ProductImagesController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/ProductImagesController.cs) (`IProductImageService`)
12. [ProductReviewsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/ProductReviewsController.cs) (`IProductReviewService`)
13. [ProductsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/ProductsController.cs) (`IProductService`)
14. [ProductSpecificationsController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/ProductSpecificationsController.cs) (`IProductSpecificationService`)
15. [UsersController.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/UsersController.cs) (`IUserService`)

### 3.2 Application BAL Services & Helpers (16 / 16 Inspected via [DI.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/DI.cs))
All `16 / 16` interfaces in `Ecommerce.Application(BAL)/Interfaces/` are registered as `Scoped`:
1. `AddressService` (`IAddressService`)
2. `AuthService` (`IAuthService`)
3. `BrandService` (`IBrandService`)
4. `CartItemService` (`ICartItemService`)
5. `CartService` (`ICartService`)
6. `CategoryService` (`ICategoryService`)
7. `CouponService` (`ICouponService`)
8. `InventoryTransactionService` (`IInventoryTransactionService`)
9. `OrderService` (`IOrderService`)
10. `PaymentService` (`IPaymentService`)
11. `ProductImageService` (`IProductImageService`)
12. `ProductReviewService` (`IProductReviewService`)
13. `ProductService` (`IProductService`)
14. `ProductSpecificationService` (`IProductSpecificationService`)
15. `UserService` (`IUserService`)
16. `JwtTokenGenerator` (`IJwtTokenGenerator`)

### 3.3 Infrastructure DAL Repositories, Providers & Background Workers (20 / 20 Inspected via [DependencyInjection.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/DependencyInjection.cs) & [Program.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs))
All `18 / 18` interfaces in `Ecommerce.Core/Interfaces/` plus `IDbConnectionFactory` (`Scoped`) and `PaymentExpirationService` (`HostedService`) are registered cleanly:
- **Repositories (17):** `AddressRepository`, `BrandRepository`, `CartItemRepository`, `CartRepository`, `CategoryRepository`, `CouponRepository`, `InventoryTransactionRepository`, `OrderItemRepository`, `OrderRepository`, `OrderStatusAuditRepository`, `PaymentRepository`, `PaymentStatusAuditRepository`, `ProductImageRepository`, `ProductRepository`, `ProductReviewRepository`, `ProductSpecificationRepository`, `UserRepository`.
- **Provider (1):** [SimulatedPaymentProvider.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Providers/SimulatedPaymentProvider.cs) (`IPaymentProvider`).
- **Infrastructure Utilities / Workers:** [DbConnectionFactory.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Data/DbConnectionFactory.cs), [DbTransactionHelper.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Data/DbTransactionHelper.cs), [PaymentExpirationService.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/BackgroundServices/PaymentExpirationService.cs).

### 3.4 Cross-Cutting Checks Summary
- **DI Completeness:** Zero missing interface implementations (`18 / 18` Core interfaces, `16 / 16` BAL interfaces registered).
- **Placeholders / `TODO` / `NotImplementedException`:** Zero matches across all 4 production projects (`Core`, `BAL`, `DAL`, `API`).
- **Dapper Parameterization:** All queries use `@Parameter` bindings (`CommandDefinition` or anonymous parameter objects). SQL `$"""` interpolation in [ProductRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs) (`lines 81, 98, 143, 200, 631, 646`) and [UserRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/UserRepository.cs) (`line 120`) interpolates only compile-time `const string` SQL fragments and the strict enum switch `GetOrderByClause(ProductSortOption)` ([ProductRepository.cs:685-693](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs#L685-L693)). Dynamic `LIKE` searches escape `\`, `%`, `_`, `[` with `ESCAPE '\'`.

---

## 4. Architecture & Code Findings by Severity

### Critical Findings
None observed for solution compilation, DI wiring, or SQL injection safety.

---

### High Findings

#### HIGH-01: Simulation Payment Provider Registered Unconditionally in Infrastructure DI with Hardcoded Dev Secret
- **Files:**
  - [DependencyInjection.cs:19-21](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/DependencyInjection.cs#L19-L21)
  - [SimulatedPaymentProvider.cs:20-26](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Providers/SimulatedPaymentProvider.cs#L20-L26)
- **Evidence:** `AddInfrastructure` unconditionally binds `IPaymentProvider` to `SimulatedPaymentProvider`, which uses a hardcoded constant `SimulatorWebhookSecret = "simulator-webhook-secret-dev-only"` and synthetic session creation without environment gating.
- **Architectural Impact:** Deploying `Ecommerce.Api` in Staging/Production without swapping this registration uses deterministic mock payments and a publicly visible static HMAC secret.

#### HIGH-02: Core Business Rules & Domain State Machines Located Inside DAL Repositories with Duplicated/Divergent Coupon Logic
- **Files:**
  - [OrderRepository.cs:279-368](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L279-L368) (`CreateOrderWithTransactionAsync`)
  - [OrderRepository.cs:780-952](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L780-L952) (`AdminUpdateStatusAsync` / `AllowedTransitions`)
  - [PaymentRepository.cs:621-724](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs#L621-L724) (payment transition rules, COD expiration guard, order status checks)
  - [CouponService.cs:165-235](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/CouponService.cs#L165-L235) (`ValidateCouponAsync` / `CalculateDiscount`)
- **Evidence:**
  1. `OrderRepository` and `PaymentRepository` own domain transition graphs (`AllowedTransitions`, `PaymentRequiredTargets`), coupon eligibility/usage rules, discount calculations, and COD collection invariants directly inside DAL SQL methods (throwing `InvalidOperationException` on domain rule failures). While co-located in the repository for single-transaction `UPDLOCK, HOLDLOCK` atomicity because there is no BAL-controlled Unit of Work, it violates strict separation of DAL (data access only) vs BAL (business rules).
  2. **Duplicated & subtly divergent coupon discount logic** between [CouponService.cs:205-235](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/CouponService.cs#L205-L235) and [OrderRepository.cs:327-359](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L327-L359):
     - `CouponService.CalculateDiscount` checks `if (coupon.DiscountType == "Percentage")` (case-sensitive) and falls through `else` as a fixed amount, whereas `OrderRepository` uses `StringComparison.OrdinalIgnoreCase` and throws on unsupported types.
     - `OrderRepository.cs:348-349` throws if `MaxDiscountAmount <= 0`, whereas `CouponService.CalculateDiscount` (`lines 221-226`) clamps directly without checking `<= 0` (and DB constraint `CK_Coupons_MaxDiscount` permits `0`).
     - `OrderRepository.cs:293-299` normalizes `StartsAt`/`ExpiresAt` with `DateTime.SpecifyKind(..., DateTimeKind.Utc)`, whereas `CouponService.cs:175-179` compares `DateTime.UtcNow` against unnormalized `Kind = Unspecified` values.
  3. Similarly, [CategoryRepository.cs:159-164, 185-189](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/CategoryRepository.cs#L159-L189) repeats the self-parent business validation already enforced in [CategoryService.cs:191-195](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/CategoryService.cs#L191-L195).

---

### Medium Findings

#### MED-01: Synchronous Database Connection Opens and Synchronous Transactions Inside `async` Repository Methods
- **Evidence:**
  - **Synchronous `connection.Open()` inside `async Task` methods** (blocks thread-pool threads during TCP/login/connection-pool waits):
    - [ProductSpecificationRepository.cs:72](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductSpecificationRepository.cs#L72) (`UpsertAsync`)
    - [ProductSpecificationRepository.cs:187](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductSpecificationRepository.cs#L187) (`ReplaceProductSpecificationsAsync`)
    - [UserRepository.cs:419](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/UserRepository.cs#L419) (`SoftDeleteAsync`)
  - **Synchronous `BeginTransaction()` / `Commit()` / `Rollback()` inside `async Task` methods** across 6 repositories, bypassing the async [DbTransactionHelper.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Data/DbTransactionHelper.cs) already used by `AddressRepository`, `CartRepository`, and `CartItemRepository`:
    - [OrderRepository.cs:152, 538, 829](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L152) (15 sync transaction method calls)
    - [PaymentRepository.cs:159, 365, 569](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs#L159) (17 sync transaction method calls)
    - [ProductImageRepository.cs:101, 139, 250](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductImageRepository.cs#L101) (+ delete method; 16 sync transaction calls total)
    - [ProductSpecificationRepository.cs:75, 190](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductSpecificationRepository.cs#L75) (8 sync transaction calls)
    - [UserRepository.cs:421](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/UserRepository.cs#L421) (5 sync transaction calls in `SoftDeleteAsync`, whereas `ExecuteGuardedAdminUpdateAsync` in the same file uses `BeginTransactionAsync`).

#### MED-02: `CancellationToken` Not Propagated Through API, BAL, or Core Repository Contracts
- **Evidence:**
  - **Controllers:** `0 / 15` controllers accept `CancellationToken` on any action method.
  - **BAL Services & Interfaces:** `0 / 16` interfaces in `Ecommerce.Application(BAL)/Interfaces/` accept `CancellationToken`.
  - **Core Repository Interfaces:** Only `2 / 18` Core interfaces (`IPaymentProvider` lines 25, 36, 44; `IPaymentRepository.ExpireOverduePaymentsAsync` line 57) accept `CancellationToken`.
  - **DAL Repositories:** `14 / 18` repositories have zero `CancellationToken` usage. Even `AddressRepository`, `CartRepository`, and `CartItemRepository` rely on internal `CancellationToken cancellationToken = default` parameters on `DbTransactionHelper.ExecuteAsync` that always receive `default` (`CancellationToken.None`) because their Core interfaces do not accept a token.
- **Architectural Impact:** Aborted HTTP requests or host shutdown signals cannot cancel in-flight Dapper queries or non-payment background operations.

#### MED-03: Inconsistent Guard Rules Across Peer BAL Services
- **Evidence:**
  - `EnsureProductExistsAsync` in [ProductImageService.cs:131-141](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/ProductImageService.cs#L131-L141), `ProductReviewService.cs:194`, and [ProductSpecificationService.cs:137-149](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/ProductSpecificationService.cs#L137-L149) checks `_productRepository.GetByIdAsync(productId)` (so inactive products or products in inactive/deleted categories still allow review submission), whereas `CartItemService` checks `GetPublicByIdAsync`.
  - `BrandService.ValidateAndNormalizeLogoUrl` ([BrandService.cs:147-158](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/BrandService.cs#L147-L158)) only checks `Length <= 1000`, whereas [ProductImageService.cs:154](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Services/ProductImageService.cs#L154) validates URL format with `Uri.TryCreate(..., UriKind.Absolute)`.
  - `EnsureUserExistsAsync` throws `InvalidOperationException` (`409 Conflict`) in `OrderService.cs:255-262`, `CartService.cs:58`, and `CartItemService.cs:223`, whereas `AddressService` throws `KeyNotFoundException` (`404`) when deleted/missing and `InvalidOperationException` (`409`) when inactive.

---

### Low Findings

#### LOW-01: Duplicate Private `TryGetUserId` Wrappers in 6 Controllers Despite Existing Extension Method
- **Files:** [ClaimsPrincipalExtensions.cs:7-12](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Extensions/ClaimsPrincipalExtensions.cs#L7-L12) vs [AddressesController.cs:108](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/AddressesController.cs#L108), [CartItemsController.cs:102](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/CartItemsController.cs#L102), [CartsController.cs:63](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/CartsController.cs#L63), [OrdersController.cs:188](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/OrdersController.cs#L188), [PaymentsController.cs:233](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/PaymentsController.cs#L233), [ProductReviewsController.cs:117](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/ProductReviewsController.cs#L117).
- **Evidence:** Those 6 controllers define a one-line private helper `TryGetUserId` delegating to `User.TryGetAuthenticatedUserId(out userId)`, whereas `UsersController` calls `User.TryGetAuthenticatedUserId` directly and [AuthController.cs:65-68](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/AuthController.cs#L65-L68) reads `User.FindFirstValue(...)` directly.

#### LOW-02: Duplicate `PaymentExpirationOptions` Registration & Pre-DI Manual Validation
- **Files:** [DI.cs:46](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/DI.cs#L46) and [Program.cs:60-66](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L60-L66).
- **Evidence:** `PaymentExpirationOptions` is bound via `services.Configure<PaymentExpirationOptions>(...)` inside `DI.AddApplication` and registered a second time in `Program.cs`. Validation (`expirationOptions.Validate()`) runs only inline inside `Program.cs:63` rather than via `OptionsBuilder.Validate(...)` / `ValidateOnStart()`.

#### LOW-03: Unused / Obsolete DTO Left in BAL
- **File:** [UpdateOrderStatusDto.cs:6-12](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/DTOs/Orders/UpdateOrderStatusDto.cs#L6-L12).
- **Evidence:** Marked `[Obsolete("Use AdminUpdateOrderStatusDto instead...")]` with zero references anywhere in `Core`, `Application(BAL)`, `Infrastructure(DAL)`, or `Api`.

#### LOW-04: `CouponValidation` Rate Limiter Partitioned by IP on an Authenticated Endpoint
- **File:** [Program.cs:153-163](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L153-L163).
- **Evidence:** `POST /api/Coupons/validate` is `[Authorize]`, yet its `"CouponValidation"` rate-limiter policy partitions strictly by `httpContext.Connection.RemoteIpAddress` (`10/min`) instead of authenticated user ID, causing distinct users behind shared NAT to share one 10-request bucket.

---

### Informational Findings

#### INFO-01: Thin Controller Discipline & Direct BAL-Only Injection Are Clean Across All 15 Controllers
- All 15 API controllers delegate routing, model binding, claim extraction, and HTTP response mapping cleanly without database access or domain business calculations. The only inline check is signature header presence in [PaymentsController.cs:213](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/PaymentsController.cs#L213) (`400 Bad Request` when neither `X-Signature` nor `X-Webhook-Signature` is supplied).

#### INFO-02: Middleware Order & `AUTH-01` DB Token Revalidation Are Architecturally Sound
- [Program.cs:354-378](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs#L354-L378) registers middleware in the proper sequence: `UseExceptionHandler()` → dev-only `UseSwagger()` → `UseHttpsRedirection()` → `UseRouting()` → `UseCors(...)` → `UseRateLimiter()` → `UseAuthentication()` (with `OnTokenValidated` live DB `IsActive`/`IsDeleted`/role canonicalization) → `UseAuthorization()` → `MapControllers()`.

#### INFO-03: `CS1591` Compiler Warning Suppression
- Documented in Section 1 (`Ecommerce.Api.csproj` and `Ecommerce.Application(BAL).csproj`).
