/**
 * Centralized HTTP fetch client with JWT injection, RFC 7807 ProblemDetails parsing,
 * Retry-After handling, and 401 session redirect handling.
 */

import { API_BASE_URL, ROUTES } from './config.js';
import { clearAuth, getToken } from './storage.js';
import { buildQueryString } from './utils.js';

function getLocation() {
    return globalThis.window?.location ?? globalThis.location ?? null;
}

/**
 * Structured API error thrown on non-2xx HTTP responses or network failures.
 */
export class ApiError extends Error {
    /**
     * @param {string} message
     * @param {object} [meta]
     * @param {number} [meta.status]
     * @param {string | null} [meta.title]
     * @param {string | null} [meta.detail]
     * @param {Record<string, string[]> | null} [meta.errors]
     * @param {number | null} [meta.retryAfterSeconds]
     * @param {unknown} [meta.raw]
     */
    constructor(message, meta = {}) {
        super(message);
        this.name = 'ApiError';
        this.status = meta.status ?? 0;
        this.title = meta.title ?? null;
        this.detail = meta.detail ?? null;
        this.errors = meta.errors ?? null;
        this.retryAfterSeconds = meta.retryAfterSeconds ?? null;
        this.raw = meta.raw ?? null;
    }
}

function isPlainObject(value) {
    if (value === null || typeof value !== 'object') return false;
    const proto = Object.getPrototypeOf(value);
    return proto === Object.prototype || proto === null;
}

function extractFirstValidationError(errors) {
    if (!errors || typeof errors !== 'object') return null;

    for (const messages of Object.values(errors)) {
        if (Array.isArray(messages) && messages.length > 0 && typeof messages[0] === 'string') {
            return messages[0];
        }
        if (typeof messages === 'string' && messages.length > 0) {
            return messages;
        }
    }
    return null;
}

function parseRetryAfter(response) {
    const headerVal = response.headers?.get?.('Retry-After');
    if (!headerVal) return null;

    const trimmed = String(headerVal).trim();
    if (/^\d+$/.test(trimmed)) {
        return Number.parseInt(trimmed, 10);
    }

    const parsedDate = Date.parse(trimmed);
    if (!Number.isNaN(parsedDate)) {
        const diffSeconds = Math.ceil((parsedDate - Date.now()) / 1000);
        return diffSeconds > 0 ? diffSeconds : 0;
    }

    return null;
}

function handleUnauthorizedRedirect(skipAuthRedirect) {
    if (skipAuthRedirect === true) return;

    const loc = getLocation();
    const pathname = loc?.pathname ?? '';
    if (pathname === ROUTES.LOGIN || pathname === ROUTES.REGISTER) {
        return;
    }

    clearAuth();

    if (loc) {
        const currentUrl = `${pathname || ROUTES.HOME}${loc.search ?? ''}`;
        loc.href = `${ROUTES.LOGIN}?redirect=${encodeURIComponent(currentUrl)}`;
    }
}

/**
 * Executes an HTTP request against the configured backend API.
 * @param {string} endpoint - Root-relative API path (e.g., '/api/Products').
 * @param {object} [options]
 * @param {string} [options.method]
 * @param {Record<string, unknown>} [options.params]
 * @param {unknown} [options.body]
 * @param {Record<string, string>} [options.headers]
 * @param {boolean} [options.auth=true]
 * @param {boolean} [options.skipAuthRedirect=false]
 * @param {AbortSignal} [options.signal]
 * @returns {Promise<any>}
 */
export async function request(endpoint, options = {}) {
    const {
        method = 'GET',
        params,
        body,
        headers: customHeaders = {},
        auth = true,
        skipAuthRedirect = false,
        signal
    } = options;

    const qs = params ? buildQueryString(params) : '';
    const separator = endpoint.includes('?') ? '&' : '?';
    const url = `${API_BASE_URL}${endpoint}${qs ? `${separator}${qs}` : ''}`;

    const headers = {
        Accept: 'application/json'
    };

    let serializedBody = body;
    if (isPlainObject(body) || Array.isArray(body)) {
        headers['Content-Type'] = 'application/json';
        serializedBody = JSON.stringify(body);
    }

    if (auth !== false) {
        const token = getToken();
        if (token) {
            headers.Authorization = `Bearer ${token}`;
        }
    }

    Object.assign(headers, customHeaders);

    const fetchOptions = {
        method,
        headers
    };

    if (serializedBody !== undefined && method !== 'GET' && method !== 'HEAD') {
        fetchOptions.body = serializedBody;
    }

    if (signal !== undefined) {
        fetchOptions.signal = signal;
    }

    let response;
    try {
        response = await globalThis.fetch(url, fetchOptions);
    } catch (err) {
        if (err?.name === 'AbortError') {
            throw err;
        }
        throw new ApiError(
            'Unable to connect to the server. Please check your network connection and try again.',
            {
                status: 0,
                title: 'Network Error',
                detail: err?.message ?? 'Fetch failed',
                raw: err
            }
        );
    }

    if (response.status === 204 || response.status === 205) {
        return null;
    }

    const rawText = typeof response.text === 'function' ? await response.text() : '';
    const contentType = response.headers?.get?.('Content-Type') ?? '';

    let parsedData = null;
    if (rawText) {
        const looksJson =
            contentType.includes('json') ||
            rawText.trimStart().startsWith('{') ||
            rawText.trimStart().startsWith('[');

        if (looksJson) {
            try {
                parsedData = JSON.parse(rawText);
            } catch {
                parsedData = null;
            }
        }
    }

    if (response.ok) {
        return parsedData !== null ? parsedData : (rawText || null);
    }

    const title = typeof parsedData?.title === 'string' ? parsedData.title : null;
    const detail = typeof parsedData?.detail === 'string' ? parsedData.detail : null;
    const errors =
        parsedData?.errors && typeof parsedData.errors === 'object'
            ? parsedData.errors
            : null;
    const retryAfterSeconds = response.status === 429 ? parseRetryAfter(response) : null;

    if (response.status === 401) {
        handleUnauthorizedRedirect(skipAuthRedirect);
    }

    const firstValidationError = extractFirstValidationError(errors);
    const message =
        detail ||
        firstValidationError ||
        title ||
        `Request failed with status ${response.status}.`;

    throw new ApiError(message, {
        status: response.status,
        title,
        detail,
        errors,
        retryAfterSeconds,
        raw: parsedData ?? (rawText || null)
    });
}

export const api = Object.freeze({
    get(endpoint, options = {}) {
        return request(endpoint, { ...options, method: 'GET' });
    },
    post(endpoint, body, options = {}) {
        return request(endpoint, { ...options, method: 'POST', body });
    },
    put(endpoint, body, options = {}) {
        return request(endpoint, { ...options, method: 'PUT', body });
    },
    patch(endpoint, body, options = {}) {
        return request(endpoint, { ...options, method: 'PATCH', body });
    },
    delete(endpoint, options = {}) {
        return request(endpoint, { ...options, method: 'DELETE' });
    }
});
