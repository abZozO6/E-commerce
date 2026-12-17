/**
 * Users API service: self-service profile/password management and Admin user administration.
 */

import { api } from '../api.js';

/**
 * Returns the authenticated user's profile.
 * @param {object} [options]
 */
export function getMyProfile(options = {}) {
    return api.get('/api/Users/me', options);
}

/**
 * Updates the authenticated user's permitted profile fields (fullName, email).
 * @param {{ fullName: string, email: string }} payload
 * @param {object} [options]
 */
export function updateMyProfile(payload, options = {}) {
    return api.put('/api/Users/me', payload, options);
}

/**
 * Changes the authenticated user's password after verifying currentPassword.
 * @param {{ currentPassword: string, newPassword: string }} payload
 * @param {object} [options]
 */
export function changeMyPassword(payload, options = {}) {
    return api.put('/api/Users/me/password', payload, options);
}

/**
 * Admin-only paginated list of non-deleted users with optional role, isActive, and searchTerm filters.
 * @param {object} [filters]
 * @param {string | null} [filters.role]
 * @param {boolean | null} [filters.isActive]
 * @param {string | null} [filters.searchTerm]
 * @param {number} [filters.pageNumber]
 * @param {number} [filters.pageSize]
 * @param {object} [options]
 */
export function getUsers(filters = {}, options = {}) {
    const params = {
        role: filters.role,
        isActive: filters.isActive,
        searchTerm: filters.searchTerm,
        pageNumber: filters.pageNumber,
        pageSize: filters.pageSize
    };

    return api.get('/api/Users', { ...options, params });
}

/**
 * Admin-only lookup of a user by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Users/${id}`, options);
}

/**
 * Admin-only endpoint to activate or deactivate a user account.
 * @param {number} id
 * @param {{ isActive: boolean }} payload
 * @param {object} [options]
 */
export function updateStatus(id, payload, options = {}) {
    return api.patch(`/api/Users/${id}/status`, payload, options);
}

/**
 * Admin-only endpoint to update a user's role ('Customer' | 'Admin').
 * @param {number} id
 * @param {{ role: string }} payload
 * @param {object} [options]
 */
export function updateRole(id, payload, options = {}) {
    return api.patch(`/api/Users/${id}/role`, payload, options);
}
