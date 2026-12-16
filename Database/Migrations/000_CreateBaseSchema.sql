-- Migration: 000_CreateBaseSchema.sql
-- Target:    EcommerceDb
-- Purpose:   Reproducible, idempotent baseline schema for fresh deployments and isolated tests.
--            Derived from EcommerceDb_Final_Updated.sql and reconciled with migrations 001-008.

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    -- 0. Sequences
    IF OBJECT_ID(N'dbo.ProductSkuSequence', N'SO') IS NULL
    BEGIN
        CREATE SEQUENCE dbo.ProductSkuSequence AS BIGINT
            START WITH 1
            INCREMENT BY 1;
    END;

    -- 1. Users
    IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Users (
            UserId BIGINT IDENTITY(1,1) NOT NULL,
            FullName NVARCHAR(150) NOT NULL,
            Email NVARCHAR(256) NOT NULL,
            PasswordHash NVARCHAR(500) NOT NULL,
            Role NVARCHAR(20) NOT NULL
                CONSTRAINT DF_Users_Role DEFAULT 'Customer',
            IsActive BIT NOT NULL
                CONSTRAINT DF_Users_IsActive DEFAULT 1,
            IsDeleted BIT NOT NULL
                CONSTRAINT DF_Users_IsDeleted DEFAULT 0,
            DeletedAt DATETIME2 NULL,
            CreatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_Users_CreatedAt DEFAULT SYSUTCDATETIME(),

            CONSTRAINT PK_Users PRIMARY KEY CLUSTERED (UserId),
            CONSTRAINT CK_Users_Role
                CHECK (Role IN ('Customer', 'Admin')),
            CONSTRAINT CK_Users_DeletionState
                CHECK (
                    (IsDeleted = 0 AND DeletedAt IS NULL)
                    OR
                    (IsDeleted = 1 AND DeletedAt IS NOT NULL)
                )
        );
    END;

    -- 2. Brands
    IF OBJECT_ID(N'dbo.Brands', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Brands (
            BrandId BIGINT IDENTITY(1,1) NOT NULL,
            Name NVARCHAR(100) NOT NULL,
            Slug NVARCHAR(120) NOT NULL,
            LogoUrl NVARCHAR(1000) NULL,
            IsActive BIT NOT NULL
                CONSTRAINT DF_Brands_IsActive DEFAULT 1,
            IsDeleted BIT NOT NULL
                CONSTRAINT DF_Brands_IsDeleted DEFAULT 0,

            CONSTRAINT PK_Brands PRIMARY KEY CLUSTERED (BrandId),
            CONSTRAINT UQ_Brands_Name UNIQUE (Name),
            CONSTRAINT UQ_Brands_Slug UNIQUE (Slug)
        );
    END;

    -- 3. Categories
    IF OBJECT_ID(N'dbo.Categories', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Categories (
            CategoryId BIGINT IDENTITY(1,1) NOT NULL,
            Name NVARCHAR(100) NOT NULL,
            Slug NVARCHAR(120) NOT NULL,
            ParentCategoryId BIGINT NULL,
            IsActive BIT NOT NULL
                CONSTRAINT DF_Categories_IsActive DEFAULT 1,
            IsDeleted BIT NOT NULL
                CONSTRAINT DF_Categories_IsDeleted DEFAULT 0,

            CONSTRAINT PK_Categories PRIMARY KEY CLUSTERED (CategoryId),
            CONSTRAINT UQ_Categories_Slug UNIQUE (Slug),
            CONSTRAINT FK_Categories_Parent
                FOREIGN KEY (ParentCategoryId)
                REFERENCES dbo.Categories(CategoryId),
            CONSTRAINT CK_Categories_NoSelfParent
                CHECK (
                    ParentCategoryId IS NULL
                    OR ParentCategoryId <> CategoryId
                )
        );
    END;

    -- 4. Products
    IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Products (
            ProductId BIGINT IDENTITY(1,1) NOT NULL,
            BrandId BIGINT NULL,
            CategoryId BIGINT NOT NULL,
            Name NVARCHAR(200) NOT NULL,
            Slug NVARCHAR(220) NOT NULL,
            SKU NVARCHAR(64) NOT NULL,
            Description NVARCHAR(MAX) NULL,
            Price DECIMAL(18,2) NOT NULL,
            StockQuantity INT NOT NULL
                CONSTRAINT DF_Products_StockQuantity DEFAULT 0,
            WarrantyMonths INT NULL,
            IsActive BIT NOT NULL
                CONSTRAINT DF_Products_IsActive DEFAULT 1,
            CreatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_Products_CreatedAt DEFAULT SYSUTCDATETIME(),
            RowVersion ROWVERSION NOT NULL,

            CONSTRAINT PK_Products PRIMARY KEY CLUSTERED (ProductId),
            CONSTRAINT UQ_Products_SKU UNIQUE (SKU),
            CONSTRAINT UQ_Products_Slug UNIQUE (Slug),
            CONSTRAINT CK_Products_Price CHECK (Price >= 0),
            CONSTRAINT CK_Products_Stock CHECK (StockQuantity >= 0),
            CONSTRAINT CK_Products_Warranty
                CHECK (WarrantyMonths IS NULL OR WarrantyMonths >= 0),
            CONSTRAINT FK_Products_Brands
                FOREIGN KEY (BrandId) REFERENCES dbo.Brands(BrandId),
            CONSTRAINT FK_Products_Categories
                FOREIGN KEY (CategoryId) REFERENCES dbo.Categories(CategoryId)
        );
    END;

    -- 5. ProductImages
    IF OBJECT_ID(N'dbo.ProductImages', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.ProductImages (
            ProductImageId BIGINT IDENTITY(1,1) NOT NULL,
            ProductId BIGINT NOT NULL,
            ImageUrl NVARCHAR(1000) NOT NULL,
            AltText NVARCHAR(200) NULL,
            DisplayOrder INT NOT NULL
                CONSTRAINT DF_ProductImages_DisplayOrder DEFAULT 0,
            IsPrimary BIT NOT NULL
                CONSTRAINT DF_ProductImages_IsPrimary DEFAULT 0,

            CONSTRAINT PK_ProductImages PRIMARY KEY CLUSTERED (ProductImageId),
            CONSTRAINT CK_ProductImages_DisplayOrder
                CHECK (DisplayOrder >= 0),
            CONSTRAINT FK_ProductImages_Products
                FOREIGN KEY (ProductId) REFERENCES dbo.Products(ProductId) ON DELETE CASCADE
        );
    END;

    -- 6. ProductSpecifications
    IF OBJECT_ID(N'dbo.ProductSpecifications', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.ProductSpecifications (
            SpecificationId BIGINT IDENTITY(1,1) NOT NULL,
            ProductId BIGINT NOT NULL,
            SpecName NVARCHAR(100) NOT NULL,
            SpecValue NVARCHAR(500) NOT NULL,
            DisplayOrder INT NOT NULL
                CONSTRAINT DF_ProductSpecifications_DisplayOrder DEFAULT 0,

            CONSTRAINT PK_ProductSpecifications PRIMARY KEY CLUSTERED (SpecificationId),
            CONSTRAINT FK_ProductSpecifications_Products
                FOREIGN KEY (ProductId) REFERENCES dbo.Products(ProductId) ON DELETE CASCADE,
            CONSTRAINT UQ_ProductSpecifications_Product_Spec
                UNIQUE (ProductId, SpecName)
        );
    END;

    -- 7. Addresses
    IF OBJECT_ID(N'dbo.Addresses', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Addresses (
            AddressId BIGINT IDENTITY(1,1) NOT NULL,
            UserId BIGINT NOT NULL,
            Label NVARCHAR(50) NULL,
            City NVARCHAR(100) NOT NULL,
            Street NVARCHAR(200) NOT NULL,
            Phone NVARCHAR(30) NOT NULL,
            BuildingDetails NVARCHAR(200) NULL,
            IsDefault BIT NOT NULL
                CONSTRAINT DF_Addresses_IsDefault DEFAULT 0,

            CONSTRAINT PK_Addresses PRIMARY KEY CLUSTERED (AddressId),
            CONSTRAINT FK_Addresses_Users
                FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
        );
    END;

    -- 8. Carts
    IF OBJECT_ID(N'dbo.Carts', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Carts (
            CartId BIGINT IDENTITY(1,1) NOT NULL,
            UserId BIGINT NOT NULL,
            CreatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_Carts_CreatedAt DEFAULT SYSUTCDATETIME(),
            UpdatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_Carts_UpdatedAt DEFAULT SYSUTCDATETIME(),

            CONSTRAINT PK_Carts PRIMARY KEY CLUSTERED (CartId),
            CONSTRAINT UQ_Carts_UserId UNIQUE (UserId),
            CONSTRAINT FK_Carts_Users
                FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
        );
    END;

    -- 9. CartItems
    IF OBJECT_ID(N'dbo.CartItems', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.CartItems (
            CartItemId BIGINT IDENTITY(1,1) NOT NULL,
            CartId BIGINT NOT NULL,
            ProductId BIGINT NOT NULL,
            Quantity INT NOT NULL,
            AddedAt DATETIME2 NOT NULL
                CONSTRAINT DF_CartItems_AddedAt DEFAULT SYSUTCDATETIME(),

            CONSTRAINT PK_CartItems PRIMARY KEY CLUSTERED (CartItemId),
            CONSTRAINT UQ_CartItems_Cart_Product
                UNIQUE (CartId, ProductId),
            CONSTRAINT CK_CartItems_Quantity CHECK (Quantity > 0),
            CONSTRAINT FK_CartItems_Carts
                FOREIGN KEY (CartId) REFERENCES dbo.Carts(CartId) ON DELETE CASCADE,
            CONSTRAINT FK_CartItems_Products
                FOREIGN KEY (ProductId) REFERENCES dbo.Products(ProductId)
        );
    END;

    -- 10. Coupons
    IF OBJECT_ID(N'dbo.Coupons', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Coupons (
            CouponId BIGINT IDENTITY(1,1) NOT NULL,
            Code NVARCHAR(50) NOT NULL,
            DiscountType NVARCHAR(20) NOT NULL,
            DiscountValue DECIMAL(18,2) NOT NULL,
            MinOrderAmount DECIMAL(18,2) NOT NULL
                CONSTRAINT DF_Coupons_MinOrderAmount DEFAULT 0,
            MaxDiscountAmount DECIMAL(18,2) NULL,
            StartsAt DATETIME2 NOT NULL,
            ExpiresAt DATETIME2 NOT NULL,
            UsageLimit INT NULL,
            IsActive BIT NOT NULL
                CONSTRAINT DF_Coupons_IsActive DEFAULT 1,

            CONSTRAINT PK_Coupons PRIMARY KEY CLUSTERED (CouponId),
            CONSTRAINT UQ_Coupons_Code UNIQUE (Code),
            CONSTRAINT CK_Coupons_Type
                CHECK (DiscountType IN ('Percentage', 'Fixed')),
            CONSTRAINT CK_Coupons_Value
                CHECK (
                    DiscountValue > 0
                    AND (
                        DiscountType <> 'Percentage'
                        OR DiscountValue <= 100
                    )
                ),
            CONSTRAINT CK_Coupons_MinOrder
                CHECK (MinOrderAmount >= 0),
            CONSTRAINT CK_Coupons_MaxDiscount
                CHECK (MaxDiscountAmount IS NULL OR MaxDiscountAmount >= 0),
            CONSTRAINT CK_Coupons_Dates
                CHECK (ExpiresAt > StartsAt),
            CONSTRAINT CK_Coupons_Usage
                CHECK (UsageLimit IS NULL OR UsageLimit > 0)
        );
    END;

    -- 11. Orders
    IF OBJECT_ID(N'dbo.Orders', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Orders (
            OrderId BIGINT IDENTITY(1,1) NOT NULL,
            OrderNumber UNIQUEIDENTIFIER NOT NULL
                CONSTRAINT DF_Orders_OrderNumber DEFAULT NEWID(),
            UserId BIGINT NOT NULL,
            CouponId BIGINT NULL,

            Status NVARCHAR(30) NOT NULL
                CONSTRAINT DF_Orders_Status DEFAULT 'Pending',
            PaymentStatus NVARCHAR(30) NOT NULL
                CONSTRAINT DF_Orders_PaymentStatus DEFAULT 'Pending',

            Subtotal DECIMAL(18,2) NOT NULL,
            DiscountAmount DECIMAL(18,2) NOT NULL
                CONSTRAINT DF_Orders_DiscountAmount DEFAULT 0,
            ShippingCost DECIMAL(18,2) NOT NULL
                CONSTRAINT DF_Orders_ShippingCost DEFAULT 0,
            TotalAmount DECIMAL(18,2) NOT NULL,

            ShippingFullName NVARCHAR(150) NOT NULL,
            ShippingPhone NVARCHAR(30) NOT NULL,
            ShippingCity NVARCHAR(100) NOT NULL,
            ShippingStreet NVARCHAR(200) NOT NULL,
            ShippingBuildingDetails NVARCHAR(200) NULL,

            CreatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_Orders_CreatedAt DEFAULT SYSUTCDATETIME(),

            CONSTRAINT PK_Orders PRIMARY KEY CLUSTERED (OrderId),
            CONSTRAINT UQ_Orders_OrderNumber UNIQUE (OrderNumber),
            CONSTRAINT CK_Orders_Status
                CHECK (Status IN (
                    'Pending', 'Confirmed', 'Processing',
                    'Shipped', 'Delivered', 'Cancelled', 'Returned'
                )),
            CONSTRAINT CK_Orders_PaymentStatus
                CHECK (PaymentStatus IN (
                    'Pending', 'Paid', 'Failed',
                    'Refunded', 'PartiallyRefunded'
                )),
            CONSTRAINT CK_Orders_Amounts
                CHECK (
                    Subtotal >= 0
                    AND DiscountAmount >= 0
                    AND ShippingCost >= 0
                    AND TotalAmount >= 0
                    AND DiscountAmount <= Subtotal
                    AND TotalAmount = Subtotal - DiscountAmount + ShippingCost
                ),
            CONSTRAINT FK_Orders_Users
                FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId),
            CONSTRAINT FK_Orders_Coupons
                FOREIGN KEY (CouponId) REFERENCES dbo.Coupons(CouponId)
        );
    END;

    -- 12. OrderItems
    IF OBJECT_ID(N'dbo.OrderItems', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.OrderItems (
            OrderItemId BIGINT IDENTITY(1,1) NOT NULL,
            OrderId BIGINT NOT NULL,
            ProductId BIGINT NOT NULL,
            ProductName NVARCHAR(200) NOT NULL,
            SKU NVARCHAR(64) NOT NULL,
            UnitPrice DECIMAL(18,2) NOT NULL,
            Quantity INT NOT NULL,
            LineTotal DECIMAL(18,2) NOT NULL,

            CONSTRAINT PK_OrderItems PRIMARY KEY CLUSTERED (OrderItemId),
            CONSTRAINT CK_OrderItems_Values
                CHECK (
                    UnitPrice >= 0
                    AND Quantity > 0
                    AND LineTotal = UnitPrice * Quantity
                ),
            CONSTRAINT FK_OrderItems_Orders
                FOREIGN KEY (OrderId) REFERENCES dbo.Orders(OrderId),
            CONSTRAINT FK_OrderItems_Products
                FOREIGN KEY (ProductId) REFERENCES dbo.Products(ProductId)
        );
    END;

    -- 13. Payments
    IF OBJECT_ID(N'dbo.Payments', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.Payments (
            PaymentId BIGINT IDENTITY(1,1) NOT NULL,
            OrderId BIGINT NOT NULL,
            Provider NVARCHAR(50) NOT NULL,
            ProviderReference NVARCHAR(200) NULL,
            Amount DECIMAL(18,2) NOT NULL,
            Status NVARCHAR(30) NOT NULL
                CONSTRAINT DF_Payments_Status DEFAULT 'Pending',
            PaidAt DATETIME2 NULL,
            CreatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_Payments_CreatedAt DEFAULT SYSUTCDATETIME(),

            CONSTRAINT PK_Payments PRIMARY KEY CLUSTERED (PaymentId),
            CONSTRAINT CK_Payments_Amount CHECK (Amount > 0),
            CONSTRAINT CK_Payments_Status
                CHECK (Status IN (
                    'Pending', 'Succeeded', 'Failed',
                    'Cancelled', 'Refunded'
                )),
            CONSTRAINT FK_Payments_Orders
                FOREIGN KEY (OrderId) REFERENCES dbo.Orders(OrderId)
        );
    END;

    -- 14. ProductReviews
    IF OBJECT_ID(N'dbo.ProductReviews', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.ProductReviews (
            ReviewId BIGINT IDENTITY(1,1) NOT NULL,
            ProductId BIGINT NOT NULL,
            UserId BIGINT NOT NULL,
            Rating TINYINT NOT NULL,
            Comment NVARCHAR(1000) NULL,
            CreatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_ProductReviews_CreatedAt DEFAULT SYSUTCDATETIME(),

            CONSTRAINT PK_ProductReviews PRIMARY KEY CLUSTERED (ReviewId),
            CONSTRAINT UQ_ProductReviews_User_Product
                UNIQUE (UserId, ProductId),
            CONSTRAINT CK_ProductReviews_Rating
                CHECK (Rating BETWEEN 1 AND 5),
            CONSTRAINT FK_ProductReviews_Products
                FOREIGN KEY (ProductId) REFERENCES dbo.Products(ProductId),
            CONSTRAINT FK_ProductReviews_Users
                FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
        );
    END;

    -- 15. InventoryTransactions
    IF OBJECT_ID(N'dbo.InventoryTransactions', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.InventoryTransactions (
            InventoryTransactionId BIGINT IDENTITY(1,1) NOT NULL,
            ProductId BIGINT NOT NULL,
            QuantityChange INT NOT NULL,
            TransactionType NVARCHAR(30) NOT NULL,
            ReferenceOrderId BIGINT NULL,
            CreatedAt DATETIME2 NOT NULL
                CONSTRAINT DF_InventoryTransactions_CreatedAt DEFAULT SYSUTCDATETIME(),
            Notes NVARCHAR(500) NULL,

            CONSTRAINT PK_InventoryTransactions PRIMARY KEY CLUSTERED (InventoryTransactionId),
            CONSTRAINT CK_Inventory_Quantity
                CHECK (QuantityChange <> 0),
            CONSTRAINT CK_Inventory_Type
                CHECK (TransactionType IN (
                    'Restock', 'Sale', 'Return', 'Adjustment'
                )),
            CONSTRAINT FK_Inventory_Products
                FOREIGN KEY (ProductId) REFERENCES dbo.Products(ProductId),
            CONSTRAINT FK_Inventory_Orders
                FOREIGN KEY (ReferenceOrderId) REFERENCES dbo.Orders(OrderId)
        );
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
    BEGIN
        ROLLBACK TRANSACTION;
    END;

    THROW;
END CATCH;
GO

BEGIN TRY
    BEGIN TRANSACTION;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Users_Email_NotDeleted' AND object_id = OBJECT_ID(N'dbo.Users'))
    BEGIN
        CREATE UNIQUE INDEX UX_Users_Email_NotDeleted
            ON dbo.Users(Email)
            WHERE IsDeleted = 0;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Products_CategoryId' AND object_id = OBJECT_ID(N'dbo.Products'))
    BEGIN
        CREATE INDEX IX_Products_CategoryId
            ON dbo.Products(CategoryId);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Products_BrandId' AND object_id = OBJECT_ID(N'dbo.Products'))
    BEGIN
        CREATE INDEX IX_Products_BrandId
            ON dbo.Products(BrandId);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProductImages_ProductId' AND object_id = OBJECT_ID(N'dbo.ProductImages'))
    BEGIN
        CREATE INDEX IX_ProductImages_ProductId
            ON dbo.ProductImages(ProductId);
    END;

    IF NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name IN (N'UX_ProductImages_OnePrimaryPerProduct', N'UX_ProductImages_Primary')
          AND object_id = OBJECT_ID(N'dbo.ProductImages')
    )
    BEGIN
        CREATE UNIQUE INDEX UX_ProductImages_OnePrimaryPerProduct
            ON dbo.ProductImages(ProductId)
            WHERE IsPrimary = 1;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProductSpecifications_Name_Value' AND object_id = OBJECT_ID(N'dbo.ProductSpecifications'))
    BEGIN
        CREATE INDEX IX_ProductSpecifications_Name_Value
            ON dbo.ProductSpecifications(SpecName, SpecValue);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Addresses_UserId' AND object_id = OBJECT_ID(N'dbo.Addresses'))
    BEGIN
        CREATE INDEX IX_Addresses_UserId
            ON dbo.Addresses(UserId);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Addresses_Default' AND object_id = OBJECT_ID(N'dbo.Addresses'))
    BEGIN
        CREATE UNIQUE INDEX UX_Addresses_Default
            ON dbo.Addresses(UserId)
            WHERE IsDefault = 1;
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CartItems_ProductId' AND object_id = OBJECT_ID(N'dbo.CartItems'))
    BEGIN
        CREATE INDEX IX_CartItems_ProductId
            ON dbo.CartItems(ProductId);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Orders_User_CreatedAt' AND object_id = OBJECT_ID(N'dbo.Orders'))
    BEGIN
        CREATE INDEX IX_Orders_User_CreatedAt
            ON dbo.Orders(UserId, CreatedAt DESC);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrderItems_OrderId' AND object_id = OBJECT_ID(N'dbo.OrderItems'))
    BEGIN
        CREATE INDEX IX_OrderItems_OrderId
            ON dbo.OrderItems(OrderId);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Payments_OrderId' AND object_id = OBJECT_ID(N'dbo.Payments'))
    BEGIN
        CREATE INDEX IX_Payments_OrderId
            ON dbo.Payments(OrderId);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProductReviews_ProductId' AND object_id = OBJECT_ID(N'dbo.ProductReviews'))
    BEGIN
        CREATE INDEX IX_ProductReviews_ProductId
            ON dbo.ProductReviews(ProductId);
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_InventoryTransactions_ProductId' AND object_id = OBJECT_ID(N'dbo.InventoryTransactions'))
    BEGIN
        CREATE INDEX IX_InventoryTransactions_ProductId
            ON dbo.InventoryTransactions(ProductId);
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
    BEGIN
        ROLLBACK TRANSACTION;
    END;

    THROW;
END CATCH;
GO
