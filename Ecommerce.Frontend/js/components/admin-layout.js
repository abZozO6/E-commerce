/**
 * Shared Admin Layout component: enforces Admin route guard, initializes navbar/footer,
 * and mounts the Admin sidebar into #admin-sidebar-root.
 */

import { requireAdmin } from '../auth.js';
import { ROUTES } from '../config.js';
import { initFooter } from './footer.js';
import { initNavbar } from './navbar.js';

export const ADMIN_NAV_ITEMS = Object.freeze([
    { key: 'dashboard', label: 'Dashboard', href: ROUTES.ADMIN_DASHBOARD },
    { key: 'products', label: 'Products', href: ROUTES.ADMIN_PRODUCTS },
    { key: 'categories-brands', label: 'Categories & Brands', href: ROUTES.ADMIN_CATEGORIES_BRANDS },
    { key: 'coupons', label: 'Coupons', href: ROUTES.ADMIN_COUPONS },
    { key: 'orders', label: 'Orders', href: ROUTES.ADMIN_ORDERS },
    { key: 'payments', label: 'Payments', href: ROUTES.ADMIN_PAYMENTS },
    { key: 'users', label: 'Users', href: ROUTES.ADMIN_USERS }
]);

function renderAdminSidebar(sidebarRoot, activeKey) {
    if (!sidebarRoot) return;
    sidebarRoot.replaceChildren();

    const card = document.createElement('nav');
    card.className = 'admin-sidebar-card';
    card.setAttribute('aria-label', 'Admin navigation');

    const heading = document.createElement('div');
    heading.className = 'admin-sidebar-heading';
    heading.textContent = 'Admin Panel';

    const list = document.createElement('div');
    list.className = 'admin-nav-list';

    for (const item of ADMIN_NAV_ITEMS) {
        const link = document.createElement('a');
        link.href = item.href;
        link.className = item.key === activeKey ? 'admin-nav-link active' : 'admin-nav-link';
        link.textContent = item.label;
        if (item.key === activeKey) {
            link.setAttribute('aria-current', 'page');
        }
        list.appendChild(link);
    }

    const divider = document.createElement('div');
    divider.className = 'admin-nav-divider';

    const storeLink = document.createElement('a');
    storeLink.href = ROUTES.HOME;
    storeLink.className = 'admin-nav-link';
    storeLink.textContent = '\u2190 Back to Store';

    list.append(divider, storeLink);
    card.append(heading, list);
    sidebarRoot.appendChild(card);
}

/**
 * Guards an Admin page via `requireAdmin()`, initializes navbar/footer,
 * and mounts the Admin sidebar highlighting `activeKey`.
 * Returns the authorized Admin user or `null` if blocked/redirected.
 * @param {string} activeKey
 * @returns {Promise<{ userId: number, fullName: string, email: string, role: string } | null>}
 */
export async function initAdminPage(activeKey) {
    const authorized = await requireAdmin();
    if (!authorized) {
        return null;
    }

    initNavbar({ activePath: ROUTES.ADMIN_DASHBOARD });
    initFooter();

    if (typeof document !== 'undefined') {
        const sidebarRoot = document.getElementById('admin-sidebar-root');
        renderAdminSidebar(sidebarRoot, activeKey);
    }

    return authorized;
}
