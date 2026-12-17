/**
 * Shared helpers for Login and Registration pages: validation mapping,
 * field error rendering, password visibility toggles, and 429 countdown timers.
 */

const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/**
 * Validates email format and max length (256 chars, matching RegisterDto/UserInputValidator).
 * @param {string} email
 * @returns {boolean}
 */
export function isValidEmail(email) {
    if (!email || typeof email !== 'string') return false;
    const trimmed = email.trim();
    return trimmed.length > 0 && trimmed.length <= 256 && EMAIL_PATTERN.test(trimmed);
}

/**
 * Maps ASP.NET ValidationProblemDetails `errors` dictionary keys case-insensitively
 * onto known form field keys (e.g. 'Email' -> 'email', 'FullName' -> 'fullName').
 * @param {Record<string, string[] | string> | null | undefined} errorsDict
 * @param {string[]} allowedFields
 * @returns {Record<string, string>}
 */
export function mapValidationErrors(errorsDict, allowedFields) {
    const mapped = {};
    if (!errorsDict || typeof errorsDict !== 'object' || !Array.isArray(allowedFields)) {
        return mapped;
    }

    const lowerToCanonical = new Map(
        allowedFields.map((field) => [field.toLowerCase(), field])
    );

    for (const [rawKey, rawMessages] of Object.entries(errorsDict)) {
        const canonical = lowerToCanonical.get(String(rawKey).toLowerCase());
        if (!canonical) continue;

        let msg = null;
        if (Array.isArray(rawMessages) && rawMessages.length > 0 && typeof rawMessages[0] === 'string') {
            msg = rawMessages[0];
        } else if (typeof rawMessages === 'string' && rawMessages.trim()) {
            msg = rawMessages;
        }

        if (msg) {
            mapped[canonical] = msg;
        }
    }

    return mapped;
}

/**
 * Displays an inline field error message and applies `.is-invalid` styling.
 * @param {HTMLInputElement | null} inputEl
 * @param {HTMLElement | null} errorEl
 * @param {string} message
 */
export function setFieldError(inputEl, errorEl, message) {
    inputEl?.classList?.add('is-invalid');
    inputEl?.setAttribute?.('aria-invalid', 'true');
    if (errorEl) {
        errorEl.textContent = message;
    }
}

/**
 * Clears an inline field error message and `.is-invalid` styling.
 * @param {HTMLInputElement | null} inputEl
 * @param {HTMLElement | null} errorEl
 */
export function clearFieldError(inputEl, errorEl) {
    inputEl?.classList?.remove('is-invalid');
    inputEl?.removeAttribute?.('aria-invalid');
    if (errorEl) {
        errorEl.textContent = '';
    }
}

/**
 * Displays an inline form alert banner using textContent only.
 * @param {HTMLElement | null} alertEl
 * @param {string} message
 * @param {'error' | 'success' | 'warning' | 'info'} [variant='error']
 */
export function showFormAlert(alertEl, message, variant = 'error') {
    if (!alertEl) return;
    alertEl.className = `alert alert-${variant} auth-banner`;
    alertEl.textContent = message;
}

/**
 * Hides an inline form alert banner.
 * @param {HTMLElement | null} alertEl
 */
export function hideFormAlert(alertEl) {
    if (!alertEl) return;
    alertEl.classList.add('hidden');
    alertEl.textContent = '';
}

/**
 * Wires an accessible password visibility toggle button for a password input.
 * @param {HTMLInputElement | null} inputEl
 * @param {HTMLButtonElement | null} toggleBtn
 */
export function wirePasswordToggle(inputEl, toggleBtn) {
    if (!inputEl || !toggleBtn) return;

    toggleBtn.addEventListener('click', () => {
        const currentlyHidden = inputEl.type === 'password';
        inputEl.type = currentlyHidden ? 'text' : 'password';
        toggleBtn.textContent = currentlyHidden ? 'Hide' : 'Show';
        toggleBtn.setAttribute('aria-pressed', String(currentlyHidden));
        toggleBtn.setAttribute('aria-label', currentlyHidden ? 'Hide password' : 'Show password');
    });
}

/**
 * Starts a 1-second countdown banner for HTTP 429 rate-limit responses and disables submit
 * until the timer expires.
 * @param {{
 *   bannerEl: HTMLElement | null,
 *   textEl: HTMLElement | null,
 *   timerEl: HTMLElement | null,
 *   submitBtn: HTMLButtonElement | null,
 *   seconds: number,
 *   baseMessage: string
 * }} config
 * @returns {() => void} cleanup function
 */
export function startRateLimitCountdown({
    bannerEl,
    textEl,
    timerEl,
    submitBtn,
    seconds,
    baseMessage
}) {
    let remaining = Math.max(1, Number.parseInt(seconds, 10) || 60);

    if (bannerEl) {
        bannerEl.classList.remove('hidden');
    }
    if (textEl) {
        textEl.textContent = baseMessage;
    }
    if (submitBtn) {
        submitBtn.disabled = true;
    }

    const updateTimerText = () => {
        if (timerEl) {
            timerEl.textContent = `Retry in ${remaining}s`;
        }
    };

    updateTimerText();

    const intervalId = setInterval(() => {
        remaining -= 1;
        if (remaining <= 0) {
            clearInterval(intervalId);
            if (bannerEl) {
                bannerEl.classList.add('hidden');
            }
            if (timerEl) {
                timerEl.textContent = '';
            }
            if (submitBtn) {
                submitBtn.disabled = false;
            }
            return;
        }
        updateTimerText();
    }, 1000);

    return () => {
        clearInterval(intervalId);
    };
}
