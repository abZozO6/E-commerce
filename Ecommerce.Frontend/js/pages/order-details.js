/**
 * Order Details page controller: status timeline, shipping snapshot, line items,
 * financial breakdown, customer order cancellation, and payment initiation/retry.
 */

import { requireAuth } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { showApiError, showToast } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { refreshNavbarCartCount } from '../services/cart.service.js';
import { cancelMyOrder, getMyOrderById } from '../services/orders.service.js';
import {
    getByOrderId as getPaymentsByOrderId,
    initiateForOrder,
    retryForOrder
} from '../services/payments.service.js';
import {
    formatCurrency,
    formatDateTime,
    getQueryParam,
    getStatusBadgeClass,
    setButtonLoading
} from '../utils.js';
import { formatShortOrderNumber } from './orders.js';

const TIMELINE_STEPS = Object.freeze(['Pending', 'Confirmed', 'Processing', 'Shipped', 'Delivered']);

/**
 * Parses and validates `?id={orderId}` as a positive integer.
 * @param {string} [searchString]
 * @returns {number | null}
 */
export function parseOrderIdParam(searchString = '') {
    const params = new URLSearchParams(searchString);
    const raw = params.get('id');
    if (!raw || !/^\d+$/.test(raw.trim())) return null;
    const id = Number.parseInt(raw.trim(), 10);
    return id > 0 ? id : null;
}

/**
 * Returns true if the customer can cancel the order (Pending and not Paid).
 * @param {{ status?: string, paymentStatus?: string } | null | undefined} order
 * @returns {boolean}
 */
export function canCustomerCancelOrder(order) {
    if (!order || typeof order !== 'object') return false;
    return order.status === 'Pending' && order.paymentStatus !== 'Paid';
}

/**
 * Checks whether a payment attempt is currently Pending and unexpired.
 * @param {{ status?: string, expiresAt?: string | null } | null | undefined} payment
 * @param {number} [nowMs]
 * @returns {boolean}
 */
export function isPaymentAttemptActivePending(payment, nowMs = Date.now()) {
    if (!payment || payment.status !== 'Pending') return false;
    if (!payment.expiresAt) return true;
    const expMs = Date.parse(payment.expiresAt);
    if (Number.isNaN(expMs)) return true;
    return expMs > nowMs;
}

/**
 * Determines the customer online-payment action for an order.
 * @param {{ status?: string, paymentStatus?: string, paymentMethod?: string } | null | undefined} order
 * @param {Array<{ status?: string, expiresAt?: string | null }>} [payments]
 * @param {number} [nowMs]
 * @returns {'none' | 'initiate' | 'retry' | 'pending'}
 */
export function getOrderPaymentAction(order, payments = [], nowMs = Date.now()) {
    if (!order || typeof order !== 'object') return 'none';
    if (
        order.paymentMethod === 'CashOnDelivery' ||
        order.status !== 'Pending' ||
        order.paymentStatus === 'Paid'
    ) {
        return 'none';
    }

    if (!Array.isArray(payments) || payments.length === 0) {
        return 'initiate';
    }

    const hasActivePending = payments.some((p) => isPaymentAttemptActivePending(p, nowMs));
    return hasActivePending ? 'pending' : 'retry';
}

function renderNotFoundState(root, message = 'The requested order could not be found.') {
    root.replaceChildren();
    const empty = document.createElement('div');
    empty.className = 'empty-state';

    const title = document.createElement('h1');
    title.className = 'empty-state-title';
    title.textContent = 'Order Not Found';

    const text = document.createElement('p');
    text.className = 'empty-state-text';
    text.textContent = message;

    const back = document.createElement('a');
    back.href = ROUTES.ORDERS;
    back.className = 'btn btn-primary';
    back.textContent = 'Back to My Orders';

    empty.append(title, text, back);
    root.appendChild(empty);
}

function buildTimelineElement(order) {
    if (order.status === 'Cancelled' || order.status === 'Returned') {
        const banner = document.createElement('div');
        banner.className =
            order.status === 'Cancelled' ? 'alert alert-error' : 'alert alert-warning';
        banner.textContent =
            order.status === 'Cancelled'
                ? 'This order has been cancelled.'
                : 'This order has been returned.';
        return banner;
    }

    const timeline = document.createElement('div');
    timeline.className = 'order-timeline';
    const currentIndex = TIMELINE_STEPS.indexOf(order.status);

    TIMELINE_STEPS.forEach((stepName, idx) => {
        const stepEl = document.createElement('div');
        stepEl.className = 'timeline-step';
        if (currentIndex > idx) {
            stepEl.classList.add('is-done');
        } else if (currentIndex === idx) {
            stepEl.classList.add('is-current');
        }

        const dot = document.createElement('div');
        dot.className = 'timeline-dot';
        dot.textContent = currentIndex > idx ? '\u2713' : String(idx + 1);

        const label = document.createElement('span');
        label.textContent = stepName;

        stepEl.append(dot, label);
        timeline.appendChild(stepEl);
    });

    return timeline;
}

export async function initOrderDetailsPage() {
    const user = await requireAuth();
    if (!user) return;

    initNavbar({ activePath: ROUTES.ORDERS });
    initFooter();
    refreshNavbarCartCount();

    const root = document.getElementById('order-details-root');
    if (!root) return;

    const orderId = parseOrderIdParam(window.location.search);
    if (!orderId) {
        renderNotFoundState(root, 'No valid order ID was specified.');
        return;
    }

    let order = null;
    let payments = [];

    const fetchOrderAndPayments = async () => {
        const [orderRes, paymentsRes] = await Promise.allSettled([
            getMyOrderById(orderId, { skipAuthRedirect: true }),
            getPaymentsByOrderId(orderId, { skipAuthRedirect: true })
        ]);

        if (orderRes.status === 'rejected') {
            throw orderRes.reason;
        }
        order = orderRes.value;
        payments =
            paymentsRes.status === 'fulfilled' && Array.isArray(paymentsRes.value)
                ? paymentsRes.value
                : [];
    };

    const renderPage = () => {
        if (!order) {
            renderNotFoundState(root);
            return;
        }

        document.title = `Order ${formatShortOrderNumber(order.orderNumber)} - Ecommerce Store`;
        root.replaceChildren();

        // Top Alerts (?created=1 or ?paymentError=1)
        if (getQueryParam('created') === '1') {
            const createdBanner = document.createElement('div');
            createdBanner.className = 'alert alert-success';
            createdBanner.textContent = 'Order placed! Here are your order confirmation and payment details.';
            root.appendChild(createdBanner);
        } else if (getQueryParam('paymentError') === '1') {
            const payErrBanner = document.createElement('div');
            payErrBanner.className = 'alert alert-warning';
            payErrBanner.textContent =
                'Your order was created, but the online payment session could not be started automatically. You can initiate or retry payment below.';
            root.appendChild(payErrBanner);
        }

        // Header
        const header = document.createElement('div');
        header.className = 'flex-between';
        header.style.flexWrap = 'wrap';

        const headerLeft = document.createElement('div');
        const h1 = document.createElement('h1');
        h1.style.marginBottom = 'var(--space-1)';
        h1.textContent = `Order ${formatShortOrderNumber(order.orderNumber)}`;
        const sub = document.createElement('p');
        sub.className = 'text-sm text-muted';
        sub.style.margin = '0';
        sub.textContent = `Reference: ${order.orderNumber} \u2022 Placed ${formatDateTime(order.createdAt)}`;
        headerLeft.append(h1, sub);

        const headerBadges = document.createElement('div');
        headerBadges.className = 'flex';
        const orderBadge = document.createElement('span');
        orderBadge.className = `badge ${getStatusBadgeClass(order.status)}`;
        orderBadge.textContent = `Order: ${order.status}`;
        const payBadge = document.createElement('span');
        payBadge.className = `badge ${getStatusBadgeClass(order.paymentStatus)}`;
        payBadge.textContent = `Payment: ${order.paymentStatus}`;
        const backBtn = document.createElement('a');
        backBtn.href = ROUTES.ORDERS;
        backBtn.className = 'btn btn-outline btn-sm';
        backBtn.textContent = 'All Orders';
        headerBadges.append(orderBadge, payBadge, backBtn);

        header.append(headerLeft, headerBadges);
        root.appendChild(header);

        // Timeline Stepper
        root.appendChild(buildTimelineElement(order));

        // 2-Column Content
        const grid = document.createElement('div');
        grid.className = 'order-details-grid';

        // Left Column: Items Table + Payment Attempts
        const leftCol = document.createElement('div');
        leftCol.className = 'stack';

        const itemsCard = document.createElement('div');
        itemsCard.className = 'card';
        const itemsHdr = document.createElement('div');
        itemsHdr.className = 'card-header';
        const itemsTitle = document.createElement('h2');
        itemsTitle.style.margin = '0';
        itemsTitle.textContent = 'Order Items';
        itemsHdr.appendChild(itemsTitle);

        const tableWrap = document.createElement('div');
        tableWrap.className = 'table-wrapper';
        tableWrap.style.border = '0';
        tableWrap.style.borderRadius = '0';
        tableWrap.style.boxShadow = 'none';

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const trHead = document.createElement('tr');
        for (const [colName, isNum] of [
            ['Product', false],
            ['SKU', false],
            ['Unit Price', true],
            ['Qty', true],
            ['Line Total', true]
        ]) {
            const th = document.createElement('th');
            th.scope = 'col';
            if (isNum) th.className = 'is-numeric';
            th.textContent = colName;
            trHead.appendChild(th);
        }
        thead.appendChild(trHead);

        const tbody = document.createElement('tbody');
        for (const item of order.items ?? []) {
            const tr = document.createElement('tr');

            const nameTd = document.createElement('td');
            const prodLink = document.createElement('a');
            prodLink.href = `${ROUTES.PRODUCT_DETAILS}?id=${encodeURIComponent(String(item.productId))}`;
            prodLink.style.fontWeight = '600';
            prodLink.textContent = item.productName;
            nameTd.appendChild(prodLink);

            const skuTd = document.createElement('td');
            skuTd.className = 'text-muted';
            skuTd.textContent = item.sku || '-';

            const unitTd = document.createElement('td');
            unitTd.className = 'is-numeric';
            unitTd.textContent = formatCurrency(item.unitPrice);

            const qtyTd = document.createElement('td');
            qtyTd.className = 'is-numeric';
            qtyTd.textContent = String(item.quantity);

            const lineTd = document.createElement('td');
            lineTd.className = 'is-numeric';
            const strong = document.createElement('strong');
            strong.textContent = formatCurrency(item.lineTotal);
            lineTd.appendChild(strong);

            tr.append(nameTd, skuTd, unitTd, qtyTd, lineTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        tableWrap.appendChild(table);
        itemsCard.append(itemsHdr, tableWrap);
        leftCol.appendChild(itemsCard);

        // Payment Attempts Card (shown for online payment methods or when records exist)
        if (order.paymentMethod !== 'CashOnDelivery' || payments.length > 0) {
            const payCard = document.createElement('div');
            payCard.className = 'card';
            const payHdr = document.createElement('div');
            payHdr.className = 'card-header';
            const payTitle = document.createElement('h2');
            payTitle.style.margin = '0';
            payTitle.textContent = 'Payment Attempts';
            payHdr.appendChild(payTitle);

            const payBody = document.createElement('div');
            payBody.className = 'card-body payment-attempts-list';

            let savedSession = null;
            try {
                const rawSession = globalThis.sessionStorage?.getItem(`ecommerce_last_payment_${order.orderId}`);
                if (rawSession) savedSession = JSON.parse(rawSession);
            } catch {
                savedSession = null;
            }

            if (payments.length === 0) {
                const noPay = document.createElement('p');
                noPay.className = 'text-sm text-muted';
                noPay.style.margin = '0';
                noPay.textContent = 'No payment attempts recorded yet.';
                payBody.appendChild(noPay);
            } else {
                for (const p of payments) {
                    const attemptEl = document.createElement('div');
                    attemptEl.className = 'payment-attempt-card';

                    const topRow = document.createElement('div');
                    topRow.className = 'payment-attempt-header';
                    const provStrong = document.createElement('strong');
                    provStrong.textContent = `${p.provider} \u2022 ${formatCurrency(p.amount)}`;
                    const stBadge = document.createElement('span');
                    stBadge.className = `badge ${getStatusBadgeClass(p.status)}`;
                    stBadge.textContent = p.status;
                    topRow.append(provStrong, stBadge);
                    attemptEl.appendChild(topRow);

                    if (p.providerReference) {
                        const refLine = document.createElement('span');
                        refLine.className = 'text-xs text-muted';
                        refLine.textContent = `Reference: ${p.providerReference}`;
                        attemptEl.appendChild(refLine);
                    }

                    if (p.status === 'Pending' && p.expiresAt) {
                        const expLine = document.createElement('span');
                        expLine.className = 'text-xs text-secondary';
                        expLine.textContent = `Expires: ${formatDateTime(p.expiresAt)}`;
                        attemptEl.appendChild(expLine);
                    }

                    if (p.paidAt) {
                        const paidLine = document.createElement('span');
                        paidLine.className = 'text-xs';
                        paidLine.style.color = 'var(--color-success-text)';
                        paidLine.textContent = `Paid at: ${formatDateTime(p.paidAt)}`;
                        attemptEl.appendChild(paidLine);
                    }

                    if (
                        savedSession &&
                        Number(savedSession.paymentId) === Number(p.paymentId) &&
                        savedSession.checkoutUrl
                    ) {
                        const sessLine = document.createElement('span');
                        sessLine.className = 'text-xs text-muted';
                        sessLine.textContent = `Simulator Session: ${savedSession.providerSessionId || savedSession.checkoutUrl}`;
                        attemptEl.appendChild(sessLine);
                    }

                    payBody.appendChild(attemptEl);
                }
            }

            payCard.append(payHdr, payBody);
            leftCol.appendChild(payCard);
        }

        // Right Column: Financial Summary, Shipping Snapshot, Actions
        const rightCol = document.createElement('div');
        rightCol.className = 'stack';

        // Financial Breakdown Card
        const finCard = document.createElement('div');
        finCard.className = 'card';
        const finHdr = document.createElement('div');
        finHdr.className = 'card-header';
        const finTitle = document.createElement('h2');
        finTitle.style.margin = '0';
        finTitle.textContent = 'Order Summary';
        finHdr.appendChild(finTitle);

        const finBody = document.createElement('div');
        finBody.className = 'card-body stack';
        const rows = document.createElement('div');
        rows.className = 'order-summary-rows';

        const addSummaryRow = (label, valueText, isDiscount = false) => {
            const row = document.createElement('div');
            row.className = 'order-summary-row';
            const lbl = document.createElement('span');
            lbl.textContent = label;
            const val = document.createElement('strong');
            if (isDiscount) val.style.color = 'var(--color-success-text)';
            val.textContent = valueText;
            row.append(lbl, val);
            rows.appendChild(row);
        };

        addSummaryRow(
            'Payment Method',
            order.paymentMethod === 'CashOnDelivery' ? 'Cash on Delivery' : order.paymentMethod
        );
        addSummaryRow('Subtotal', formatCurrency(order.subtotal));
        if ((Number(order.discountAmount) || 0) > 0) {
            addSummaryRow('Discount', `-${formatCurrency(order.discountAmount)}`, true);
        }
        addSummaryRow('Shipping', formatCurrency(order.shippingCost));

        const totalRow = document.createElement('div');
        totalRow.className = 'order-summary-total';
        const totalLbl = document.createElement('span');
        totalLbl.textContent = 'Total';
        const totalVal = document.createElement('span');
        totalVal.textContent = formatCurrency(order.totalAmount);
        totalRow.append(totalLbl, totalVal);

        finBody.append(rows, totalRow);
        finCard.append(finHdr, finBody);
        rightCol.appendChild(finCard);

        // Shipping Snapshot Card
        const shipCard = document.createElement('div');
        shipCard.className = 'card';
        const shipHdr = document.createElement('div');
        shipHdr.className = 'card-header';
        const shipTitle = document.createElement('h2');
        shipTitle.style.margin = '0';
        shipTitle.textContent = 'Shipping Address';
        shipHdr.appendChild(shipTitle);

        const shipBody = document.createElement('div');
        shipBody.className = 'card-body shipping-snapshot-lines';
        const sName = document.createElement('strong');
        sName.style.color = 'var(--color-text-primary)';
        sName.textContent = order.shippingFullName;
        const sStreet = document.createElement('span');
        sStreet.textContent = order.shippingStreet;
        const sCity = document.createElement('span');
        sCity.textContent = order.shippingCity;
        shipBody.append(sName, sStreet, sCity);

        if (order.shippingBuildingDetails) {
            const sBldg = document.createElement('span');
            sBldg.textContent = order.shippingBuildingDetails;
            shipBody.appendChild(sBldg);
        }
        const sPhone = document.createElement('span');
        sPhone.textContent = `Phone: ${order.shippingPhone}`;
        shipBody.appendChild(sPhone);

        shipCard.append(shipHdr, shipBody);
        rightCol.appendChild(shipCard);

        // Actions Card (Payment + Cancel)
        const paymentAction = getOrderPaymentAction(order, payments);
        const cancellable = canCustomerCancelOrder(order);

        if (paymentAction !== 'none' || cancellable) {
            const actCard = document.createElement('div');
            actCard.className = 'card';
            const actHdr = document.createElement('div');
            actHdr.className = 'card-header';
            const actTitle = document.createElement('h2');
            actTitle.style.margin = '0';
            actTitle.textContent = 'Actions';
            actHdr.appendChild(actTitle);

            const actBody = document.createElement('div');
            actBody.className = 'card-body stack';

            if (paymentAction === 'initiate' || paymentAction === 'retry') {
                const payBtn = document.createElement('button');
                payBtn.type = 'button';
                payBtn.className = 'btn btn-primary btn-block';
                payBtn.textContent = paymentAction === 'initiate' ? 'Initiate Online Payment' : 'Retry Payment';

                payBtn.addEventListener('click', async () => {
                    setButtonLoading(payBtn, true, 'Starting payment...');
                    try {
                        const res =
                            paymentAction === 'initiate'
                                ? await initiateForOrder(order.orderId, { provider: 'Simulator' })
                                : await retryForOrder(order.orderId, { provider: 'Simulator' });
                        try {
                            globalThis.sessionStorage?.setItem(
                                `ecommerce_last_payment_${order.orderId}`,
                                JSON.stringify(res)
                            );
                        } catch {
                            // Ignore storage failure
                        }
                        showToast('Payment attempt created.', 'success');
                    } catch (err) {
                        showApiError(err, 'Unable to initiate payment.');
                    } finally {
                        setButtonLoading(payBtn, false);
                        await reloadOrderDetails();
                    }
                });

                actBody.appendChild(payBtn);
            } else if (paymentAction === 'pending') {
                const activeAttempt = payments.find((p) => isPaymentAttemptActivePending(p));
                const pendingNotice = document.createElement('div');
                pendingNotice.className = 'alert alert-info';
                pendingNotice.textContent = activeAttempt?.expiresAt
                    ? `An online payment attempt (${activeAttempt.providerReference || 'pending'}) is awaiting confirmation until ${formatDateTime(activeAttempt.expiresAt)}.`
                    : 'An online payment attempt is currently awaiting confirmation.';
                actBody.appendChild(pendingNotice);
            }

            if (cancellable) {
                const cancelBtn = document.createElement('button');
                cancelBtn.type = 'button';
                cancelBtn.className = 'btn btn-danger btn-block';
                cancelBtn.textContent = 'Cancel Order';

                cancelBtn.addEventListener('click', async () => {
                    const confirmed =
                        typeof window.confirm === 'function'
                            ? window.confirm('Are you sure you want to cancel this order?')
                            : true;
                    if (!confirmed) return;

                    setButtonLoading(cancelBtn, true, 'Cancelling...');
                    try {
                        await cancelMyOrder(order.orderId);
                        showToast('Order cancelled successfully.', 'success');
                    } catch (err) {
                        showApiError(err, 'Unable to cancel order.');
                    } finally {
                        setButtonLoading(cancelBtn, false);
                        await reloadOrderDetails();
                    }
                });

                actBody.appendChild(cancelBtn);
            }

            actCard.append(actHdr, actBody);
            rightCol.appendChild(actCard);
        }

        grid.append(leftCol, rightCol);
        root.appendChild(grid);
    };

    const reloadOrderDetails = async () => {
        try {
            await fetchOrderAndPayments();
            renderPage();
        } catch (err) {
            if (err?.status === 404 || err?.status === 400) {
                renderNotFoundState(root);
                return;
            }
            showApiError(err, 'Unable to load order details.');
        }
    };

    await reloadOrderDetails();
}

if (typeof document !== 'undefined') {
    initOrderDetailsPage();
}
