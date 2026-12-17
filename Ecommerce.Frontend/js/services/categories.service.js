/**
 * Categories API service: public active/tree endpoints and Admin CRUD endpoints.
 */

import { api } from '../api.js';

/**
 * Returns all active, non-deleted categories (public storefront).
 * @param {object} [options]
 */
export function getActive(options = {}) {
    return api.get('/api/Categories/active', options);
}

/**
 * Returns all top-level (root) active categories (public storefront).
 * @param {object} [options]
 */
export function getRoot(options = {}) {
    return api.get('/api/Categories/root', options);
}

/**
 * Returns active child subcategories for a given parent category (public storefront).
 * @param {number} parentCategoryId
 * @param {object} [options]
 */
export function getSubcategories(parentCategoryId, options = {}) {
    return api.get(`/api/Categories/${parentCategoryId}/subcategories`, options);
}

/**
 * Returns a category by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Categories/${id}`, options);
}

/**
 * Returns an active category by URL slug.
 * @param {string} slug
 * @param {object} [options]
 */
export function getBySlug(slug, options = {}) {
    return api.get(`/api/Categories/slug/${encodeURIComponent(slug)}`, options);
}

/**
 * Admin-only listing of all non-deleted categories (including inactive).
 * @param {object} [options]
 */
export function getAll(options = {}) {
    return api.get('/api/Categories', options);
}

/**
 * Admin-only category creation.
 * @param {{ name: string, parentCategoryId?: number | null, isActive?: boolean }} payload
 * @param {object} [options]
 */
export function create(payload, options = {}) {
    return api.post('/api/Categories', payload, options);
}

/**
 * Admin-only category update.
 * @param {number} id
 * @param {{ name: string, parentCategoryId?: number | null, isActive: boolean }} payload
 * @param {object} [options]
 */
export function update(id, payload, options = {}) {
    return api.put(`/api/Categories/${id}`, payload, options);
}

/**
 * Admin-only category soft-delete.
 * @param {number} id
 * @param {object} [options]
 */
export function remove(id, options = {}) {
    return api.delete(`/api/Categories/${id}`, options);
}
