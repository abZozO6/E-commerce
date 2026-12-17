/**
 * Shared formatting, sanitization, DOM, and URL query utilities.
 */

const HTML_ESCAPE_MAP = Object.freeze({
    '&': '&amp;',
    '<': '&lt;',
    '>': '&gt;',
    '"': '&quot;',
    "'": '&#39;'
});

const STATUS_BADGE_MAP = Object.freeze({
    pending: 'badge-warning',
    confirmed: 'badge-info',
    processing: 'badge-info',
    shipped: 'badge-info',
    delivered: 'badge-success',
    paid: 'badge-success',
    succeeded: 'badge-success',
    active: 'badge-success',
    cancelled: 'badge-danger',
    failed: 'badge-danger',
    inactive: 'badge-danger',
    unavailable: 'badge-danger',
    returned: 'badge-neutral',
    refunded: 'badge-neutral',
    partiallyrefunded: 'badge-neutral'
});

/**
 * Escapes HTML special characters to prevent XSS when interpolating untrusted values.
 * @param {unknown} value
 * @returns {string}
 */
export function escapeHtml(value) {
    if (value === null || value === undefined) {
        return '';
    }

    return String(value).replace(/[&<>"']/g, (ch) => HTML_ESCAPE_MAP[ch]);
}

/**
 * Formats a numeric amount using Intl.NumberFormat.
 * @param {number | string | null | undefined} amount
 * @param {string} currency
 * @returns {string}
 */
export function formatCurrency(amount, currency = 'USD') {
    if (amount === null || amount === undefined || amount === '') {
        return '-';
    }

    const numeric = Number(amount);
    if (!Number.isFinite(numeric)) {
        return '-';
    }

    return new Intl.NumberFormat('en-US', {
        style: 'currency',
        currency,
        minimumFractionDigits: 2,
        maximumFractionDigits: 2
    }).format(numeric);
}

/**
 * Parses an ISO UTC timestamp string and formats it as a local date and time string.
 * @param {string | null | undefined} isoUtcString
 * @returns {string}
 */
export function formatDateTime(isoUtcString) {
    if (!isoUtcString || typeof isoUtcString !== 'string') {
        return '-';
    }

    const date = new Date(isoUtcString);
    if (Number.isNaN(date.getTime())) {
        return '-';
    }

    return new Intl.DateTimeFormat('en-US', {
        year: 'numeric',
        month: 'short',
        day: 'numeric',
        hour: '2-digit',
        minute: '2-digit'
    }).format(date);
}

/**
 * Parses an ISO UTC timestamp string and formats it as a local calendar date string.
 * @param {string | null | undefined} isoUtcString
 * @returns {string}
 */
export function formatDate(isoUtcString) {
    if (!isoUtcString || typeof isoUtcString !== 'string') {
        return '-';
    }

    const date = new Date(isoUtcString);
    if (Number.isNaN(date.getTime())) {
        return '-';
    }

    return new Intl.DateTimeFormat('en-US', {
        year: 'numeric',
        month: 'short',
        day: 'numeric'
    }).format(date);
}

/**
 * Returns a debounced wrapper around fn that delays execution until delay ms after the last call.
 * @param {Function} fn
 * @param {number} delay
 * @returns {Function}
 */
export function debounce(fn, delay = 300) {
    let timerId = null;

    const debounced = (...args) => {
        if (timerId !== null) {
            clearTimeout(timerId);
        }
        timerId = setTimeout(() => {
            timerId = null;
            fn(...args);
        }, delay);
    };

    debounced.cancel = () => {
        if (timerId !== null) {
            clearTimeout(timerId);
            timerId = null;
        }
    };

    return debounced;
}

/**
 * Reads a single query parameter from the current URL search string.
 * @param {string} name
 * @returns {string | null}
 */
export function getQueryParam(name) {
    const search = globalThis.window?.location?.search ?? globalThis.location?.search ?? '';
    const params = new URLSearchParams(search);
    return params.get(name);
}

/**
 * Builds a URL query string (without leading '?'), omitting null, undefined, and empty-string values.
 * @param {Record<string, unknown> | null | undefined} params
 * @returns {string}
 */
export function buildQueryString(params) {
    if (!params || typeof params !== 'object') {
        return '';
    }

    const searchParams = new URLSearchParams();
    for (const [key, value] of Object.entries(params)) {
        if (value === null || value === undefined || value === '') {
            continue;
        }
        if (Array.isArray(value)) {
            for (const item of value) {
                if (item !== null && item !== undefined && item !== '') {
                    searchParams.append(key, String(item));
                }
            }
        } else {
            searchParams.set(key, String(value));
        }
    }

    return searchParams.toString();
}

/**
 * Toggles a button's disabled & loading state while preserving and restoring its original label.
 * @param {HTMLButtonElement | null | undefined} button
 * @param {boolean} isLoading
 * @param {string} [loadingText]
 */
export function setButtonLoading(button, isLoading, loadingText) {
    if (!button) return;

    if (isLoading) {
        if (button.dataset) {
            if (button.dataset.originalText === undefined) {
                button.dataset.originalText = button.textContent ?? '';
            }
        } else if (button._originalText === undefined) {
            button._originalText = button.textContent ?? '';
        }

        button.disabled = true;
        button.classList?.add('is-loading');
        button.setAttribute?.('aria-busy', 'true');
        if (loadingText !== undefined) {
            button.textContent = loadingText;
        }
    } else {
        button.disabled = false;
        button.classList?.remove('is-loading');
        button.removeAttribute?.('aria-busy');

        const original = button.dataset?.originalText ?? button._originalText;
        if (original !== undefined) {
            button.textContent = original;
            if (button.dataset) {
                delete button.dataset.originalText;
            } else {
                delete button._originalText;
            }
        }
    }
}

/**
 * Maps backend Order, Payment, and Active status strings to CSS badge classes from components.css.
 * @param {string | null | undefined} status
 * @returns {string}
 */
export function getStatusBadgeClass(status) {
    if (!status || typeof status !== 'string') {
        return 'badge-neutral';
    }

    const normalized = status.trim().toLowerCase().replace(/[\s_-]+/g, '');
    return STATUS_BADGE_MAP[normalized] ?? 'badge-neutral';
}

const CONTROL_CHARS_RE = /[\u0000-\u001F\u007F]/;

/**
 * Validates that a URL uses http://, https://, or (optionally) a safe root-relative path.
 * Rejects control characters, backslashes, protocol-relative //, javascript:, vbscript:, and data: URIs.
 * @param {unknown} url
 * @param {{ allowRelative?: boolean }} [options]
 * @returns {boolean}
 */
export function isSafeHttpUrl(url, { allowRelative = false } = {}) {
    if (typeof url !== 'string') return false;
    const trimmed = url.trim();
    if (!trimmed || CONTROL_CHARS_RE.test(trimmed) || trimmed.startsWith('//') || trimmed.startsWith('/\\')) {
        return false;
    }

    if (allowRelative && trimmed.startsWith('/')) {
        return !trimmed.includes('\\');
    }

    try {
        const parsed = new URL(trimmed);
        return parsed.protocol === 'http:' || parsed.protocol === 'https:';
    } catch {
        return false;
    }
}

/**
 * Validates image URLs safely (alias over isSafeHttpUrl).
 * @param {unknown} url
 * @param {{ allowRelative?: boolean }} [options]
 * @returns {boolean}
 */
export function isSafeImageUrl(url, options = {}) {
    return isSafeHttpUrl(url, options);
}

/**
 * Attaches a one-time image load error fallback handler to prevent broken browser image icons.
 * @param {HTMLImageElement | null | undefined} img
 * @param {() => void} onFallback
 */
export function attachImageFallback(img, onFallback) {
    if (!img || typeof img.addEventListener !== 'function' || typeof onFallback !== 'function') {
        return;
    }
    img.addEventListener('error', () => {
        onFallback();
    }, { once: true });
}

/**
 * Binds accessible backdrop-click and Escape-key dismissal to a modal backdrop element.
 * @param {HTMLElement | null | undefined} backdropEl
 * @param {() => void} onClose
 * @param {{ doc?: Document | null }} [options]
 * @returns {() => void} Cleanup callback
 */
export function bindModalDismiss(backdropEl, onClose, options = {}) {
    if (!backdropEl || typeof onClose !== 'function') {
        return () => {};
    }

    const doc = options.doc ?? globalThis.document ?? null;

    const handleBackdropClick = (event) => {
        if (event.target === backdropEl) {
            onClose();
        }
    };

    const handleKeyDown = (event) => {
        if (event.key === 'Escape' && !backdropEl.classList?.contains('hidden')) {
            onClose();
        }
    };

    backdropEl.addEventListener?.('click', handleBackdropClick);
    doc?.addEventListener?.('keydown', handleKeyDown);

    return () => {
        backdropEl.removeEventListener?.('click', handleBackdropClick);
        doc?.removeEventListener?.('keydown', handleKeyDown);
    };
}
