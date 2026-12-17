/**
 * Toast notification component with automatic API error formatting.
 */

const VALID_TYPES = new Set(['success', 'error', 'warning', 'info']);
const CONTAINER_ID = 'toast-container';

function ensureContainer() {
    if (typeof document === 'undefined') return null;

    let container = document.getElementById(CONTAINER_ID);
    if (!container) {
        container = document.createElement('div');
        container.id = CONTAINER_ID;
        container.className = 'toast-container';
        container.setAttribute('aria-live', 'polite');
        container.setAttribute('role', 'region');
        container.setAttribute('aria-label', 'Notifications');
        document.body.appendChild(container);
    }
    return container;
}

function removeToastElement(toastEl) {
    if (!toastEl || toastEl.dataset?.removing === 'true') return;
    if (toastEl.dataset) {
        toastEl.dataset.removing = 'true';
    }
    toastEl.classList?.add('is-leaving');

    setTimeout(() => {
        toastEl.remove?.();
    }, 220);
}

/**
 * Displays a toast notification inside #toast-container.
 * @param {string} message
 * @param {'success' | 'error' | 'warning' | 'info'} [type='info']
 * @param {{ duration?: number }} [options]
 * @returns {HTMLElement | null}
 */
export function showToast(message, type = 'info', options = {}) {
    const container = ensureContainer();
    if (!container) return null;

    const safeType = VALID_TYPES.has(type) ? type : 'info';
    const defaultDuration = safeType === 'error' ? 6000 : 4000;
    const duration = options.duration !== undefined ? options.duration : defaultDuration;

    const toast = document.createElement('div');
    toast.className = `toast toast-${safeType}`;
    toast.setAttribute('role', safeType === 'error' || safeType === 'warning' ? 'alert' : 'status');

    const msgSpan = document.createElement('span');
    msgSpan.className = 'toast-message';
    msgSpan.textContent = message === null || message === undefined ? '' : String(message);

    const closeBtn = document.createElement('button');
    closeBtn.type = 'button';
    closeBtn.className = 'toast-close';
    closeBtn.setAttribute('aria-label', 'Dismiss notification');
    closeBtn.textContent = '\u00D7';

    let timerId = null;
    const dismiss = () => {
        if (timerId !== null) {
            clearTimeout(timerId);
            timerId = null;
        }
        removeToastElement(toast);
    };

    closeBtn.addEventListener('click', dismiss);

    toast.appendChild(msgSpan);
    toast.appendChild(closeBtn);
    container.appendChild(toast);

    if (typeof duration === 'number' && duration > 0) {
        timerId = setTimeout(dismiss, duration);
    }

    return toast;
}

/**
 * Formats an ApiError (or generic Error) into a concise user-facing message.
 * @param {unknown} error
 * @param {string} [fallbackMessage]
 * @returns {string}
 */
export function formatApiErrorMessage(error, fallbackMessage = 'An unexpected error occurred.') {
    if (!error || typeof error !== 'object') {
        return typeof error === 'string' && error.trim() ? error : fallbackMessage;
    }

    const status = error.status;

    if (status === 429) {
        const base =
            (typeof error.detail === 'string' && error.detail.trim()) ||
            (typeof error.message === 'string' && error.message.trim()) ||
            'Too many requests. Please try again later.';

        if (Number.isFinite(error.retryAfterSeconds) && error.retryAfterSeconds > 0) {
            const suffix = `Retry after ${error.retryAfterSeconds}s.`;
            return base.includes(String(error.retryAfterSeconds)) ? base : `${base} ${suffix}`;
        }
        return base;
    }

    if (status === 400 && error.errors && typeof error.errors === 'object') {
        for (const value of Object.values(error.errors)) {
            if (Array.isArray(value) && value.length > 0 && typeof value[0] === 'string' && value[0].trim()) {
                return value[0];
            }
            if (typeof value === 'string' && value.trim()) {
                return value;
            }
        }
    }

    if (typeof error.detail === 'string' && error.detail.trim()) {
        return error.detail;
    }

    if (typeof error.message === 'string' && error.message.trim()) {
        return error.message;
    }

    return fallbackMessage;
}

/**
 * Formats an ApiError and displays it as an error toast.
 * @param {unknown} error
 * @param {string} [fallbackMessage]
 * @returns {string} The formatted error message.
 */
export function showApiError(error, fallbackMessage = 'An unexpected error occurred.') {
    const formatted = formatApiErrorMessage(error, fallbackMessage);
    showToast(formatted, 'error');
    return formatted;
}
