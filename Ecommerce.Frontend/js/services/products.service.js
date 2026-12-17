/**
 * Products API service: public catalog, details, images, specifications, and Admin CRUD.
 */

import { api } from '../api.js';

/**
 * Returns a paginated, filtered, and sorted public product catalog.
 * @param {object} [filters]
 * @param {number | null} [filters.categoryId]
 * @param {number | null} [filters.brandId]
 * @param {string | null} [filters.searchTerm]
 * @param {number | null} [filters.minPrice]
 * @param {number | null} [filters.maxPrice]
 * @param {boolean | null} [filters.inStock]
 * @param {string | null} [filters.sortBy]
 * @param {number} [filters.pageNumber]
 * @param {number} [filters.pageSize]
 * @param {object} [options]
 */
export function getCatalog(filters = {}, options = {}) {
    const params = {
        categoryId: filters.categoryId,
        brandId: filters.brandId,
        searchTerm: filters.searchTerm,
        minPrice: filters.minPrice,
        maxPrice: filters.maxPrice,
        inStock: filters.inStock,
        sortBy: filters.sortBy,
        pageNumber: filters.pageNumber,
        pageSize: filters.pageSize
    };

    return api.get('/api/Products', { ...options, params });
}

/**
 * Returns public product summary by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Products/${id}`, options);
}

/**
 * Returns public product details by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getDetailsById(id, options = {}) {
    return api.get(`/api/Products/${id}/details`, options);
}

/**
 * Returns public product details by URL slug.
 * @param {string} slug
 * @param {object} [options]
 */
export function getBySlug(slug, options = {}) {
    return api.get(`/api/Products/slug/${encodeURIComponent(slug)}`, options);
}

/**
 * Returns all images for a product.
 * @param {number} productId
 * @param {object} [options]
 */
export function getImages(productId, options = {}) {
    return api.get(`/api/products/${productId}/images`, options);
}

/**
 * Returns the primary image for a product.
 * @param {number} productId
 * @param {object} [options]
 */
export function getMainImage(productId, options = {}) {
    return api.get(`/api/products/${productId}/images/main`, options);
}

/**
 * Returns all specifications for a product.
 * @param {number} productId
 * @param {object} [options]
 */
export function getSpecifications(productId, options = {}) {
    return api.get(`/api/products/${productId}/specifications`, options);
}

/**
 * Admin-only paginated listing of all products (including inactive items).
 * @param {{ pageNumber?: number, pageSize?: number }} [pagination]
 * @param {object} [options]
 */
export function getAllAdmin({ pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get('/api/Products/all', {
        ...options,
        params: { pageNumber, pageSize }
    });
}

/**
 * Admin-only product lookup by ID (including inactive items).
 * @param {number} id
 * @param {object} [options]
 */
export function getAdminById(id, options = {}) {
    return api.get(`/api/Products/admin/${id}`, options);
}

/**
 * Admin-only full product details (including inactive items and RowVersion).
 * @param {number} id
 * @param {object} [options]
 */
export function getAdminDetailsById(id, options = {}) {
    return api.get(`/api/Products/admin/${id}/details`, options);
}

/**
 * Admin-only product creation.
 * @param {object} payload - CreateProductDto
 * @param {object} [options]
 */
export function create(payload, options = {}) {
    return api.post('/api/Products', payload, options);
}

/**
 * Admin-only product update with RowVersion concurrency token.
 * @param {number} id
 * @param {object} payload - UpdateProductDto
 * @param {object} [options]
 */
export function update(id, payload, options = {}) {
    return api.put(`/api/Products/${id}`, payload, options);
}

/**
 * Admin-only atomic stock adjustment with RowVersion concurrency token.
 * @param {number} id
 * @param {{ quantityChange: number, transactionType: 'Restock' | 'Adjustment', notes?: string | null, rowVersion: string }} payload
 * @param {object} [options]
 */
export function adjustStock(id, payload, options = {}) {
    return api.patch(`/api/Products/${id}/stock`, payload, options);
}

/**
 * Admin-only activation/deactivation toggle.
 * ProductsController.SetActiveStatus binds `[FromBody] bool isActive`.
 * @param {number} id
 * @param {boolean | { isActive: boolean }} payload
 * @param {object} [options]
 */
export function updateStatus(id, payload, options = {}) {
    const isActive = typeof payload === 'boolean' ? payload : Boolean(payload?.isActive);
    return api.patch(`/api/Products/${id}/status`, JSON.stringify(isActive), {
        ...options,
        headers: {
            'Content-Type': 'application/json',
            ...(options.headers ?? {})
        }
    });
}

/**
 * Admin-only: adds an image to a product.
 * @param {number} productId
 * @param {{ imageUrl: string, altText?: string | null, isPrimary?: boolean, displayOrder?: number }} payload
 * @param {object} [options]
 */
export function addImage(productId, payload, options = {}) {
    return api.post(`/api/products/${productId}/images`, payload, options);
}

/**
 * Admin-only: updates an existing product image.
 * @param {number} productId
 * @param {number} imageId
 * @param {{ imageUrl: string, altText?: string | null, displayOrder?: number }} payload
 * @param {object} [options]
 */
export function updateImage(productId, imageId, payload, options = {}) {
    return api.put(`/api/products/${productId}/images/${imageId}`, payload, options);
}

/**
 * Admin-only: sets a product image as the primary image.
 * @param {number} productId
 * @param {number} imageId
 * @param {object} [options]
 */
export function setMainImage(productId, imageId, options = {}) {
    return api.patch(`/api/products/${productId}/images/${imageId}/main`, undefined, options);
}

/**
 * Admin-only: deletes a product image.
 * @param {number} productId
 * @param {number} imageId
 * @param {object} [options]
 */
export function removeImage(productId, imageId, options = {}) {
    return api.delete(`/api/products/${productId}/images/${imageId}`, options);
}

/**
 * Admin-only: creates or updates a single specification on a product.
 * @param {number} productId
 * @param {{ specName: string, specValue: string, displayOrder?: number }} payload
 * @param {object} [options]
 */
export function upsertSpecification(productId, payload, options = {}) {
    return api.post(`/api/products/${productId}/specifications`, payload, options);
}

/**
 * Admin-only: bulk-replaces all specifications on a product.
 * @param {number} productId
 * @param {Array<{ specName: string, specValue: string, displayOrder?: number }>} specifications
 * @param {object} [options]
 */
export function replaceSpecifications(productId, specifications, options = {}) {
    return api.put(`/api/products/${productId}/specifications`, specifications, options);
}

/**
 * Admin-only: updates a single specification on a product.
 * @param {number} productId
 * @param {number} specId
 * @param {{ specName: string, specValue: string, displayOrder?: number }} payload
 * @param {object} [options]
 */
export function updateSpecification(productId, specId, payload, options = {}) {
    return api.put(`/api/products/${productId}/specifications/${specId}`, payload, options);
}

/**
 * Admin-only: deletes a single specification on a product.
 * @param {number} productId
 * @param {number} specId
 * @param {object} [options]
 */
export function removeSpecification(productId, specId, options = {}) {
    return api.delete(`/api/products/${productId}/specifications/${specId}`, options);
}
