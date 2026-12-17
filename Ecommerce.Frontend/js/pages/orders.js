/**
 * Customer Orders List page controller: paginated order history synced with ?page=
 * and status/payment badges.
 */

import { requireAuth } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { renderPagination } from '../components/pagination.js';
import { formatApiErrorMessage } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { refreshNavbarCartCount } from '../services/cart.service.js';
import { getMyOrders } from '../services/orders.service.js';
import { formatCurrency, formatDateTime, getStatusBadgeClass } from '../utils.js';

const ORDERS_PAGE_SIZE = 10;

/**
 * Parses ?page= query parameter into a positive integer (defaults to 1).
 * @param {string} [searchString]
 * @returns {number}
 */
export function parseOrdersPageParam(searchString = '') {
    const params = new URLSearchParams(searchString);
    const raw = params.get('page');
    if (!raw || !/^\d+$/.test(raw.trim())) return 1;
    const parsed = Number.parseInt(raw.trim(), 10);
    return parsed > 0 ? parsed : 1;
}

/**
 * Formats a GUID OrderNumber into a short readable display label.
 * @param {string | null | undefined} orderNumber
 * @returns {string}
 */
export function formatShortOrderNumber(orderNumber) {
    if (!orderNumber || typeof orderNumber !== 'string') return '#--------';
    const compact = orderNumber.replace(/-/g, '').slice(0, 8).toUpperCase();
    return `#${compact}`;
}

export async function initOrdersPage() {
    const user = await requireAuth();
    if (!user) return;

    initNavbar({ activePath: ROUTES.ORDERS });
    initFooter();
    refreshNavbarCartCount();

    const listContainer = document.getElementById('orders-list-container');
    const paginationEl = document.getElementById('orders-pagination');
    const errorEl = document.getElementById('orders-error');

    let currentPage = parseOrdersPageParam(window.location.search);

    const renderEmptyOrders = () => {
        listContainer.replaceChildren();
        paginationEl?.classList.add('hidden');

        const empty = document.createElement('div');
        empty.className = 'empty-state';

        const title = document.createElement('h2');
        title.className = 'empty-state-title';
        title.textContent = 'You have not placed any orders yet';

        const text = document.createElement('p');
        text.className = 'empty-state-text';
        text.textContent = 'Explore our catalog and place your first order today.';

        const cta = document.createElement('a');
        cta.href = ROUTES.PRODUCTS;
        cta.className = 'btn btn-primary';
        cta.textContent = 'Browse Products';

        empty.append(title, text, cta);
        listContainer.appendChild(empty);
    };

    const renderOrdersTable = (paged) => {
        const items = paged?.items ?? [];
        if (items.length === 0) {
            renderEmptyOrders();
            return;
        }

        const wrapper = document.createElement('div');
        wrapper.className = 'table-wrapper';

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const hdrRow = document.createElement('tr');
        for (const [label, isNum] of [
            ['Order', false],
            ['Placed On', false],
            ['Order Status', false],
            ['Payment', false],
            ['Method', false],
            ['Total', true],
            ['Actions', true]
        ]) {
            const th = document.createElement('th');
            th.scope = 'col';
            if (isNum) th.className = 'is-numeric';
            th.textContent = label;
            hdrRow.appendChild(th);
        }
        thead.appendChild(hdrRow);

        const tbody = document.createElement('tbody');
        for (const order of items) {
            const tr = document.createElement('tr');

            const orderTd = document.createElement('td');
            const codeSpan = document.createElement('span');
            codeSpan.className = 'order-number-code';
            codeSpan.title = String(order.orderNumber ?? '');
            codeSpan.textContent = formatShortOrderNumber(order.orderNumber);
            orderTd.appendChild(codeSpan);

            const dateTd = document.createElement('td');
            dateTd.textContent = formatDateTime(order.createdAt);

            const statusTd = document.createElement('td');
            const statusBadge = document.createElement('span');
            statusBadge.className = `badge ${getStatusBadgeClass(order.status)}`;
            statusBadge.textContent = order.status;
            statusTd.appendChild(statusBadge);

            const payStatusTd = document.createElement('td');
            const payBadge = document.createElement('span');
            payBadge.className = `badge ${getStatusBadgeClass(order.paymentStatus)}`;
            payBadge.textContent = order.paymentStatus;
            payStatusTd.appendChild(payBadge);

            const methodTd = document.createElement('td');
            const methodBadge = document.createElement('span');
            methodBadge.className = 'badge badge-neutral';
            methodBadge.textContent =
                order.paymentMethod === 'CashOnDelivery' ? 'Cash on Delivery' : (order.paymentMethod || '-');
            methodTd.appendChild(methodBadge);

            const totalTd = document.createElement('td');
            totalTd.className = 'is-numeric';
            const totalStrong = document.createElement('strong');
            totalStrong.textContent = formatCurrency(order.totalAmount);
            totalTd.appendChild(totalStrong);

            const actionTd = document.createElement('td');
            actionTd.className = 'is-numeric';
            const viewLink = document.createElement('a');
            viewLink.href = `${ROUTES.ORDER_DETAILS}?id=${encodeURIComponent(String(order.orderId))}`;
            viewLink.className = 'btn btn-outline btn-sm';
            viewLink.textContent = 'View Details';
            actionTd.appendChild(viewLink);

            tr.append(orderTd, dateTd, statusTd, payStatusTd, methodTd, totalTd, actionTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        wrapper.appendChild(table);
        listContainer.replaceChildren(wrapper);

        renderPagination(paginationEl, paged, (targetPage) => {
            loadOrders(targetPage, { syncUrl: true });
        });
    };

    const loadOrders = async (page = 1, { syncUrl = false } = {}) => {
        currentPage = page;
        if (syncUrl) {
            const target = page > 1 ? `${ROUTES.ORDERS}?page=${page}` : ROUTES.ORDERS;
            window.history.replaceState(null, '', target);
        }

        errorEl?.classList.add('hidden');
        try {
            const paged = await getMyOrders({ pageNumber: currentPage, pageSize: ORDERS_PAGE_SIZE });
            renderOrdersTable(paged);
        } catch (err) {
            listContainer.replaceChildren();
            paginationEl?.classList.add('hidden');
            if (errorEl) {
                errorEl.className = 'alert alert-error inline-error-box';
                errorEl.replaceChildren();
                const msg = document.createElement('span');
                msg.textContent = formatApiErrorMessage(err, 'Unable to load your orders.');
                const retryBtn = document.createElement('button');
                retryBtn.type = 'button';
                retryBtn.className = 'btn btn-outline btn-sm';
                retryBtn.textContent = 'Retry';
                retryBtn.addEventListener('click', () => loadOrders(currentPage));
                errorEl.append(msg, retryBtn);
            }
        }
    };

    window.addEventListener('popstate', () => {
        const page = parseOrdersPageParam(window.location.search);
        loadOrders(page, { syncUrl: false });
    });

    await loadOrders(currentPage, { syncUrl: false });
}

if (typeof document !== 'undefined') {
    initOrdersPage();
}
