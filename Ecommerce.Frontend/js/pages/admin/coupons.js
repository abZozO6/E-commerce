/**
 * Admin Coupons management page controller: list, filter, create, edit, and delete coupons.
 */

import { initAdminPage } from '../../components/admin-layout.js';
import { showApiError, showToast } from '../../components/toast.js';
import {
    create as createCoupon,
    getAll as getAllCoupons,
    remove as removeCoupon,
    update as updateCoupon
} from '../../services/coupons.service.js';
import { bindModalDismiss, formatCurrency, formatDateTime, getStatusBadgeClass, setButtonLoading } from '../../utils.js';
import { clearFieldError, mapValidationErrors, setFieldError } from '../auth-shared.js';

function pad2(n) {
    return String(n).padStart(2, '0');
}

/**
 * Converts a UTC ISO timestamp string to a local `YYYY-MM-DDTHH:mm` datetime-local value.
 * @param {string | null | undefined} isoUtcString
 * @returns {string}
 */
export function toDateTimeLocalInput(isoUtcString) {
    if (!isoUtcString || typeof isoUtcString !== 'string') return '';
    const d = new Date(isoUtcString);
    if (Number.isNaN(d.getTime())) return '';
    return `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}T${pad2(d.getHours())}:${pad2(d.getMinutes())}`;
}

/**
 * Converts a `datetime-local` input string (or ISO string) into a UTC ISO-8601 string.
 * @param {string | null | undefined} localValue
 * @returns {string | null}
 */
export function fromDateTimeLocalInput(localValue) {
    if (!localValue || typeof localValue !== 'string' || !localValue.trim()) return null;
    const d = new Date(localValue.trim());
    if (Number.isNaN(d.getTime())) return null;
    return d.toISOString();
}

/**
 * Computes display status label and CSS badge class for a coupon.
 * @param {{ isActive?: boolean, startsAt?: string, expiresAt?: string }} coupon
 * @param {number} [nowMs]
 */
export function getCouponStatusInfo(coupon, nowMs = Date.now()) {
    if (!coupon?.isActive) {
        return { label: 'Inactive', badgeClass: getStatusBadgeClass('Inactive') };
    }
    if (coupon.expiresAt && Date.parse(coupon.expiresAt) <= nowMs) {
        return { label: 'Expired', badgeClass: 'badge-warning' };
    }
    if (coupon.startsAt && Date.parse(coupon.startsAt) > nowMs) {
        return { label: 'Scheduled', badgeClass: 'badge-info' };
    }
    return { label: 'Active', badgeClass: getStatusBadgeClass('Active') };
}

/**
 * Filters coupons client-side by code substring and status filter.
 * @param {Array<object>} coupons
 * @param {{ searchCode?: string, statusFilter?: string }} criteria
 * @param {number} [nowMs]
 */
export function filterCoupons(coupons, { searchCode = '', statusFilter = 'all' } = {}, nowMs = Date.now()) {
    if (!Array.isArray(coupons)) return [];
    const q = searchCode.trim().toUpperCase();

    return coupons.filter((c) => {
        if (q && !String(c.code ?? '').toUpperCase().includes(q)) {
            return false;
        }
        const st = getCouponStatusInfo(c, nowMs).label.toLowerCase();
        if (statusFilter === 'active') return st === 'active';
        if (statusFilter === 'inactive') return st === 'inactive';
        if (statusFilter === 'expired') return st === 'expired';
        return true;
    });
}

/**
 * Validates CreateCouponDto / UpdateCouponDto fields client-side.
 * @param {{
 *   code: string,
 *   discountType: string,
 *   discountValue: number | string,
 *   minOrderAmount?: number | string,
 *   maxDiscountAmount?: number | string | null,
 *   startsAt: string,
 *   expiresAt: string,
 *   usageLimit?: number | string | null,
 *   isActive?: boolean
 * }} values
 */
export function validateCouponForm(values = {}) {
    const errors = {};

    const code = typeof values.code === 'string' ? values.code.trim().toUpperCase() : '';
    if (!code) {
        errors.code = 'Coupon code is required.';
    } else if (code.length > 50) {
        errors.code = 'Coupon code cannot exceed 50 characters.';
    }

    const discountType = values.discountType === 'Fixed' ? 'Fixed' : values.discountType === 'Percentage' ? 'Percentage' : '';
    if (!discountType) {
        errors.discountType = "Discount type must be 'Percentage' or 'Fixed'.";
    }

    const discountValue = Number(values.discountValue);
    if (!Number.isFinite(discountValue) || discountValue <= 0) {
        errors.discountValue = 'Discount value must be greater than 0.';
    } else if (discountType === 'Percentage' && discountValue > 100) {
        errors.discountValue = 'Percentage discount cannot exceed 100.';
    }

    const minRaw = values.minOrderAmount === '' || values.minOrderAmount === null || values.minOrderAmount === undefined
        ? 0
        : Number(values.minOrderAmount);
    if (!Number.isFinite(minRaw) || minRaw < 0) {
        errors.minOrderAmount = 'Minimum order amount must be 0 or greater.';
    }

    const hasMax = values.maxDiscountAmount !== '' && values.maxDiscountAmount !== null && values.maxDiscountAmount !== undefined;
    const maxVal = hasMax ? Number(values.maxDiscountAmount) : null;
    if (hasMax && (!Number.isFinite(maxVal) || maxVal <= 0)) {
        errors.maxDiscountAmount = 'Max discount cap must be greater than 0.';
    }

    const hasLimit = values.usageLimit !== '' && values.usageLimit !== null && values.usageLimit !== undefined;
    const limitVal = hasLimit ? Number(values.usageLimit) : null;
    if (hasLimit && (!Number.isInteger(limitVal) || limitVal < 1)) {
        errors.usageLimit = 'Usage limit must be a positive whole number.';
    }

    const startsIso = fromDateTimeLocalInput(values.startsAt);
    const expiresIso = fromDateTimeLocalInput(values.expiresAt);
    if (!startsIso) {
        errors.startsAt = 'Start date/time is required.';
    }
    if (!expiresIso) {
        errors.expiresAt = 'Expiration date/time is required.';
    } else if (startsIso && Date.parse(expiresIso) <= Date.parse(startsIso)) {
        errors.expiresAt = 'Expiration date must be later than the start date.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            code,
            discountType: discountType || 'Percentage',
            discountValue: Number(discountValue.toFixed(2)),
            minOrderAmount: Number(minRaw.toFixed(2)),
            maxDiscountAmount: maxVal !== null ? Number(maxVal.toFixed(2)) : null,
            startsAt: startsIso,
            expiresAt: expiresIso,
            usageLimit: limitVal,
            isActive: values.isActive !== false
        }
    };
}

export async function initAdminCouponsPage() {
    const admin = await initAdminPage('coupons');
    if (!admin) return;

    const addBtn = document.getElementById('coupon-add-btn');
    const filterCodeInput = document.getElementById('coupon-filter-code');
    const filterStatusSelect = document.getElementById('coupon-filter-status');
    const countLabel = document.getElementById('coupon-count-label');
    const tableWrap = document.getElementById('coupons-table-wrap');

    const backdrop = document.getElementById('coupon-modal-backdrop');
    const modalTitle = document.getElementById('coupon-modal-title');
    const form = document.getElementById('coupon-modal-form');
    const modalAlert = document.getElementById('coupon-modal-alert');
    const saveBtn = document.getElementById('coupon-modal-save');

    const inputs = {
        code: document.getElementById('cpn-code'),
        discountType: document.getElementById('cpn-type'),
        discountValue: document.getElementById('cpn-value'),
        minOrderAmount: document.getElementById('cpn-min'),
        maxDiscountAmount: document.getElementById('cpn-max'),
        usageLimit: document.getElementById('cpn-limit'),
        startsAt: document.getElementById('cpn-starts'),
        expiresAt: document.getElementById('cpn-expires'),
        isActive: document.getElementById('cpn-active')
    };

    const errEls = {
        code: document.getElementById('cpn-code-error'),
        discountType: document.getElementById('cpn-type-error'),
        discountValue: document.getElementById('cpn-value-error'),
        minOrderAmount: document.getElementById('cpn-min-error'),
        maxDiscountAmount: document.getElementById('cpn-max-error'),
        usageLimit: document.getElementById('cpn-limit-error'),
        startsAt: document.getElementById('cpn-starts-error'),
        expiresAt: document.getElementById('cpn-expires-error')
    };

    let coupons = [];
    let editingCoupon = null;

    const clearAllFieldErrors = () => {
        modalAlert?.classList.add('hidden');
        for (const [k, errEl] of Object.entries(errEls)) {
            clearFieldError(inputs[k], errEl);
        }
    };

    const openModal = (coupon = null) => {
        editingCoupon = coupon;
        clearAllFieldErrors();

        if (modalTitle) modalTitle.textContent = coupon ? `Edit Coupon (${coupon.code})` : 'Add Coupon';

        if (coupon) {
            inputs.code.value = coupon.code ?? '';
            inputs.discountType.value = coupon.discountType ?? 'Percentage';
            inputs.discountValue.value = String(coupon.discountValue ?? '');
            inputs.minOrderAmount.value = String(coupon.minOrderAmount ?? 0);
            inputs.maxDiscountAmount.value = coupon.maxDiscountAmount !== null && coupon.maxDiscountAmount !== undefined ? String(coupon.maxDiscountAmount) : '';
            inputs.usageLimit.value = coupon.usageLimit !== null && coupon.usageLimit !== undefined ? String(coupon.usageLimit) : '';
            inputs.startsAt.value = toDateTimeLocalInput(coupon.startsAt);
            inputs.expiresAt.value = toDateTimeLocalInput(coupon.expiresAt);
            inputs.isActive.checked = Boolean(coupon.isActive);
        } else {
            form?.reset();
            inputs.discountType.value = 'Percentage';
            inputs.minOrderAmount.value = '0';
            inputs.isActive.checked = true;
            const now = new Date();
            const nextMonth = new Date(now.getTime() + 30 * 24 * 60 * 60 * 1000);
            inputs.startsAt.value = toDateTimeLocalInput(now.toISOString());
            inputs.expiresAt.value = toDateTimeLocalInput(nextMonth.toISOString());
        }

        backdrop?.classList.remove('hidden');
        inputs.code?.focus();
    };

    const closeModal = () => {
        editingCoupon = null;
        backdrop?.classList.add('hidden');
        form?.reset();
    };

    const renderTable = () => {
        if (!tableWrap) return;
        const filtered = filterCoupons(coupons, {
            searchCode: filterCodeInput?.value ?? '',
            statusFilter: filterStatusSelect?.value ?? 'all'
        });

        if (countLabel) {
            countLabel.textContent = `${filtered.length} ${filtered.length === 1 ? 'coupon' : 'coupons'}`;
        }

        tableWrap.replaceChildren();
        if (filtered.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'card-body text-sm text-muted';
            empty.textContent = 'No coupons match your filter.';
            tableWrap.appendChild(empty);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const trHead = document.createElement('tr');
        for (const [hdr, isNum] of [
            ['Code', false],
            ['Discount', false],
            ['Min Order', true],
            ['Max Cap', true],
            ['Valid Window', false],
            ['Limit', true],
            ['Status', false],
            ['Actions', true]
        ]) {
            const th = document.createElement('th');
            th.scope = 'col';
            if (isNum) th.className = 'is-numeric';
            th.textContent = hdr;
            trHead.appendChild(th);
        }
        thead.appendChild(trHead);

        const tbody = document.createElement('tbody');
        for (const c of filtered) {
            const tr = document.createElement('tr');

            const codeTd = document.createElement('td');
            const codeBadge = document.createElement('span');
            codeBadge.className = 'order-number-code';
            codeBadge.style.fontFamily = 'var(--font-mono)';
            codeBadge.style.fontWeight = '700';
            codeBadge.textContent = c.code;
            codeTd.appendChild(codeBadge);

            const discTd = document.createElement('td');
            discTd.textContent =
                c.discountType === 'Percentage'
                    ? `${Number(c.discountValue)}%`
                    : formatCurrency(c.discountValue);

            const minTd = document.createElement('td');
            minTd.className = 'is-numeric';
            minTd.textContent = formatCurrency(c.minOrderAmount);

            const maxTd = document.createElement('td');
            maxTd.className = 'is-numeric';
            maxTd.textContent = c.maxDiscountAmount !== null && c.maxDiscountAmount !== undefined
                ? formatCurrency(c.maxDiscountAmount)
                : '\u2014';

            const windowTd = document.createElement('td');
            windowTd.className = 'text-xs';
            windowTd.textContent = `${formatDateTime(c.startsAt)} \u2192 ${formatDateTime(c.expiresAt)}`;

            const limitTd = document.createElement('td');
            limitTd.className = 'is-numeric';
            limitTd.textContent = c.usageLimit !== null && c.usageLimit !== undefined ? String(c.usageLimit) : '\u221E';

            const statusInfo = getCouponStatusInfo(c);
            const statusTd = document.createElement('td');
            const stBadge = document.createElement('span');
            stBadge.className = `badge ${statusInfo.badgeClass}`;
            stBadge.textContent = statusInfo.label;
            statusTd.appendChild(stBadge);

            const actionsTd = document.createElement('td');
            const wrap = document.createElement('div');
            wrap.className = 'table-actions';

            const editBtn = document.createElement('button');
            editBtn.type = 'button';
            editBtn.className = 'btn btn-outline btn-sm';
            editBtn.textContent = 'Edit';
            editBtn.addEventListener('click', () => openModal(c));

            const delBtn = document.createElement('button');
            delBtn.type = 'button';
            delBtn.className = 'btn btn-ghost btn-sm';
            delBtn.style.color = 'var(--color-danger)';
            delBtn.textContent = 'Delete';
            delBtn.addEventListener('click', async () => {
                const ok = typeof window.confirm === 'function' ? window.confirm(`Delete coupon "${c.code}"?`) : true;
                if (!ok) return;
                setButtonLoading(delBtn, true, 'Deleting...');
                try {
                    await removeCoupon(c.couponId);
                    showToast('Coupon deleted.', 'success');
                    await loadCoupons();
                } catch (err) {
                    showApiError(err, 'Unable to delete coupon.');
                } finally {
                    setButtonLoading(delBtn, false);
                }
            });

            wrap.append(editBtn, delBtn);
            actionsTd.appendChild(wrap);

            tr.append(codeTd, discTd, minTd, maxTd, windowTd, limitTd, statusTd, actionsTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        tableWrap.appendChild(table);
    };

    const loadCoupons = async () => {
        try {
            const list = await getAllCoupons();
            coupons = Array.isArray(list) ? list : [];
            renderTable();
        } catch (err) {
            showApiError(err, 'Unable to load coupons.');
        }
    };

    addBtn?.addEventListener('click', () => openModal(null));
    document.getElementById('coupon-modal-close')?.addEventListener('click', closeModal);
    document.getElementById('coupon-modal-cancel')?.addEventListener('click', closeModal);
    bindModalDismiss(backdrop, closeModal);
    filterCodeInput?.addEventListener('input', renderTable);
    filterStatusSelect?.addEventListener('change', renderTable);

    for (const [k, errEl] of Object.entries(errEls)) {
        inputs[k]?.addEventListener('input', () => {
            clearFieldError(inputs[k], errEl);
            modalAlert?.classList.add('hidden');
        });
    }

    inputs.code?.addEventListener('input', () => {
        inputs.code.value = inputs.code.value.toUpperCase();
    });

    form?.addEventListener('submit', async (event) => {
        event.preventDefault();
        clearAllFieldErrors();

        const validation = validateCouponForm({
            code: inputs.code?.value ?? '',
            discountType: inputs.discountType?.value ?? 'Percentage',
            discountValue: inputs.discountValue?.value ?? '',
            minOrderAmount: inputs.minOrderAmount?.value ?? '0',
            maxDiscountAmount: inputs.maxDiscountAmount?.value ?? '',
            usageLimit: inputs.usageLimit?.value ?? '',
            startsAt: inputs.startsAt?.value ?? '',
            expiresAt: inputs.expiresAt?.value ?? '',
            isActive: Boolean(inputs.isActive?.checked)
        });

        if (!validation.isValid) {
            for (const [k, msg] of Object.entries(validation.errors)) {
                setFieldError(inputs[k], errEls[k], msg);
            }
            return;
        }

        setButtonLoading(saveBtn, true, 'Saving...');
        try {
            if (editingCoupon) {
                await updateCoupon(editingCoupon.couponId, validation.payload);
                showToast('Coupon updated.', 'success');
            } else {
                await createCoupon(validation.payload);
                showToast('Coupon created.', 'success');
            }
            closeModal();
            await loadCoupons();
        } catch (err) {
            if (err?.status === 400) {
                const mapped = mapValidationErrors(err.errors, Object.keys(errEls));
                for (const [k, msg] of Object.entries(mapped)) {
                    setFieldError(inputs[k], errEls[k], msg);
                }
                if (Object.keys(mapped).length === 0 && modalAlert) {
                    modalAlert.textContent = err.detail || err.message || 'Validation failed.';
                    modalAlert.classList.remove('hidden');
                }
            } else if (modalAlert) {
                modalAlert.textContent = err?.detail || err?.message || 'Unable to save coupon.';
                modalAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(saveBtn, false);
        }
    });

    await loadCoupons();
}

if (typeof document !== 'undefined') {
    initAdminCouponsPage();
}
