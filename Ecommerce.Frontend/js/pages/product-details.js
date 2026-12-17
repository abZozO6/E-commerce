/**
 * Product Details & Reviews page controller: gallery, specs, Add to Cart,
 * rating summary, paginated reviews, verified-purchase create, and edit/delete.
 */

import { getCurrentUser, isAuthenticated } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { renderPagination } from '../components/pagination.js';
import { showToast } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { addItem, refreshNavbarCartCount } from '../services/cart.service.js';
import {
    getBySlug,
    getDetailsById,
    getImages,
    getSpecifications
} from '../services/products.service.js';
import {
    create as createReview,
    getDetailsByProductId as getReviewDetails,
    getSummary as getReviewSummary,
    remove as removeReview,
    update as updateReview
} from '../services/reviews.service.js';
import { attachImageFallback, formatCurrency, formatDate, isSafeHttpUrl, setButtonLoading } from '../utils.js';

const MAX_REVIEW_COMMENT_LENGTH = 1000;
const REVIEWS_PAGE_SIZE = 10;

const PLACEHOLDER_SVG =
    '<svg viewBox="0 0 24 24" width="72" height="72" fill="none" stroke="currentColor" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"><rect width="18" height="18" x="3" y="3" rx="2" ry="2"/><circle cx="9" cy="9" r="2"/><path d="m21 15-3.086-3.086a2 2 0 0 0-2.828 0L6 21"/></svg>';

function createPlaceholderStage() {
    const wrap = document.createElement('span');
    wrap.className = 'product-card-stage-icon';
    wrap.setAttribute('aria-hidden', 'true');
    wrap.innerHTML = PLACEHOLDER_SVG;
    return wrap;
}

function isSafeImageUrl(url) {
    return isSafeHttpUrl(url, { allowRelative: true });
}

/**
 * Resolves `?slug=` or `?id=` from URL search string.
 * @param {string} [searchString]
 * @returns {{ mode: 'slug' | 'id', slug: string | null, id: number | null } | null}
 */
export function resolveProductIdentifier(searchString = '') {
    const params = new URLSearchParams(searchString);
    const rawSlug = params.get('slug');
    if (rawSlug && rawSlug.trim()) {
        return { mode: 'slug', slug: rawSlug.trim(), id: null };
    }

    const rawId = params.get('id');
    if (rawId && /^\d+$/.test(rawId.trim())) {
        const id = Number.parseInt(rawId.trim(), 10);
        if (id > 0) {
            return { mode: 'id', slug: null, id };
        }
    }

    return null;
}

/**
 * Validates Add-to-Cart integer quantity (>= 1).
 * @param {unknown} rawValue
 * @returns {{ valid: boolean, quantity: number | null, error: string | null }}
 */
export function validateQuantityInput(rawValue) {
    const str = String(rawValue ?? '').trim();
    if (!/^\d+$/.test(str)) {
        return { valid: false, quantity: null, error: 'Quantity must be a whole number of at least 1.' };
    }
    const qty = Number.parseInt(str, 10);
    if (!Number.isInteger(qty) || qty < 1) {
        return { valid: false, quantity: null, error: 'Quantity must be at least 1.' };
    }
    return { valid: true, quantity: qty, error: null };
}

/**
 * Validates review rating (1..5) and optional comment (<= 1000 chars).
 * @param {{ rating: unknown, comment?: unknown }} values
 * @returns {{ isValid: boolean, errors: { rating?: string, comment?: string }, payload: { rating: number, comment: string | null } }}
 */
export function validateReviewForm({ rating, comment = '' } = {}) {
    const errors = {};
    const numRating = Number(rating);

    if (!Number.isInteger(numRating) || numRating < 1 || numRating > 5) {
        errors.rating = 'Please select a rating between 1 and 5.';
    }

    const text = typeof comment === 'string' ? comment.trim() : '';
    if (text.length > MAX_REVIEW_COMMENT_LENGTH) {
        errors.comment = `Comment cannot exceed ${MAX_REVIEW_COMMENT_LENGTH} characters.`;
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            rating: numRating,
            comment: text.length > 0 ? text : null
        }
    };
}

/**
 * Returns true if the user owns the review and can edit it.
 * @param {{ userId?: number } | null | undefined} review
 * @param {{ userId?: number } | null | undefined} user
 * @returns {boolean}
 */
export function canEditReview(review, user) {
    if (!review || !user) return false;
    return Number(review.userId) > 0 && Number(review.userId) === Number(user.userId);
}

/**
 * Returns true if the user owns the review OR has the Admin role.
 * @param {{ userId?: number } | null | undefined} review
 * @param {{ userId?: number, role?: string } | null | undefined} user
 * @returns {boolean}
 */
export function canDeleteReview(review, user) {
    if (!review || !user) return false;
    if (user.role === 'Admin') return true;
    return Number(review.userId) > 0 && Number(review.userId) === Number(user.userId);
}

/**
 * Maps review creation/update API errors into clear user-facing copy.
 * @param {unknown} error
 * @returns {string}
 */
export function mapReviewSubmissionError(error) {
    if (!error || typeof error !== 'object') {
        return 'Unable to submit review right now.';
    }
    if (error.status === 403) {
        return 'Only customers who have purchased this product can leave a review.';
    }
    if (error.status === 409) {
        return error.detail || error.message || 'You have already reviewed this product.';
    }
    if (error.status === 400 && error.errors && typeof error.errors === 'object') {
        for (const val of Object.values(error.errors)) {
            if (Array.isArray(val) && val[0]) return val[0];
            if (typeof val === 'string' && val) return val;
        }
    }
    return error.detail || error.message || 'Unable to submit review right now.';
}

/**
 * Maps Add-to-Cart API errors into clear user-facing copy.
 * @param {unknown} error
 * @returns {string}
 */
export function mapAddToCartError(error) {
    if (!error || typeof error !== 'object') {
        return 'Unable to add item to cart.';
    }
    if (error.status === 409) {
        return error.detail || error.message || 'This item is unavailable or exceeds available stock.';
    }
    return error.detail || error.message || 'Unable to add item to cart.';
}

/**
 * Sorts product images placing the primary image first, then by displayOrder.
 * @param {Array<object>} images
 * @returns {Array<object>}
 */
export function sortProductImages(images) {
    if (!Array.isArray(images)) return [];
    return [...images].sort((a, b) => {
        if (Boolean(a?.isPrimary) !== Boolean(b?.isPrimary)) {
            return a?.isPrimary ? -1 : 1;
        }
        const orderDiff = (Number(a?.displayOrder) || 0) - (Number(b?.displayOrder) || 0);
        if (orderDiff !== 0) return orderDiff;
        return (Number(a?.productImageId) || 0) - (Number(b?.productImageId) || 0);
    });
}

/**
 * Sorts product specifications ascending by displayOrder.
 * @param {Array<object>} specs
 * @returns {Array<object>}
 */
export function sortProductSpecifications(specs) {
    if (!Array.isArray(specs)) return [];
    return [...specs].sort((a, b) => {
        const orderDiff = (Number(a?.displayOrder) || 0) - (Number(b?.displayOrder) || 0);
        if (orderDiff !== 0) return orderDiff;
        return (Number(a?.specId) || 0) - (Number(b?.specId) || 0);
    });
}

function renderNotFoundState(root, message = 'This product could not be found or is currently unavailable.') {
    root.replaceChildren();
    const empty = document.createElement('div');
    empty.className = 'empty-state';

    const title = document.createElement('h1');
    title.className = 'empty-state-title';
    title.textContent = 'Product Not Found / Unavailable';

    const text = document.createElement('p');
    text.className = 'empty-state-text';
    text.textContent = message;

    const backLink = document.createElement('a');
    backLink.href = ROUTES.PRODUCTS;
    backLink.className = 'btn btn-primary';
    backLink.textContent = 'Back to Products';

    empty.appendChild(title);
    empty.appendChild(text);
    empty.appendChild(backLink);
    root.appendChild(empty);
}

function renderStarString(rating) {
    const filled = Math.max(0, Math.min(5, Math.round(Number(rating) || 0)));
    return '\u2605'.repeat(filled) + '\u2606'.repeat(5 - filled);
}

export async function initProductDetailsPage() {
    initNavbar({ activePath: ROUTES.PRODUCTS });
    initFooter();

    if (isAuthenticated()) {
        refreshNavbarCartCount();
    }

    const root = document.getElementById('product-details-root');
    if (!root) return;

    const identifier = resolveProductIdentifier(window.location.search);
    if (!identifier) {
        renderNotFoundState(root, 'No valid product ID or slug was specified.');
        return;
    }

    let product;
    try {
        product =
            identifier.mode === 'slug'
                ? await getBySlug(identifier.slug, { skipAuthRedirect: true })
                : await getDetailsById(identifier.id, { skipAuthRedirect: true });
    } catch (err) {
        if (err?.status === 404 || err?.status === 400) {
            renderNotFoundState(root);
            return;
        }
        renderNotFoundState(root, err?.detail || err?.message || 'Unable to load product details.');
        return;
    }

    if (!product) {
        renderNotFoundState(root);
        return;
    }

    document.title = `${product.name} - Ecommerce Store`;

    const [imagesRes, specsRes, summaryRes, reviewsRes] = await Promise.allSettled([
        getImages(product.productId, { skipAuthRedirect: true }),
        getSpecifications(product.productId, { skipAuthRedirect: true }),
        getReviewSummary(product.productId, { skipAuthRedirect: true }),
        getReviewDetails(product.productId, { pageNumber: 1, pageSize: REVIEWS_PAGE_SIZE }, { skipAuthRedirect: true })
    ]);

    const rawImages = imagesRes.status === 'fulfilled' && Array.isArray(imagesRes.value) ? imagesRes.value : [];
    const sortedImages = sortProductImages(rawImages);
    if (sortedImages.length === 0 && isSafeImageUrl(product.imageUrl)) {
        sortedImages.push({
            productImageId: 0,
            imageUrl: product.imageUrl,
            altText: product.name,
            isPrimary: true,
            displayOrder: 0
        });
    }

    const sortedSpecs =
        specsRes.status === 'fulfilled' && Array.isArray(specsRes.value)
            ? sortProductSpecifications(specsRes.value)
            : [];

    let ratingSummary =
        summaryRes.status === 'fulfilled' && summaryRes.value
            ? summaryRes.value
            : {
                productId: product.productId,
                averageRating: product.averageRating ?? 0,
                totalReviews: product.totalReviews ?? 0
            };

    let pagedReviews =
        reviewsRes.status === 'fulfilled' && reviewsRes.value
            ? reviewsRes.value
            : { items: [], pageNumber: 1, pageSize: REVIEWS_PAGE_SIZE, totalCount: 0, totalPages: 0 };

    let currentReviewsPage = pagedReviews.pageNumber || 1;
    const currentUser = isAuthenticated() ? getCurrentUser() : null;

    root.replaceChildren();

    // Breadcrumbs
    const breadcrumbs = document.createElement('nav');
    breadcrumbs.className = 'breadcrumbs';
    breadcrumbs.setAttribute('aria-label', 'Breadcrumb');

    const homeLink = document.createElement('a');
    homeLink.href = ROUTES.HOME;
    homeLink.textContent = 'Home';
    const sep1 = document.createElement('span');
    sep1.textContent = '/';
    const catLink = document.createElement('a');
    catLink.href = `${ROUTES.PRODUCTS}?categoryId=${encodeURIComponent(String(product.categoryId))}`;
    catLink.textContent = product.categoryName || 'Products';
    const sep2 = document.createElement('span');
    sep2.textContent = '/';
    const currentCrumb = document.createElement('span');
    currentCrumb.textContent = product.name;
    breadcrumbs.append(homeLink, sep1, catLink, sep2, currentCrumb);
    root.appendChild(breadcrumbs);

    // Top 2-Column Product Layout
    const topGrid = document.createElement('div');
    topGrid.className = 'product-detail-layout';

    // Gallery Column
    const gallery = document.createElement('div');
    gallery.className = 'product-gallery';

    const mainStage = document.createElement('div');
    mainStage.className = 'product-main-stage';

    const setMainImage = (imgObj) => {
        mainStage.replaceChildren();
        if (imgObj && isSafeImageUrl(imgObj.imageUrl)) {
            const img = document.createElement('img');
            img.src = imgObj.imageUrl;
            img.alt = imgObj.altText || product.name;
            attachImageFallback(img, () => {
                mainStage.replaceChildren(createPlaceholderStage());
            });
            mainStage.appendChild(img);
        } else {
            mainStage.appendChild(createPlaceholderStage());
        }
    };

    setMainImage(sortedImages[0] ?? null);
    gallery.appendChild(mainStage);

    if (sortedImages.length > 1) {
        const thumbsStrip = document.createElement('div');
        thumbsStrip.className = 'product-thumbnails';

        sortedImages.forEach((imgObj, idx) => {
            if (!isSafeImageUrl(imgObj.imageUrl)) return;
            const thumbBtn = document.createElement('button');
            thumbBtn.type = 'button';
            thumbBtn.className = idx === 0 ? 'product-thumb-btn active' : 'product-thumb-btn';
            thumbBtn.setAttribute('aria-label', imgObj.altText || `View image ${idx + 1}`);

            const thumbImg = document.createElement('img');
            thumbImg.src = imgObj.imageUrl;
            thumbImg.alt = imgObj.altText || product.name;
            attachImageFallback(thumbImg, () => {
                const fallback = createPlaceholderStage();
                fallback.style.transform = 'scale(0.5)';
                thumbBtn.replaceChildren(fallback);
            });
            thumbBtn.appendChild(thumbImg);

            thumbBtn.addEventListener('click', () => {
                for (const sibling of thumbsStrip.querySelectorAll('.product-thumb-btn')) {
                    sibling.classList.remove('active');
                }
                thumbBtn.classList.add('active');
                setMainImage(imgObj);
            });

            thumbsStrip.appendChild(thumbBtn);
        });

        gallery.appendChild(thumbsStrip);
    }

    topGrid.appendChild(gallery);

    // Purchase Summary Column
    const summaryCard = document.createElement('div');
    summaryCard.className = 'product-summary-card';

    const titleEl = document.createElement('h1');
    titleEl.className = 'product-detail-title';
    titleEl.textContent = product.name;
    summaryCard.appendChild(titleEl);

    const metaRow = document.createElement('div');
    metaRow.className = 'product-meta-row';

    const ratingPill = document.createElement('span');
    ratingPill.className = 'product-rating-pill';
    const starSpan = document.createElement('span');
    starSpan.className = 'product-rating-star';
    starSpan.textContent = '\u2605';
    const ratingValSpan = document.createElement('span');
    ratingValSpan.id = 'product-header-rating';
    ratingValSpan.textContent =
        (ratingSummary.totalReviews ?? 0) > 0
            ? `${Number(ratingSummary.averageRating).toFixed(1)} (${ratingSummary.totalReviews} reviews)`
            : 'No reviews yet';
    ratingPill.append(starSpan, ratingValSpan);
    metaRow.appendChild(ratingPill);

    if (product.brandName) {
        const brandSpan = document.createElement('span');
        brandSpan.textContent = `Brand: ${product.brandName}`;
        metaRow.appendChild(brandSpan);
    }

    if (product.sku) {
        const skuSpan = document.createElement('span');
        skuSpan.textContent = `SKU: ${product.sku}`;
        metaRow.appendChild(skuSpan);
    }

    summaryCard.appendChild(metaRow);

    const priceEl = document.createElement('div');
    priceEl.className = 'product-detail-price';
    priceEl.textContent = formatCurrency(product.price);
    summaryCard.appendChild(priceEl);

    const factsBox = document.createElement('div');
    factsBox.className = 'product-facts';

    const availRow = document.createElement('div');
    availRow.className = 'product-fact-row';
    const availLabel = document.createElement('span');
    availLabel.textContent = 'Availability';
    const availBadge = document.createElement('span');
    availBadge.className = product.inStock ? 'badge badge-success' : 'badge badge-danger';
    availBadge.textContent = product.inStock ? 'In Stock' : 'Out of Stock';
    availRow.append(availLabel, availBadge);
    factsBox.appendChild(availRow);

    if (product.warrantyMonths !== null && product.warrantyMonths !== undefined) {
        const warrantyRow = document.createElement('div');
        warrantyRow.className = 'product-fact-row';
        const wLabel = document.createElement('span');
        wLabel.textContent = 'Warranty';
        const wVal = document.createElement('strong');
        wVal.textContent = `${product.warrantyMonths} ${product.warrantyMonths === 1 ? 'month' : 'months'}`;
        warrantyRow.append(wLabel, wVal);
        factsBox.appendChild(warrantyRow);
    }

    summaryCard.appendChild(factsBox);

    // Quantity Stepper + Add to Cart CTA
    const purchaseErrorEl = document.createElement('div');
    purchaseErrorEl.className = 'alert alert-error hidden';
    purchaseErrorEl.setAttribute('role', 'alert');

    const purchaseRow = document.createElement('div');
    purchaseRow.className = 'purchase-row';

    const stepper = document.createElement('div');
    stepper.className = 'quantity-stepper';

    const decBtn = document.createElement('button');
    decBtn.type = 'button';
    decBtn.className = 'quantity-stepper-btn';
    decBtn.setAttribute('aria-label', 'Decrease quantity');
    decBtn.textContent = '\u2212';
    decBtn.disabled = !product.inStock;

    const qtyInput = document.createElement('input');
    qtyInput.type = 'number';
    qtyInput.min = '1';
    qtyInput.step = '1';
    qtyInput.value = '1';
    qtyInput.className = 'quantity-input';
    qtyInput.setAttribute('aria-label', 'Quantity');
    qtyInput.disabled = !product.inStock;

    const incBtn = document.createElement('button');
    incBtn.type = 'button';
    incBtn.className = 'quantity-stepper-btn';
    incBtn.setAttribute('aria-label', 'Increase quantity');
    incBtn.textContent = '+';
    incBtn.disabled = !product.inStock;

    decBtn.addEventListener('click', () => {
        const cur = Number.parseInt(qtyInput.value, 10) || 1;
        qtyInput.value = String(Math.max(1, cur - 1));
    });

    incBtn.addEventListener('click', () => {
        const cur = Number.parseInt(qtyInput.value, 10) || 1;
        qtyInput.value = String(cur + 1);
    });

    stepper.append(decBtn, qtyInput, incBtn);

    const addCartBtn = document.createElement('button');
    addCartBtn.type = 'button';
    addCartBtn.className = 'btn btn-primary btn-lg add-to-cart-btn';
    addCartBtn.disabled = !product.inStock;
    addCartBtn.textContent = product.inStock ? 'Add to Cart' : 'Currently Unavailable';

    addCartBtn.addEventListener('click', async () => {
        purchaseErrorEl.classList.add('hidden');

        if (!isAuthenticated()) {
            const currentUrl = `${window.location.pathname}${window.location.search}`;
            showToast('Please sign in to add items to your cart.', 'info');
            window.location.href = `${ROUTES.LOGIN}?redirect=${encodeURIComponent(currentUrl)}`;
            return;
        }

        const qtyCheck = validateQuantityInput(qtyInput.value);
        if (!qtyCheck.valid) {
            purchaseErrorEl.textContent = qtyCheck.error;
            purchaseErrorEl.classList.remove('hidden');
            return;
        }

        setButtonLoading(addCartBtn, true, 'Adding...');
        try {
            await addItem({ productId: product.productId, quantity: qtyCheck.quantity });
            await refreshNavbarCartCount();
            showToast(`Added ${qtyCheck.quantity} to cart.`, 'success');
        } catch (err) {
            const msg = mapAddToCartError(err);
            purchaseErrorEl.textContent = msg;
            purchaseErrorEl.classList.remove('hidden');
            showToast(msg, 'error');
        } finally {
            setButtonLoading(addCartBtn, false);
        }
    });

    purchaseRow.append(stepper, addCartBtn);
    summaryCard.append(purchaseRow, purchaseErrorEl);

    topGrid.appendChild(summaryCard);
    root.appendChild(topGrid);

    // Description Section
    if (product.description && product.description.trim()) {
        const descCard = document.createElement('section');
        descCard.className = 'card';
        const descHeader = document.createElement('div');
        descHeader.className = 'card-header';
        const descTitle = document.createElement('h2');
        descTitle.style.margin = '0';
        descTitle.textContent = 'Description';
        descHeader.appendChild(descTitle);

        const descBody = document.createElement('div');
        descBody.className = 'card-body';
        const descP = document.createElement('p');
        descP.className = 'product-description-text';
        descP.textContent = product.description;
        descBody.appendChild(descP);

        descCard.append(descHeader, descBody);
        root.appendChild(descCard);
    }

    // Specifications Section (hidden cleanly if empty)
    if (sortedSpecs.length > 0) {
        const specsSection = document.createElement('section');
        specsSection.className = 'stack-sm';
        const specsTitle = document.createElement('h2');
        specsTitle.textContent = 'Specifications';
        specsSection.appendChild(specsTitle);

        const tableWrap = document.createElement('div');
        tableWrap.className = 'table-wrapper';
        const table = document.createElement('table');
        table.className = 'table specs-table';
        const tbody = document.createElement('tbody');

        for (const spec of sortedSpecs) {
            const tr = document.createElement('tr');
            const th = document.createElement('th');
            th.scope = 'row';
            th.textContent = spec.specName;
            const td = document.createElement('td');
            td.textContent = spec.specValue;
            tr.append(th, td);
            tbody.appendChild(tr);
        }

        table.appendChild(tbody);
        tableWrap.appendChild(table);
        specsSection.appendChild(tableWrap);
        root.appendChild(specsSection);
    }

    // Reviews Section
    const reviewsSection = document.createElement('section');
    reviewsSection.className = 'stack';
    const reviewsHeading = document.createElement('h2');
    reviewsHeading.textContent = 'Customer Reviews';
    reviewsSection.appendChild(reviewsHeading);

    const reviewsLayout = document.createElement('div');
    reviewsLayout.className = 'reviews-layout';

    // Rating Summary Card
    const summaryBox = document.createElement('aside');
    summaryBox.className = 'rating-summary-card';
    const scoreBig = document.createElement('div');
    scoreBig.className = 'rating-score-big';
    const scoreStars = document.createElement('div');
    scoreStars.className = 'review-stars';
    const scoreCount = document.createElement('p');
    scoreCount.className = 'text-sm text-muted';
    scoreCount.style.margin = '0';
    summaryBox.append(scoreBig, scoreStars, scoreCount);
    reviewsLayout.appendChild(summaryBox);

    const renderSummaryBox = () => {
        const total = Number(ratingSummary?.totalReviews) || 0;
        const avg = Number(ratingSummary?.averageRating) || 0;
        scoreBig.textContent = total > 0 ? avg.toFixed(1) : '0.0';
        scoreStars.textContent = renderStarString(avg);
        scoreCount.textContent = total === 1 ? 'Based on 1 review' : `Based on ${total} reviews`;

        const hdrRating = document.getElementById('product-header-rating');
        if (hdrRating) {
            hdrRating.textContent = total > 0 ? `${avg.toFixed(1)} (${total} reviews)` : 'No reviews yet';
        }
    };
    renderSummaryBox();

    // Right column: Composer + Reviews List + Pagination
    const reviewsMain = document.createElement('div');
    reviewsMain.className = 'stack';

    const composerCard = document.createElement('div');
    composerCard.className = 'card';
    const composerHeader = document.createElement('div');
    composerHeader.className = 'card-header';
    const composerTitle = document.createElement('h3');
    composerTitle.style.margin = '0';
    composerTitle.textContent = 'Write a Review';
    composerHeader.appendChild(composerTitle);

    const composerBody = document.createElement('div');
    composerBody.className = 'card-body';

    const reviewsListEl = document.createElement('div');
    reviewsListEl.className = 'review-list';
    const reviewsPaginationEl = document.createElement('div');

    const refreshReviewsAndSummary = async (page = currentReviewsPage) => {
        const [sumRes, listRes] = await Promise.allSettled([
            getReviewSummary(product.productId, { skipAuthRedirect: true }),
            getReviewDetails(product.productId, { pageNumber: page, pageSize: REVIEWS_PAGE_SIZE }, { skipAuthRedirect: true })
        ]);
        if (sumRes.status === 'fulfilled' && sumRes.value) {
            ratingSummary = sumRes.value;
            renderSummaryBox();
        }
        if (listRes.status === 'fulfilled' && listRes.value) {
            pagedReviews = listRes.value;
            currentReviewsPage = pagedReviews.pageNumber || 1;
            renderReviewCards();
        }
    };

    if (!currentUser) {
        const guestBox = document.createElement('div');
        guestBox.className = 'flex-between';
        const guestText = document.createElement('span');
        guestText.className = 'text-sm text-secondary';
        guestText.textContent = 'Have you purchased this product? Sign in to share your feedback.';
        const currentUrl = `${window.location.pathname}${window.location.search}`;
        const loginLink = document.createElement('a');
        loginLink.href = `${ROUTES.LOGIN}?redirect=${encodeURIComponent(currentUrl)}`;
        loginLink.className = 'btn btn-primary btn-sm';
        loginLink.textContent = 'Sign in to write a review';
        guestBox.append(guestText, loginLink);
        composerBody.appendChild(guestBox);
    } else {
        const reviewAlertEl = document.createElement('div');
        reviewAlertEl.className = 'alert alert-error hidden';
        reviewAlertEl.style.marginBottom = 'var(--space-4)';
        reviewAlertEl.setAttribute('role', 'alert');

        const reviewForm = document.createElement('form');
        reviewForm.noValidate = true;

        const ratingGroup = document.createElement('div');
        ratingGroup.className = 'form-group';
        const ratingLabel = document.createElement('label');
        ratingLabel.htmlFor = 'review-rating';
        ratingLabel.className = 'form-label';
        ratingLabel.textContent = 'Rating';
        const ratingSelect = document.createElement('select');
        ratingSelect.id = 'review-rating';
        ratingSelect.className = 'form-select';
        for (let r = 5; r >= 1; r--) {
            const opt = document.createElement('option');
            opt.value = String(r);
            opt.textContent = `${r} ${r === 1 ? 'Star' : 'Stars'}`;
            ratingSelect.appendChild(opt);
        }
        ratingGroup.append(ratingLabel, ratingSelect);

        const commentGroup = document.createElement('div');
        commentGroup.className = 'form-group';
        const commentLabel = document.createElement('label');
        commentLabel.htmlFor = 'review-comment';
        commentLabel.className = 'form-label';
        commentLabel.textContent = 'Comment (optional)';
        const commentArea = document.createElement('textarea');
        commentArea.id = 'review-comment';
        commentArea.className = 'form-textarea';
        commentArea.maxLength = MAX_REVIEW_COMMENT_LENGTH;
        commentArea.placeholder = 'Share what you liked or how the product performs...';

        const counterEl = document.createElement('div');
        counterEl.className = 'char-counter';
        counterEl.textContent = `0 / ${MAX_REVIEW_COMMENT_LENGTH}`;

        const commentErrEl = document.createElement('span');
        commentErrEl.className = 'form-error';

        commentArea.addEventListener('input', () => {
            const len = commentArea.value.length;
            counterEl.textContent = `${len} / ${MAX_REVIEW_COMMENT_LENGTH}`;
            counterEl.classList.toggle('is-over', len > MAX_REVIEW_COMMENT_LENGTH);
            commentArea.classList.remove('is-invalid');
            commentErrEl.textContent = '';
            reviewAlertEl.classList.add('hidden');
        });

        commentGroup.append(commentLabel, commentArea, counterEl, commentErrEl);

        const submitReviewBtn = document.createElement('button');
        submitReviewBtn.type = 'submit';
        submitReviewBtn.className = 'btn btn-primary';
        submitReviewBtn.textContent = 'Submit Review';

        reviewForm.addEventListener('submit', async (event) => {
            event.preventDefault();
            reviewAlertEl.classList.add('hidden');
            commentErrEl.textContent = '';

            const check = validateReviewForm({
                rating: ratingSelect.value,
                comment: commentArea.value
            });

            if (!check.isValid) {
                if (check.errors.comment) {
                    commentArea.classList.add('is-invalid');
                    commentErrEl.textContent = check.errors.comment;
                }
                if (check.errors.rating) {
                    reviewAlertEl.textContent = check.errors.rating;
                    reviewAlertEl.classList.remove('hidden');
                }
                return;
            }

            setButtonLoading(submitReviewBtn, true, 'Submitting...');
            try {
                await createReview(product.productId, check.payload);
                commentArea.value = '';
                counterEl.textContent = `0 / ${MAX_REVIEW_COMMENT_LENGTH}`;
                ratingSelect.value = '5';
                showToast('Review submitted!', 'success');
                await refreshReviewsAndSummary(1);
            } catch (err) {
                const msg = mapReviewSubmissionError(err);
                reviewAlertEl.textContent = msg;
                reviewAlertEl.classList.remove('hidden');
            } finally {
                setButtonLoading(submitReviewBtn, false);
            }
        });

        reviewForm.append(ratingGroup, commentGroup, submitReviewBtn);
        composerBody.append(reviewAlertEl, reviewForm);
    }

    composerCard.append(composerHeader, composerBody);
    reviewsMain.appendChild(composerCard);

    const renderReviewCards = () => {
        reviewsListEl.replaceChildren();
        const items = pagedReviews?.items ?? [];

        if (items.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'empty-state';
            const eTitle = document.createElement('h4');
            eTitle.className = 'empty-state-title';
            eTitle.textContent = 'No reviews yet';
            const eText = document.createElement('p');
            eText.className = 'empty-state-text';
            eText.textContent = 'Be the first verified buyer to review this product.';
            empty.append(eTitle, eText);
            reviewsListEl.appendChild(empty);
            renderPagination(reviewsPaginationEl, pagedReviews, () => {});
            return;
        }

        for (const review of items) {
            const card = document.createElement('article');
            card.className = 'review-card';

            const hdr = document.createElement('div');
            hdr.className = 'review-card-header';

            const authorBlock = document.createElement('div');
            const authorName = document.createElement('strong');
            authorName.textContent = review.userFullName || 'Customer';
            const dateEl = document.createElement('div');
            dateEl.className = 'text-xs text-muted';
            dateEl.textContent = formatDate(review.createdAt);
            authorBlock.append(authorName, dateEl);

            const rightMeta = document.createElement('div');
            rightMeta.className = 'flex';
            const stars = document.createElement('span');
            stars.className = 'review-stars';
            stars.setAttribute('aria-label', `${review.rating} out of 5 stars`);
            stars.textContent = renderStarString(review.rating);
            rightMeta.appendChild(stars);

            const actions = document.createElement('div');
            actions.className = 'review-actions';

            const commentP = document.createElement('p');
            commentP.className = 'review-comment';
            commentP.textContent = review.comment || '';

            if (canEditReview(review, currentUser)) {
                const editBtn = document.createElement('button');
                editBtn.type = 'button';
                editBtn.className = 'btn btn-ghost btn-sm';
                editBtn.textContent = 'Edit';

                editBtn.addEventListener('click', () => {
                    if (card.querySelector('.review-edit-form')) return;

                    const editForm = document.createElement('form');
                    editForm.className = 'review-edit-form stack-sm';

                    const editRating = document.createElement('select');
                    editRating.className = 'form-select';
                    for (let r = 5; r >= 1; r--) {
                        const opt = document.createElement('option');
                        opt.value = String(r);
                        opt.textContent = `${r} ${r === 1 ? 'Star' : 'Stars'}`;
                        if (r === Number(review.rating)) opt.selected = true;
                        editRating.appendChild(opt);
                    }

                    const editComment = document.createElement('textarea');
                    editComment.className = 'form-textarea';
                    editComment.maxLength = MAX_REVIEW_COMMENT_LENGTH;
                    editComment.value = review.comment ?? '';

                    const editErr = document.createElement('span');
                    editErr.className = 'form-error';

                    const editActions = document.createElement('div');
                    editActions.className = 'flex';
                    const saveBtn = document.createElement('button');
                    saveBtn.type = 'submit';
                    saveBtn.className = 'btn btn-primary btn-sm';
                    saveBtn.textContent = 'Save Changes';

                    const cancelBtn = document.createElement('button');
                    cancelBtn.type = 'button';
                    cancelBtn.className = 'btn btn-secondary btn-sm';
                    cancelBtn.textContent = 'Cancel';
                    cancelBtn.addEventListener('click', () => {
                        editForm.remove();
                        commentP.classList.remove('hidden');
                    });

                    editForm.addEventListener('submit', async (ev) => {
                        ev.preventDefault();
                        editErr.textContent = '';
                        const check = validateReviewForm({
                            rating: editRating.value,
                            comment: editComment.value
                        });
                        if (!check.isValid) {
                            editErr.textContent = check.errors.comment || check.errors.rating || 'Invalid review.';
                            return;
                        }

                        setButtonLoading(saveBtn, true, 'Saving...');
                        try {
                            await updateReview(product.productId, review.reviewId, check.payload);
                            showToast('Review updated.', 'success');
                            await refreshReviewsAndSummary(currentReviewsPage);
                        } catch (err) {
                            editErr.textContent = mapReviewSubmissionError(err);
                        } finally {
                            setButtonLoading(saveBtn, false);
                        }
                    });

                    editActions.append(saveBtn, cancelBtn);
                    editForm.append(editRating, editComment, editErr, editActions);
                    commentP.classList.add('hidden');
                    card.appendChild(editForm);
                });

                actions.appendChild(editBtn);
            }

            if (canDeleteReview(review, currentUser)) {
                const delBtn = document.createElement('button');
                delBtn.type = 'button';
                delBtn.className = 'btn btn-ghost btn-sm';
                delBtn.style.color = 'var(--color-danger)';
                delBtn.textContent = 'Delete';

                delBtn.addEventListener('click', async () => {
                    const confirmed =
                        typeof window.confirm === 'function'
                            ? window.confirm('Are you sure you want to delete this review?')
                            : true;
                    if (!confirmed) return;

                    setButtonLoading(delBtn, true, 'Deleting...');
                    try {
                        await removeReview(product.productId, review.reviewId);
                        showToast('Review deleted.', 'success');
                        const nextPage = items.length === 1 && currentReviewsPage > 1 ? currentReviewsPage - 1 : currentReviewsPage;
                        await refreshReviewsAndSummary(nextPage);
                    } catch (err) {
                        showToast(mapReviewSubmissionError(err), 'error');
                    } finally {
                        setButtonLoading(delBtn, false);
                    }
                });

                actions.appendChild(delBtn);
            }

            if (actions.children.length > 0) {
                rightMeta.appendChild(actions);
            }

            hdr.append(authorBlock, rightMeta);
            card.append(hdr);
            if (review.comment) {
                card.appendChild(commentP);
            } else {
                commentP.textContent = '(No written comment)';
                commentP.className = 'text-sm text-muted';
                card.appendChild(commentP);
            }

            reviewsListEl.appendChild(card);
        }

        renderPagination(reviewsPaginationEl, pagedReviews, async (targetPage) => {
            await refreshReviewsAndSummary(targetPage);
        });
    };

    renderReviewCards();
    reviewsMain.append(reviewsListEl, reviewsPaginationEl);
    reviewsLayout.appendChild(reviewsMain);
    reviewsSection.appendChild(reviewsLayout);
    root.appendChild(reviewsSection);
}

if (typeof document !== 'undefined') {
    initProductDetailsPage();
}
