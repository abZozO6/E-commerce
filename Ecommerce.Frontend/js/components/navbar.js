/**
 * Shared navigation bar component with role-aware links, mobile drawer, and live cart badge.
 */

import { getCurrentUser, isAdmin, isAuthenticated, logout } from '../auth.js';
import { ROUTES } from '../config.js';

let navbarAbortController = null;

function isPathActive(linkHref, activePath, matchPrefix = false) {
    if (!activePath) return false;
    if (matchPrefix) {
        return activePath.startsWith(linkHref);
    }
    if (linkHref === ROUTES.HOME && (activePath === '/' || activePath === ROUTES.HOME)) {
        return true;
    }
    return activePath === linkHref;
}

function createNavLink(label, href, activePath, { matchPrefix = false, badgeCount = null, badgeId = null } = {}) {
    const link = document.createElement('a');
    link.href = href;
    link.className = 'nav-link';
    if (isPathActive(href, activePath, matchPrefix)) {
        link.classList.add('active');
        link.setAttribute('aria-current', 'page');
    }

    const labelSpan = document.createElement('span');
    labelSpan.textContent = label;
    link.appendChild(labelSpan);

    if (badgeId !== null) {
        const badge = document.createElement('span');
        badge.id = badgeId;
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
    const authenticated = isAuthenticated();
    const admin = authenticated && isAdmin();
    const currentUser = authenticated ? getCurrentUser() : null;

    const navItems = [
        { label: 'Home', href: ROUTES.HOME },
        { label: 'Products', href: ROUTES.PRODUCTS }
    ];

    if (authenticated) {
        navItems.push(
            { label: 'Cart', href: ROUTES.CART, badgeId: 'nav-cart-count', badgeCount: initialCartCount },
            { label: 'Orders', href: ROUTES.ORDERS },
            { label: 'Profile', href: ROUTES.PROFILE }
        );
        if (admin) {
            navItems.push({ label: 'Admin Panel', href: ROUTES.ADMIN_DASHBOARD, matchPrefix: true, prefix: '/pages/admin/' });
        }
    } else {
        navItems.push(
            { label: 'Login', href: ROUTES.LOGIN },
            { label: 'Register', href: ROUTES.REGISTER }
        );
    }

    root.replaceChildren();

    const nav = document.createElement('nav');
    nav.className = 'navbar';
    nav.setAttribute('aria-label', 'Main navigation');

    const inner = document.createElement('div');
    inner.className = 'container navbar-inner';

    // Brand
    const brand = document.createElement('a');
    brand.href = ROUTES.HOME;
    brand.className = 'navbar-brand';
    brand.textContent = 'Ecommerce Store';
    inner.appendChild(brand);

    // Desktop links
    const desktopNav = document.createElement('div');
    desktopNav.className = 'navbar-nav';
    for (const item of navItems) {
        const isActive = item.prefix
            ? activePath.startsWith(item.prefix)
            : isPathActive(item.href, activePath);
        const link = createNavLink(item.label, item.href, activePath, {
            badgeId: item.badgeId ?? null,
            badgeCount: item.badgeCount ?? null
        });
        if (isActive && !link.classList.contains('active')) {
            link.classList.add('active');
            link.setAttribute('aria-current', 'page');
        }
        desktopNav.appendChild(link);
    }
    inner.appendChild(desktopNav);

    // Right actions (user info / logout + mobile toggle)
    const actions = document.createElement('div');
    actions.className = 'navbar-actions';

    if (authenticated) {
        const userChip = document.createElement('div');
        userChip.className = 'user-menu flex';

        if (currentUser?.fullName) {
            const nameSpan = document.createElement('span');
            nameSpan.className = 'text-sm text-muted';
            nameSpan.textContent = currentUser.fullName;
            userChip.appendChild(nameSpan);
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
    toggleBtn.textContent = '\u2630';
    actions.appendChild(toggleBtn);

    inner.appendChild(actions);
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
    drawerTitle.textContent = currentUser?.fullName ? currentUser.fullName : 'Menu';

    const drawerClose = document.createElement('button');
    drawerClose.type = 'button';
    drawerClose.className = 'btn btn-ghost btn-sm';
    drawerClose.setAttribute('aria-label', 'Close navigation menu');
    drawerClose.textContent = '\u00D7';

    drawerHeader.appendChild(drawerTitle);
    drawerHeader.appendChild(drawerClose);
    drawer.appendChild(drawerHeader);

    const drawerNav = document.createElement('div');
    drawerNav.className = 'mobile-drawer-nav';
    for (const item of navItems) {
        const isActive = item.prefix
            ? activePath.startsWith(item.prefix)
            : isPathActive(item.href, activePath);

        const mobileLink = createNavLink(item.label, item.href, activePath, {
            badgeId: null,
            badgeCount: null
        });
        if (item.badgeId) {
            const mobileBadge = document.createElement('span');
            mobileBadge.className = 'badge-count';
            mobileBadge.setAttribute('data-cart-badge', 'true');
            mobileBadge.textContent = String(initialCartCount);
            mobileLink.appendChild(mobileBadge);
        }
        if (isActive && !mobileLink.classList.contains('active')) {
            mobileLink.classList.add('active');
            mobileLink.setAttribute('aria-current', 'page');
        }
        drawerNav.appendChild(mobileLink);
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
