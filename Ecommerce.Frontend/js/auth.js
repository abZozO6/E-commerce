/**
 * Authentication state management, live /api/Auth/me sync, and route guards.
 */

import { api } from './api.js';
import { ROUTES } from './config.js';
import { clearAuth, getToken, getUser, setToken, setUser } from './storage.js';
import { getQueryParam } from './utils.js';

function getLocation() {
    return globalThis.window?.location ?? globalThis.location ?? null;
}

/**
 * Validates that a redirect target is a safe root-relative local path.
 * Blocks protocol-relative URLs (//evil.com) and external schemes (https://evil.com).
 * @param {string | null | undefined} redirectParam
 * @param {string} [fallback]
 * @returns {string}
 */
const CONTROL_CHARS_RE = /[\u0000-\u001F\u007F]/;

export function getSafeRedirectPath(redirectParam, fallback = ROUTES.HOME) {
    if (!redirectParam || typeof redirectParam !== 'string') {
        return fallback;
    }

    const trimmed = redirectParam.trim();
    if (
        !trimmed ||
        CONTROL_CHARS_RE.test(trimmed) ||
        !trimmed.startsWith('/') ||
        trimmed.startsWith('//') ||
        trimmed.startsWith('/\\') ||
        trimmed.includes('\\')
    ) {
        return fallback;
    }

    try {
        const parsed = new URL(trimmed, 'http://localhost');
        if (parsed.origin !== 'http://localhost') {
            return fallback;
        }
        return `${parsed.pathname}${parsed.search}${parsed.hash}`;
    } catch {
        return fallback;
    }
}

/**
 * Returns true when a JWT token is currently stored.
 * @returns {boolean}
 */
export function isAuthenticated() {
    return Boolean(getToken());
}

/**
 * Returns the currently stored user profile, or null.
 * @returns {{ userId: number, fullName: string, email: string, role: string } | null}
 */
export function getCurrentUser() {
    return getUser();
}

/**
 * Returns true if the stored current user has the Admin role.
 * @returns {boolean}
 */
export function isAdmin() {
    return getCurrentUser()?.role === 'Admin';
}

/**
 * Persists JWT token and user profile fields from an AuthResponseDto payload.
 * @param {{ userId: number, fullName: string, email: string, role: string, token: string }} authResponse
 */
export function saveSession(authResponse) {
    if (!authResponse || typeof authResponse !== 'object' || !authResponse.token) {
        return;
    }

    setToken(authResponse.token);
    setUser({
        userId: authResponse.userId,
        fullName: authResponse.fullName ?? '',
        email: authResponse.email ?? '',
        role: authResponse.role ?? ''
    });
}

/**
 * Synchronizes the stored user profile with GET /api/Auth/me so live role/status
 * changes (AUTH-01) take effect immediately. Clears auth storage on 401.
 * @returns {Promise<{ userId: number, fullName: string, email: string, role: string } | null>}
 */
export async function syncCurrentUser() {
    if (!getToken()) {
        return null;
    }

    try {
        const me = await api.get('/api/Auth/me', { skipAuthRedirect: true });
        if (me && typeof me === 'object') {
            setUser({
                userId: me.userId,
                fullName: me.fullName ?? '',
                email: me.email ?? '',
                role: me.role ?? ''
            });
            return getUser();
        }
        return null;
    } catch (err) {
        if (err?.status === 401) {
            clearAuth();
            return null;
        }
        throw err;
    }
}

/**
 * Clears local authentication state and redirects the browser.
 * @param {string} [redirectTo]
 */
export function logout(redirectTo = ROUTES.LOGIN) {
    clearAuth();
    const loc = getLocation();
    if (loc) {
        loc.href = getSafeRedirectPath(redirectTo, ROUTES.LOGIN);
    }
}

/**
 * Async route guard for authenticated pages. Verifies token and syncs /api/Auth/me.
 * Redirects to login with ?redirect=... if unauthenticated or rejected.
 * @returns {Promise<{ userId: number, fullName: string, email: string, role: string } | null>}
 */
export async function requireAuth() {
    const loc = getLocation();
    const currentUrl = `${loc?.pathname ?? ROUTES.HOME}${loc?.search ?? ''}`;

    if (!getToken()) {
        if (loc) {
            loc.href = `${ROUTES.LOGIN}?redirect=${encodeURIComponent(currentUrl)}`;
        }
        return null;
    }

    const user = await syncCurrentUser();
    if (!user) {
        if (loc) {
            loc.href = `${ROUTES.LOGIN}?redirect=${encodeURIComponent(currentUrl)}`;
        }
        return null;
    }

    return user;
}

/**
 * Async route guard for Admin pages. Verifies authentication and Admin role.
 * Redirects non-Admin users to HOME.
 * @returns {Promise<{ userId: number, fullName: string, email: string, role: string } | null>}
 */
export async function requireAdmin() {
    const user = await requireAuth();
    if (!user) {
        return null;
    }

    if (user.role !== 'Admin') {
        const loc = getLocation();
        if (loc) {
            loc.href = `${ROUTES.HOME}?unauthorized=1`;
        }
        return null;
    }

    return user;
}

/**
 * Redirects already-authenticated users away from login/register pages to a safe local path.
 * @returns {boolean}
 */
export function redirectIfAuthenticated() {
    if (!isAuthenticated()) {
        return false;
    }

    const target = getSafeRedirectPath(getQueryParam('redirect'), ROUTES.HOME);
    const loc = getLocation();
    if (loc) {
        loc.href = target;
    }
    return true;
}
