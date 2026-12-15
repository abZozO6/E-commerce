# API Contract, Validation & Swagger Readiness Audit

## 1. Swagger / OpenAPI Improvements
- Enabled XML documentation generation in [`Ecommerce.Api.csproj`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Ecommerce.Api.csproj) and [`Ecommerce.Application(BAL).csproj`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Ecommerce.Application(BAL).csproj).
- Configured Swashbuckle via [`SwaggerServiceCollectionExtensions.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Extensions/SwaggerServiceCollectionExtensions.cs):
  - OpenAPI document metadata (`Ecommerce API`, `v1`).
  - HTTP `Bearer` JWT security scheme (`SecuritySchemeType.Http`, `bearerFormat: "JWT"`).
  - Operation filter (`AuthorizeOperationFilter`) that attaches `Bearer` security requirements and `401`/`403` responses only to endpoints requiring authentication (excluding `[AllowAnonymous]` routes), plus role annotations in operation descriptions.
  - Automatic XML comment inclusion for API controllers and BAL DTOs.
  - Swagger UI remains enabled strictly in Development (`app.Environment.IsDevelopment()`).

## 2. API Response Consistency & UTC DateTime Serialization
- Added [`UtcDateTimeJsonConverter`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Serialization/UtcDateTimeJsonConverter.cs) to `AddControllers().AddJsonOptions(...)` in [`Program.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Program.cs) so `DateTime` values (including SQL Server `DATETIME2` with `DateTimeKind.Unspecified`) serialize as ISO-8601 UTC with trailing `Z`.
- Replaced raw anonymous `{ message = ... }` / `{ error = ... }` 409 and 400 error payloads in [`OrdersController.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/OrdersController.cs) and [`PaymentsController.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Controllers/PaymentsController.cs) with RFC 7807 `Problem(...)` (`ProblemDetails`) responses matching [`GlobalExceptionHandler.cs`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Middleware/GlobalExceptionHandler.cs).
- Centralized authenticated `UserId > 0` extraction via [`ClaimsPrincipalExtensions.TryGetAuthenticatedUserId`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Api/Extensions/ClaimsPrincipalExtensions.cs) across `AddressesController`, `CartsController`, `CartItemsController`, `OrdersController`, `PaymentsController`, `ProductReviewsController`, and `UsersController`.

## 3. DTO Validation Improvements
Added DataAnnotations, `IValidatableObject`, and [`MaxDecimalPlacesAttribute`](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Application(BAL)/Helpers/MaxDecimalPlacesAttribute.cs) validation before BAL execution (returning `400 ValidationProblemDetails`):
- Addresses: `CreateAddressDto`, `UpdateAddressDto` (required fields & DB max lengths).
- Brands & Categories: `CreateBrandDto`, `UpdateBrandDto`, `CreateCategoryDto`, `UpdateCategoryDto` (`Name` lengths, `ParentCategoryId >= 1`).
- Cart Items: `AddCartItemDto`, `UpdateCartItemQuantityDto` (`ProductId >= 1`, `Quantity >= 1`).
- Coupons: `CreateCouponDto`, `UpdateCouponDto`, `CouponsController.ValidateCoupon` (`Code`, `DiscountType` Percentage/Fixed, `DiscountValue > 0` and `<= 100` for Percentage, 2-decimal precision, `ExpiresAt > StartsAt`, `UsageLimit >= 1`, `orderAmount >= 0.01`).
- Products / Images / Reviews / Specs: `CreateProductDto`, `UpdateProductDto`, `AdjustStockDto`, `CreateProductImageDto`, `UpdateProductImageDto`, `CreateProductReviewDto`, `UpdateProductReviewDto`, `UpsertProductSpecificationDto` (`Price` 2-decimal precision, `Rating` 1–5, `DisplayOrder >= 0`, `TransactionType` whitelist, non-zero `QuantityChange`, length limits matching SQL schema).
- Users: `UpdateUserRoleDto` (`Customer|Admin` regex).

---

## 4. Complete API Endpoint Contract Inventory

### Auth (`/api/Auth`)
| Method | Route | Auth | Role | Query Params | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|---|
| POST | `/api/Auth/register` | AllowAnonymous | — | — | `RegisterDto` | `AuthResponseDto` | 201, 400, 409, 429 |
| POST | `/api/Auth/login` | AllowAnonymous | — | — | `LoginDto` | `AuthResponseDto` | 200, 400, 401, 429 |
| GET | `/api/Auth/me` | Authorize | Any | — | — | Claims object (`UserId, FullName, Email, Role`) | 200, 401 |

### Users (`/api/Users`)
| Method | Route | Auth | Role | Query Params | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|---|
| GET | `/api/Users/me` | Authorize | Any | — | — | `UserProfileDto` | 200, 401 |
| PUT | `/api/Users/me` | Authorize | Any | — | `UpdateUserProfileDto` | `UserProfileDto` | 200, 400, 401, 409 |
| PUT | `/api/Users/me/password` | Authorize | Any | — | `ChangePasswordDto` | — | 204, 400, 401 |
| GET | `/api/Users` | Authorize | Admin | `role, isActive, searchTerm, pageNumber, pageSize` | — | `PagedResult<AdminUserDto>` | 200, 400, 401, 403 |
| GET | `/api/Users/{id:long}` | Authorize | Admin | — | — | `AdminUserDto` | 200, 400, 401, 403, 404 |
| PUT / PATCH | `/api/Users/{id:long}/status` | Authorize | Admin | — | `UpdateUserStatusDto` | — | 204, 400, 401, 403, 404, 409 |
| PUT / PATCH | `/api/Users/{id:long}/role` | Authorize | Admin | — | `UpdateUserRoleDto` | — | 204, 400, 401, 403, 404, 409 |

### Products (`/api/Products`)
| Method | Route | Auth | Role | Query Params | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|---|
| GET | `/api/Products` | AllowAnonymous | — | `categoryId, brandId, searchTerm, minPrice, maxPrice, inStock, sortBy, pageNumber, pageSize` | — | `PagedResult<ProductCardDto>` | 200, 400 |
| GET | `/api/Products/{id:long}` | AllowAnonymous | — | — | — | `PublicProductDetailsDto` | 200, 400, 404 |
| GET | `/api/Products/slug/{slug}` | AllowAnonymous | — | — | — | `PublicProductDetailsDto` | 200, 400, 404 |
| GET | `/api/Products/{id:long}/details` | AllowAnonymous | — | — | — | `PublicProductDetailsDto` | 200, 400, 404 |
| GET | `/api/Products/all` | Authorize | Admin | — | — | `IEnumerable<ProductDto>` | 200, 401, 403 |
| GET | `/api/Products/admin/{id:long}` | Authorize | Admin | — | — | `ProductDto` | 200, 400, 401, 403, 404 |
| GET | `/api/Products/admin/{id:long}/details` | Authorize | Admin | — | — | `ProductDetailsDto` | 200, 400, 401, 403, 404 |
| POST | `/api/Products` | Authorize | Admin | — | `CreateProductDto` | `ProductDto` | 201, 400, 401, 403, 404, 409 |
| PUT | `/api/Products/{id:long}` | Authorize | Admin | — | `UpdateProductDto` | — | 204, 400, 401, 403, 404, 409 |
| PATCH / PUT | `/api/Products/{id:long}/stock` | Authorize | Admin | — | `AdjustStockDto` | — | 204, 400, 401, 403, 404, 409 |
| PATCH / PUT | `/api/Products/{id:long}/status` | Authorize | Admin | — | `bool` | — | 204, 400, 401, 403, 404 |

### Product Images (`/api/products/{productId:long}/images`)
| Method | Route | Auth | Role | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|
| GET | `/api/products/{productId:long}/images` | Public | — | — | `IEnumerable<ProductImageDto>` | 200, 400, 404 |
| GET | `/api/products/{productId:long}/images/main` | Public | — | — | `ProductImageDto` | 200, 400, 404 |
| GET | `/api/products/{productId:long}/images/{imageId:long}` | Public | — | — | `ProductImageDto` | 200, 400, 404 |
| POST | `/api/products/{productId:long}/images` | Authorize | Admin | `CreateProductImageDto` | `ProductImageDto` | 201, 400, 401, 403, 404 |
| PUT | `/api/products/{productId:long}/images/{imageId:long}` | Authorize | Admin | `UpdateProductImageDto` | — | 204, 400, 401, 403, 404 |
| PATCH / PUT | `/api/products/{productId:long}/images/{imageId:long}/main` | Authorize | Admin | — | — | 204, 400, 401, 403, 404 |
| DELETE | `/api/products/{productId:long}/images/{imageId:long}` | Authorize | Admin | — | — | 204, 400, 401, 403, 404 |

### Product Reviews (`/api/products/{productId:long}/reviews`, `/api/reviews/my`)
| Method | Route | Auth | Role | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|
| GET | `/api/products/{productId:long}/reviews` | Public | — | — | `IEnumerable<ProductReviewDto>` | 200, 400, 404 |
| GET | `/api/products/{productId:long}/reviews/details` | Public | — | — | `IEnumerable<ProductReviewDetailsDto>` | 200, 400, 404 |
| GET | `/api/products/{productId:long}/reviews/summary` | Public | — | — | `ProductRatingSummaryDto` | 200, 400, 404 |
| GET | `/api/products/{productId:long}/reviews/{reviewId:long}` | Public | — | — | `ProductReviewDto` | 200, 400, 404 |
| POST | `/api/products/{productId:long}/reviews` | Authorize | Any | `CreateProductReviewDto` | `ProductReviewDto` | 201, 400, 401, 404, 409 |
| PUT | `/api/products/{productId:long}/reviews/{reviewId:long}` | Authorize | Owner | `UpdateProductReviewDto` | — | 204, 400, 401, 404 |
| DELETE | `/api/products/{productId:long}/reviews/{reviewId:long}` | Authorize | Owner/Admin | — | — | 204, 400, 401, 404 |
| GET | `/api/reviews/my` | Authorize | Any | — | `IEnumerable<ProductReviewDto>` | 200, 401 |

### Product Specifications (`/api/products/{productId:long}/specifications`)
| Method | Route | Auth | Role | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|
| GET | `/api/products/{productId:long}/specifications` | Public | — | — | `IEnumerable<ProductSpecificationDto>` | 200, 400, 404 |
| GET | `/api/products/{productId:long}/specifications/{specId:long}` | Public | — | — | `ProductSpecificationDto` | 200, 400, 404 |
| POST | `/api/products/{productId:long}/specifications` | Authorize | Admin | `UpsertProductSpecificationDto` | `ProductSpecificationDto` | 201, 400, 401, 403, 404 |
| PUT | `/api/products/{productId:long}/specifications` | Authorize | Admin | `IEnumerable<UpsertProductSpecificationDto>` | — | 204, 400, 401, 403, 404 |
| PUT | `/api/products/{productId:long}/specifications/{specId:long}` | Authorize | Admin | `UpsertProductSpecificationDto` | — | 204, 400, 401, 403, 404, 409 |
| DELETE | `/api/products/{productId:long}/specifications/{specId:long}` | Authorize | Admin | — | — | 204, 400, 401, 403, 404 |

### Categories (`/api/Categories`) & Brands (`/api/Brands`)
| Method | Route | Auth | Role | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|
| GET | `/api/Categories` | Public | — | — | `IEnumerable<CategoryDto>` | 200 |
| GET | `/api/Categories/active` | Public | — | — | `IEnumerable<CategoryDto>` | 200 |
| GET | `/api/Categories/root` | Public | — | — | `IEnumerable<CategoryDto>` | 200 |
| GET | `/api/Categories/{parentCategoryId:long}/subcategories` | Public | — | — | `IEnumerable<CategoryDto>` | 200, 400, 404 |
| GET | `/api/Categories/{id:long}` | Public | — | — | `CategoryDto` | 200, 400, 404 |
| GET | `/api/Categories/slug/{slug}` | Public | — | — | `CategoryDto` | 200, 400, 404 |
| POST | `/api/Categories` | Authorize | Admin | `CreateCategoryDto` | `CategoryDto` | 201, 400, 401, 403, 404, 409 |
| PUT | `/api/Categories/{id:long}` | Authorize | Admin | `UpdateCategoryDto` | — | 204, 400, 401, 403, 404, 409 |
| DELETE | `/api/Categories/{id:long}` | Authorize | Admin | — | — | 204, 400, 401, 403, 404, 409 |
| GET | `/api/Brands` | Public | — | — | `IEnumerable<BrandDto>` | 200 |
| GET | `/api/Brands/active` | Public | — | — | `IEnumerable<BrandDto>` | 200 |
| GET | `/api/Brands/{id:long}` | Public | — | — | `BrandDto` | 200, 400, 404 |
| GET | `/api/Brands/slug/{slug}` | Public | — | — | `BrandDto` | 200, 400, 404 |
| POST | `/api/Brands` | Authorize | Admin | `CreateBrandDto` | `BrandDto` | 201, 400, 401, 403, 409 |
| PUT | `/api/Brands/{id:long}` | Authorize | Admin | `UpdateBrandDto` | — | 204, 400, 401, 403, 404, 409 |
| DELETE | `/api/Brands/{id:long}` | Authorize | Admin | — | — | 204, 400, 401, 403, 404 |

### Addresses (`/api/Addresses`), Cart (`/api/cart`, `/api/Carts`), & Cart Items (`/api/cart/items`, `/api/CartItems`)
| Method | Route | Auth | Role | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|
| GET | `/api/Addresses` | Authorize | Owner | — | `IEnumerable<AddressDto>` | 200, 401 |
| GET | `/api/Addresses/{id:long}` | Authorize | Owner | — | `AddressDto` | 200, 400, 401, 404 |
| POST | `/api/Addresses` | Authorize | Owner | `CreateAddressDto` | `AddressDto` | 201, 400, 401, 404 |
| PUT | `/api/Addresses/{id:long}` | Authorize | Owner | `UpdateAddressDto` | — | 204, 400, 401, 404 |
| DELETE | `/api/Addresses/{id:long}` | Authorize | Owner | — | — | 204, 400, 401, 404 |
| PATCH / PUT | `/api/Addresses/{id:long}/default` | Authorize | Owner | — | — | 204, 400, 401, 404 |
| GET | `/api/cart` (`/api/Carts`) | Authorize | Owner | — | `CartDto` | 200, 401 |
| DELETE | `/api/cart` (`/api/Carts`) | Authorize | Owner | — | — | 204, 401, 404 |
| POST | `/api/cart/touch` (`/api/Carts/touch`) | Authorize | Owner | — | — | 204, 401, 404 |
| GET | `/api/cart/items` (`/api/CartItems`) | Authorize | Owner | — | `IEnumerable<CartItemDto>` | 200, 401 |
| GET | `/api/cart/details` & `/api/cart/items/details` | Authorize | Owner | — | `IEnumerable<CartItemDetailsDto>` | 200, 401 |
| POST | `/api/cart/items` | Authorize | Owner | `AddCartItemDto` | `CartItemDto` | 200, 400, 401, 404, 409 |
| PUT | `/api/cart/items/{cartItemId:long}` | Authorize | Owner | `UpdateCartItemQuantityDto` | — | 204, 400, 401, 404, 409 |
| DELETE | `/api/cart/items/{cartItemId:long}` | Authorize | Owner | — | — | 204, 401, 404 |
| DELETE | `/api/cart/items` | Authorize | Owner | — | — | 204, 401, 404 |

### Coupons (`/api/Coupons`), Orders (`/api/Orders`), Payments (`/api/Payments`), Inventory (`/api/inventory-transactions`)
| Method | Route | Auth | Role | Query Params | Request DTO | Response DTO | Status Codes |
|---|---|---|---|---|---|---|---|
| POST | `/api/Coupons/validate` | Authorize | Any | `code, orderAmount` | — | `CouponValidationDto` | 200, 400, 401, 429 |
| GET | `/api/Coupons` | Authorize | Admin | — | — | `IEnumerable<CouponDto>` | 200, 401, 403 |
| GET | `/api/Coupons/{id:long}` | Authorize | Admin | — | — | `CouponDto` | 200, 400, 401, 403, 404 |
| GET | `/api/Coupons/code/{code}` | Authorize | Admin | — | — | `CouponDto` | 200, 400, 401, 403, 404 |
| POST | `/api/Coupons` | Authorize | Admin | — | `CreateCouponDto` | `CouponDto` | 201, 400, 401, 403, 409 |
| PUT | `/api/Coupons/{id:long}` | Authorize | Admin | — | `UpdateCouponDto` | — | 204, 400, 401, 403, 404, 409 |
| DELETE | `/api/Coupons/{id:long}` | Authorize | Admin | — | — | — | 204, 400, 401, 403, 404, 409 |
| GET | `/api/Orders/my` | Authorize | Owner | — | — | `IEnumerable<OrderDto>` | 200, 401 |
| GET | `/api/Orders/my/{id:long}` | Authorize | Owner | — | — | `OrderDto` | 200, 400, 401, 404 |
| POST | `/api/Orders` | Authorize | Any | — | `CreateOrderDto` | `OrderDto` | 201, 400, 401, 403, 404, 409 |
| POST / PUT | `/api/Orders/my/{id:long}/cancel` | Authorize | Owner | — | — | — | 204, 400, 401, 403, 404, 409 |
| GET | `/api/Orders` | Authorize | Admin | `status` | — | `IEnumerable<OrderDto>` | 200, 401, 403 |
| GET | `/api/Orders/{id:long}` | Authorize | Admin | — | — | `OrderDto` | 200, 400, 401, 403, 404 |
| PUT | `/api/Orders/{id:long}/status` | Authorize | Admin | — | `AdminUpdateOrderStatusDto` | — / status message | 204, 200, 400, 401, 403, 404, 409 |
| POST / PUT | `/api/Orders/{id:long}/cancel` | Authorize | Admin | — | — | — / status message | 204, 200, 401, 403, 404, 409 |
| GET | `/api/Orders/{id:long}/audit-logs` | Authorize | Admin | — | — | `IEnumerable<OrderStatusAuditLogDto>` | 200, 401, 403, 404 |
| POST | `/api/Payments/order/{orderId:long}` | Authorize | Owner | — | `CreatePaymentDto` | `InitiatePaymentResult` | 201, 400, 401, 403, 404, 409 |
| POST | `/api/Payments/order/{orderId:long}/retry` | Authorize | Owner | — | `CreatePaymentDto` | `InitiatePaymentResult` | 201, 400, 401, 403, 404, 409 |
| GET | `/api/Payments/{id:long}` | Authorize | Owner | — | — | `PaymentDto` | 200, 400, 401, 404 |
| GET | `/api/Payments/order/{orderId:long}` | Authorize | Owner | — | — | `IEnumerable<PaymentDto>` | 200, 400, 401, 403, 404 |
| GET | `/api/Payments` | Authorize | Admin | `status` | — | `IEnumerable<PaymentDto>` | 200, 401, 403 |
| PUT | `/api/Payments/{id:long}/status` | Authorize | Admin | — | `AdminUpdatePaymentStatusDto` | — / status message | 204, 200, 400, 401, 403, 404, 409 |
| POST | `/api/Payments/order/{orderId:long}/collect-cod` | Authorize | Admin | — | `CollectCodPaymentDto` | message | 200, 400, 401, 403, 404, 409 |
| POST | `/api/Payments/{id:long}/refund` | Authorize | Admin | — | `RefundPaymentDto` | — / status message | 204, 200, 400, 401, 403, 404, 409, 502 |
| GET | `/api/Payments/{id:long}/audit-logs` | Authorize | Admin | — | — | `IEnumerable<PaymentStatusAuditLogDto>` | 200, 401, 403 |
| POST | `/api/Payments/webhook` | AllowAnonymous | HMAC `X-Signature` | — | Raw JSON body | message + updated flag | 200, 400, 401, 409 |
| GET | `/api/inventory-transactions/{id:long}` | Authorize | Admin | — | — | `InventoryTransactionDto` | 200, 400, 401, 403, 404 |
| GET | `/api/inventory-transactions/product/{productId:long}` | Authorize | Admin | — | — | `IEnumerable<InventoryTransactionDto>` | 200, 400, 401, 403 |
| GET | `/api/inventory-transactions/order/{orderId:long}` | Authorize | Admin | — | — | `IEnumerable<InventoryTransactionDto>` | 200, 400, 401, 403 |

---

## 5. Frontend Integration Readiness & Non-Blocking Findings
- **CORS:** Configured cleanly via `Cors:AllowedOrigins` with `Retry-After` exposed and `AllowCredentials()` disabled. Development profile under `https` requires calling `https://localhost:7272` to avoid `UseHttpsRedirection` preflight redirects.
- **Storefront Categories / Brands Routes:** Storefront should call `GET /api/Categories/active` and `GET /api/Brands/active`; `GET /api/Categories` and `GET /api/Brands` currently return inactive records without `[Authorize(Roles = "Admin")]` (preserved to avoid breaking existing callers).
- **Sub-resources on Inactive Products:** `ProductImagesController`, `ProductReviewsController`, and `ProductSpecificationsController` `GET` routes check `ProductRepository.GetByIdAsync` (`null` check only, not `IsActive = 1`).
- **Missing Endpoints (Future):** Self-service forgot/reset password, token refresh/revocation, account soft-delete endpoint, checkout shipping-cost preview, and pagination on Admin orders/payments/coupons/reviews lists.
