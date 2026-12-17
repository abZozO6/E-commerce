/**
 * Storefront Home page controller: loads active categories, brands, and newest arrivals
 * in parallel with skeleton placeholders and graceful partial-error retry handling.
 */

import { isAuthenticated } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { createProductCard, createProductSkeletonCard } from '../components/product-card.js';
import { formatApiErrorMessage } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { getActive as getActiveBrands } from '../services/brands.service.js';
import { refreshNavbarCartCount } from '../services/cart.service.js';
import { getActive as getActiveCategories } from '../services/categories.service.js';
import { getCatalog } from '../services/products.service.js';

function renderInlineRetry(container, message, onRetry) {
    if (!container) return;
    container.className = 'alert alert-error inline-error-box';
    container.replaceChildren();

    const text = document.createElement('span');
    text.textContent = message;

    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'btn btn-outline btn-sm';
    btn.textContent = 'Retry';
    btn.addEventListener('click', onRetry);

    container.appendChild(text);
    container.appendChild(btn);
}

function renderCategories(container, categories) {
    if (!container) return;
    container.replaceChildren();

    const allPill = document.createElement('a');
    allPill.href = ROUTES.PRODUCTS;
    allPill.className = 'category-pill active';
    allPill.textContent = 'All Categories';
    container.appendChild(allPill);

    for (const category of categories) {
        const pill = document.createElement('a');
        pill.href = `${ROUTES.PRODUCTS}?categoryId=${encodeURIComponent(String(category.categoryId))}`;
        pill.className = 'category-pill';
        pill.textContent = category.name;
        container.appendChild(pill);
    }
}

function renderBrands(container, brands) {
    if (!container) return;
    container.replaceChildren();

    if (brands.length === 0) {
        const empty = document.createElement('span');
        empty.className = 'text-sm text-muted';
        empty.textContent = 'No active brands available.';
        container.appendChild(empty);
        return;
    }

    for (const brand of brands) {
        const pill = document.createElement('a');
        pill.href = `${ROUTES.PRODUCTS}?brandId=${encodeURIComponent(String(brand.brandId))}`;
        pill.className = 'brand-pill';
        pill.textContent = brand.name;
        container.appendChild(pill);
    }
}

function renderProducts(container, items) {
    if (!container) return;
    container.replaceChildren();

    if (!items || items.length === 0) {
        const empty = document.createElement('div');
        empty.className = 'empty-state';
        empty.style.gridColumn = '1 / -1';

        const title = document.createElement('h3');
        title.className = 'empty-state-title';
        title.textContent = 'No products available yet';

        const text = document.createElement('p');
        text.className = 'empty-state-text';
        text.textContent = 'Check back soon or browse the full catalog.';

        const cta = document.createElement('a');
        cta.href = ROUTES.PRODUCTS;
        cta.className = 'btn btn-primary btn-sm';
        cta.textContent = 'Browse All Products';

        empty.appendChild(title);
        empty.appendChild(text);
        empty.appendChild(cta);
        container.appendChild(empty);
        return;
    }

    for (const product of items) {
        container.appendChild(createProductCard(product));
    }
}

function showSkeletons(categoriesEl, brandsEl, productsEl) {
    if (categoriesEl) {
        categoriesEl.replaceChildren();
        for (let i = 0; i < 6; i++) {
            const sk = document.createElement('span');
            sk.className = 'skeleton';
            sk.style.width = '112px';
            sk.style.height = '38px';
            sk.style.borderRadius = '9999px';
            sk.style.flexShrink = '0';
            categoriesEl.appendChild(sk);
        }
    }

    if (brandsEl) {
        brandsEl.replaceChildren();
        for (let i = 0; i < 5; i++) {
            const sk = document.createElement('span');
            sk.className = 'skeleton';
            sk.style.width = '90px';
            sk.style.height = '30px';
            sk.style.borderRadius = '9999px';
            brandsEl.appendChild(sk);
        }
    }

    if (productsEl) {
        productsEl.replaceChildren();
        for (let i = 0; i < 6; i++) {
            productsEl.appendChild(createProductSkeletonCard());
        }
    }
}

export async function initHomePage() {
    initNavbar({ activePath: ROUTES.HOME });
    initFooter();

    if (isAuthenticated()) {
        refreshNavbarCartCount();
    }

    const categoriesEl = document.getElementById('home-categories');
    const categoriesErrorEl = document.getElementById('home-categories-error');
    const brandsEl = document.getElementById('home-brands');
    const brandsErrorEl = document.getElementById('home-brands-error');
    const productsEl = document.getElementById('home-products-grid');
    const productsErrorEl = document.getElementById('home-products-error');

    const loadCategories = async () => {
        categoriesErrorEl?.classList.add('hidden');
        try {
            const list = await getActiveCategories({ skipAuthRedirect: true });
            renderCategories(categoriesEl, Array.isArray(list) ? list : []);
        } catch (err) {
            categoriesEl?.replaceChildren();
            renderInlineRetry(
                categoriesErrorEl,
                formatApiErrorMessage(err, 'Unable to load categories.'),
                loadCategories
            );
        }
    };

    const loadBrands = async () => {
        brandsErrorEl?.classList.add('hidden');
        try {
            const list = await getActiveBrands({ skipAuthRedirect: true });
            renderBrands(brandsEl, Array.isArray(list) ? list : []);
        } catch (err) {
            brandsEl?.replaceChildren();
            renderInlineRetry(
                brandsErrorEl,
                formatApiErrorMessage(err, 'Unable to load brands.'),
                loadBrands
            );
        }
    };

    const loadProducts = async () => {
        productsErrorEl?.classList.add('hidden');
        try {
            const paged = await getCatalog(
                { sortBy: 'newest', pageNumber: 1, pageSize: 9 },
                { skipAuthRedirect: true }
            );
            renderProducts(productsEl, paged?.items ?? []);
        } catch (err) {
            productsEl?.replaceChildren();
            renderInlineRetry(
                productsErrorEl,
                formatApiErrorMessage(err, 'Unable to load newest arrivals.'),
                loadProducts
            );
        }
    };

    showSkeletons(categoriesEl, brandsEl, productsEl);
    await Promise.allSettled([loadCategories(), loadBrands(), loadProducts()]);
}

if (typeof document !== 'undefined') {
    initHomePage();
}
