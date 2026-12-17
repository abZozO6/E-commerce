/**
 * Shared footer component rendered inside #footer-root.
 */

import { ROUTES } from '../config.js';

/**
 * Renders the storefront footer into #footer-root.
 * @returns {HTMLElement | null}
 */
export function initFooter() {
    if (typeof document === 'undefined') return null;

    const root = document.getElementById('footer-root');
    if (!root) return null;

    root.classList.add('footer');
    root.replaceChildren();

    const container = document.createElement('div');
    container.className = 'container footer-inner';

    const copy = document.createElement('p');
    copy.className = 'text-muted';
    copy.style.margin = '0';
    copy.textContent = `\u00A9 ${new Date().getFullYear()} Ecommerce Store. All rights reserved.`;

    const linksNav = document.createElement('nav');
    linksNav.className = 'footer-links';
    linksNav.setAttribute('aria-label', 'Footer navigation');

    const footerLinks = [
        { label: 'Home', href: ROUTES.HOME },
        { label: 'Products', href: ROUTES.PRODUCTS },
        { label: 'Cart', href: ROUTES.CART },
        { label: 'Orders', href: ROUTES.ORDERS },
        { label: 'Profile', href: ROUTES.PROFILE }
    ];

    for (const item of footerLinks) {
        const a = document.createElement('a');
        a.href = item.href;
        a.textContent = item.label;
        linksNav.appendChild(a);
    }

    container.appendChild(copy);
    container.appendChild(linksNav);
    root.appendChild(container);

    return root;
}
