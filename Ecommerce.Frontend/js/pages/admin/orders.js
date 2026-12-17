/**
 * Admin Orders management page controller: filter/paginate orders, inspect shipping/items,
 * perform valid OrderRepository status transitions, cancel orders, and inspect audit & inventory trails.
 */

import { initAdminPage } from '../../components/admin-layout.js';
import { renderPagination } from '../../components/pagination.js';
import { formatApiErrorMessage, showApiError, showToast } from '../../components/toast.js';
import { ROUTES } from '../../config.js';
import { getByOrderId as getInventoryByOrderId } from '../../services/inventory.service.js';
import {
    cancelAdminOrder,
    getAll as getAllOrders,
    getAuditLogs as getOrderAuditLogs,
    getById as getOrderById,
    updateStatus as updateOrderStatus
} from '../../services/orders.service.js';
import { formatCurrency, formatDateTime, getStatusBadgeClass, setButtonLoading } from '../../utils.js';
import { clearFieldError, setFieldError } from '../auth-shared.js';
import { formatShortOrderNumber, parseOrdersPageParam } from '../orders.js';
import { getInventoryTransactionBadgeClass } from './products.js';

const ADMIN_ORDERS_PAGE_SIZE = 15;

export const ADMIN_ORDER_STATUSES = Object.freeze([
    'Pending',
    'Confirmed',
    'Processing',
    'Shipped',
    'Delivered',
    'Cancelled',
    'Returned'
]);

/**
 * Exact transition map mirrored from Ecommerce.Infrastructure(DAL)/Repositories/OrderRepository.cs.
 */
export const ORDER_ALLOWED_TRANSITIONS = Object.freeze({
    Pending: Object.freeze(['Confirmed', 'Cancelled']),
    Confirmed: Object.freeze(['Processing', 'Cancelled']),
    Processing: Object.freeze(['Shipped', 'Cancelled']),
    Shipped: Object.freeze(['Delivered', 'Returned']),
    Delivered: Object.freeze(['Returned']),
    Cancelled: Object.freeze([]),
    Returned: Object.freeze([])
});

/**
 * Target statuses requiring Paid status for non-COD orders (OrderRepository.PaymentRequiredTargets).
 */
export const PAYMENT_REQUIRED_ORDER_TARGETS = Object.freeze([
    'Confirmed',
    'Processing',
    'Shipped',
    'Delivered'
]);

function normalizeOrderStatus(status) {
    if (typeof status !== 'string') return '';
    const trimmed = status.trim().toLowerCase();
    return ADMIN_ORDER_STATUSES.find((s) => s.toLowerCase() === trimmed) ?? '';
}

/**
 * Returns allowed next statuses for a given current order status.
 * @param {string | null | undefined} currentStatus
 * @returns {string[]}
 */
export function getAllowedNextOrderStatuses(currentStatus) {
    const normalized = normalizeOrderStatus(currentStatus);
    if (!normalized) return [];
    return [...(ORDER_ALLOWED_TRANSITIONS[normalized] ?? [])];
}

/**
 * Mirrors OrderRepository payment validation:
 * - COD requires Paid only for Delivered.
 * - Online methods require Paid for Confirmed, Processing, Shipped, and Delivered.
 * @param {{ paymentMethod?: string | null, paymentStatus?: string | null } | null | undefined} order
 * @param {string | null | undefined} targetStatus
 * @returns {boolean}
 */
export function doesOrderTransitionRequirePayment(order, targetStatus) {
    const normalizedTarget = normalizeOrderStatus(targetStatus);
    if (!normalizedTarget) return false;

    const isCod = String(order?.paymentMethod ?? '').trim().toLowerCase() === 'cashondelivery';
    const requiresPaid = isCod
        ? normalizedTarget === 'Delivered'
        : PAYMENT_REQUIRED_ORDER_TARGETS.includes(normalizedTarget);

    if (!requiresPaid) return false;

    return String(order?.paymentStatus ?? '').trim().toLowerCase() !== 'paid';
}

/**
 * Returns true if the order allows transitioning to Cancelled from its current status.
 * @param {{ status?: string | null } | null | undefined} order
 * @returns {boolean}
 */
export function isOrderCancellableByAdmin(order) {
    return getAllowedNextOrderStatuses(order?.status).includes('Cancelled');
}

/**
 * Parses ?status=&page= query params cleanly.
 * @param {string} [searchString]
 * @returns {{ status: string, pageNumber: number }}
 */
export function parseAdminOrdersQuery(searchString = '') {
    const params = new URLSearchParams(searchString);
    const rawStatus = params.get('status') ?? '';
    const status = normalizeOrderStatus(rawStatus);
    const pageNumber = parseOrdersPageParam(searchString);
    return { status, pageNumber };
}

function createSummaryRow(label, valueText, isStrong = false) {
    const row = document.createElement('div');
    row.className = 'flex-between';

    const labelEl = document.createElement('span');
    labelEl.className = 'text-secondary';
    labelEl.textContent = label;

    const valEl = document.createElement(isStrong ? 'strong' : 'span');
    valEl.textContent = valueText;

    row.append(labelEl, valEl);
    return row;
}

export async function initAdminOrdersPage() {
    const admin = await initAdminPage('orders');
    if (!admin) return;

    const filterWrap = document.getElementById('orders-status-filters');
    const totalBadgeEl = document.getElementById('orders-total-badge');
    const refreshBtn = document.getElementById('orders-refresh-btn');
    const pageErrorEl = document.getElementById('orders-page-error');
    const tableWrap = document.getElementById('orders-table-wrap');
    const paginationEl = document.getElementById('orders-pagination');

    // Modal DOM
    const modalBackdrop = document.getElementById('order-modal-backdrop');
    const omTitle = document.getElementById('om-title');
    const omClose = document.getElementById('om-close');
    const omDone = document.getElementById('om-done');
    const omAlert = document.getElementById('om-alert');
    const omOverviewLoading = document.getElementById('om-overview-loading');
    const omOverviewContent = document.getElementById('om-overview-content');

    const omStatusBadge = document.getElementById('om-status-badge');
    const omPaymentStatusBadge = document.getElementById('om-payment-status-badge');
    const omPaymentMethodBadge = document.getElementById('om-payment-method-badge');
    const omCreatedAt = document.getElementById('om-created-at');
    const omShippingSummary = document.getElementById('om-shipping-summary');
    const omFinancialSummary = document.getElementById('om-financial-summary');
    const omItemsWrap = document.getElementById('om-items-wrap');

    const omStatusForm = document.getElementById('om-status-form');
    const omTransitionHint = document.getElementById('om-transition-hint');
    const omNewStatusSelect = document.getElementById('om-new-status');
    const omNewStatusError = document.getElementById('om-new-status-error');
    const omReasonInput = document.getElementById('om-reason');
    const omReasonError = document.getElementById('om-reason-error');
    const omUpdateSubmitBtn = document.getElementById('om-update-submit');

    const omCancelSection = document.getElementById('om-cancel-section');
    const omCancelToggleBtn = document.getElementById('om-cancel-toggle');
    const omCancelConfirmBox = document.getElementById('om-cancel-confirm-box');
    const omCancelReasonInput = document.getElementById('om-cancel-reason');
    const omCancelConfirmBtn = document.getElementById('om-cancel-confirm-btn');
    const omCancelAbortBtn = document.getElementById('om-cancel-abort-btn');

    const omTabAudit = document.getElementById('om-tab-audit');
    const omTabInventory = document.getElementById('om-tab-inventory');
    const omPanelAudit = document.getElementById('om-panel-audit');
    const omPanelInventory = document.getElementById('om-panel-inventory');
    const omAuditList = document.getElementById('om-audit-list');
    const omInventoryWrap = document.getElementById('om-inventory-wrap');

    let queryState = parseAdminOrdersQuery(window.location.search);
    let activeOrder = null;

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

    const setModalAlert = (message) => {
        if (!omAlert) return;
        if (!message) {
            omAlert.classList.add('hidden');
            omAlert.textContent = '';
            return;
        }
        omAlert.classList.remove('hidden');
        omAlert.textContent = message;
    };

    const renderFilterPills = () => {
        if (!filterWrap) return;
        filterWrap.replaceChildren();

        const options = [{ label: 'All', value: '' }, ...ADMIN_ORDER_STATUSES.map((s) => ({ label: s, value: s }))];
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
                loadOrders();
            });
            filterWrap.appendChild(btn);
        }
    };

    const switchModalTab = (tab) => {
        const isAudit = tab === 'audit';
        omTabAudit.classList.toggle('active', isAudit);
        omTabInventory.classList.toggle('active', !isAudit);
        omTabAudit.setAttribute('aria-selected', String(isAudit));
        omTabInventory.setAttribute('aria-selected', String(!isAudit));
        omPanelAudit.classList.toggle('hidden', !isAudit);
        omPanelInventory.classList.toggle('hidden', isAudit);
    };

    const closeModal = () => {
        modalBackdrop.classList.add('hidden');
        activeOrder = null;
        setModalAlert(null);
    };

    const updateTransitionHint = () => {
        if (!activeOrder || !omTransitionHint) return;
        const target = omNewStatusSelect.value;

        if (!target) {
            omTransitionHint.className = 'alert alert-info';
            omTransitionHint.textContent = `Order is in terminal status "${activeOrder.status}". No further status transitions are allowed.`;
            return;
        }

        if (target === 'Cancelled') {
            const paySt = String(activeOrder.paymentStatus ?? '').trim().toLowerCase();
            if (paySt === 'paid' || paySt === 'partiallyrefunded') {
                omTransitionHint.className = 'alert alert-warning';
                omTransitionHint.textContent = 'This order is Paid. Issue a refund in Admin Payments before cancelling.';
                return;
            }
            omTransitionHint.className = 'alert alert-info';
            omTransitionHint.textContent = 'Cancelling restores item stock and cancels any pending payment attempts.';
            return;
        }

        if (target === 'Returned') {
            omTransitionHint.className = 'alert alert-warning';
            omTransitionHint.textContent = 'Marking Returned restores item stock automatically. Refunding the customer remains a separate action in Payments.';
            return;
        }

        if (doesOrderTransitionRequirePayment(activeOrder, target)) {
            const isCod = String(activeOrder.paymentMethod ?? '').trim().toLowerCase() === 'cashondelivery';
            omTransitionHint.className = 'alert alert-warning';
            omTransitionHint.textContent = isCod
                ? `COD order payment is still "${activeOrder.paymentStatus}". Collect COD payment before marking Delivered.`
                : `Payment status is "${activeOrder.paymentStatus}". Online payment must be Paid before transitioning to ${target}.`;
            return;
        }

        omTransitionHint.className = 'hidden';
        omTransitionHint.textContent = '';
    };

    const renderAuditLogs = (logs) => {
        omAuditList.replaceChildren();
        if (!Array.isArray(logs) || logs.length === 0) {
            const p = document.createElement('p');
            p.className = 'text-sm text-secondary';
            p.textContent = 'No status audit log entries recorded for this order.';
            omAuditList.appendChild(p);
            return;
        }

        for (const entry of logs) {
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
            if (entry.adminUserId) {
                actorBadge.textContent = `Admin #${entry.adminUserId}`;
            } else if (entry.customerUserId) {
                actorBadge.textContent = `Customer #${entry.customerUserId}`;
            } else {
                actorBadge.textContent = 'System';
            }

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
            omAuditList.appendChild(card);
        }
    };

    const renderInventoryMovements = (txList) => {
        omInventoryWrap.replaceChildren();
        if (!Array.isArray(txList) || txList.length === 0) {
            const p = document.createElement('p');
            p.className = 'text-sm text-secondary';
            p.style.padding = 'var(--space-3)';
            p.textContent = 'No inventory transactions linked to this order.';
            omInventoryWrap.appendChild(p);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const hr = document.createElement('tr');
        for (const h of ['Type', 'Product ID', 'Qty Change', 'Notes', 'Date']) {
            const th = document.createElement('th');
            th.textContent = h;
            if (h === 'Qty Change') th.className = 'is-numeric';
            hr.appendChild(th);
        }
        thead.appendChild(hr);

        const tbody = document.createElement('tbody');
        for (const tx of txList) {
            const tr = document.createElement('tr');

            const typeTd = document.createElement('td');
            const badge = document.createElement('span');
            badge.className = `badge ${getInventoryTransactionBadgeClass(tx.transactionType)}`;
            badge.textContent = tx.transactionType;
            typeTd.appendChild(badge);

            const prodTd = document.createElement('td');
            prodTd.textContent = `#${tx.productId}`;

            const qtyTd = document.createElement('td');
            qtyTd.className = 'is-numeric';
            const qty = Number(tx.quantityChange ?? 0);
            qtyTd.textContent = qty > 0 ? `+${qty}` : String(qty);

            const notesTd = document.createElement('td');
            notesTd.className = 'text-sm text-secondary';
            notesTd.textContent = tx.notes || '-';

            const dateTd = document.createElement('td');
            dateTd.className = 'text-xs text-muted';
            dateTd.textContent = formatDateTime(tx.createdAt);

            tr.append(typeTd, prodTd, qtyTd, notesTd, dateTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        omInventoryWrap.appendChild(table);
    };

    const renderOrderModalContent = (order, auditLogs, inventoryTxs) => {
        activeOrder = order;
        omTitle.textContent = `Manage Order ${formatShortOrderNumber(order.orderNumber)} (#${order.orderId})`;

        omStatusBadge.className = `badge ${getStatusBadgeClass(order.status)}`;
        omStatusBadge.textContent = `Status: ${order.status}`;

        omPaymentStatusBadge.className = `badge ${getStatusBadgeClass(order.paymentStatus)}`;
        omPaymentStatusBadge.textContent = `Payment: ${order.paymentStatus}`;

        omPaymentMethodBadge.textContent = order.paymentMethod || '-';
        omCreatedAt.textContent = `Placed ${formatDateTime(order.createdAt)}`;

        omShippingSummary.replaceChildren(
            createSummaryRow('Recipient', `${order.shippingFullName || '-'} (User #${order.userId})`),
            createSummaryRow('Phone', order.shippingPhone || '-'),
            createSummaryRow('City', order.shippingCity || '-'),
            createSummaryRow('Street', order.shippingStreet || '-'),
            createSummaryRow('Building Details', order.shippingBuildingDetails || '-')
        );

        omFinancialSummary.replaceChildren(
            createSummaryRow('Subtotal', formatCurrency(order.subtotal)),
            createSummaryRow('Discount', Number(order.discountAmount) > 0 ? `-${formatCurrency(order.discountAmount)}` : formatCurrency(0)),
            createSummaryRow('Shipping', formatCurrency(order.shippingCost)),
            createSummaryRow('Total Amount', formatCurrency(order.totalAmount), true)
        );

        // Items table
        omItemsWrap.replaceChildren();
        const itemsTable = document.createElement('table');
        itemsTable.className = 'table';
        const iHead = document.createElement('thead');
        const iHeadRow = document.createElement('tr');
        for (const h of ['Product', 'SKU', 'Unit Price', 'Qty', 'Line Total']) {
            const th = document.createElement('th');
            th.textContent = h;
            if (h === 'Unit Price' || h === 'Qty' || h === 'Line Total') th.className = 'is-numeric';
            iHeadRow.appendChild(th);
        }
        iHead.appendChild(iHeadRow);

        const iBody = document.createElement('tbody');
        for (const item of order.items ?? []) {
            const tr = document.createElement('tr');

            const nameTd = document.createElement('td');
            const link = document.createElement('a');
            link.href = `${ROUTES.PRODUCT_DETAILS}?id=${encodeURIComponent(item.productId)}`;
            link.textContent = item.productName || `Product #${item.productId}`;
            nameTd.appendChild(link);

            const skuTd = document.createElement('td');
            skuTd.className = 'text-xs text-muted';
            skuTd.textContent = item.sku || '-';

            const unitTd = document.createElement('td');
            unitTd.className = 'is-numeric';
            unitTd.textContent = formatCurrency(item.unitPrice);

            const qtyTd = document.createElement('td');
            qtyTd.className = 'is-numeric';
            qtyTd.textContent = String(item.quantity ?? 0);

            const lineTd = document.createElement('td');
            lineTd.className = 'is-numeric';
            lineTd.textContent = formatCurrency(item.lineTotal);

            tr.append(nameTd, skuTd, unitTd, qtyTd, lineTd);
            iBody.appendChild(tr);
        }
        itemsTable.append(iHead, iBody);
        omItemsWrap.appendChild(itemsTable);

        // Status dropdown
        const allowedNext = getAllowedNextOrderStatuses(order.status);
        omNewStatusSelect.replaceChildren();
        clearFieldError(omNewStatusSelect, omNewStatusError);
        clearFieldError(omReasonInput, omReasonError);
        omReasonInput.value = '';

        if (allowedNext.length === 0) {
            const opt = document.createElement('option');
            opt.value = '';
            opt.textContent = 'No further transitions available';
            omNewStatusSelect.appendChild(opt);
            omNewStatusSelect.disabled = true;
            omReasonInput.disabled = true;
            omUpdateSubmitBtn.disabled = true;
        } else {
            for (const nextStatus of allowedNext) {
                const opt = document.createElement('option');
                opt.value = nextStatus;
                opt.textContent = nextStatus;
                omNewStatusSelect.appendChild(opt);
            }
            omNewStatusSelect.disabled = false;
            omReasonInput.disabled = false;
            omUpdateSubmitBtn.disabled = false;
        }

        // Cancel section
        const cancellable = isOrderCancellableByAdmin(order);
        omCancelSection.classList.toggle('hidden', !cancellable);
        omCancelConfirmBox.classList.add('hidden');
        omCancelReasonInput.value = '';

        updateTransitionHint();
        renderAuditLogs(auditLogs);
        renderInventoryMovements(inventoryTxs);
    };

    const openOrderModal = async (orderId) => {
        setModalAlert(null);
        omTitle.textContent = `Manage Order #${orderId}`;
        omOverviewLoading.classList.remove('hidden');
        omOverviewContent.classList.add('hidden');
        switchModalTab('audit');
        modalBackdrop.classList.remove('hidden');

        try {
            const [order, logs, inv] = await Promise.all([
                getOrderById(orderId),
                getOrderAuditLogs(orderId),
                getInventoryByOrderId(orderId)
            ]);
            renderOrderModalContent(order, logs, inv);
            omOverviewLoading.classList.add('hidden');
            omOverviewContent.classList.remove('hidden');
        } catch (err) {
            omOverviewLoading.classList.add('hidden');
            setModalAlert(formatApiErrorMessage(err, 'Unable to load order details.'));
        }
    };

    const renderOrdersTable = (items) => {
        tableWrap.replaceChildren();
        if (!Array.isArray(items) || items.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'empty-state';
            empty.style.border = '0';
            const title = document.createElement('h3');
            title.className = 'empty-state-title';
            title.textContent = queryState.status ? `No ${queryState.status} orders found` : 'No orders found';
            empty.appendChild(title);
            tableWrap.appendChild(empty);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const hr = document.createElement('tr');
        for (const h of ['Order', 'Customer / Shipping', 'Created', 'Status', 'Payment', 'Method', 'Total', 'Actions']) {
            const th = document.createElement('th');
            th.textContent = h;
            if (h === 'Total') th.className = 'is-numeric';
            hr.appendChild(th);
        }
        thead.appendChild(hr);

        const tbody = document.createElement('tbody');
        for (const order of items) {
            const tr = document.createElement('tr');

            const idTd = document.createElement('td');
            const numStrong = document.createElement('strong');
            numStrong.textContent = formatShortOrderNumber(order.orderNumber);
            const idSub = document.createElement('div');
            idSub.className = 'text-xs text-muted';
            idSub.textContent = `ID #${order.orderId}`;
            idTd.append(numStrong, idSub);

            const custTd = document.createElement('td');
            const custName = document.createElement('div');
            custName.textContent = order.shippingFullName || `User #${order.userId}`;
            const custCity = document.createElement('div');
            custCity.className = 'text-xs text-muted';
            custCity.textContent = order.shippingCity || '';
            custTd.append(custName, custCity);

            const dateTd = document.createElement('td');
            dateTd.className = 'text-sm text-secondary';
            dateTd.textContent = formatDateTime(order.createdAt);

            const statusTd = document.createElement('td');
            const stBadge = document.createElement('span');
            stBadge.className = `badge ${getStatusBadgeClass(order.status)}`;
            stBadge.textContent = order.status;
            statusTd.appendChild(stBadge);

            const payTd = document.createElement('td');
            const pBadge = document.createElement('span');
            pBadge.className = `badge ${getStatusBadgeClass(order.paymentStatus)}`;
            pBadge.textContent = order.paymentStatus;
            payTd.appendChild(pBadge);

            const methodTd = document.createElement('td');
            const mBadge = document.createElement('span');
            mBadge.className = 'badge badge-neutral';
            mBadge.textContent = order.paymentMethod || '-';
            methodTd.appendChild(mBadge);

            const totalTd = document.createElement('td');
            totalTd.className = 'is-numeric';
            totalTd.textContent = formatCurrency(order.totalAmount);

            const actTd = document.createElement('td');
            actTd.className = 'table-actions';
            const manageBtn = document.createElement('button');
            manageBtn.type = 'button';
            manageBtn.className = 'btn btn-secondary btn-sm';
            manageBtn.textContent = 'Manage';
            manageBtn.addEventListener('click', () => openOrderModal(order.orderId));
            actTd.appendChild(manageBtn);

            tr.append(idTd, custTd, dateTd, statusTd, payTd, methodTd, totalTd, actTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        tableWrap.appendChild(table);
    };

    const loadOrders = async () => {
        setPageError(null);
        try {
            const paged = await getAllOrders({
                status: queryState.status || null,
                pageNumber: queryState.pageNumber,
                pageSize: ADMIN_ORDERS_PAGE_SIZE
            });
            totalBadgeEl.textContent = `${paged.totalCount ?? 0} orders`;
            renderOrdersTable(paged.items ?? []);
            renderPagination(paginationEl, paged, (targetPage) => {
                queryState = { ...queryState, pageNumber: targetPage };
                syncUrl(queryState.status, queryState.pageNumber);
                loadOrders();
                window.scrollTo?.({ top: 0, behavior: 'smooth' });
            });
        } catch (err) {
            tableWrap.replaceChildren();
            paginationEl?.classList.add('hidden');
            setPageError(formatApiErrorMessage(err, 'Unable to load orders.'));
        }
    };

    omNewStatusSelect.addEventListener('change', () => {
        clearFieldError(omNewStatusSelect, omNewStatusError);
        updateTransitionHint();
    });

    omReasonInput.addEventListener('input', () => clearFieldError(omReasonInput, omReasonError));

    omStatusForm.addEventListener('submit', async (event) => {
        event.preventDefault();
        if (!activeOrder) return;
        setModalAlert(null);

        const newStatus = omNewStatusSelect.value;
        const reason = omReasonInput.value.trim();

        let hasErr = false;
        if (!newStatus) {
            setFieldError(omNewStatusSelect, omNewStatusError, 'Select a valid next status.');
            hasErr = true;
        }
        if (!reason) {
            setFieldError(omReasonInput, omReasonError, 'Reason is required.');
            hasErr = true;
        } else if (reason.length > 500) {
            setFieldError(omReasonInput, omReasonError, 'Reason cannot exceed 500 characters.');
            hasErr = true;
        }
        if (hasErr) return;

        setButtonLoading(omUpdateSubmitBtn, true, 'Updating...');
        try {
            await updateOrderStatus(activeOrder.orderId, { newStatus, reason });
            showToast(`Order #${activeOrder.orderId} updated to ${newStatus}.`, 'success');
            await Promise.all([openOrderModal(activeOrder.orderId), loadOrders()]);
        } catch (err) {
            setModalAlert(formatApiErrorMessage(err, 'Could not update order status.'));
            showApiError(err, 'Could not update order status.');
        } finally {
            setButtonLoading(omUpdateSubmitBtn, false);
        }
    });

    omCancelToggleBtn.addEventListener('click', () => {
        omCancelConfirmBox.classList.remove('hidden');
    });

    omCancelAbortBtn.addEventListener('click', () => {
        omCancelConfirmBox.classList.add('hidden');
    });

    omCancelConfirmBtn.addEventListener('click', async () => {
        if (!activeOrder) return;
        setModalAlert(null);
        const customReason = omCancelReasonInput.value.trim();

        setButtonLoading(omCancelConfirmBtn, true, 'Cancelling...');
        try {
            if (customReason) {
                await updateOrderStatus(activeOrder.orderId, {
                    newStatus: 'Cancelled',
                    reason: customReason
                });
            } else {
                await cancelAdminOrder(activeOrder.orderId);
            }
            showToast(`Order #${activeOrder.orderId} cancelled.`, 'success');
            await Promise.all([openOrderModal(activeOrder.orderId), loadOrders()]);
        } catch (err) {
            setModalAlert(formatApiErrorMessage(err, 'Could not cancel order.'));
            showApiError(err, 'Could not cancel order.');
        } finally {
            setButtonLoading(omCancelConfirmBtn, false);
        }
    });

    omTabAudit.addEventListener('click', () => switchModalTab('audit'));
    omTabInventory.addEventListener('click', () => switchModalTab('inventory'));
    omClose.addEventListener('click', closeModal);
    omDone.addEventListener('click', closeModal);
    modalBackdrop.addEventListener('click', (e) => {
        if (e.target === modalBackdrop) closeModal();
    });
    document.addEventListener('keydown', (e) => {
        if (e.key === 'Escape' && !modalBackdrop.classList.contains('hidden')) {
            closeModal();
        }
    });

    refreshBtn.addEventListener('click', () => loadOrders());

    renderFilterPills();
    await loadOrders();
}

if (typeof document !== 'undefined') {
    initAdminOrdersPage();
}
