using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Inventory;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

public class InventoryTransactionService : IInventoryTransactionService
{
    private readonly IInventoryTransactionRepository _repository;

    public InventoryTransactionService(IInventoryTransactionRepository repository)
    {
        _repository = repository;
    }

    public async Task<InventoryTransactionDto?> GetByIdAsync(
        long transactionId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(transactionId, nameof(transactionId));

        var transaction = await _repository.GetByIdAsync(transactionId, cancellationToken);

        if (transaction is null)
            return null;

        return MapToDto(transaction);
    }

    public async Task<IEnumerable<InventoryTransactionDto>> GetByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(productId, nameof(productId));

        var transactions = await _repository.GetByProductIdAsync(productId, cancellationToken);

        return transactions.Select(MapToDto).ToList();
    }

    public async Task<PagedResult<InventoryTransactionDto>> GetPagedByProductIdAsync(
        long productId,
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        ValidateId(productId, nameof(productId));
        PaginationHelper.Validate(pageNumber, pageSize);

        var (items, totalCount) = await _repository.GetPagedByProductIdAsync(
            productId, pageNumber, pageSize, cancellationToken);
        return PaginationHelper.ToPagedResult(items.Select(MapToDto).ToList(), totalCount, pageNumber, pageSize);
    }

    public async Task<IEnumerable<InventoryTransactionDto>> GetByOrderIdAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));

        var transactions = await _repository.GetByOrderIdAsync(orderId, cancellationToken);

        return transactions.Select(MapToDto).ToList();
    }

    private static InventoryTransactionDto MapToDto(Ecommerce.Core.Entities.InventoryTransaction transaction)
    {
        return new InventoryTransactionDto
        {
            InventoryTransactionId = transaction.InventoryTransactionId,
            ProductId = transaction.ProductId,
            QuantityChange = transaction.QuantityChange,
            TransactionType = transaction.TransactionType,
            ReferenceOrderId = transaction.ReferenceOrderId,
            CreatedAt = transaction.CreatedAt,
            Notes = transaction.Notes
        };
    }

    private static void ValidateId(long id, string parameterName)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(parameterName);
    }
}
