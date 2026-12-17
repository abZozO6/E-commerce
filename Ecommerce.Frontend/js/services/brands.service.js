/**
 * Brands API service: public active brand endpoints and Admin CRUD endpoints.
 */

import { api } from '../api.js';

/**
 * Returns all active, non-deleted brands ordered by name (public storefront).
 * @param {object} [options]
 */
export function getActive(options = {}) {
    return api.get('/api/Brands/active', options);
}

/**
 * Returns a brand by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Brands/${id}`, options);
}

/**
 * Returns an active brand by URL slug.
 * @param {string} slug
 * @param {object} [options]
 */
export function getBySlug(slug, options = {}) {
    return api.get(`/api/Brands/slug/${encodeURIComponent(slug)}`, options);
}

/**
 * Admin-only listing of all non-deleted brands (including inactive).
 * @param {object} [options]
 */
export function getAll(options = {}) {
    return api.get('/api/Brands', options);
}

/**
 * Admin-only brand creation.
 * @param {{ name: string, logoUrl?: string | null, isActive?: boolean }} payload
 * @param {object} [options]
 */
export function create(payload, options = {}) {
    return api.post('/api/Brands', payload, options);
}

/**
 * Admin-only brand update.
 * @param {number} id
 * @param {{ name: string, logoUrl?: string | null, isActive: boolean }} payload
 * @param {object} [options]
 */
export function update(id, payload, options = {}) {
    return api.put(`/api/Brands/${id}`, payload, options);
}

/**
 * Admin-only brand soft-delete.
 * @param {number} id
 * @param {object} [options]
 */
export function remove(id, options = {}) {
    return api.delete(`/api/Brands/${id}`, options);
}
