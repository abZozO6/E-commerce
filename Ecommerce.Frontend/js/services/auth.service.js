/**
 * Auth API service: registration, login, and authenticated user claims lookup.
 */

import { api } from '../api.js';

/**
 * Registers a new customer account.
 * @param {{ fullName: string, email: string, password: string }} payload
 * @param {object} [options]
 * @returns {Promise<{ userId: number, fullName: string, email: string, role: string, token: string, expiresAt: string }>}
 */
export function register({ fullName, email, password }, options = {}) {
    return api.post(
        '/api/Auth/register',
        { fullName, email, password },
        { ...options, auth: false, skipAuthRedirect: true }
    );
}

/**
 * Authenticates a user and returns a JWT session payload.
 * @param {{ email: string, password: string }} payload
 * @param {object} [options]
 * @returns {Promise<{ userId: number, fullName: string, email: string, role: string, token: string, expiresAt: string }>}
 */
export function login({ email, password }, options = {}) {
    return api.post(
        '/api/Auth/login',
        { email, password },
        { ...options, auth: false, skipAuthRedirect: true }
    );
}

/**
 * Retrieves the currently authenticated user's live JWT claims summary.
 * @param {object} [options]
 * @returns {Promise<{ userId: number, fullName: string, email: string, role: string }>}
 */
export function me(options = {}) {
    return api.get('/api/Auth/me', options);
}
