using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface ICategoryRepository
{
    Task<IEnumerable<Category>> GetAllActiveAsync(CancellationToken cancellationToken = default);

    Task<IEnumerable<Category>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<IEnumerable<Category>> GetRootCategoriesAsync(CancellationToken cancellationToken = default);

    Task<IEnumerable<Category>> GetSubCategoriesAsync(long parentCategoryId, CancellationToken cancellationToken = default);

    Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default);

    Task<Category?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

    // before update or delete check slug 
    Task<bool> ExistsBySlugAsync(string slug, long? excludeCategoryId = null, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(Category category, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(Category category, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long categoryId, CancellationToken cancellationToken = default);
}
