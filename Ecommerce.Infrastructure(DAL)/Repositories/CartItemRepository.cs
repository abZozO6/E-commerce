using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class CartItemRepository : ICartItemRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public CartItemRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<CartItem?> GetByIdAsync(long cartItemId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CartItemId, CartId, ProductId, Quantity, AddedAt
            FROM dbo.CartItems
            WHERE CartItemId = @CartItemId;
            """;

        return await connection.QueryFirstOrDefaultAsync<CartItem>(
            new CommandDefinition(sql, new { CartItemId = cartItemId }, cancellationToken: cancellationToken));
    }

    public async Task<CartItem?> GetByCartAndProductAsync(
        long cartId,
        long productId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CartItemId, CartId, ProductId, Quantity, AddedAt
            FROM dbo.CartItems
            WHERE CartId = @CartId AND ProductId = @ProductId;
            """;

        return await connection.QueryFirstOrDefaultAsync<CartItem>(
            new CommandDefinition(sql, new { CartId = cartId, ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<CartItem>> GetByCartIdAsync(long cartId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CartItemId, CartId, ProductId, Quantity, AddedAt
            FROM dbo.CartItems
            WHERE CartId = @CartId
            ORDER BY AddedAt DESC;
            """;

        return await connection.QueryAsync<CartItem>(
            new CommandDefinition(sql, new { CartId = cartId }, cancellationToken: cancellationToken));
    }

    public async Task<long> AddOrIncrementAsync(CartItem item, CancellationToken cancellationToken = default)
    {
        if (item.Quantity <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(item.Quantity), "Quantity must be greater than zero.");

        using var connection = _connectionFactory.CreateConnection();

        const string sql = """
        DECLARE @CartItemId BIGINT;

        SELECT @CartItemId = CartItemId
        FROM dbo.CartItems WITH (UPDLOCK, HOLDLOCK)
        WHERE CartId = @CartId AND ProductId = @ProductId;

        IF @CartItemId IS NOT NULL
        BEGIN
            UPDATE dbo.CartItems
            SET Quantity = Quantity + @Quantity
            WHERE CartItemId = @CartItemId;
        END
        ELSE
        BEGIN
            INSERT INTO dbo.CartItems (CartId, ProductId, Quantity)
            VALUES (@CartId, @ProductId, @Quantity);

            SET @CartItemId = CAST(SCOPE_IDENTITY() AS BIGINT);
        END;

        UPDATE dbo.Carts
        SET UpdatedAt = SYSUTCDATETIME()
        WHERE CartId = @CartId;

        SELECT @CartItemId;
        """;

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            (db, transaction, ct) =>
                db.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        sql,
                        new
                        {
                            item.CartId,
                            item.ProductId,
                            item.Quantity
                        },
                        transaction: transaction,
                        cancellationToken: ct)),
            cancellationToken);
    }

    public async Task<bool> UpdateQuantityAsync(
        long cartItemId,
        long cartId,
        int newQuantity,
        CancellationToken cancellationToken = default)
    {
        if (newQuantity <= 0)
            return false;

        using var connection = _connectionFactory.CreateConnection();

        const string sql = """
        UPDATE dbo.CartItems
        SET Quantity = @Quantity
        WHERE CartItemId = @CartItemId
          AND CartId = @CartId;

        IF @@ROWCOUNT = 0
            SELECT CAST(0 AS BIT);
        ELSE
        BEGIN
            UPDATE dbo.Carts
            SET UpdatedAt = SYSUTCDATETIME()
            WHERE CartId = @CartId;

            SELECT CAST(1 AS BIT);
        END;
        """;

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            (db, transaction, ct) =>
                db.ExecuteScalarAsync<bool>(
                    new CommandDefinition(
                        sql,
                        new
                        {
                            CartItemId = cartItemId,
                            CartId = cartId,
                            Quantity = newQuantity
                        },
                        transaction: transaction,
                        cancellationToken: ct)),
            cancellationToken);
    }

    public async Task<bool> DeleteAsync(long cartItemId, long cartId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        const string sql = """
        DELETE FROM dbo.CartItems
        WHERE CartItemId = @CartItemId
          AND CartId = @CartId;

        IF @@ROWCOUNT = 0
            SELECT CAST(0 AS BIT);
        ELSE
        BEGIN
            UPDATE dbo.Carts
            SET UpdatedAt = SYSUTCDATETIME()
            WHERE CartId = @CartId;

            SELECT CAST(1 AS BIT);
        END;
        """;

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            (db, transaction, ct) =>
                db.ExecuteScalarAsync<bool>(
                    new CommandDefinition(
                        sql,
                        new { CartItemId = cartItemId, CartId = cartId },
                        transaction: transaction,
                        cancellationToken: ct)),
            cancellationToken);
    }

    public async Task<bool> ClearCartAsync(long cartId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        const string sql = """
        IF NOT EXISTS (
            SELECT 1
            FROM dbo.Carts
            WHERE CartId = @CartId
        )
        BEGIN
            SELECT CAST(0 AS BIT);
            RETURN;
        END;

        DELETE FROM dbo.CartItems
        WHERE CartId = @CartId;

        UPDATE dbo.Carts
        SET UpdatedAt = SYSUTCDATETIME()
        WHERE CartId = @CartId;

        SELECT CAST(1 AS BIT);
        """;

        return await DbTransactionHelper.ExecuteAsync(
            connection,
            (db, transaction, ct) =>
                db.ExecuteScalarAsync<bool>(
                    new CommandDefinition(
                        sql,
                        new { CartId = cartId },
                        transaction: transaction,
                        cancellationToken: ct)),
            cancellationToken);
    }

    public async Task<IEnumerable<CartItemDetails>> GetDetailsByCartIdAsync(
        long cartId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
        SELECT
            ci.CartItemId,
            ci.CartId,
            ci.ProductId,
            ci.Quantity,
            ci.AddedAt,
            p.Name AS ProductName,
            p.Price AS UnitPrice,
            pi.ImageUrl,
            CAST(CASE
                WHEN p.IsActive = 1
                 AND c.IsDeleted = 0
                 AND c.IsActive = 1
                 AND (p.BrandId IS NULL OR (b.IsDeleted = 0 AND b.IsActive = 1))
                THEN 1 ELSE 0 END AS BIT) AS IsAvailable
        FROM dbo.CartItems ci
        INNER JOIN dbo.Products p
            ON ci.ProductId = p.ProductId
        INNER JOIN dbo.Categories c
            ON p.CategoryId = c.CategoryId
        LEFT JOIN dbo.Brands b
            ON p.BrandId = b.BrandId
        LEFT JOIN dbo.ProductImages pi
            ON p.ProductId = pi.ProductId
            AND pi.IsPrimary = 1
        WHERE ci.CartId = @CartId
        ORDER BY ci.AddedAt DESC;
        """;

        return await connection.QueryAsync<CartItemDetails>(
            new CommandDefinition(sql, new { CartId = cartId }, cancellationToken: cancellationToken));
    }
}
