namespace Ecommerce.Application_BAL_.DTOs.Common;

/// <summary>
/// Standard paginated response wrapper for catalog and collection endpoints.
/// </summary>
public class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; set; } = Array.Empty<T>();
    public int PageNumber { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
    public bool HasPreviousPage => TotalPages > 0 && PageNumber > 1;
    public bool HasNextPage => PageNumber < TotalPages;
}
