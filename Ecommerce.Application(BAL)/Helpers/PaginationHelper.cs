using System;
using System.Collections.Generic;
using Ecommerce.Application_BAL_.DTOs.Common;

namespace Ecommerce.Application_BAL_.Helpers;

internal static class PaginationHelper
{
    public const int DefaultPageNumber = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static void Validate(int pageNumber, int pageSize)
    {
        if (pageNumber < 1)
            throw new ArgumentException("Page number must be at least 1.");

        if (pageSize < 1 || pageSize > MaxPageSize)
            throw new ArgumentException($"Page size must be between 1 and {MaxPageSize}.");
    }

    public static PagedResult<TDto> ToPagedResult<TDto>(
        IReadOnlyList<TDto> items,
        int totalCount,
        int pageNumber,
        int pageSize)
    {
        int totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);

        return new PagedResult<TDto>
        {
            Items = items,
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        };
    }
}
