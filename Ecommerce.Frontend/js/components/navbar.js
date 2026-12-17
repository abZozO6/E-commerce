/**
 * Shared navigation bar component with brand wordmark, pill search form,
 * inline SVG icon links, role-aware navigation, mobile drawer, and live cart badge.
 */

import { getCurrentUser, isAdmin, isAuthenticated, logout } from '../auth.js';
import { ROUTES } from '../config.js';
import { getQueryParam } from '../utils.js';

let navbarAbortController = null;

// Static, compile-time constant inline SVG icons (never interpolated with dynamic text)
const ICONS = Object.freeze({
    brand: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M6 2 3 6v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6l-3-4Z"/><path d="M3 6h18"/><path d="M16 10a4 4 0 0 1-8 0"/></svg>',
    search: '<svg viewBox="0 0 24 24" width="17" height="17" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/></svg>',
    arrowRight: '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M5 12h14"/><path d="m12 5 7 7-7 7"/></svg>',
    home: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="m3 9 9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><polyline points="9 22 9 12 15 12 15 22"/></svg>',
    products: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><rect width="7" height="7" x="3" y="3" rx="1"/><rect width="7" height="7" x="14" y="3" rx="1"/><rect width="7" height="7" x="14" y="14" rx="1"/><rect width="7" height="7" x="3" y="14" rx="1"/></svg>',
    cart: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><circle cx="8" cy="21" r="1"/><circle cx="19" cy="21" r="1"/><path d="M2.05 2.05h2l2.66 12.42a2 2 0 0 0 2 1.58h9.78a2 2 0 0 0 1.95-1.57l1.65-7.43H5.12"/></svg>',
    orders: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M21 8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16Z"/><path d="m3.3 7 8.7 5 8.7-5"/><path d="M12 22V12"/></svg>',
    profile: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2"/><circle cx="12" cy="7" r="4"/></svg>',
    admin: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10"/></svg>',
    login: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4"/><polyline points="10 17 15 12 10 7"/><line x1="15" x2="3" y1="12" y2="12"/></svg>',
    register: '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><line x1="19" x2="19" y1="8" y2="14"/><line x1="22" x2="16" y1="11" y2="11"/></svg>',
    menu: '<svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><line x1="4" x2="20" y1="12" y2="12"/><line x1="4" x2="20" y1="6" y2="6"/><line x1="4" x2="20" y1="18" y2="18"/></svg>'
});

function createStaticIcon(iconKey, className = 'nav-icon') {
    const span = document.createElement('span');
    span.className = className;
    span.setAttribute('aria-hidden', 'true');
    span.innerHTML = ICONS[iconKey] ?? '';
    return span;
}

function getInitials(fullName) {
    if (!fullName || typeof fullName !== 'string') return 'U';
    const parts = fullName.trim().split(/\s+/).filter(Boolean);
    if (parts.length === 0) return 'U';
    if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
    return `${parts[0][0]}${parts[parts.length - 1][0]}`.toUpperCase();
}

function isPathActive(linkHref, activePath, prefix = null) {
    if (!activePath) return false;
    if (prefix) {
        return activePath.startsWith(prefix);
    }
    if (linkHref === ROUTES.HOME && (activePath === '/' || activePath === ROUTES.HOME)) {
        return true;
    }
    return activePath === linkHref;
}

/**
 * Builds a properly encoded product search URL for navbar search submission.
 * @param {string} searchTerm
 * @returns {string}
 */
export function buildProductSearchUrl(searchTerm) {
    const trimmed = typeof searchTerm === 'string' ? searchTerm.trim() : '';
    if (!trimmed) {
        return ROUTES.PRODUCTS;
    }
    return `${ROUTES.PRODUCTS}?searchTerm=${encodeURIComponent(trimmed)}`;
}

function createSearchForm(initialQuery, signal, extraClass = '') {
    const form = document.createElement('form');
    form.className = extraClass ? `navbar-search ${extraClass}` : 'navbar-search';
    form.setAttribute('role', 'search');

    const searchIcon = createStaticIcon('search', 'navbar-search-icon');

    const input = document.createElement('input');
    input.type = 'search';
    input.name = 'searchTerm';
    input.className = 'navbar-search-input';
    input.placeholder = 'Search products, brands...';
    input.setAttribute('aria-label', 'Search products');
    input.value = initialQuery;

    const submitBtn = document.createElement('button');
    submitBtn.type = 'submit';
    submitBtn.className = 'navbar-search-submit';
    submitBtn.setAttribute('aria-label', 'Submit search');
    submitBtn.appendChild(createStaticIcon('arrowRight', 'nav-icon'));

    form.addEventListener('submit', (event) => {
        event.preventDefault?.();
        const targetUrl = buildProductSearchUrl(input.value);
        const loc = globalThis.window?.location ?? globalThis.location;
        if (loc) {
            loc.href = targetUrl;
        }
    }, { signal });

    form.appendChild(searchIcon);
    form.appendChild(input);
    form.appendChild(submitBtn);
    return form;
}

function createNavLink(item, activePath, { isMobile = false, badgeCount = 0 } = {}) {
    const link = document.createElement('a');
    link.href = item.href;
    link.className = 'nav-link';

    if (isPathActive(item.href, activePath, item.prefix ?? null)) {
        link.classList.add('active');
        link.setAttribute('aria-current', 'page');
    }

    if (item.icon) {
        link.appendChild(createStaticIcon(item.icon, 'nav-icon'));
    }

    const labelSpan = document.createElement('span');
    labelSpan.textContent = item.label;
    link.appendChild(labelSpan);

    if (item.badgeId) {
        const badge = document.createElement('span');
        if (!isMobile) {
            badge.id = item.badgeId;
        } else {
            badge.setAttribute('data-cart-badge', 'true');
        }
        badge.className = 'badge-count';
        badge.textContent = String(Math.max(0, Number(badgeCount) || 0));
        link.appendChild(badge);
    }

    return link;
}

/**
 * Updates all navbar cart count badges without reloading the page.
 * @param {number} count
 */
export function updateCartBadge(count) {
    if (typeof document === 'undefined') return;
    const normalized = Math.max(0, Number.parseInt(count, 10) || 0);
    const badges = document.querySelectorAll('[data-cart-badge], #nav-cart-count');
    for (const badge of badges) {
        badge.textContent = String(normalized);
    }
}

/**
 * Renders and wires the navigation bar inside #navbar-root.
 * @param {{ activePath?: string, cartCount?: number }} [options]
 * @returns {HTMLElement | null}
 */
export function initNavbar(options = {}) {
    if (typeof document === 'undefined') return null;

    const root = document.getElementById('navbar-root');
    if (!root) return null;

    if (navbarAbortController) {
        navbarAbortController.abort();
    }
    navbarAbortController = new AbortController();
    const { signal } = navbarAbortController;

    const activePath = options.activePath ?? globalThis.window?.location?.pathname ?? ROUTES.HOME;
    const initialCartCount = Math.max(0, Number(options.cartCount) || 0);
    const initialSearch = getQueryParam('searchTerm') ?? '';
    const authenticated = isAuthenticated();
    const admin = authenticated && isAdmin();
    const currentUser = authenticated ? getCurrentUser() : null;

    const navItems = [
        { label: 'Home', href: ROUTES.HOME, icon: 'home' },
        { label: 'Products', href: ROUTES.PRODUCTS, icon: 'products' }
    ];

    if (authenticated) {
        navItems.push(
            { label: 'Cart', href: ROUTES.CART, icon: 'cart', badgeId: 'nav-cart-count', badgeCount: initialCartCount },
            { label: 'Orders', href: ROUTES.ORDERS, icon: 'orders' },
            { label: 'Profile', href: ROUTES.PROFILE, icon: 'profile' }
        );
        if (admin) {
            navItems.push({
                label: 'Admin Panel',
                href: ROUTES.ADMIN_DASHBOARD,
                icon: 'admin',
                prefix: '/pages/admin/'
            });
        }
    } else {
        navItems.push(
            { label: 'Login', href: ROUTES.LOGIN, icon: 'login' },
            { label: 'Register', href: ROUTES.REGISTER, icon: 'register' }
        );
    }

    root.replaceChildren();

    const nav = document.createElement('nav');
    nav.className = 'navbar';
    nav.setAttribute('aria-label', 'Main navigation');

    const inner = document.createElement('div');
    inner.className = 'container navbar-inner';

    // Left: Brand wordmark + pill search bar
    const leftGroup = document.createElement('div');
    leftGroup.className = 'navbar-left';

    const brand = document.createElement('a');
    brand.href = ROUTES.HOME;
    brand.className = 'navbar-brand';
    brand.appendChild(createStaticIcon('brand', 'navbar-brand-mark'));
    const brandText = document.createElement('span');
    brandText.textContent = 'Ecommerce Store';
    brand.appendChild(brandText);

    leftGroup.appendChild(brand);
    leftGroup.appendChild(createSearchForm(initialSearch, signal));
    inner.appendChild(leftGroup);

    // Right: Icon+label links + user pill / logout + mobile toggle
    const rightGroup = document.createElement('div');
    rightGroup.className = 'navbar-right';

    const desktopNav = document.createElement('div');
    desktopNav.className = 'navbar-nav';
    for (const item of navItems) {
        desktopNav.appendChild(
            createNavLink(item, activePath, { isMobile: false, badgeCount: item.badgeCount ?? 0 })
        );
    }
    rightGroup.appendChild(desktopNav);

    const actions = document.createElement('div');
    actions.className = 'navbar-actions';

    if (authenticated) {
        const userChip = document.createElement('div');
        userChip.className = 'user-menu flex';

        if (currentUser?.fullName) {
            const userPill = document.createElement('span');
            userPill.className = 'user-pill';
            userPill.title = currentUser.fullName;

            const avatarDot = document.createElement('span');
            avatarDot.className = 'user-avatar-dot';
            avatarDot.textContent = getInitials(currentUser.fullName);

            const nameSpan = document.createElement('span');
            nameSpan.className = 'user-pill-name';
            nameSpan.textContent = currentUser.fullName;

            userPill.appendChild(avatarDot);
            userPill.appendChild(nameSpan);
            userChip.appendChild(userPill);
        }

        const logoutBtn = document.createElement('button');
        logoutBtn.type = 'button';
        logoutBtn.className = 'btn btn-outline btn-sm';
        logoutBtn.textContent = 'Logout';
        logoutBtn.addEventListener('click', () => logout(ROUTES.LOGIN), { signal });
        userChip.appendChild(logoutBtn);

        actions.appendChild(userChip);
    }

    const toggleBtn = document.createElement('button');
    toggleBtn.type = 'button';
    toggleBtn.className = 'navbar-toggle';
    toggleBtn.setAttribute('aria-expanded', 'false');
    toggleBtn.setAttribute('aria-controls', 'mobile-nav-drawer');
    toggleBtn.setAttribute('aria-label', 'Toggle navigation menu');
    toggleBtn.appendChild(createStaticIcon('menu', 'nav-icon'));
    actions.appendChild(toggleBtn);

    rightGroup.appendChild(actions);
    inner.appendChild(rightGroup);
    nav.appendChild(inner);

    // Mobile drawer backdrop + panel
    const backdrop = document.createElement('div');
    backdrop.className = 'drawer-backdrop';

    const drawer = document.createElement('aside');
    drawer.id = 'mobile-nav-drawer';
    drawer.className = 'mobile-drawer';
    drawer.setAttribute('aria-hidden', 'true');
    drawer.setAttribute('aria-label', 'Mobile navigation');

    const drawerHeader = document.createElement('div');
    drawerHeader.className = 'mobile-drawer-header';

    const drawerTitle = document.createElement('strong');
    drawerTitle.className = 'mobile-drawer-title';
    drawerTitle.textContent = currentUser?.fullName ? currentUser.fullName : 'Menu';

    const drawerClose = document.createElement('button');
    drawerClose.type = 'button';
    drawerClose.className = 'btn btn-ghost btn-sm';
    drawerClose.setAttribute('aria-label', 'Close navigation menu');
    drawerClose.textContent = '\u00D7';

    drawerHeader.appendChild(drawerTitle);
    drawerHeader.appendChild(drawerClose);
    drawer.appendChild(drawerHeader);

    const mobileSearch = createSearchForm(initialSearch, signal, 'mobile-drawer-search');
    mobileSearch.style.display = 'flex';
    mobileSearch.style.maxWidth = '100%';
    mobileSearch.style.flex = '0 0 auto';
    drawer.appendChild(mobileSearch);

    const drawerNav = document.createElement('div');
    drawerNav.className = 'mobile-drawer-nav';
    for (const item of navItems) {
        drawerNav.appendChild(
            createNavLink(item, activePath, { isMobile: true, badgeCount: item.badgeCount ?? 0 })
        );
    }
    drawer.appendChild(drawerNav);

    if (authenticated) {
        const mobileLogout = document.createElement('button');
        mobileLogout.type = 'button';
        mobileLogout.className = 'btn btn-outline btn-block';
        mobileLogout.textContent = 'Logout';
        mobileLogout.addEventListener('click', () => logout(ROUTES.LOGIN), { signal });
        drawer.appendChild(mobileLogout);
    }

    const setDrawerOpen = (open) => {
        drawer.classList.toggle('is-open', open);
        backdrop.classList.toggle('is-open', open);
        toggleBtn.setAttribute('aria-expanded', String(open));
        drawer.setAttribute('aria-hidden', String(!open));
    };

    toggleBtn.addEventListener('click', (event) => {
        event.stopPropagation();
        const isOpen = drawer.classList.contains('is-open');
        setDrawerOpen(!isOpen);
    }, { signal });

    drawerClose.addEventListener('click', () => setDrawerOpen(false), { signal });
    backdrop.addEventListener('click', () => setDrawerOpen(false), { signal });

    document.addEventListener('click', (event) => {
        if (!drawer.classList.contains('is-open')) return;
        if (!drawer.contains(event.target) && !toggleBtn.contains(event.target)) {
            setDrawerOpen(false);
        }
    }, { signal });

    document.addEventListener('keydown', (event) => {
        if (event.key === 'Escape' && drawer.classList.contains('is-open')) {
            setDrawerOpen(false);
            toggleBtn.focus?.();
        }
    }, { signal });

    if (typeof globalThis.window?.addEventListener === 'function') {
        globalThis.window.addEventListener('cart:updated', (event) => {
            updateCartBadge(event?.detail?.count ?? 0);
        }, { signal });
    }

    root.appendChild(nav);
    root.appendChild(backdrop);
    root.appendChild(drawer);

    return root;
}
