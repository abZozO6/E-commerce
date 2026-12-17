/**
 * Registration page controller: client-side validation aligned with UserInputValidator
 * (including strict <= 72 UTF-8 byte BCrypt password ceiling), error mapping, and session setup.
 */

import { redirectIfAuthenticated, saveSession } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { showApiError, showToast } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { register } from '../services/auth.service.js';
import { refreshNavbarCartCount } from '../services/cart.service.js';
import { setButtonLoading } from '../utils.js';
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

const MIN_FULL_NAME_LENGTH = 3;
const MAX_FULL_NAME_LENGTH = 150;
const MIN_PASSWORD_LENGTH = 8;
const MAX_PASSWORD_UTF8_BYTES = 72;

/**
 * Validates registration form fields against backend UserInputValidator and RegisterDto constraints.
 * @param {{ fullName: string, email: string, password: string, confirmPassword: string }} values
 * @returns {{ isValid: boolean, errors: { fullName?: string, email?: string, password?: string, confirmPassword?: string } }}
 */
export function validateRegisterForm({
    fullName = '',
    email = '',
    password = '',
    confirmPassword = ''
} = {}) {
    const errors = {};
    const trimmedName = typeof fullName === 'string' ? fullName.trim() : '';
    const trimmedEmail = typeof email === 'string' ? email.trim() : '';

    if (!trimmedName) {
        errors.fullName = 'Full name is required.';
    } else if (trimmedName.length < MIN_FULL_NAME_LENGTH || trimmedName.length > MAX_FULL_NAME_LENGTH) {
        errors.fullName = `Full name must be between ${MIN_FULL_NAME_LENGTH} and ${MAX_FULL_NAME_LENGTH} characters.`;
    }

    if (!trimmedEmail) {
        errors.email = 'Email address is required.';
    } else if (!isValidEmail(trimmedEmail)) {
        errors.email = 'Please enter a valid email address.';
    }

    if (typeof password !== 'string' || password.trim().length === 0 || password.length < MIN_PASSWORD_LENGTH) {
        errors.password = `Password must contain at least ${MIN_PASSWORD_LENGTH} characters.`;
    } else {
        const byteLength = new TextEncoder().encode(password).length;
        if (byteLength > MAX_PASSWORD_UTF8_BYTES) {
            errors.password = `Password cannot exceed ${MAX_PASSWORD_UTF8_BYTES} UTF-8 bytes.`;
        }
    }

    if (!confirmPassword) {
        errors.confirmPassword = 'Please confirm your password.';
    } else if (confirmPassword !== password) {
        errors.confirmPassword = 'Passwords do not match.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors
    };
}

export function initRegisterPage() {
    if (redirectIfAuthenticated()) {
        return;
    }

    initNavbar({ activePath: ROUTES.REGISTER });
    initFooter();

    const form = document.getElementById('register-form');
    const fullNameInput = document.getElementById('register-fullName');
    const emailInput = document.getElementById('register-email');
    const passwordInput = document.getElementById('register-password');
    const confirmPasswordInput = document.getElementById('register-confirmPassword');

    const passwordToggle = document.getElementById('register-password-toggle');
    const confirmPasswordToggle = document.getElementById('register-confirmPassword-toggle');

    const fullNameErrorEl = document.getElementById('register-fullName-error');
    const emailErrorEl = document.getElementById('register-email-error');
    const passwordErrorEl = document.getElementById('register-password-error');
    const confirmPasswordErrorEl = document.getElementById('register-confirmPassword-error');

    const alertEl = document.getElementById('register-alert');
    const rateLimitBanner = document.getElementById('register-rate-limit');
    const rateLimitText = document.getElementById('register-rate-limit-text');
    const rateLimitTimer = document.getElementById('register-rate-limit-timer');
    const submitBtn = document.getElementById('register-submit');

    wirePasswordToggle(passwordInput, passwordToggle);
    wirePasswordToggle(confirmPasswordInput, confirmPasswordToggle);

    const fields = [
        [fullNameInput, fullNameErrorEl],
        [emailInput, emailErrorEl],
        [passwordInput, passwordErrorEl],
        [confirmPasswordInput, confirmPasswordErrorEl]
    ];

    for (const [input, errorEl] of fields) {
        input?.addEventListener('input', () => {
            clearFieldError(input, errorEl);
            hideFormAlert(alertEl);
        });
    }

    let stopCountdown = null;

    form?.addEventListener('submit', async (event) => {
        event.preventDefault();
        hideFormAlert(alertEl);
        for (const [input, errorEl] of fields) {
            clearFieldError(input, errorEl);
        }

        const fullName = fullNameInput?.value ?? '';
        const email = emailInput?.value ?? '';
        const password = passwordInput?.value ?? '';
        const confirmPassword = confirmPasswordInput?.value ?? '';

        const validation = validateRegisterForm({ fullName, email, password, confirmPassword });
        if (!validation.isValid) {
            const errorPairs = [
                ['fullName', fullNameInput, fullNameErrorEl],
                ['email', emailInput, emailErrorEl],
                ['password', passwordInput, passwordErrorEl],
                ['confirmPassword', confirmPasswordInput, confirmPasswordErrorEl]
            ];

            let firstInvalid = null;
            for (const [key, input, errorEl] of errorPairs) {
                if (validation.errors[key]) {
                    setFieldError(input, errorEl, validation.errors[key]);
                    if (!firstInvalid) firstInvalid = input;
                }
            }
            firstInvalid?.focus();
            return;
        }

        setButtonLoading(submitBtn, true, 'Creating account...');

        try {
            const response = await register({
                fullName: fullName.trim(),
                email: email.trim(),
                password
            });

            if (response?.token) {
                saveSession(response);
                await refreshNavbarCartCount();
                showToast('Account created! Welcome to Ecommerce Store.', 'success');
                window.location.href = ROUTES.HOME;
            } else {
                window.location.href = `${ROUTES.LOGIN}?registered=1`;
            }
        } catch (error) {
            if (error?.status === 400) {
                const fieldErrors = mapValidationErrors(error.errors, ['fullName', 'email', 'password']);
                if (fieldErrors.fullName) setFieldError(fullNameInput, fullNameErrorEl, fieldErrors.fullName);
                if (fieldErrors.email) setFieldError(emailInput, emailErrorEl, fieldErrors.email);
                if (fieldErrors.password) setFieldError(passwordInput, passwordErrorEl, fieldErrors.password);

                if (Object.keys(fieldErrors).length === 0) {
                    showFormAlert(alertEl, error.detail || error.message || 'Please check your registration details.', 'error');
                }
            } else if (error?.status === 409) {
                const msg = error.detail || error.message || 'An account with this email already exists.';
                setFieldError(emailInput, emailErrorEl, msg);
                showFormAlert(alertEl, msg, 'error');
                emailInput?.focus();
            } else if (error?.status === 429) {
                stopCountdown?.();
                stopCountdown = startRateLimitCountdown({
                    bannerEl: rateLimitBanner,
                    textEl: rateLimitText,
                    timerEl: rateLimitTimer,
                    submitBtn,
                    seconds: error.retryAfterSeconds ?? 60,
                    baseMessage: error.detail || 'Too many registration attempts. Please wait before trying again.'
                });
            } else {
                showFormAlert(alertEl, error?.detail || error?.message || 'Unable to create account right now.', 'error');
                showApiError(error, 'Unable to create account right now.');
            }
        } finally {
            setButtonLoading(submitBtn, false);
        }
    });
}

if (typeof document !== 'undefined') {
    initRegisterPage();
}
