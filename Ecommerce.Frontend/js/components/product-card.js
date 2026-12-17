/**
 * Shared signature Product Card component aligned with Phase 1.5 design tokens
 * and Backend ProductCardDto.
 */

import { ROUTES } from '../config.js';
import { formatCurrency } from '../utils.js';

const PLACEHOLDER_SVG =
    '<svg viewBox="0 0 24 24" width="52" height="52" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"><rect width="18" height="18" x="3" y="3" rx="2" ry="2"/><circle cx="9" cy="9" r="2"/><path d="m21 15-3.086-3.086a2 2 0 0 0-2.828 0L6 21"/></svg>';

const CART_MINI_SVG =
    '<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="8" cy="21" r="1"/><circle cx="19" cy="21" r="1"/><path d="M2.05 2.05h2l2.66 12.42a2 2 0 0 0 2 1.58h9.78a2 2 0 0 0 1.95-1.57l1.65-7.43H5.12"/></svg>';

const STAR_MINI_SVG =
    '<svg viewBox="0 0 24 24" width="12" height="12" fill="currentColor" stroke="currentColor" stroke-width="1"><polygon points="12 2 15.09 8.26 22 9.27 17 14.14 18.18 21.02 12 17.77 5.82 21.02 7 14.14 2 9.27 8.91 8.26 12 2"/></svg>';

function createStaticSvgWrap(markup, className) {
    const span = document.createElement('span');
    if (className) span.className = className;
    span.setAttribute('aria-hidden', 'true');
    span.innerHTML = markup;
    return span;
}

/**
 * Builds the product details link prioritizing slug with ID fallback.
 * @param {{ productId?: number, slug?: string }} product
 * @returns {string}
 */
export function getProductDetailsUrl(product) {
    if (product?.slug && typeof product.slug === 'string' && product.slug.trim()) {
        return `${ROUTES.PRODUCT_DETAILS}?slug=${encodeURIComponent(product.slug.trim())}`;
    }
    const id = product?.productId ?? '';
    return `${ROUTES.PRODUCT_DETAILS}?id=${encodeURIComponent(String(id))}`;
}

/**
 * Renders a signature Phase 1.5 `.product-card` element from a ProductCardDto.
 * @param {{
 *   productId: number,
 *   name: string,
 *   slug?: string,
 *   price: number,
 *   inStock?: boolean,
 *   imageUrl?: string | null,
 *   categoryName?: string,
 *   brandName?: string | null,
 *   averageRating?: number,
 *   totalReviews?: number
 * }} product
 * @param {{ onAddToCart?: (product: object, buttonEl: HTMLButtonElement) => void }} [options]
 * @returns {HTMLElement}
 */
export function createProductCard(product, options = {}) {
    const detailsUrl = getProductDetailsUrl(product);
    const inStock = product?.inStock !== false;
    const avgRating = Number(product?.averageRating) || 0;
    const totalReviews = Number(product?.totalReviews) || 0;
    const productName = product?.name ? String(product.name) : 'Untitled Product';

    const card = document.createElement('article');
    card.className = 'product-card';

    // Media Stage (#F6F7FA, 4:3)
    const media = document.createElement('div');
    media.className = 'product-card-media';

    const mediaLink = document.createElement('a');
    mediaLink.href = detailsUrl;
    mediaLink.className = 'product-card-media-link';
    mediaLink.setAttribute('aria-label', productName);

    const imageUrl = typeof product?.imageUrl === 'string' ? product.imageUrl.trim() : '';
    if (imageUrl && (imageUrl.startsWith('http://') || imageUrl.startsWith('https://') || imageUrl.startsWith('/'))) {
        const img = document.createElement('img');
        img.src = imageUrl;
        img.alt = productName;
        img.loading = 'lazy';
        img.addEventListener?.('error', () => {
            mediaLink.replaceChildren(createStaticSvgWrap(PLACEHOLDER_SVG, 'product-card-stage-icon'));
        });
        mediaLink.appendChild(img);
    } else {
        mediaLink.appendChild(createStaticSvgWrap(PLACEHOLDER_SVG, 'product-card-stage-icon'));
    }
    media.appendChild(mediaLink);

    if (avgRating > 0 && totalReviews > 0) {
        const ratingChip = document.createElement('span');
        ratingChip.className = 'rating-chip';
        ratingChip.appendChild(createStaticSvgWrap(STAR_MINI_SVG, 'rating-chip-star'));
        const ratingText = document.createElement('span');
        ratingText.textContent = `${avgRating.toFixed(1)}/5`;
        ratingChip.appendChild(ratingText);
        media.appendChild(ratingChip);
    }

    if (!inStock) {
        const outBadge = document.createElement('span');
        outBadge.className = 'product-card-badge badge badge-danger';
        outBadge.textContent = 'Out of stock';
        media.appendChild(outBadge);
    } else if (avgRating >= 4.5 && totalReviews > 0) {
        const topBadge = document.createElement('span');
        topBadge.className = 'product-badge-top';
        topBadge.textContent = 'Top rated';
        media.appendChild(topBadge);
    }

    card.appendChild(media);

    // Body
    const body = document.createElement('div');
    body.className = 'product-card-body';

    const metaParts = [];
    if (product?.categoryName) metaParts.push(String(product.categoryName));
    if (product?.brandName) metaParts.push(String(product.brandName));
    if (metaParts.length > 0) {
        const meta = document.createElement('div');
        meta.className = 'product-card-meta';
        meta.textContent = metaParts.join(' \u2022 ');
        body.appendChild(meta);
    }

    const titleEl = document.createElement('h3');
    titleEl.className = 'product-card-title';
    const titleLink = document.createElement('a');
    titleLink.href = detailsUrl;
    titleLink.textContent = productName;
    titleEl.appendChild(titleLink);
    body.appendChild(titleEl);

    card.appendChild(body);

    // Actions: Signature Price Pill CTA
    const actions = document.createElement('div');
    actions.className = 'product-card-actions';

    const formattedPrice = formatCurrency(product?.price);
    if (typeof options.onAddToCart === 'function') {
        const ctaBtn = document.createElement('button');
        ctaBtn.type = 'button';
        ctaBtn.className = 'price-pill-btn';
        ctaBtn.disabled = !inStock;
        ctaBtn.appendChild(createStaticSvgWrap(CART_MINI_SVG));
        const priceSpan = document.createElement('span');
        priceSpan.textContent = inStock ? formattedPrice : `${formattedPrice} (Unavailable)`;
        ctaBtn.appendChild(priceSpan);
        ctaBtn.addEventListener('click', () => options.onAddToCart(product, ctaBtn));
        actions.appendChild(ctaBtn);
    } else {
        const ctaLink = document.createElement('a');
        ctaLink.href = detailsUrl;
        ctaLink.className = 'price-pill-btn';
        ctaLink.appendChild(createStaticSvgWrap(CART_MINI_SVG));
        const priceSpan = document.createElement('span');
        priceSpan.textContent = formattedPrice;
        ctaLink.appendChild(priceSpan);
        actions.appendChild(ctaLink);
    }

    card.appendChild(actions);
    return card;
}

/**
 * Renders a shimmer skeleton card matching `.product-card` dimensions.
 * @returns {HTMLElement}
 */
export function createProductSkeletonCard() {
    const card = document.createElement('div');
    card.className = 'product-card skeleton-product-card';
    card.setAttribute('aria-hidden', 'true');

    const media = document.createElement('div');
    media.className = 'skeleton skeleton-product-media';

    const titleLine = document.createElement('div');
    titleLine.className = 'skeleton skeleton-text';
    titleLine.style.width = '78%';
    titleLine.style.marginInline = 'auto';

    const btnLine = document.createElement('div');
    btnLine.className = 'skeleton skeleton-pill-btn';

    card.appendChild(media);
    card.appendChild(titleLine);
    card.appendChild(btnLine);
    return card;
}
