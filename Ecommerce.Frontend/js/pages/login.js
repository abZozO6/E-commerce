/**
 * Login page controller: validation, live 429 rate-limit countdown,
 * session persistence, cart badge sync, and safe post-login redirect.
 */

import { getSafeRedirectPath, isAdmin, redirectIfAuthenticated, saveSession } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { showApiError, showToast } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { login } from '../services/auth.service.js';
import { refreshNavbarCartCount } from '../services/cart.service.js';
import { getQueryParam, setButtonLoading } from '../utils.js';
import {
    clearFieldError,
    hideFormAlert,
    isValidEmail,
    mapValidationErrors,
    setFieldError,
    showFormAlert,
    startRateLimitCountdown,
    wirePasswordToggle
} from './auth-shared.js';

/**
 * Validates login form inputs client-side before sending API request.
 * @param {{ email: string, password: string }} values
 * @returns {{ isValid: boolean, errors: { email?: string, password?: string } }}
 */
export function validateLoginForm({ email = '', password = '' } = {}) {
    const errors = {};
    const trimmedEmail = typeof email === 'string' ? email.trim() : '';

    if (!trimmedEmail) {
        errors.email = 'Email address is required.';
    } else if (!isValidEmail(trimmedEmail)) {
        errors.email = 'Please enter a valid email address.';
    }

    if (typeof password !== 'string' || password.trim().length === 0) {
        errors.password = 'Password is required.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors
    };
}

/**
 * Computes the post-login destination honoring safe local ?redirect= targets
 * while defaulting Admin users to the Admin Dashboard and Customers to Home.
 * @param {string | null | undefined} redirectParam
 * @param {boolean} userIsAdmin
 * @returns {string}
 */
export function resolvePostLoginRedirect(redirectParam, userIsAdmin) {
    const safeExplicit = getSafeRedirectPath(redirectParam, null);
    if (safeExplicit) {
        return safeExplicit;
    }
    return userIsAdmin ? ROUTES.ADMIN_DASHBOARD : ROUTES.HOME;
}

export function initLoginPage() {
    if (redirectIfAuthenticated()) {
        return;
    }

    initNavbar({ activePath: ROUTES.LOGIN });
    initFooter();

    const form = document.getElementById('login-form');
    const emailInput = document.getElementById('login-email');
    const passwordInput = document.getElementById('login-password');
    const passwordToggle = document.getElementById('login-password-toggle');
    const emailErrorEl = document.getElementById('login-email-error');
    const passwordErrorEl = document.getElementById('login-password-error');
    const alertEl = document.getElementById('login-alert');
    const rateLimitBanner = document.getElementById('login-rate-limit');
    const rateLimitText = document.getElementById('login-rate-limit-text');
    const rateLimitTimer = document.getElementById('login-rate-limit-timer');
    const submitBtn = document.getElementById('login-submit');

    if (getQueryParam('registered') === '1') {
        showFormAlert(alertEl, 'Account created successfully! Please sign in.', 'success');
    }

    wirePasswordToggle(passwordInput, passwordToggle);

    emailInput?.addEventListener('input', () => {
        clearFieldError(emailInput, emailErrorEl);
        hideFormAlert(alertEl);
    });

    passwordInput?.addEventListener('input', () => {
        clearFieldError(passwordInput, passwordErrorEl);
        hideFormAlert(alertEl);
    });

    let stopCountdown = null;

    form?.addEventListener('submit', async (event) => {
        event.preventDefault();
        hideFormAlert(alertEl);
        clearFieldError(emailInput, emailErrorEl);
        clearFieldError(passwordInput, passwordErrorEl);

        const email = emailInput?.value ?? '';
        const password = passwordInput?.value ?? '';
        const validation = validateLoginForm({ email, password });

        if (!validation.isValid) {
            if (validation.errors.email) {
                setFieldError(emailInput, emailErrorEl, validation.errors.email);
            }
            if (validation.errors.password) {
                setFieldError(passwordInput, passwordErrorEl, validation.errors.password);
            }
            const firstInvalid = validation.errors.email ? emailInput : passwordInput;
            firstInvalid?.focus();
            return;
        }

        setButtonLoading(submitBtn, true, 'Signing in...');

        try {
            const response = await login({ email: email.trim(), password });
            saveSession(response);
            await refreshNavbarCartCount();
            showToast('Signed in successfully.', 'success');

            const destination = resolvePostLoginRedirect(getQueryParam('redirect'), isAdmin());
            window.location.href = destination;
        } catch (error) {
            if (error?.status === 400) {
                const fieldErrors = mapValidationErrors(error.errors, ['email', 'password']);
                if (fieldErrors.email) {
                    setFieldError(emailInput, emailErrorEl, fieldErrors.email);
                }
                if (fieldErrors.password) {
                    setFieldError(passwordInput, passwordErrorEl, fieldErrors.password);
                }
                if (!fieldErrors.email && !fieldErrors.password) {
                    showFormAlert(alertEl, error.detail || error.message || 'Please check your input.', 'error');
                }
            } else if (error?.status === 401) {
                showFormAlert(alertEl, error.detail || error.message || 'Invalid email or password.', 'error');
            } else if (error?.status === 429) {
                stopCountdown?.();
                stopCountdown = startRateLimitCountdown({
                    bannerEl: rateLimitBanner,
                    textEl: rateLimitText,
                    timerEl: rateLimitTimer,
                    submitBtn,
                    seconds: error.retryAfterSeconds ?? 60,
                    baseMessage: error.detail || 'Too many login attempts. Please wait before trying again.'
                });
            } else {
                showFormAlert(alertEl, error?.detail || error?.message || 'Unable to sign in right now.', 'error');
                showApiError(error, 'Unable to sign in right now.');
            }
        } finally {
            setButtonLoading(submitBtn, false);
        }
    });
}

if (typeof document !== 'undefined') {
    initLoginPage();
}
