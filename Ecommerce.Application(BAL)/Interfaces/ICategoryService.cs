using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Categories;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface ICategoryService
{
    Task<IEnumerable<CategoryDto>> GetAllActiveAsync(CancellationToken cancellationToken = default);

    Task<IEnumerable<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<IEnumerable<CategoryDto>> GetRootCategoriesAsync(CancellationToken cancellationToken = default);

    Task<IEnumerable<CategoryDto>> GetSubCategoriesAsync(long parentCategoryId, CancellationToken cancellationToken = default);

    Task<CategoryDto?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default);

    Task<CategoryDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

    Task<CategoryDto> CreateAsync(CreateCategoryDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long categoryId, UpdateCategoryDto dto, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long categoryId, CancellationToken cancellationToken = default);
}
