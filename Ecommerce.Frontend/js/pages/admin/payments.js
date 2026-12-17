/**
 * Admin Payments management page controller: filter/paginate payments, collect COD payments,
 * issue online refunds, perform valid manual status updates, and inspect audit trails.
 */

import { initAdminPage } from '../../components/admin-layout.js';
import { renderPagination } from '../../components/pagination.js';
import { formatApiErrorMessage, showApiError, showToast } from '../../components/toast.js';
import {
    collectCod,
    getAll as getAllPayments,
    getAuditLogs as getPaymentAuditLogs,
    refund as refundPayment,
    updateStatus as updatePaymentStatus
} from '../../services/payments.service.js';
import { formatCurrency, formatDateTime, getStatusBadgeClass, setButtonLoading } from '../../utils.js';
import { clearFieldError, setFieldError } from '../auth-shared.js';
import { parseOrdersPageParam } from '../orders.js';

const ADMIN_PAYMENTS_PAGE_SIZE = 15;

export const ADMIN_PAYMENT_STATUSES = Object.freeze([
    'Pending',
    'Succeeded',
    'Failed',
    'Cancelled',
    'Refunded'
]);

/**
 * Exact transition map mirrored from Ecommerce.Infrastructure(DAL)/Repositories/PaymentRepository.cs.
 */
export const PAYMENT_ALLOWED_TRANSITIONS = Object.freeze({
    Pending: Object.freeze(['Succeeded', 'Failed', 'Cancelled']),
    Failed: Object.freeze(['Cancelled']),
    Succeeded: Object.freeze(['Refunded']),
    Cancelled: Object.freeze([]),
    Refunded: Object.freeze([])
});

function normalizePaymentStatus(status) {
    if (typeof status !== 'string') return '';
    const trimmed = status.trim().toLowerCase();
    return ADMIN_PAYMENT_STATUSES.find((s) => s.toLowerCase() === trimmed) ?? '';
}

/**
 * Returns valid next payment statuses per PaymentRepository.AllowedTransitions.
 * @param {string | null | undefined} currentStatus
 * @returns {string[]}
 */
export function getAllowedNextPaymentStatuses(currentStatus) {
    const normalized = normalizePaymentStatus(currentStatus);
    if (!normalized) return [];
    return [...(PAYMENT_ALLOWED_TRANSITIONS[normalized] ?? [])];
}

/**
 * Returns true if the payment uses CashOnDelivery provider.
 * @param {{ provider?: string | null } | null | undefined} payment
 * @returns {boolean}
 */
export function isCodPayment(payment) {
    const provider = String(payment?.provider ?? '').trim().toLowerCase();
    return provider === 'cashondelivery' || provider === 'cod';
}

/**
 * Returns true when COD collection endpoint is eligible (COD provider in Pending status).
 * @param {{ provider?: string | null, status?: string | null } | null | undefined} payment
 * @returns {boolean}
 */
export function canCollectCod(payment) {
    if (!isCodPayment(payment)) return false;
    return normalizePaymentStatus(payment?.status) === 'Pending';
}

/**
 * Returns true when online refund endpoint is eligible (Succeeded status + non-empty providerReference).
 * COD payments have no providerReference and use offline manual Refunded status update instead.
 * @param {{ status?: string | null, providerReference?: string | null } | null | undefined} payment
 * @returns {boolean}
 */
export function canRefundOnlinePayment(payment) {
    if (normalizePaymentStatus(payment?.status) !== 'Succeeded') return false;
    return typeof payment?.providerReference === 'string' && payment.providerReference.trim().length > 0;
}

/**
 * Parses ?status=&page= query params cleanly.
 * @param {string} [searchString]
 * @returns {{ status: string, pageNumber: number }}
 */
export function parseAdminPaymentsQuery(searchString = '') {
    const params = new URLSearchParams(searchString);
    const rawStatus = params.get('status') ?? '';
    const status = normalizePaymentStatus(rawStatus);
    const pageNumber = parseOrdersPageParam(searchString);
    return { status, pageNumber };
}

function createInfoRow(label, valueText, isStrong = false) {
    const row = document.createElement('div');
    row.className = 'flex-between';
    row.style.gap = 'var(--space-2)';

    const labelEl = document.createElement('span');
    labelEl.className = 'text-secondary';
    labelEl.textContent = label;

    const valEl = document.createElement(isStrong ? 'strong' : 'span');
    valEl.textContent = valueText;

    row.append(labelEl, valEl);
    return row;
}

export async function initAdminPaymentsPage() {
    const admin = await initAdminPage('payments');
    if (!admin) return;

    const filterWrap = document.getElementById('pay-status-filters');
    const totalBadgeEl = document.getElementById('pay-total-badge');
    const refreshBtn = document.getElementById('pay-refresh-btn');
    const pageErrorEl = document.getElementById('pay-page-error');
    const tableWrap = document.getElementById('pay-table-wrap');
    const paginationEl = document.getElementById('pay-pagination');

    // Drawer DOM
    const drawerBackdrop = document.getElementById('pay-drawer-backdrop');
    const pmTitle = document.getElementById('pm-title');
    const pmClose = document.getElementById('pm-close');
    const pmDone = document.getElementById('pm-done');
    const pmAlert = document.getElementById('pm-alert');
    const pmProviderBadge = document.getElementById('pm-provider-badge');
    const pmStatusBadge = document.getElementById('pm-status-badge');
    const pmSummaryRows = document.getElementById('pm-summary-rows');

    const pmCodSection = document.getElementById('pm-cod-section');
    const pmCodForm = document.getElementById('pm-cod-form');
    const pmCodRef = document.getElementById('pm-cod-ref');
    const pmCodReason = document.getElementById('pm-cod-reason');
    const pmCodReasonError = document.getElementById('pm-cod-reason-error');
    const pmCodStartBtn = document.getElementById('pm-cod-start-btn');
    const pmCodConfirmRow = document.getElementById('pm-cod-confirm-row');
    const pmCodConfirmBtn = document.getElementById('pm-cod-confirm-btn');
    const pmCodCancelBtn = document.getElementById('pm-cod-cancel-btn');

    const pmRefundSection = document.getElementById('pm-refund-section');
    const pmRefundForm = document.getElementById('pm-refund-form');
    const pmRefundReason = document.getElementById('pm-refund-reason');
    const pmRefundReasonError = document.getElementById('pm-refund-reason-error');
    const pmRefundStartBtn = document.getElementById('pm-refund-start-btn');
    const pmRefundConfirmRow = document.getElementById('pm-refund-confirm-row');
    const pmRefundConfirmBtn = document.getElementById('pm-refund-confirm-btn');
    const pmRefundCancelBtn = document.getElementById('pm-refund-cancel-btn');

    const pmManualHint = document.getElementById('pm-manual-hint');
    const pmStatusForm = document.getElementById('pm-status-form');
    const pmNewStatusSelect = document.getElementById('pm-new-status');
    const pmNewStatusError = document.getElementById('pm-new-status-error');
    const pmTxRef = document.getElementById('pm-tx-ref');
    const pmStatusReason = document.getElementById('pm-status-reason');
    const pmStatusReasonError = document.getElementById('pm-status-reason-error');
    const pmStatusSubmitBtn = document.getElementById('pm-status-submit');

    const pmAuditCount = document.getElementById('pm-audit-count');
    const pmAuditList = document.getElementById('pm-audit-list');

    let queryState = parseAdminPaymentsQuery(window.location.search);
    let currentItems = [];
    let activePayment = null;

    const syncUrl = (status, page) => {
        const params = new URLSearchParams();
        if (status) params.set('status', status);
        if (page > 1) params.set('page', String(page));
        const qs = params.toString();
        const url = qs ? `${window.location.pathname}?${qs}` : window.location.pathname;
        window.history.replaceState(null, '', url);
    };

    const setPageError = (message) => {
        if (!pageErrorEl) return;
        if (!message) {
            pageErrorEl.className = 'hidden';
            pageErrorEl.textContent = '';
            return;
        }
        pageErrorEl.className = 'alert alert-error';
        pageErrorEl.textContent = message;
    };

    const setDrawerAlert = (message) => {
        if (!pmAlert) return;
        if (!message) {
            pmAlert.classList.add('hidden');
            pmAlert.textContent = '';
            return;
        }
        pmAlert.classList.remove('hidden');
        pmAlert.textContent = message;
    };

    const closeDrawer = () => {
        drawerBackdrop.classList.add('hidden');
        activePayment = null;
        setDrawerAlert(null);
    };

    const renderFilterPills = () => {
        if (!filterWrap) return;
        filterWrap.replaceChildren();

        const options = [{ label: 'All', value: '' }, ...ADMIN_PAYMENT_STATUSES.map((s) => ({ label: s, value: s }))];
        for (const opt of options) {
            const btn = document.createElement('button');
            btn.type = 'button';
            const isActive = queryState.status === opt.value;
            btn.className = isActive ? 'category-pill active' : 'category-pill';
            btn.textContent = opt.label;
            btn.setAttribute('aria-pressed', String(isActive));
            btn.addEventListener('click', () => {
                if (queryState.status === opt.value) return;
                queryState = { status: opt.value, pageNumber: 1 };
                syncUrl(queryState.status, queryState.pageNumber);
                renderFilterPills();
                loadPayments();
            });
            filterWrap.appendChild(btn);
        }
    };

    const renderAuditLogs = (logs) => {
        pmAuditList.replaceChildren();
        const entries = Array.isArray(logs) ? logs : [];
        pmAuditCount.textContent = `${entries.length} ${entries.length === 1 ? 'entry' : 'entries'}`;

        if (entries.length === 0) {
            const p = document.createElement('p');
            p.className = 'text-sm text-secondary';
            p.textContent = 'No status audit log entries recorded for this payment.';
            pmAuditList.appendChild(p);
            return;
        }

        for (const entry of entries) {
            const card = document.createElement('div');
            card.className = 'audit-entry';

            const top = document.createElement('div');
            top.className = 'flex-between';
            top.style.flexWrap = 'wrap';
            top.style.gap = 'var(--space-2)';

            const badges = document.createElement('div');
            badges.className = 'flex';
            badges.style.gap = 'var(--space-2)';

            const oldBadge = document.createElement('span');
            oldBadge.className = `badge ${getStatusBadgeClass(entry.oldStatus)}`;
            oldBadge.textContent = entry.oldStatus || '-';

            const arrow = document.createElement('span');
            arrow.className = 'text-muted';
            arrow.textContent = '\u2192';

            const newBadge = document.createElement('span');
            newBadge.className = `badge ${getStatusBadgeClass(entry.newStatus)}`;
            newBadge.textContent = entry.newStatus || '-';

            const actorBadge = document.createElement('span');
            actorBadge.className = 'badge badge-neutral';
            actorBadge.textContent = entry.adminUserId ? `Admin #${entry.adminUserId}` : 'System / Provider';

            badges.append(oldBadge, arrow, newBadge, actorBadge);

            const timeEl = document.createElement('span');
            timeEl.className = 'text-xs text-muted';
            timeEl.textContent = formatDateTime(entry.changedAt);

            top.append(badges, timeEl);

            const reasonEl = document.createElement('p');
            reasonEl.className = 'text-sm';
            reasonEl.style.margin = '0';
            reasonEl.textContent = entry.reason || 'No reason recorded.';

            card.append(top, reasonEl);

            if (entry.transactionReference) {
                const refEl = document.createElement('span');
                refEl.className = 'text-xs text-muted';
                refEl.textContent = `Ref: ${entry.transactionReference}`;
                card.appendChild(refEl);
            }

            pmAuditList.appendChild(card);
        }
    };

    const populateDrawer = async (payment, focusSection = null) => {
        activePayment = payment;
        setDrawerAlert(null);

        pmTitle.textContent = `Payment #${payment.paymentId} (Order #${payment.orderId})`;
        pmProviderBadge.textContent = payment.provider || '-';
        pmStatusBadge.className = `badge ${getStatusBadgeClass(payment.status)}`;
        pmStatusBadge.textContent = payment.status;

        pmSummaryRows.replaceChildren(
            createInfoRow('Order ID', `#${payment.orderId}`),
            createInfoRow('Amount', formatCurrency(payment.amount), true),
            createInfoRow('Provider Reference', payment.providerReference || (isCodPayment(payment) ? 'Cash (none)' : '-')),
            createInfoRow('Created At', formatDateTime(payment.createdAt)),
            createInfoRow('Paid At', payment.paidAt ? formatDateTime(payment.paidAt) : '-'),
            createInfoRow('Expires At', payment.expiresAt ? formatDateTime(payment.expiresAt) : '-')
        );

        // COD section
        const codEligible = canCollectCod(payment);
        pmCodSection.classList.toggle('hidden', !codEligible);
        pmCodRef.value = '';
        pmCodReason.value = 'Cash collected on delivery.';
        clearFieldError(pmCodReason, pmCodReasonError);
        pmCodStartBtn.classList.remove('hidden');
        pmCodConfirmRow.classList.add('hidden');

        // Online Refund section
        const refundEligible = canRefundOnlinePayment(payment);
        pmRefundSection.classList.toggle('hidden', !refundEligible);
        pmRefundReason.value = '';
        clearFieldError(pmRefundReason, pmRefundReasonError);
        pmRefundStartBtn.classList.remove('hidden');
        pmRefundConfirmRow.classList.add('hidden');

        // Manual status update section
        const allowedNext = getAllowedNextPaymentStatuses(payment.status);
        pmNewStatusSelect.replaceChildren();
        clearFieldError(pmNewStatusSelect, pmNewStatusError);
        clearFieldError(pmStatusReason, pmStatusReasonError);
        pmTxRef.value = '';
        pmStatusReason.value = '';

        if (allowedNext.length === 0) {
            const opt = document.createElement('option');
            opt.value = '';
            opt.textContent = 'No further transitions available';
            pmNewStatusSelect.appendChild(opt);
            pmNewStatusSelect.disabled = true;
            pmTxRef.disabled = true;
            pmStatusReason.disabled = true;
            pmStatusSubmitBtn.disabled = true;

            pmManualHint.className = 'alert alert-info';
            pmManualHint.textContent = `Payment is in terminal state "${payment.status}".`;
        } else {
            for (const st of allowedNext) {
                const opt = document.createElement('option');
                opt.value = st;
                opt.textContent = st;
                pmNewStatusSelect.appendChild(opt);
            }
            pmNewStatusSelect.disabled = false;
            pmTxRef.disabled = false;
            pmStatusReason.disabled = false;
            pmStatusSubmitBtn.disabled = false;

            if (isCodPayment(payment) && normalizePaymentStatus(payment.status) === 'Succeeded') {
                pmManualHint.className = 'alert alert-info';
                pmManualHint.textContent = 'Cash on Delivery payments have no online provider reference. Selecting Refunded records an offline COD refund and marks the Order Refunded.';
            } else {
                pmManualHint.className = 'hidden';
                pmManualHint.textContent = '';
            }
        }

        drawerBackdrop.classList.remove('hidden');

        if (focusSection === 'cod' && codEligible) {
            pmCodStartBtn.classList.add('hidden');
            pmCodConfirmRow.classList.remove('hidden');
        }

        pmAuditList.replaceChildren();
        const skel = document.createElement('div');
        skel.className = 'skeleton';
        skel.style.height = '84px';
        pmAuditList.appendChild(skel);

        try {
            const logs = await getPaymentAuditLogs(payment.paymentId);
            renderAuditLogs(logs);
        } catch (err) {
            pmAuditList.replaceChildren();
            setDrawerAlert(formatApiErrorMessage(err, 'Unable to load payment audit logs.'));
        }
    };

    const renderPaymentsTable = (items) => {
        tableWrap.replaceChildren();
        if (!Array.isArray(items) || items.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'empty-state';
            empty.style.border = '0';
            const title = document.createElement('h3');
            title.className = 'empty-state-title';
            title.textContent = queryState.status ? `No ${queryState.status} payments found` : 'No payments found';
            empty.appendChild(title);
            tableWrap.appendChild(empty);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const hr = document.createElement('tr');
        for (const h of ['ID', 'Order', 'Provider', 'Reference', 'Amount', 'Status', 'Paid / Expires', 'Created', 'Actions']) {
            const th = document.createElement('th');
            th.textContent = h;
            if (h === 'Amount') th.className = 'is-numeric';
            hr.appendChild(th);
        }
        thead.appendChild(hr);

        const tbody = document.createElement('tbody');
        for (const payment of items) {
            const tr = document.createElement('tr');

            const idTd = document.createElement('td');
            idTd.textContent = `#${payment.paymentId}`;

            const orderTd = document.createElement('td');
            orderTd.textContent = `Order #${payment.orderId}`;

            const provTd = document.createElement('td');
            const provBadge = document.createElement('span');
            provBadge.className = 'badge badge-neutral';
            provBadge.textContent = payment.provider || '-';
            provTd.appendChild(provBadge);

            const refTd = document.createElement('td');
            refTd.className = 'text-xs text-muted';
            refTd.textContent = payment.providerReference || (isCodPayment(payment) ? 'Cash' : '-');

            const amtTd = document.createElement('td');
            amtTd.className = 'is-numeric';
            amtTd.textContent = formatCurrency(payment.amount);

            const stTd = document.createElement('td');
            const stBadge = document.createElement('span');
            stBadge.className = `badge ${getStatusBadgeClass(payment.status)}`;
            stBadge.textContent = payment.status;
            stTd.appendChild(stBadge);

            const timeTd = document.createElement('td');
            timeTd.className = 'text-xs text-secondary';
            if (payment.paidAt) {
                timeTd.textContent = `Paid ${formatDateTime(payment.paidAt)}`;
            } else if (payment.expiresAt) {
                timeTd.textContent = `Exp ${formatDateTime(payment.expiresAt)}`;
            } else {
                timeTd.textContent = '-';
            }

            const createdTd = document.createElement('td');
            createdTd.className = 'text-xs text-muted';
            createdTd.textContent = formatDateTime(payment.createdAt);

            const actTd = document.createElement('td');
            actTd.className = 'table-actions';

            if (canCollectCod(payment)) {
                const codBtn = document.createElement('button');
                codBtn.type = 'button';
                codBtn.className = 'btn btn-primary btn-sm';
                codBtn.textContent = 'Collect COD';
                codBtn.addEventListener('click', () => populateDrawer(payment, 'cod'));
                actTd.appendChild(codBtn);
            }

            const manageBtn = document.createElement('button');
            manageBtn.type = 'button';
            manageBtn.className = 'btn btn-secondary btn-sm';
            manageBtn.textContent = 'Manage / Audit';
            manageBtn.addEventListener('click', () => populateDrawer(payment));
            actTd.appendChild(manageBtn);

            tr.append(idTd, orderTd, provTd, refTd, amtTd, stTd, timeTd, createdTd, actTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        tableWrap.appendChild(table);
    };

    const loadPayments = async () => {
        setPageError(null);
        try {
            const paged = await getAllPayments({
                status: queryState.status || null,
                pageNumber: queryState.pageNumber,
                pageSize: ADMIN_PAYMENTS_PAGE_SIZE
            });
            currentItems = Array.isArray(paged.items) ? paged.items : [];
            totalBadgeEl.textContent = `${paged.totalCount ?? 0} payments`;
            renderPaymentsTable(currentItems);
            renderPagination(paginationEl, paged, (targetPage) => {
                queryState = { ...queryState, pageNumber: targetPage };
                syncUrl(queryState.status, queryState.pageNumber);
                loadPayments();
                window.scrollTo?.({ top: 0, behavior: 'smooth' });
            });
            return currentItems;
        } catch (err) {
            currentItems = [];
            tableWrap.replaceChildren();
            paginationEl?.classList.add('hidden');
            setPageError(formatApiErrorMessage(err, 'Unable to load payments.'));
            return [];
        }
    };

    const refreshDrawerAfterMutation = async (paymentId, fallbackStatus) => {
        const items = await loadPayments();
        const refreshed = items.find((p) => p.paymentId === paymentId);
        if (refreshed) {
            await populateDrawer(refreshed);
        } else if (activePayment) {
            await populateDrawer({
                ...activePayment,
                status: fallbackStatus || activePayment.status
            });
        }
    };

    // COD events
    pmCodStartBtn.addEventListener('click', () => {
        pmCodStartBtn.classList.add('hidden');
        pmCodConfirmRow.classList.remove('hidden');
    });

    pmCodCancelBtn.addEventListener('click', () => {
        pmCodConfirmRow.classList.add('hidden');
        pmCodStartBtn.classList.remove('hidden');
    });

    pmCodReason.addEventListener('input', () => clearFieldError(pmCodReason, pmCodReasonError));

    pmCodForm.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!activePayment) return;
        setDrawerAlert(null);

        const collectionReference = pmCodRef.value.trim() || null;
        const reason = pmCodReason.value.trim();

        if (!reason) {
            setFieldError(pmCodReason, pmCodReasonError, 'Reason is required for COD collection.');
            return;
        }
        if (reason.length > 500) {
            setFieldError(pmCodReason, pmCodReasonError, 'Reason cannot exceed 500 characters.');
            return;
        }

        setButtonLoading(pmCodConfirmBtn, true, 'Collecting...');
        try {
            await collectCod(activePayment.orderId, { collectionReference, reason });
            showToast(`COD payment collected for Order #${activePayment.orderId}.`, 'success');
            await refreshDrawerAfterMutation(activePayment.paymentId, 'Succeeded');
        } catch (err) {
            setDrawerAlert(formatApiErrorMessage(err, 'Could not record COD collection.'));
            showApiError(err, 'Could not record COD collection.');
            await loadPayments();
        } finally {
            setButtonLoading(pmCodConfirmBtn, false);
        }
    });

    // Refund events
    pmRefundStartBtn.addEventListener('click', () => {
        pmRefundStartBtn.classList.add('hidden');
        pmRefundConfirmRow.classList.remove('hidden');
    });

    pmRefundCancelBtn.addEventListener('click', () => {
        pmRefundConfirmRow.classList.add('hidden');
        pmRefundStartBtn.classList.remove('hidden');
    });

    pmRefundReason.addEventListener('input', () => clearFieldError(pmRefundReason, pmRefundReasonError));

    pmRefundForm.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!activePayment) return;
        setDrawerAlert(null);

        const reason = pmRefundReason.value.trim();
        if (!reason) {
            setFieldError(pmRefundReason, pmRefundReasonError, 'Reason is required for a refund.');
            return;
        }
        if (reason.length > 500) {
            setFieldError(pmRefundReason, pmRefundReasonError, 'Reason cannot exceed 500 characters.');
            return;
        }

        setButtonLoading(pmRefundConfirmBtn, true, 'Refunding...');
        try {
            await refundPayment(activePayment.paymentId, { reason });
            showToast(`Payment #${activePayment.paymentId} refunded.`, 'success');
            await refreshDrawerAfterMutation(activePayment.paymentId, 'Refunded');
        } catch (err) {
            setDrawerAlert(formatApiErrorMessage(err, 'Could not process refund.'));
            showApiError(err, 'Could not process refund.');
            await loadPayments();
        } finally {
            setButtonLoading(pmRefundConfirmBtn, false);
        }
    });

    // Manual Status update events
    pmStatusReason.addEventListener('input', () => clearFieldError(pmStatusReason, pmStatusReasonError));
    pmNewStatusSelect.addEventListener('change', () => clearFieldError(pmNewStatusSelect, pmNewStatusError));

    pmStatusForm.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!activePayment) return;
        setDrawerAlert(null);

        const newStatus = pmNewStatusSelect.value;
        const transactionReference = pmTxRef.value.trim() || null;
        const reason = pmStatusReason.value.trim();

        let hasErr = false;
        if (!newStatus) {
            setFieldError(pmNewStatusSelect, pmNewStatusError, 'Select a valid status.');
            hasErr = true;
        }
        if (!reason) {
            setFieldError(pmStatusReason, pmStatusReasonError, 'Reason is required.');
            hasErr = true;
        } else if (reason.length > 500) {
            setFieldError(pmStatusReason, pmStatusReasonError, 'Reason cannot exceed 500 characters.');
            hasErr = true;
        }
        if (hasErr) return;

        setButtonLoading(pmStatusSubmitBtn, true, 'Updating...');
        try {
            await updatePaymentStatus(activePayment.paymentId, {
                newStatus,
                transactionReference,
                reason
            });
            showToast(`Payment #${activePayment.paymentId} updated to ${newStatus}.`, 'success');
            await refreshDrawerAfterMutation(activePayment.paymentId, newStatus);
        } catch (err) {
            setDrawerAlert(formatApiErrorMessage(err, 'Could not update payment status.'));
            showApiError(err, 'Could not update payment status.');
            await loadPayments();
        } finally {
            setButtonLoading(pmStatusSubmitBtn, false);
        }
    });

    pmClose.addEventListener('click', closeDrawer);
    pmDone.addEventListener('click', closeDrawer);
    drawerBackdrop.addEventListener('click', (e) => {
        if (e.target === drawerBackdrop) closeDrawer();
    });
    document.addEventListener('keydown', (e) => {
        if (e.key === 'Escape' && !drawerBackdrop.classList.contains('hidden')) {
            closeDrawer();
        }
    });

    refreshBtn.addEventListener('click', () => loadPayments());

    renderFilterPills();
    await loadPayments();
}

if (typeof document !== 'undefined') {
    initAdminPaymentsPage();
}
