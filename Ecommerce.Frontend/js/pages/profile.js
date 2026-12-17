/**
 * Customer Profile, Security, Saved Addresses & My Reviews page controller.
 */

import { requireAuth, syncCurrentUser } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { renderPagination } from '../components/pagination.js';
import { showApiError, showToast } from '../components/toast.js';
import { ROUTES } from '../config.js';
import {
    create as createAddress,
    getAll as getAddresses,
    remove as removeAddress,
    setDefault as setDefaultAddress,
    update as updateAddress
} from '../services/addresses.service.js';
import { refreshNavbarCartCount } from '../services/cart.service.js';
import {
    getMyReviews,
    remove as removeReview
} from '../services/reviews.service.js';
import {
    changeMyPassword,
    getMyProfile,
    updateMyProfile
} from '../services/users.service.js';
import { formatDate, setButtonLoading } from '../utils.js';
import {
    clearFieldError,
    hideFormAlert,
    isValidEmail,
    mapValidationErrors,
    setFieldError,
    showFormAlert,
    wirePasswordToggle
} from './auth-shared.js';

export const VALID_PROFILE_TABS = Object.freeze(['profile', 'security', 'addresses', 'reviews']);
const REVIEWS_PAGE_SIZE = 10;
const MAX_PASSWORD_UTF8_BYTES = 72;

/**
 * Resolves `?tab=` query parameter, defaulting to `'profile'` for missing or unknown tabs.
 * @param {string} [searchString]
 * @returns {'profile' | 'security' | 'addresses' | 'reviews'}
 */
export function resolveProfileTab(searchString = '') {
    const params = new URLSearchParams(searchString);
    const raw = params.get('tab');
    if (!raw) return 'profile';
    const normalized = raw.trim().toLowerCase();
    return VALID_PROFILE_TABS.includes(normalized) ? normalized : 'profile';
}

/**
 * Validates profile update inputs against UpdateUserProfileDto rules.
 * @param {{ fullName: string, email: string }} values
 */
export function validateProfileForm({ fullName = '', email = '' } = {}) {
    const errors = {};
    const trimmedName = typeof fullName === 'string' ? fullName.trim() : '';
    const trimmedEmail = typeof email === 'string' ? email.trim() : '';

    if (!trimmedName) {
        errors.fullName = 'Full name is required.';
    } else if (trimmedName.length < 3 || trimmedName.length > 150) {
        errors.fullName = 'Full name must be between 3 and 150 characters.';
    }

    if (!trimmedEmail) {
        errors.email = 'Email address is required.';
    } else if (!isValidEmail(trimmedEmail)) {
        errors.email = 'Please enter a valid email address.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            fullName: trimmedName,
            email: trimmedEmail
        }
    };
}

/**
 * Validates password change inputs against UserService.ChangeMyPasswordAsync rules.
 * @param {{ currentPassword: string, newPassword: string, confirmNewPassword: string }} values
 */
export function validatePasswordChangeForm({
    currentPassword = '',
    newPassword = '',
    confirmNewPassword = ''
} = {}) {
    const errors = {};

    if (typeof currentPassword !== 'string' || currentPassword.trim().length === 0) {
        errors.currentPassword = 'Current password is required.';
    }

    if (typeof newPassword !== 'string' || newPassword.trim().length === 0 || newPassword.length < 8) {
        errors.newPassword = 'New password must contain at least 8 characters.';
    } else if (new TextEncoder().encode(newPassword).length > MAX_PASSWORD_UTF8_BYTES) {
        errors.newPassword = `New password cannot exceed ${MAX_PASSWORD_UTF8_BYTES} UTF-8 bytes.`;
    } else if (newPassword === currentPassword) {
        errors.newPassword = 'New password must be different from your current password.';
    }

    if (!confirmNewPassword) {
        errors.confirmNewPassword = 'Please confirm your new password.';
    } else if (confirmNewPassword !== newPassword) {
        errors.confirmNewPassword = 'New passwords do not match.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors
    };
}

/**
 * Validates saved shipping address inputs against CreateAddressDto / UpdateAddressDto rules.
 * @param {{ label?: string, city: string, street: string, phone: string, buildingDetails?: string, isDefault?: boolean }} values
 */
export function validateAddressForm({
    label = '',
    city = '',
    street = '',
    phone = '',
    buildingDetails = '',
    isDefault = false
} = {}) {
    const errors = {};
    const trimmedLabel = typeof label === 'string' ? label.trim() : '';
    const trimmedCity = typeof city === 'string' ? city.trim() : '';
    const trimmedStreet = typeof street === 'string' ? street.trim() : '';
    const trimmedPhone = typeof phone === 'string' ? phone.trim() : '';
    const trimmedBuilding = typeof buildingDetails === 'string' ? buildingDetails.trim() : '';

    if (trimmedLabel.length > 50) {
        errors.label = 'Label cannot exceed 50 characters.';
    }

    if (!trimmedCity) {
        errors.city = 'City is required.';
    } else if (trimmedCity.length > 100) {
        errors.city = 'City cannot exceed 100 characters.';
    }

    if (!trimmedStreet) {
        errors.street = 'Street address is required.';
    } else if (trimmedStreet.length > 200) {
        errors.street = 'Street address cannot exceed 200 characters.';
    }

    if (!trimmedPhone) {
        errors.phone = 'Phone number is required.';
    } else if (trimmedPhone.length > 30) {
        errors.phone = 'Phone number cannot exceed 30 characters.';
    }

    if (trimmedBuilding.length > 200) {
        errors.buildingDetails = 'Building details cannot exceed 200 characters.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            label: trimmedLabel || null,
            city: trimmedCity,
            street: trimmedStreet,
            phone: trimmedPhone,
            buildingDetails: trimmedBuilding || null,
            isDefault: Boolean(isDefault)
        }
    };
}

function renderStars(rating) {
    const filled = Math.max(0, Math.min(5, Math.round(Number(rating) || 0)));
    return '\u2605'.repeat(filled) + '\u2606'.repeat(5 - filled);
}

export async function initProfilePage() {
    const user = await requireAuth();
    if (!user) return;

    initNavbar({ activePath: ROUTES.PROFILE });
    initFooter();
    refreshNavbarCartCount();

    const accountBadgesEl = document.getElementById('profile-account-badges');
    const tabButtons = Array.from(document.querySelectorAll('.profile-tab'));
    const panels = {
        profile: document.getElementById('panel-profile'),
        security: document.getElementById('panel-security'),
        addresses: document.getElementById('panel-addresses'),
        reviews: document.getElementById('panel-reviews')
    };

    // Profile form elements
    const profileForm = document.getElementById('profile-form');
    const profileNameInput = document.getElementById('profile-fullName');
    const profileEmailInput = document.getElementById('profile-email');
    const profileNameErr = document.getElementById('profile-fullName-error');
    const profileEmailErr = document.getElementById('profile-email-error');
    const profileAlert = document.getElementById('profile-alert');
    const profileSubmit = document.getElementById('profile-submit');

    // Password form elements
    const passwordForm = document.getElementById('password-form');
    const curPwInput = document.getElementById('password-current');
    const newPwInput = document.getElementById('password-new');
    const confirmPwInput = document.getElementById('password-confirm');
    const curPwErr = document.getElementById('password-current-error');
    const newPwErr = document.getElementById('password-new-error');
    const confirmPwErr = document.getElementById('password-confirm-error');
    const passwordAlert = document.getElementById('password-alert');
    const passwordSubmit = document.getElementById('password-submit');

    wirePasswordToggle(curPwInput, document.getElementById('toggle-current-password'));
    wirePasswordToggle(newPwInput, document.getElementById('toggle-new-password'));
    wirePasswordToggle(confirmPwInput, document.getElementById('toggle-confirm-password'));

    // Address elements
    const addressAddBtn = document.getElementById('address-add-btn');
    const addressFormCard = document.getElementById('address-form-card');
    const addressFormTitle = document.getElementById('address-form-title');
    const addressFormCancel = document.getElementById('address-form-cancel');
    const addressForm = document.getElementById('address-form');
    const addressAlert = document.getElementById('address-alert');
    const addressLabelInput = document.getElementById('address-label');
    const addressPhoneInput = document.getElementById('address-phone');
    const addressCityInput = document.getElementById('address-city');
    const addressStreetInput = document.getElementById('address-street');
    const addressBuildingInput = document.getElementById('address-building');
    const addressDefaultRow = document.getElementById('address-default-row');
    const addressDefaultCheckbox = document.getElementById('address-isDefault');
    const addressSubmit = document.getElementById('address-submit');
    const addressErrors = {
        label: document.getElementById('address-label-error'),
        phone: document.getElementById('address-phone-error'),
        city: document.getElementById('address-city-error'),
        street: document.getElementById('address-street-error'),
        buildingDetails: document.getElementById('address-building-error')
    };
    const addressesListEl = document.getElementById('addresses-list');

    // Reviews elements
    const myReviewsListEl = document.getElementById('my-reviews-list');
    const myReviewsPaginationEl = document.getElementById('my-reviews-pagination');

    let activeTab = resolveProfileTab(window.location.search);
    let editingAddressId = null;
    let addressesLoaded = false;
    let reviewsLoaded = false;
    let reviewsPage = 1;

    const renderAccountBadges = (profile) => {
        if (!accountBadgesEl || !profile) return;
        accountBadgesEl.replaceChildren();

        const roleBadge = document.createElement('span');
        roleBadge.className = profile.role === 'Admin' ? 'badge badge-info' : 'badge badge-success';
        roleBadge.textContent = profile.role || 'Customer';

        const memberBadge = document.createElement('span');
        memberBadge.className = 'badge badge-neutral';
        memberBadge.textContent = `Member since ${formatDate(profile.createdAt)}`;

        accountBadgesEl.append(roleBadge, memberBadge);
    };

    const loadProfileData = async () => {
        try {
            const profile = await getMyProfile();
            if (profileNameInput) profileNameInput.value = profile.fullName ?? '';
            if (profileEmailInput) profileEmailInput.value = profile.email ?? '';
            renderAccountBadges(profile);
        } catch (err) {
            showApiError(err, 'Unable to load your profile.');
        }
    };

    const openAddressForm = (address = null) => {
        hideFormAlert(addressAlert);
        clearFieldError(addressLabelInput, addressErrors.label);
        clearFieldError(addressPhoneInput, addressErrors.phone);
        clearFieldError(addressCityInput, addressErrors.city);
        clearFieldError(addressStreetInput, addressErrors.street);
        clearFieldError(addressBuildingInput, addressErrors.buildingDetails);

        if (address) {
            editingAddressId = address.addressId;
            if (addressFormTitle) addressFormTitle.textContent = 'Edit Shipping Address';
            if (addressLabelInput) addressLabelInput.value = address.label ?? '';
            if (addressPhoneInput) addressPhoneInput.value = address.phone ?? '';
            if (addressCityInput) addressCityInput.value = address.city ?? '';
            if (addressStreetInput) addressStreetInput.value = address.street ?? '';
            if (addressBuildingInput) addressBuildingInput.value = address.buildingDetails ?? '';
            addressDefaultRow?.classList.add('hidden');
        } else {
            editingAddressId = null;
            if (addressFormTitle) addressFormTitle.textContent = 'Add Shipping Address';
            addressForm?.reset();
            addressDefaultRow?.classList.remove('hidden');
        }

        addressFormCard?.classList.remove('hidden');
        addressCityInput?.focus();
    };

    const closeAddressForm = () => {
        editingAddressId = null;
        addressFormCard?.classList.add('hidden');
        addressForm?.reset();
        hideFormAlert(addressAlert);
    };

    const renderAddressCards = (addresses) => {
        if (!addressesListEl) return;
        addressesListEl.replaceChildren();

        if (!addresses || addresses.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'empty-state';
            empty.style.gridColumn = '1 / -1';

            const title = document.createElement('h3');
            title.className = 'empty-state-title';
            title.textContent = 'No saved addresses yet';

            const text = document.createElement('p');
            text.className = 'empty-state-text';
            text.textContent = 'Add a shipping address for faster checkout.';

            const cta = document.createElement('button');
            cta.type = 'button';
            cta.className = 'btn btn-primary btn-sm';
            cta.textContent = 'Add your first address';
            cta.addEventListener('click', () => openAddressForm(null));

            empty.append(title, text, cta);
            addressesListEl.appendChild(empty);
            return;
        }

        for (const addr of addresses) {
            const card = document.createElement('article');
            card.className = addr.isDefault ? 'address-card is-default' : 'address-card';

            const hdr = document.createElement('div');
            hdr.className = 'address-card-header';
            const labelEl = document.createElement('strong');
            labelEl.textContent = addr.label || 'Shipping Address';
            hdr.appendChild(labelEl);

            if (addr.isDefault) {
                const defaultBadge = document.createElement('span');
                defaultBadge.className = 'badge badge-success';
                defaultBadge.textContent = 'Default';
                hdr.appendChild(defaultBadge);
            }

            const lines = document.createElement('div');
            lines.className = 'address-card-lines';

            const streetLine = document.createElement('span');
            streetLine.textContent = addr.street;
            const cityLine = document.createElement('span');
            cityLine.textContent = addr.city;
            lines.append(streetLine, cityLine);

            if (addr.buildingDetails) {
                const buildingLine = document.createElement('span');
                buildingLine.textContent = addr.buildingDetails;
                lines.appendChild(buildingLine);
            }

            const phoneLine = document.createElement('span');
            phoneLine.textContent = `Phone: ${addr.phone}`;
            lines.appendChild(phoneLine);

            const actions = document.createElement('div');
            actions.className = 'address-card-actions';

            const editBtn = document.createElement('button');
            editBtn.type = 'button';
            editBtn.className = 'btn btn-secondary btn-sm';
            editBtn.textContent = 'Edit';
            editBtn.addEventListener('click', () => openAddressForm(addr));
            actions.appendChild(editBtn);

            if (!addr.isDefault) {
                const defaultBtn = document.createElement('button');
                defaultBtn.type = 'button';
                defaultBtn.className = 'btn btn-outline btn-sm';
                defaultBtn.textContent = 'Set as Default';
                defaultBtn.addEventListener('click', async () => {
                    setButtonLoading(defaultBtn, true, 'Updating...');
                    try {
                        await setDefaultAddress(addr.addressId);
                        showToast('Default shipping address updated.', 'success');
                        await loadAddressesData();
                    } catch (err) {
                        showApiError(err, 'Unable to update default address.');
                    } finally {
                        setButtonLoading(defaultBtn, false);
                    }
                });
                actions.appendChild(defaultBtn);
            }

            const deleteBtn = document.createElement('button');
            deleteBtn.type = 'button';
            deleteBtn.className = 'btn btn-ghost btn-sm';
            deleteBtn.style.color = 'var(--color-danger)';
            deleteBtn.textContent = 'Delete';
            deleteBtn.addEventListener('click', async () => {
                const confirmed =
                    typeof window.confirm === 'function'
                        ? window.confirm('Delete this shipping address?')
                        : true;
                if (!confirmed) return;

                setButtonLoading(deleteBtn, true, 'Deleting...');
                try {
                    await removeAddress(addr.addressId);
                    showToast('Address deleted.', 'success');
                    await loadAddressesData();
                } catch (err) {
                    showApiError(err, 'Unable to delete address.');
                } finally {
                    setButtonLoading(deleteBtn, false);
                }
            });
            actions.appendChild(deleteBtn);

            card.append(hdr, lines, actions);
            addressesListEl.appendChild(card);
        }
    };

    const loadAddressesData = async () => {
        if (!addressesListEl) return;
        try {
            const list = await getAddresses();
            addressesLoaded = true;
            renderAddressCards(Array.isArray(list) ? list : []);
        } catch (err) {
            showApiError(err, 'Unable to load saved addresses.');
        }
    };

    const loadMyReviewsData = async (page = reviewsPage) => {
        if (!myReviewsListEl) return;
        try {
            const paged = await getMyReviews({ pageNumber: page, pageSize: REVIEWS_PAGE_SIZE });
            reviewsLoaded = true;
            reviewsPage = paged?.pageNumber || 1;
            const items = paged?.items ?? [];

            myReviewsListEl.replaceChildren();
            if (items.length === 0) {
                const empty = document.createElement('div');
                empty.className = 'empty-state';
                const title = document.createElement('h3');
                title.className = 'empty-state-title';
                title.textContent = 'No reviews written yet';
                const text = document.createElement('p');
                text.className = 'empty-state-text';
                text.textContent = 'Reviews you submit on purchased products will appear here.';
                const cta = document.createElement('a');
                cta.href = ROUTES.PRODUCTS;
                cta.className = 'btn btn-primary btn-sm';
                cta.textContent = 'Browse Products';
                empty.append(title, text, cta);
                myReviewsListEl.appendChild(empty);
                renderPagination(myReviewsPaginationEl, paged, () => {});
                return;
            }

            for (const rev of items) {
                const card = document.createElement('article');
                card.className = 'review-item-card';

                const hdr = document.createElement('div');
                hdr.className = 'review-item-header';

                const left = document.createElement('div');
                const productLink = document.createElement('a');
                productLink.href = `${ROUTES.PRODUCT_DETAILS}?id=${encodeURIComponent(String(rev.productId))}`;
                productLink.style.fontWeight = '700';
                productLink.textContent = `Product #${rev.productId}`;
                const dateEl = document.createElement('div');
                dateEl.className = 'text-xs text-muted';
                dateEl.textContent = formatDate(rev.createdAt);
                left.append(productLink, dateEl);

                const right = document.createElement('div');
                right.className = 'flex';
                const stars = document.createElement('span');
                stars.className = 'review-stars';
                stars.setAttribute('aria-label', `${rev.rating} out of 5 stars`);
                stars.textContent = renderStars(rev.rating);

                const delBtn = document.createElement('button');
                delBtn.type = 'button';
                delBtn.className = 'btn btn-ghost btn-sm';
                delBtn.style.color = 'var(--color-danger)';
                delBtn.textContent = 'Delete';
                delBtn.addEventListener('click', async () => {
                    const confirmed =
                        typeof window.confirm === 'function'
                            ? window.confirm('Delete this product review?')
                            : true;
                    if (!confirmed) return;

                    setButtonLoading(delBtn, true, 'Deleting...');
                    try {
                        await removeReview(rev.productId, rev.reviewId);
                        showToast('Review deleted.', 'success');
                        const nextPage = items.length === 1 && reviewsPage > 1 ? reviewsPage - 1 : reviewsPage;
                        await loadMyReviewsData(nextPage);
                    } catch (err) {
                        showApiError(err, 'Unable to delete review.');
                    } finally {
                        setButtonLoading(delBtn, false);
                    }
                });

                right.append(stars, delBtn);
                hdr.append(left, right);

                const commentP = document.createElement('p');
                commentP.className = rev.comment ? 'review-comment-text' : 'text-sm text-muted';
                commentP.textContent = rev.comment || '(No written comment)';

                card.append(hdr, commentP);
                myReviewsListEl.appendChild(card);
            }

            renderPagination(myReviewsPaginationEl, paged, (targetPage) => {
                loadMyReviewsData(targetPage);
            });
        } catch (err) {
            showApiError(err, 'Unable to load your reviews.');
        }
    };

    const activateTab = (tabName, { replaceUrl = true } = {}) => {
        activeTab = VALID_PROFILE_TABS.includes(tabName) ? tabName : 'profile';

        for (const btn of tabButtons) {
            const isActive = btn.dataset.tab === activeTab;
            btn.classList.toggle('active', isActive);
            btn.setAttribute('aria-selected', String(isActive));
        }

        for (const [key, panel] of Object.entries(panels)) {
            panel?.classList.toggle('hidden', key !== activeTab);
        }

        if (replaceUrl) {
            const target = activeTab === 'profile' ? ROUTES.PROFILE : `${ROUTES.PROFILE}?tab=${activeTab}`;
            window.history.replaceState(null, '', target);
        }

        if (activeTab === 'addresses' && !addressesLoaded) {
            loadAddressesData();
        } else if (activeTab === 'reviews' && !reviewsLoaded) {
            loadMyReviewsData(1);
        }
    };

    for (const btn of tabButtons) {
        btn.addEventListener('click', () => activateTab(btn.dataset.tab));
    }

    window.addEventListener('popstate', () => {
        activateTab(resolveProfileTab(window.location.search), { replaceUrl: false });
    });

    // Profile form events
    profileNameInput?.addEventListener('input', () => {
        clearFieldError(profileNameInput, profileNameErr);
        hideFormAlert(profileAlert);
    });
    profileEmailInput?.addEventListener('input', () => {
        clearFieldError(profileEmailInput, profileEmailErr);
        hideFormAlert(profileAlert);
    });

    profileForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        hideFormAlert(profileAlert);
        clearFieldError(profileNameInput, profileNameErr);
        clearFieldError(profileEmailInput, profileEmailErr);

        const validation = validateProfileForm({
            fullName: profileNameInput?.value ?? '',
            email: profileEmailInput?.value ?? ''
        });

        if (!validation.isValid) {
            if (validation.errors.fullName) setFieldError(profileNameInput, profileNameErr, validation.errors.fullName);
            if (validation.errors.email) setFieldError(profileEmailInput, profileEmailErr, validation.errors.email);
            return;
        }

        setButtonLoading(profileSubmit, true, 'Saving...');
        try {
            const updated = await updateMyProfile(validation.payload);
            renderAccountBadges(updated);
            await syncCurrentUser();
            initNavbar({ activePath: ROUTES.PROFILE });
            refreshNavbarCartCount();
            showToast('Profile updated successfully.', 'success');
        } catch (err) {
            if (err?.status === 400) {
                const mapped = mapValidationErrors(err.errors, ['fullName', 'email']);
                if (mapped.fullName) setFieldError(profileNameInput, profileNameErr, mapped.fullName);
                if (mapped.email) setFieldError(profileEmailInput, profileEmailErr, mapped.email);
                if (Object.keys(mapped).length === 0) {
                    showFormAlert(profileAlert, err.detail || err.message || 'Please check your profile inputs.');
                }
            } else if (err?.status === 409) {
                const msg = err.detail || err.message || 'An account with this email already exists.';
                setFieldError(profileEmailInput, profileEmailErr, msg);
                showFormAlert(profileAlert, msg);
                profileEmailInput?.focus();
            } else {
                showFormAlert(profileAlert, err?.detail || err?.message || 'Unable to update profile.');
            }
        } finally {
            setButtonLoading(profileSubmit, false);
        }
    });

    // Password form events
    for (const [input, errEl] of [
        [curPwInput, curPwErr],
        [newPwInput, newPwErr],
        [confirmPwInput, confirmPwErr]
    ]) {
        input?.addEventListener('input', () => {
            clearFieldError(input, errEl);
            hideFormAlert(passwordAlert);
        });
    }

    passwordForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        hideFormAlert(passwordAlert);
        clearFieldError(curPwInput, curPwErr);
        clearFieldError(newPwInput, newPwErr);
        clearFieldError(confirmPwInput, confirmPwErr);

        const validation = validatePasswordChangeForm({
            currentPassword: curPwInput?.value ?? '',
            newPassword: newPwInput?.value ?? '',
            confirmNewPassword: confirmPwInput?.value ?? ''
        });

        if (!validation.isValid) {
            if (validation.errors.currentPassword) setFieldError(curPwInput, curPwErr, validation.errors.currentPassword);
            if (validation.errors.newPassword) setFieldError(newPwInput, newPwErr, validation.errors.newPassword);
            if (validation.errors.confirmNewPassword) setFieldError(confirmPwInput, confirmPwErr, validation.errors.confirmNewPassword);
            return;
        }

        setButtonLoading(passwordSubmit, true, 'Updating...');
        try {
            await changeMyPassword({
                currentPassword: curPwInput.value,
                newPassword: newPwInput.value
            });
            passwordForm.reset();
            showToast('Password updated successfully.', 'success');
        } catch (err) {
            if (err?.status === 400) {
                const mapped = mapValidationErrors(err.errors, ['currentPassword', 'newPassword']);
                if (mapped.currentPassword) setFieldError(curPwInput, curPwErr, mapped.currentPassword);
                if (mapped.newPassword) setFieldError(newPwInput, newPwErr, mapped.newPassword);
                if (Object.keys(mapped).length === 0) {
                    showFormAlert(passwordAlert, err.detail || err.message || 'Current password is incorrect.');
                }
            } else {
                showFormAlert(passwordAlert, err?.detail || err?.message || 'Unable to change password.');
            }
        } finally {
            setButtonLoading(passwordSubmit, false);
        }
    });

    // Address form events
    addressAddBtn?.addEventListener('click', () => openAddressForm(null));
    addressFormCancel?.addEventListener('click', closeAddressForm);

    for (const [input, errEl] of [
        [addressLabelInput, addressErrors.label],
        [addressPhoneInput, addressErrors.phone],
        [addressCityInput, addressErrors.city],
        [addressStreetInput, addressErrors.street],
        [addressBuildingInput, addressErrors.buildingDetails]
    ]) {
        input?.addEventListener('input', () => {
            clearFieldError(input, errEl);
            hideFormAlert(addressAlert);
        });
    }

    addressForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        hideFormAlert(addressAlert);

        const validation = validateAddressForm({
            label: addressLabelInput?.value ?? '',
            phone: addressPhoneInput?.value ?? '',
            city: addressCityInput?.value ?? '',
            street: addressStreetInput?.value ?? '',
            buildingDetails: addressBuildingInput?.value ?? '',
            isDefault: Boolean(addressDefaultCheckbox?.checked)
        });

        if (!validation.isValid) {
            const pairs = [
                ['label', addressLabelInput, addressErrors.label],
                ['phone', addressPhoneInput, addressErrors.phone],
                ['city', addressCityInput, addressErrors.city],
                ['street', addressStreetInput, addressErrors.street],
                ['buildingDetails', addressBuildingInput, addressErrors.buildingDetails]
            ];
            for (const [k, inp, errEl] of pairs) {
                if (validation.errors[k]) {
                    setFieldError(inp, errEl, validation.errors[k]);
                }
            }
            return;
        }

        setButtonLoading(addressSubmit, true, 'Saving...');
        try {
            if (editingAddressId !== null) {
                const { label, city, street, phone, buildingDetails } = validation.payload;
                await updateAddress(editingAddressId, { label, city, street, phone, buildingDetails });
                showToast('Address updated.', 'success');
            } else {
                await createAddress(validation.payload);
                showToast('Address added.', 'success');
            }
            closeAddressForm();
            await loadAddressesData();
        } catch (err) {
            if (err?.status === 400) {
                const mapped = mapValidationErrors(err.errors, ['label', 'phone', 'city', 'street', 'buildingDetails']);
                if (mapped.label) setFieldError(addressLabelInput, addressErrors.label, mapped.label);
                if (mapped.phone) setFieldError(addressPhoneInput, addressErrors.phone, mapped.phone);
                if (mapped.city) setFieldError(addressCityInput, addressErrors.city, mapped.city);
                if (mapped.street) setFieldError(addressStreetInput, addressErrors.street, mapped.street);
                if (mapped.buildingDetails) setFieldError(addressBuildingInput, addressErrors.buildingDetails, mapped.buildingDetails);
                if (Object.keys(mapped).length === 0) {
                    showFormAlert(addressAlert, err.detail || err.message || 'Please check address fields.');
                }
            } else {
                showFormAlert(addressAlert, err?.detail || err?.message || 'Unable to save address.');
            }
        } finally {
            setButtonLoading(addressSubmit, false);
        }
    });

    await loadProfileData();
    activateTab(activeTab, { replaceUrl: false });
}

if (typeof document !== 'undefined') {
    initProfilePage();
}
