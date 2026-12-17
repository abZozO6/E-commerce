/**
 * Addresses API service: customer shipping address CRUD and default address switching.
 */

import { api } from '../api.js';

/**
 * Returns all shipping addresses belonging to the authenticated user.
 * @param {object} [options]
 */
export function getAll(options = {}) {
    return api.get('/api/Addresses', options);
}

/**
 * Returns a specific shipping address owned by the authenticated user.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Addresses/${id}`, options);
}

/**
 * Creates a new shipping address for the authenticated user.
 * @param {{ label?: string | null, city: string, street: string, phone: string, buildingDetails?: string | null, isDefault?: boolean }} payload
 * @param {object} [options]
 */
export function create(payload, options = {}) {
    return api.post('/api/Addresses', payload, options);
}

/**
 * Updates an existing shipping address owned by the authenticated user.
 * @param {number} id
 * @param {{ label?: string | null, city: string, street: string, phone: string, buildingDetails?: string | null }} payload
 * @param {object} [options]
 */
export function update(id, payload, options = {}) {
    return api.put(`/api/Addresses/${id}`, payload, options);
}

/**
 * Sets the specified shipping address as the authenticated user's default address.
 * @param {number} id
 * @param {object} [options]
 */
export function setDefault(id, options = {}) {
    return api.patch(`/api/Addresses/${id}/default`, undefined, options);
}

/**
 * Deletes a shipping address owned by the authenticated user.
 * @param {number} id
 * @param {object} [options]
 */
export function remove(id, options = {}) {
    return api.delete(`/api/Addresses/${id}`, options);
}
