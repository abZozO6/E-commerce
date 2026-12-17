/**
 * Admin Dashboard controller: guards Admin access, fetches bounded pageSize: 5
 * snapshots for Orders, Payments, Products, and Users, and renders KPIs + recent activity.
 */

import { initAdminPage } from '../../components/admin-layout.js';
import { formatApiErrorMessage } from '../../components/toast.js';
import { ROUTES } from '../../config.js';
import { getAll as getAllOrders } from '../../services/orders.service.js';
import { getAll as getAllPayments } from '../../services/payments.service.js';
import { getAllAdmin as getAllProductsAdmin } from '../../services/products.service.js';
import { getUsers } from '../../services/users.service.js';
import { formatCurrency, formatDateTime, getStatusBadgeClass, setButtonLoading } from '../../utils.js';
import { formatShortOrderNumber } from '../orders.js';

function createKpiCard(label, valueText, subText) {
    const card = document.createElement('div');
    card.className = 'kpi-card';

    const lbl = document.createElement('span');
    lbl.className = 'kpi-label';
    lbl.textContent = label;

    const val = document.createElement('div');
    val.className = 'kpi-value';
    val.textContent = valueText;

    const sub = document.createElement('span');
    sub.className = 'kpi-sub';
    sub.textContent = subText;

    card.append(lbl, val, sub);
    return card;
}

function renderRecentOrdersTable(container, orders) {
    if (!container) return;
    container.replaceChildren();

    if (!orders || orders.length === 0) {
        const body = document.createElement('div');
        body.className = 'card-body text-sm text-muted';
        body.textContent = 'No orders found yet.';
        container.appendChild(body);
        return;
    }

    const table = document.createElement('table');
    table.className = 'table';

    const thead = document.createElement('thead');
    const trHead = document.createElement('tr');
    for (const [text, isNum] of [
        ['Order', false],
        ['Customer', false],
        ['Placed On', false],
        ['Status', false],
        ['Payment', false],
        ['Total', true]
    ]) {
        const th = document.createElement('th');
        th.scope = 'col';
        if (isNum) th.className = 'is-numeric';
        th.textContent = text;
        trHead.appendChild(th);
    }
    thead.appendChild(trHead);

    const tbody = document.createElement('tbody');
    for (const order of orders) {
        const tr = document.createElement('tr');

        const orderTd = document.createElement('td');
        const link = document.createElement('a');
        link.href = `${ROUTES.ADMIN_ORDERS}?id=${encodeURIComponent(String(order.orderId))}`;
        link.style.fontWeight = '700';
        link.textContent = formatShortOrderNumber(order.orderNumber);
        orderTd.appendChild(link);

        const custTd = document.createElement('td');
        custTd.textContent = order.shippingFullName || `User #${order.userId}`;

        const dateTd = document.createElement('td');
        dateTd.textContent = formatDateTime(order.createdAt);

        const statusTd = document.createElement('td');
        const stBadge = document.createElement('span');
        stBadge.className = `badge ${getStatusBadgeClass(order.status)}`;
        stBadge.textContent = order.status;
        statusTd.appendChild(stBadge);

        const payTd = document.createElement('td');
        const payBadge = document.createElement('span');
        payBadge.className = `badge ${getStatusBadgeClass(order.paymentStatus)}`;
        payBadge.textContent = order.paymentStatus;
        payTd.appendChild(payBadge);

        const totalTd = document.createElement('td');
        totalTd.className = 'is-numeric';
        totalTd.textContent = formatCurrency(order.totalAmount);

        tr.append(orderTd, custTd, dateTd, statusTd, payTd, totalTd);
        tbody.appendChild(tr);
    }

    table.append(thead, tbody);
    container.appendChild(table);
}

function renderRecentPaymentsTable(container, payments) {
    if (!container) return;
    container.replaceChildren();

    if (!payments || payments.length === 0) {
        const body = document.createElement('div');
        body.className = 'card-body text-sm text-muted';
        body.textContent = 'No payments recorded yet.';
        container.appendChild(body);
        return;
    }

    const table = document.createElement('table');
    table.className = 'table';

    const thead = document.createElement('thead');
    const trHead = document.createElement('tr');
    for (const [text, isNum] of [
        ['Payment ID', false],
        ['Order ID', false],
        ['Provider', false],
        ['Status', false],
        ['Created', false],
        ['Amount', true]
    ]) {
        const th = document.createElement('th');
        th.scope = 'col';
        if (isNum) th.className = 'is-numeric';
        th.textContent = text;
        trHead.appendChild(th);
    }
    thead.appendChild(trHead);

    const tbody = document.createElement('tbody');
    for (const p of payments) {
        const tr = document.createElement('tr');

        const idTd = document.createElement('td');
        idTd.textContent = `#${p.paymentId}`;

        const orderTd = document.createElement('td');
        const orderLink = document.createElement('a');
        orderLink.href = `${ROUTES.ADMIN_PAYMENTS}?orderId=${encodeURIComponent(String(p.orderId))}`;
        orderLink.textContent = `Order #${p.orderId}`;
        orderTd.appendChild(orderLink);

        const provTd = document.createElement('td');
        provTd.textContent = p.provider;

        const stTd = document.createElement('td');
        const stBadge = document.createElement('span');
        stBadge.className = `badge ${getStatusBadgeClass(p.status)}`;
        stBadge.textContent = p.status;
        stTd.appendChild(stBadge);

        const createdTd = document.createElement('td');
        createdTd.textContent = formatDateTime(p.createdAt);

        const amountTd = document.createElement('td');
        amountTd.className = 'is-numeric';
        amountTd.textContent = formatCurrency(p.amount);

        tr.append(idTd, orderTd, provTd, stTd, createdTd, amountTd);
        tbody.appendChild(tr);
    }

    table.append(thead, tbody);
    container.appendChild(table);
}

export async function initAdminDashboardPage() {
    const admin = await initAdminPage('dashboard');
    if (!admin) return;

    const kpisEl = document.getElementById('dashboard-kpis');
    const ordersEl = document.getElementById('dashboard-recent-orders');
    const paymentsEl = document.getElementById('dashboard-recent-payments');
    const errorEl = document.getElementById('dashboard-error');
    const refreshBtn = document.getElementById('dashboard-refresh-btn');

    const loadDashboard = async () => {
        errorEl?.classList.add('hidden');

        const [ordersRes, paymentsRes, productsRes, usersRes] = await Promise.allSettled([
            getAllOrders({ pageNumber: 1, pageSize: 5 }),
            getAllPayments({ pageNumber: 1, pageSize: 5 }),
            getAllProductsAdmin({ pageNumber: 1, pageSize: 5 }),
            getUsers({ pageNumber: 1, pageSize: 5 })
        ]);

        const failures = [];

        if (kpisEl) {
            kpisEl.replaceChildren();
            const ordersCount = ordersRes.status === 'fulfilled' ? String(ordersRes.value?.totalCount ?? 0) : 'Error';
            const paymentsCount = paymentsRes.status === 'fulfilled' ? String(paymentsRes.value?.totalCount ?? 0) : 'Error';
            const productsCount = productsRes.status === 'fulfilled' ? String(productsRes.value?.totalCount ?? 0) : 'Error';
            const usersCount = usersRes.status === 'fulfilled' ? String(usersRes.value?.totalCount ?? 0) : 'Error';

            kpisEl.append(
                createKpiCard('Total Orders', ordersCount, 'All customer orders'),
                createKpiCard('Total Payments', paymentsCount, 'Recorded payment attempts'),
                createKpiCard('Total Products', productsCount, 'Active & inactive catalog'),
                createKpiCard('Total Users', usersCount, 'Registered accounts')
            );
        }

        if (ordersRes.status === 'fulfilled') {
            renderRecentOrdersTable(ordersEl, ordersRes.value?.items ?? []);
        } else {
            failures.push(formatApiErrorMessage(ordersRes.reason, 'Failed to load orders'));
            if (ordersEl) {
                ordersEl.replaceChildren();
                const msg = document.createElement('div');
                msg.className = 'card-body text-sm';
                msg.style.color = 'var(--color-danger)';
                msg.textContent = formatApiErrorMessage(ordersRes.reason, 'Unable to load recent orders.');
                ordersEl.appendChild(msg);
            }
        }

        if (paymentsRes.status === 'fulfilled') {
            renderRecentPaymentsTable(paymentsEl, paymentsRes.value?.items ?? []);
        } else {
            failures.push(formatApiErrorMessage(paymentsRes.reason, 'Failed to load payments'));
            if (paymentsEl) {
                paymentsEl.replaceChildren();
                const msg = document.createElement('div');
                msg.className = 'card-body text-sm';
                msg.style.color = 'var(--color-danger)';
                msg.textContent = formatApiErrorMessage(paymentsRes.reason, 'Unable to load recent payments.');
                paymentsEl.appendChild(msg);
            }
        }

        if (productsRes.status === 'rejected') {
            failures.push(formatApiErrorMessage(productsRes.reason, 'Failed to load products count'));
        }
        if (usersRes.status === 'rejected') {
            failures.push(formatApiErrorMessage(usersRes.reason, 'Failed to load users count'));
        }

        if (failures.length > 0 && errorEl) {
            errorEl.className = 'alert alert-warning inline-error-box';
            errorEl.replaceChildren();
            const span = document.createElement('span');
            span.textContent = `Some dashboard metrics failed to load: ${failures[0]}`;
            const retryBtn = document.createElement('button');
            retryBtn.type = 'button';
            retryBtn.className = 'btn btn-outline btn-sm';
            retryBtn.textContent = 'Retry';
            retryBtn.addEventListener('click', loadDashboard);
            errorEl.append(span, retryBtn);
        }
    };

    refreshBtn?.addEventListener('click', async () => {
        setButtonLoading(refreshBtn, true, 'Refreshing...');
        try {
            await loadDashboard();
        } finally {
            setButtonLoading(refreshBtn, false);
        }
    });

    await loadDashboard();
}

if (typeof document !== 'undefined') {
    initAdminDashboardPage();
}
