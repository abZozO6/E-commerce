/**
 * Safe localStorage wrapper for persisting JWT tokens and current user profile data.
 */

import { STORAGE_KEYS } from './config.js';

function getStorage() {
    return globalThis.window?.localStorage ?? globalThis.localStorage ?? null;
}

/**
 * Retrieves the stored JWT token.
 * @returns {string | null}
 */
export function getToken() {
    const storage = getStorage();
    if (!storage) return null;

    try {
        const token = storage.getItem(STORAGE_KEYS.TOKEN);
        return typeof token === 'string' && token.length > 0 ? token : null;
    } catch {
        return null;
    }
}

/**
 * Persists the JWT token.
 * @param {string} token
 */
export function setToken(token) {
    const storage = getStorage();
    if (!storage) return;

    if (typeof token !== 'string' || token.trim().length === 0) {
        removeToken();
        return;
    }

    try {
        storage.setItem(STORAGE_KEYS.TOKEN, token);
    } catch {
        // Ignore storage quota/availability errors in restricted contexts
    }
}

/**
 * Removes the stored JWT token.
 */
export function removeToken() {
    const storage = getStorage();
    if (!storage) return;

    try {
        storage.removeItem(STORAGE_KEYS.TOKEN);
    } catch {
        // Ignore storage errors
    }
}

/**
 * Retrieves and parses the stored user object, auto-clearing corrupted JSON.
 * @returns {object | null}
 */
export function getUser() {
    const storage = getStorage();
    if (!storage) return null;

    try {
        const raw = storage.getItem(STORAGE_KEYS.USER);
        if (!raw) return null;

        const parsed = JSON.parse(raw);
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
            removeUser();
            return null;
        }

        return parsed;
    } catch {
        removeUser();
        return null;
    }
}

/**
 * Persists the user profile object as JSON.
 * @param {object | null} user
 */
export function setUser(user) {
    const storage = getStorage();
    if (!storage) return;

    if (!user || typeof user !== 'object' || Array.isArray(user)) {
        removeUser();
        return;
    }

    try {
        storage.setItem(STORAGE_KEYS.USER, JSON.stringify(user));
    } catch {
        // Ignore storage errors
    }
}

/**
 * Removes the stored user profile object.
 */
export function removeUser() {
    const storage = getStorage();
    if (!storage) return;

    try {
        storage.removeItem(STORAGE_KEYS.USER);
    } catch {
        // Ignore storage errors
    }
}

/**
 * Clears both token and user profile from storage.
 */
export function clearAuth() {
    removeToken();
    removeUser();
}
