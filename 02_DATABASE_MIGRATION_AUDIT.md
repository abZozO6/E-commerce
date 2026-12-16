# Audit Step 2 — Database, Migrations & Schema Alignment

**Audit Scope:** SQL Server schema, migrations `001`–`008` in [Database/Migrations](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations), all 17 Dapper repositories in [Ecommerce.Infrastructure(DAL)/Repositories](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories), and read-only schema drift inspection of live `EcommerceDb`.  
**Mode:** Audit-only (no application or database schema changes applied).  
**Safety Compliance:** Live `EcommerceDb` (`Server=.`) was queried read-only against `sys.*` catalog views and `DATABASEPROPERTYEX`. All migration execution tests ran against ephemeral isolated `(localdb)\MSSQLLocalDB` databases that were immediately dropped (`DROP DATABASE`) after verification.

---

## 1. Executive Summary

| Check | Outcome | Evidence |
| --- | --- | --- |
| Fresh empty DB bootstrap (`001`–`008`) | **FAIL (8 / 8 fail)** | Repository contains no initial `000` baseline DDL script (`dbo.Users`, `dbo.Categories`, `dbo.Orders`, `dbo.Payments`, `dbo.Products`, `dbo.ProductSkuSequence`, etc. are absent from `Database/Migrations/`). |
| Baseline + chronological `001`–`008` (isolated LocalDB) | **PASS (8 / 8 exit code 0)** | Ran sequentially against a pre-`001` baseline DB with `QUOTED_IDENTIFIER ON` and `ANSI_NULLS ON`. |
| Re-run idempotency Pass 2 (`001`–`008`) | **PASS (8 / 8 exit code 0)** | All 8 scripts re-ran cleanly without error (`003` emits upgrade `PRINT` unconditionally; see details below). |
| Live `EcommerceDb` drift vs. `001`–`008` | **DRIFT DETECTED** | Live DB is **missing migrations `007` and `008`**, carries **4 duplicate unique indexes**, has an **XOR vs. OR** difference on `CK_OrderStatusAuditLogs_Actor`, contains **SSMS `sysdiagrams` artifacts**, and uses **`Arabic_CI_AI`** collation. |
| Repository SQL vs. schema alignment | **ALIGNED ON COLUMNS/TYPES; GAPS IN INDEXING & CATCHES** | Column names, nullability, decimals, UTC conventions, and CHECK constraint values match `sys.columns` / `sys.check_constraints`; **5 high/medium query/index & concurrency/exception gaps** identified. |

---

## 2. Chronological Verification Table (`001`–`008`)

> Verified empirically on ephemeral `(localdb)\MSSQLLocalDB` databases:
> 1. **Blank DB test (`TempMigBlank_*`):** Executing `001`–`008` with `sqlcmd -b`.
> 2. **Baseline + Pass 1 + Pass 2 (`TempMigBase_*`):** Pre-`001` baseline DDL seeded with `SET QUOTED_IDENTIFIER ON; SET ANSI_NULLS ON;`, followed by `001`–`008` twice in order.

| # | Migration File | Depends On | Empty DB Run | Baseline Pass 1 | Idempotency Pass 2 | Verification Notes |
| --- | --- | --- | --- | --- | --- | --- |
| 001 | [001_FixSoftDeleteUniqueIndexes.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/001_FixSoftDeleteUniqueIndexes.sql) | Pre-existing `dbo.Categories`, `dbo.Brands` | FAIL (`Msg 208`: invalid `dbo.Categories`) | PASS (`0`) | PASS (`0`) | Drops `UQ_Categories_Slug`, `UQ_Brands_Name`, `UQ_Brands_Slug` (note: only drops `sys.key_constraints`, not prior unique indexes); creates `UX_*_Active` filtered (`WHERE IsDeleted = 0`). Uses `QUOTED_IDENTIFIER ON`, `ANSI_NULLS ON`, `XACT_ABORT ON`. |
| 002 | [002_CreatePaymentStatusAuditLogs.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/002_CreatePaymentStatusAuditLogs.sql) | Pre-existing `dbo.Payments`, `dbo.Users` | FAIL (`Msg 1767`: FK `dbo.Payments` missing) | PASS (`0`) | PASS (`0`) | Creates `dbo.PaymentStatusAuditLogs` with `PK_PaymentStatusAuditLogs`, FKs to `Payments` & `Users` (`NO_ACTION`), covering indexes `IX_PaymentStatusAuditLogs_PaymentId` & `_AdminUserId`. Uses unnamed `DEFAULT SYSUTCDATETIME()` (generates `DF__PaymentSt__Chang__*`). No status `CHECK` constraint. |
| 003 | [003_CreateOrderStatusAuditLogs.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/003_CreateOrderStatusAuditLogs.sql) | Pre-existing `dbo.Orders`, `dbo.Users` | FAIL (`Msg 1767`: FK `dbo.Orders` missing) | PASS (`0`) | PASS (`0`)* | **Missing `SET ANSI_NULLS ON;`** at header (required by SQL Server for filtered indexes if session runs with `ANSI_NULLS OFF`). Creates `CK_OrderStatusAuditLogs_Actor` as `AdminUserId IS NOT NULL OR CustomerUserId IS NOT NULL` (inclusive `OR`, whereas live DB & isolated test schema enforce exclusive `XOR`). Re-run `ELSE` block unconditionally prints `'upgraded successfully'` and does not validate/tighten an existing `CK_OrderStatusAuditLogs_Actor`. |
| 004 | [004_HardenPaymentsSchema.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/004_HardenPaymentsSchema.sql) | Pre-existing `dbo.Payments` + migration `002` | FAIL (`Msg 4902`: `dbo.Payments` missing) | PASS (`0`) | PASS (`0`) | Adds `CK_Payments_Amount` (`Amount > 0`), `CK_Payments_Status` (`Pending/Succeeded/Failed/Cancelled/Refunded`), `UX_Payments_OneActivePaymentPerOrder`, `UX_Payments_Provider_ProviderReference`, and alters `PaymentStatusAuditLogs.AdminUserId` to `NULL` with filtered `IX_PaymentStatusAuditLogs_AdminUserId`. Uses `INFORMATION_SCHEMA.COLUMNS` without `TABLE_SCHEMA = 'dbo'` filter (`line 78`). |
| 005 | [005_AddCodAndPaymentExpiration.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs) ([005 script](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/005_AddCodAndPaymentExpiration.sql)) | Pre-existing `dbo.Orders`, `dbo.Payments` | FAIL (`Msg 4902`: `dbo.Orders` missing) | PASS (`0`) | PASS (`0`) | Adds `Orders.PaymentMethod` (`DEFAULT 'Card'` + `CK_Orders_PaymentMethod`), `Payments.ExpiresAt` (`DATETIME2(7) NULL`), and `IX_Payments_Pending_ExpiresAt` (`(ExpiresAt, PaymentId) WHERE Status = 'Pending' AND ExpiresAt IS NOT NULL`). Properly filters `TABLE_SCHEMA = 'dbo'`. |
| 006 | [006_AddUserAccountLockout.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/006_AddUserAccountLockout.sql) | Pre-existing `dbo.Users` | FAIL (`Msg 50001`: `dbo.Users` missing) | PASS (`0`) | PASS (`0`) | Explicitly checks `OBJECT_ID(N'dbo.Users', N'U')`, adds `FailedLoginAttempts` (`INT NOT NULL DF_Users_FailedLoginAttempts DEFAULT (0)`) and `LockoutEnd` (`DATETIME2(7) NULL`) wrapped in `BEGIN TRY ... CATCH` rollback. |
| 007 | [007_AddProductsCatalogIndexes.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/007_AddProductsCatalogIndexes.sql) | Pre-existing `dbo.Products` | FAIL (`Msg 50001`: `dbo.Products` missing) | PASS (`0`) | PASS (`0`) | Adds `IX_Products_Active_CreatedAt`, `IX_Products_Active_Category_CreatedAt`, and `IX_Products_Active_Price` (`WHERE IsActive = 1`). See index/query gap in Section 4 (`SKU` & `Name` omitted). |
| 008 | [008_AddUsersDirectoryIndex.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/008_AddUsersDirectoryIndex.sql) | Pre-existing `dbo.Users` | FAIL (`Msg 50001`: `dbo.Users` missing) | PASS (`0`) | PASS (`0`) | Adds `IX_Users_NotDeleted_CreatedAt ON dbo.Users (CreatedAt DESC, UserId DESC) INCLUDE (FullName, Email, Role, IsActive, LockoutEnd) WHERE IsDeleted = 0`. See Key Lookup gap in Section 4 (`DeletedAt`). |

> Note: There is no `__MigrationHistory` / `SchemaVersions` tracking table; ordering relies strictly on manual filename execution (`001`–`008`), and no `000_CreateBaseSchema.sql` exists in source control (base schema currently only lives live in `EcommerceDb` and duplicated inside [IsolatedAuditInfrastructure.cs:99-328](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/IsolatedAuditInfrastructure.cs#L99-L328)).

---

## 3. Live `EcommerceDb` vs. Migrations Drift Report (Read-Only Inspection)

Inspected on `Server=.`, `Database=EcommerceDb` (`Microsoft SQL Server 2022 Developer Edition 16.0.1230.4`, database collation `Arabic_CI_AI`).

1. **Pending / Unapplied Migrations (`007` and `008` missing on live `EcommerceDb`):**
   - `dbo.Products` in live `EcommerceDb` has only `PK__Products__...`, `UQ_Products_SKU`, `UQ_Products_Slug`, `IX_Products_BrandId`, and `IX_Products_CategoryId`. **`IX_Products_Active_CreatedAt`, `IX_Products_Active_Category_CreatedAt`, and `IX_Products_Active_Price` from [007_AddProductsCatalogIndexes.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/007_AddProductsCatalogIndexes.sql) are NOT present.**
   - `dbo.Users` in live `EcommerceDb` has only `PK__Users__...` and `UX_Users_Email_NotDeleted`. **`IX_Users_NotDeleted_CreatedAt` from [008_AddUsersDirectoryIndex.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/008_AddUsersDirectoryIndex.sql) is NOT present.**

2. **Duplicate Unique Indexes in Live `EcommerceDb` (4 redundant index pairs):**
   - `dbo.Payments`: Both `UX_Payments_Provider_ProviderReference` (`Provider, ProviderReference WHERE ProviderReference IS NOT NULL`) AND `UX_Payments_ProviderReference` (exact same key columns & filter predicate).
   - `dbo.ProductImages`: Both `UX_ProductImages_OnePrimaryPerProduct` (`ProductId WHERE IsPrimary = 1`) AND `UX_ProductImages_Primary` (exact same key & filter).
   - `dbo.ProductReviews`: Both `UQ_ProductReviews_User_Product` (`UNIQUE (UserId, ProductId)`) AND `UX_ProductReviews_ProductId_UserId` (`UNIQUE (ProductId, UserId)`).
   - `dbo.ProductSpecifications`: Both `UQ_ProductSpecifications_Product_Spec` (`UNIQUE (ProductId, SpecName)`) AND `UX_ProductSpecifications_ProductId_SpecName` (exact same key).
   - Every write to these 4 tables maintains duplicate unique B-tree indexes.

3. **`CK_OrderStatusAuditLogs_Actor` Definition Drift:**
   - Live `EcommerceDb` enforces **exclusive XOR**: `([AdminUserId] IS NOT NULL AND [CustomerUserId] IS NULL OR [AdminUserId] IS NULL AND [CustomerUserId] IS NOT NULL)`.
   - [003_CreateOrderStatusAuditLogs.sql:41-42](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/003_CreateOrderStatusAuditLogs.sql#L41-L42) specifies **inclusive OR**: `(AdminUserId IS NOT NULL OR CustomerUserId IS NOT NULL)`.
   - [IsolatedAuditInfrastructure.cs:285-287](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/IsolatedAuditInfrastructure.cs#L285-L287) matches the live `XOR` constraint rather than `003`.

4. **System-Generated Constraint Names, Tooling Artifacts & Collation:**
   - All baseline PKs (`PK__Users__...`, `PK__Orders__...`, etc.) and `PaymentStatusAuditLogs.ChangedAt` default (`DF__PaymentSt__Chang__3C34F16F`) have system-generated names rather than explicit deterministic names.
   - Live `EcommerceDb` contains SSMS database diagram artifacts (`dbo.sysdiagrams`, `dbo.fn_diagramobjects`, and 7 `sp_*diagram*` procedures).
   - Live `EcommerceDb` collation is `Arabic_CI_AI`, whereas migrations omit explicit `COLLATE` specifications and fresh databases inherit server default collation (`SQL_Latin1_General_CP1_CI_AS` on LocalDB).

---

## 4. Repository SQL Query & Schema Cross-Check

All 17 repositories in [Ecommerce.Infrastructure(DAL)/Repositories](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories) were cross-checked line-by-line against the migrated schema:

### 4.1 Schema-to-Query Mismatches & Index Alignment Issues

| Repository File & Method | SQL / Location | Schema / Index Mismatch | Impact |
| --- | --- | --- | --- |
| [UserRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/UserRepository.cs#L137-L143) (`GetPagedAsync`) | `SELECT UserId, FullName, Email, Role, IsActive, IsDeleted, DeletedAt, CreatedAt, LockoutEnd FROM dbo.Users WHERE IsDeleted = 0 ...` | [008_AddUsersDirectoryIndex.sql:30-33](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/008_AddUsersDirectoryIndex.sql#L30-L33) `IX_Users_NotDeleted_CreatedAt` only `INCLUDE`s `(FullName, Email, Role, IsActive, LockoutEnd)`. Selecting `DeletedAt` (which is always `NULL` when `IsDeleted = 0` per `CK_Users_DeletionState`) forces a clustered **Key Lookup** for every returned row, defeating `008`'s covering-index goal. | Extra random I/O on Admin user directory pagination. |
| [ProductRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs#L33-L49) (`GetCatalogAsync`, `GetActiveFilteredAsync`) | `OR p.SKU = @SearchTerm` and `ORDER BY p.Name ASC/DESC` ([lines 206-243](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs#L206-L243), [lines 643-651](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs#L643-L651)) | [007_AddProductsCatalogIndexes.sql](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/007_AddProductsCatalogIndexes.sql) filtered covering indexes omit `SKU` from `INCLUDE` lists and provide no index ordered by `(Name, ProductId)`. Because the parameterized query compiles a single plan including `OR p.SKU = @SearchTerm`, evaluating that predicate forces a **Key Lookup** on `dbo.Products`. | Degrades covering scan benefit of `007` on catalog pages and sorts by `Name`. |
| [PaymentRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs#L83-L112) (`GetByTransactionReferenceAsync`) | `SELECT TOP (2) ... FROM dbo.Payments WHERE ProviderReference = @ProviderReference` | `UX_Payments_Provider_ProviderReference` (`004`) is keyed on `(Provider, ProviderReference) WHERE ProviderReference IS NOT NULL`. Querying `ProviderReference` alone cannot seek on the leading `Provider` column and triggers an index/table scan. | Linear scan on `dbo.Payments` during webhook reference lookup. |
| [OrderRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L298-L303) & [CouponRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/CouponRepository.cs#L78-L92) (`CreateOrderWithTransactionAsync`, `GetUsageCountAsync`, `DeleteAsync`) | `WHERE CouponId = @CouponId AND Status <> 'Cancelled'` and `WHERE CouponId = @CouponId` | `dbo.Orders` has no index on `CouponId` (only `PK`, `UQ_Orders_OrderNumber`, `IX_Orders_User_CreatedAt`). | Full scan of `dbo.Orders` during every coupon-bearing checkout (`UPDLOCK` transaction), usage count lookup, and coupon deletion check. |
| [InventoryTransactionRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/InventoryTransactionRepository.cs#L54-L69) (`GetByOrderIdAsync`) | `SELECT ... FROM dbo.InventoryTransactions WHERE ReferenceOrderId = @OrderId ORDER BY CreatedAt DESC, InventoryTransactionId DESC` | `dbo.InventoryTransactions` has only `PK` and `IX_InventoryTransactions_ProductId`; no index on `ReferenceOrderId`. | Full clustered index scan when querying inventory history for an order. |
| [OrderRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L69-L96) (`GetAllAsync`) | `FROM dbo.Orders WHERE (@Status IS NULL OR Status = @Status) ORDER BY CreatedAt DESC` | `dbo.Orders` has no index on `(Status, CreatedAt DESC)` or `(CreatedAt DESC)`. | Full clustered scan + sort on Admin order listings. |
| [OrderStatusAuditRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderStatusAuditRepository.cs#L36-L49) & [PaymentStatusAuditRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/PaymentStatusAuditRepository.cs#L31-L44) | `SELECT AuditLogId, OrderId, AdminUserId, CustomerUserId, OldStatus, NewStatus, Reason, ChangedAt` / `..., TransactionReference, Reason, ...` | `IX_OrderStatusAuditLogs_OrderId` (`003`) omits `AdminUserId, CustomerUserId, Reason` from `INCLUDE`; `IX_PaymentStatusAuditLogs_PaymentId` (`002`) omits `TransactionReference, Reason`. | Key Lookups required per audit log row on detail queries. |

### 4.2 Constraint, Soft-Delete & Exception-Handling Alignment Details

- **Aligned Entities & CHECK Constraints:**
  - `Users.Role` (`'Admin'`, `'Customer'`), `Coupons.DiscountType` (`'Fixed'`, `'Percentage'`), `Coupons.MaxDiscountAmount >= 0`, `Orders.Status` (7 states), `Orders.PaymentStatus` (5 states), `Orders.PaymentMethod` (`'Card'`, `'Wallet'`, `'BankTransfer'`, `'CashOnDelivery'`), `Orders` & `OrderItems` amount/total equations, `Payments.Status` (5 states), `Payments.Amount > 0`, `InventoryTransactions.TransactionType` (`'Sale'`, `'Return'`, `'Restock'`, `'Adjustment'`), `ProductImages` single-primary partial index, and `Addresses` single-default partial index all match repository SQL writes and C# constants.
  - Lock acquisition order (`Orders` -> `Payments` -> `PaymentStatusAuditLogs`) is consistent across `OrderRepository.CancelOrderWithTransactionAsync`, `OrderRepository.AdminUpdateStatusAsync`, `PaymentRepository.CreateInternalAsync`, `PaymentRepository.ApplyStatusUpdateAsync`, and `PaymentRepository.CollectCodPaymentAsync`.
- **Soft-Delete Flag Consistency:**
  - [CategoryRepository.cs:223-227](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/CategoryRepository.cs#L223-L227) (`DeleteAsync`) sets `IsDeleted = 1, IsActive = 0`, whereas [BrandRepository.cs:179-182](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/BrandRepository.cs#L179-L182) (`DeleteAsync`) sets only `IsDeleted = 1` (leaving `IsActive = 1`) and [UserRepository.cs:432-436](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/UserRepository.cs#L432-L436) (`SoftDeleteAsync`) sets only `IsDeleted = 1, DeletedAt = SYSUTCDATETIME()` (leaving `IsActive = 1`). `UserRepository.SoftDeleteAsync` also deletes `dbo.Carts` directly (`line 446`), relying implicitly on `FK_CartItems_Carts` `ON DELETE CASCADE` (unlike [CartRepository.cs:116-124](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/CartRepository.cs#L116-L124) which deletes `CartItems` first).
- **Unique Violation Exception Mapping Gaps (`2601` / `2627`):**
  - [ProductRepository.cs:384-387](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs#L384-L387) (`CreateAsync`) and [ProductReviewRepository.cs:145-148](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductReviewRepository.cs#L145-L148) (`CreateAsync`) catch SQL `2601`/`2627` and throw `ConflictException` (`409`), whereas [ProductRepository.cs:390-418](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductRepository.cs#L390-L418) (`UpdateWithRowVersionAsync` updating `Slug`), [ProductSpecificationRepository.cs:226-248](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductSpecificationRepository.cs#L226-L248) (`UpdateAsync` updating `SpecName`), [CategoryRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/CategoryRepository.cs), [BrandRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/BrandRepository.cs), and [CouponRepository.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/CouponRepository.cs) let `SqlException 2601/2627` under concurrent write races bubble up as unhandled `500 Internal Server Error`.
- **Rating Summary vs. Deleted Reviewers:**
  - [ProductReviewRepository.cs:109-114](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductReviewRepository.cs#L109-L114) (`GetRatingSummaryAsync`) aggregates all rows in `dbo.ProductReviews`, whereas [ProductReviewRepository.cs:221-225](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/ProductReviewRepository.cs#L221-L225) (`GetDetailsByProductIdAsync`) filters `u.IsDeleted = 0`, so `TotalReviews` in the summary can exceed the number of rows returned by review details when a reviewer is soft-deleted.

---

## 5. Findings Classified by Severity

### Critical

- **CRIT-01 — No Reproducible Baseline Schema Migration (`000`); Fresh Database Deployment Fails (`0 / 8` Migrations Succeed):**
  - **Evidence:** [Database/Migrations](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations) begins at `001_FixSoftDeleteUniqueIndexes.sql`. Running `001`–`008` against a blank database fails in every script (`dbo.Categories`, `dbo.Payments`, `dbo.Orders`, `dbo.Users`, `dbo.Products` do not exist), and no `SchemaVersions` table tracks applied scripts. Meanwhile, tests maintain a separate hardcoded DDL copy in [IsolatedAuditInfrastructure.cs](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Tests/IsolatedAuditInfrastructure.cs), risking permanent schema divergence.
  - **Recommendation:** Script out a deterministic `000_CreateBaseSchema.sql` (with explicit constraint names) so clean environments bootstrap from migrations alone, and drive `IsolatedAuditInfrastructure` from the migration scripts rather than duplicated C# DDL strings.

### High

- **HIGH-01 — Live `EcommerceDb` Has Unapplied Migrations (`007`, `008`) & Missing Operational Indexes (`Orders.CouponId`, `Orders.Status`, `InventoryTransactions.ReferenceOrderId`, `Payments.ProviderReference`):**
  - **Evidence:**
    1. Live `EcommerceDb` lacks `007` (`IX_Products_Active_*`) and `008` (`IX_Users_NotDeleted_CreatedAt`).
    2. Across all environments (migrations + live DB), queries scan clustered indexes due to missing indexes on:
       - `dbo.Orders(CouponId) INCLUDE (Status) WHERE CouponId IS NOT NULL` ([OrderRepository.cs:299](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L299), [CouponRepository.cs:84,190](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/CouponRepository.cs#L84))
       - `dbo.Orders(Status, CreatedAt DESC)` and `dbo.Orders(CreatedAt DESC)` ([OrderRepository.cs:89-91](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L89-L91))
       - `dbo.InventoryTransactions(ReferenceOrderId, CreatedAt DESC, InventoryTransactionId DESC) WHERE ReferenceOrderId IS NOT NULL` ([InventoryTransactionRepository.cs:59-64](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/InventoryTransactionRepository.cs#L59-L64))
       - `dbo.Payments(ProviderReference) WHERE ProviderReference IS NOT NULL` ([PaymentRepository.cs:93-98](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs#L93-L98))
  - **Recommendation:** Apply `007` and `008` to `EcommerceDb` after verification, and add migration `009` creating the missing operational indexes above.

- **HIGH-02 — Migration `003` Omitted `SET ANSI_NULLS ON;` and Enforces Inclusive `OR` Actor Check Instead of Live DB's Exclusive `XOR` Constraint:**
  - **Evidence:** [003_CreateOrderStatusAuditLogs.sql:1,41-42](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Database/Migrations/003_CreateOrderStatusAuditLogs.sql#L1) lacks `SET ANSI_NULLS ON;` (required for filtered indexes `IX_OrderStatusAuditLogs_AdminUserId` / `_CustomerUserId` when invoked from `ANSI_NULLS OFF` sessions) and defines `CHECK (AdminUserId IS NOT NULL OR CustomerUserId IS NOT NULL)` rather than live DB's `((AdminUserId IS NOT NULL AND CustomerUserId IS NULL) OR (AdminUserId IS NULL AND CustomerUserId IS NOT NULL))`. Additionally, `003`'s `ELSE` upgrade path does not repair an older/weaker `CK_OrderStatusAuditLogs_Actor` constraint if one already exists.
  - **Recommendation:** Add `SET ANSI_NULLS ON;` in `003` (or reconcile in a forward migration) and standardize `CK_OrderStatusAuditLogs_Actor` to the strict `XOR` predicate across migrations and live DB.

### Medium

- **MED-01 — 4 Duplicate Unique Indexes in Live `EcommerceDb`:**
  - **Evidence:** Live `EcommerceDb` has redundant unique index pairs on `dbo.Payments` (`UX_Payments_Provider_ProviderReference` + `UX_Payments_ProviderReference`), `dbo.ProductImages` (`UX_ProductImages_OnePrimaryPerProduct` + `UX_ProductImages_Primary`), `dbo.ProductReviews` (`UQ_ProductReviews_User_Product` + `UX_ProductReviews_ProductId_UserId`), and `dbo.ProductSpecifications` (`UQ_ProductSpecifications_Product_Spec` + `UX_ProductSpecifications_ProductId_SpecName`).
  - **Recommendation:** Drop the 4 redundant indexes (`UX_Payments_ProviderReference`, `UX_ProductImages_Primary`, `UX_ProductReviews_ProductId_UserId`, `UX_ProductSpecifications_ProductId_SpecName`) in a cleanup migration to eliminate double index-write overhead.

- **MED-02 — Covering Indexes `008`, `007`, `003`, and `002` Miss Selected/Filter Columns and Cause Key Lookups:**
  - **Evidence:**
    - `UserRepository.GetPagedAsync` selects `DeletedAt` (which `IX_Users_NotDeleted_CreatedAt` in `008` omits from `INCLUDE`).
    - `ProductRepository.GetCatalogAsync` filters `OR p.SKU = @SearchTerm` and sorts `Name ASC/DESC` (which `007` filtered indexes omit from `INCLUDE` / keys).
    - `IX_OrderStatusAuditLogs_OrderId` (`003`) omits `AdminUserId, CustomerUserId, Reason`; `IX_PaymentStatusAuditLogs_PaymentId` (`002`) omits `TransactionReference, Reason`.
  - **Recommendation:** Omit `DeletedAt` (known `NULL` when `IsDeleted = 0`) from `UserRepository.GetPagedAsync` `SELECT` list, split or include `SKU` in `007` catalog indexes, and expand `INCLUDE` columns on the two audit indexes if audit queries scale.

- **MED-03 — Unhandled Unique Constraint `SqlException (2601/2627)` on Concurrent Updates:**
  - **Evidence:** `ProductRepository.UpdateWithRowVersionAsync` (`Slug`), `ProductSpecificationRepository.UpdateAsync` (`SpecName`), `CategoryRepository`, `BrandRepository`, and `CouponRepository` do not translate SQL `2601/2627` into `ConflictException` (`409`), resulting in `500` on concurrent rename races.
  - **Recommendation:** Catch `SqlException ex when (ex.Number is 2601 or 2627)` in `UpdateAsync` / `CreateAsync` repository writes and map to `ConflictException`.

- **MED-04 — Checkout vs. Cancel Lock Order Edge Case Between `dbo.Products` and `dbo.Orders`:**
  - **Evidence:** [OrderRepository.cs:215-348](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L215-L348) (`CreateOrderWithTransactionAsync`) acquires `Carts -> CartItems -> Products (UPDLOCK, HOLDLOCK) -> Coupons -> Orders -> OrderItems -> InventoryTransactions -> Payments`, whereas [OrderRepository.cs:486-607](file:///C:/Users/DRT/Desktop/EcommerceSystem/EcommerceSystem/Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs#L486-L607) (`CancelOrderWithTransactionAsync`) acquires `Orders -> Products -> Payments`.
  - **Recommendation:** Keep all `Orders` vs `Payments` paths aligned (`Orders -> Payments`, already consistent); for high concurrency, ensure product IDs locked in `RestoreStockForCancelledOrderAsync` are updated deterministically ordered by `ProductId` to avoid multi-item deadlock cycles.

### Low

- **LOW-01 — Soft-Delete `IsActive` State Inconsistency (`Brands` & `Users` vs. `Categories`) and Implicit Cascade Reliance:**
  - `CategoryRepository.DeleteAsync` sets `IsDeleted = 1, IsActive = 0`; `BrandRepository.DeleteAsync` and `UserRepository.SoftDeleteAsync` set `IsDeleted = 1` without `IsActive = 0`. Additionally, `UserRepository.SoftDeleteAsync` relies implicitly on `FK_CartItems_Carts` `ON DELETE CASCADE` rather than explicitly deleting `CartItems` first like `CartRepository.DeleteByUserIdAsync`.
- **LOW-02 — Migration `004` Schema Filter Omission & Anonymous Default Constraint in `002`:**
  - `004_HardenPaymentsSchema.sql:77-79` queries `INFORMATION_SCHEMA.COLUMNS` without `AND TABLE_SCHEMA = 'dbo'`. `002_CreatePaymentStatusAuditLogs.sql:31` uses an unnamed `DEFAULT SYSUTCDATETIME()`, producing `DF__PaymentSt__Chang__3C34F16F`.
- **LOW-03 — Rating Summary Counts Reviews From Soft-Deleted Users:**
  - `ProductReviewRepository.GetRatingSummaryAsync` includes reviews whose authors have `IsDeleted = 1`, whereas `GetDetailsByProductIdAsync` excludes `u.IsDeleted = 1`.
- **LOW-04 — Missing Status CHECK Constraints on Audit Log Tables:**
  - `OrderStatusAuditLogs` (`OldStatus`, `NewStatus` `NVARCHAR(60)`) and `PaymentStatusAuditLogs` (`OldStatus`, `NewStatus` `NVARCHAR(30)`) have no `CHECK` constraint enforcing valid status values, and `OrderStatusAuditLogs` uses `NVARCHAR(60)` while `Orders.Status` uses `NVARCHAR(30)`.

### Informational

- **INFO-01 — Database Collation & SSMS Artifacts:**
  - Live `EcommerceDb` uses `Arabic_CI_AI` (accent-insensitive unique enforcement differs subtly from C# `StringComparison.OrdinalIgnoreCase`) and contains SSMS `sysdiagrams` / diagram SP artifacts that should not be mirrored into production deployments.
- **INFO-02 — Asynchronous Transaction & `CancellationToken` Adoption:**
  - All 17 repositories use `await connection.OpenAsync(cancellationToken)` and `DbTransactionHelper.ExecuteAsync` with `CancellationToken` propagation throughout.
