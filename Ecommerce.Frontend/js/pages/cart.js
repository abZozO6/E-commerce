/**
 * Shopping Cart page controller: item listing, unavailable item guard (D-01),
 * quantity updates with 409 sync recovery, item removal, and subtotal summary.
 */

import { requireAuth } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar, updateCartBadge } from '../components/navbar.js';
import { showApiError, showToast } from '../components/toast.js';
import { ROUTES } from '../config.js';
import {
    clearItems,
    getItemsDetails,
    removeItem,
    updateItemQuantity
} from '../services/cart.service.js';
import { formatCurrency, setButtonLoading } from '../utils.js';

const PLACEHOLDER_SVG =
    '<svg viewBox="0 0 24 24" width="32" height="32" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"><rect width="18" height="18" x="3" y="3" rx="2" ry="2"/><circle cx="9" cy="9" r="2"/><path d="m21 15-3.086-3.086a2 2 0 0 0-2.828 0L6 21"/></svg>';

function isSafeImageUrl(url) {
    if (!url || typeof url !== 'string') return false;
    const trimmed = url.trim();
    return trimmed.startsWith('http://') || trimmed.startsWith('https://') || trimmed.startsWith('/');
}

/**
 * Returns true if any cart item has isAvailable === false.
 * @param {Array<{ isAvailable?: boolean }>} items
 * @returns {boolean}
 */
export function hasUnavailableItems(items) {
    return Array.isArray(items) && items.some((item) => item?.isAvailable === false);
}

/**
 * Returns true when cart is non-empty and all items are available.
 * @param {Array<{ isAvailable?: boolean }>} items
 * @returns {boolean}
 */
export function canProceedToCheckout(items) {
    return Array.isArray(items) && items.length > 0 && !hasUnavailableItems(items);
}

/**
 * Calculates total item quantity, unavailable item count, and exact 2-decimal subtotal in cents.
 * @param {Array<{ unitPrice?: number, quantity?: number, isAvailable?: boolean }>} items
 * @returns {{ itemCount: number, subtotal: number, unavailableCount: number }}
 */
export function calculateCartTotals(items) {
    if (!Array.isArray(items) || items.length === 0) {
        return { itemCount: 0, subtotal: 0, unavailableCount: 0 };
    }

    let itemCount = 0;
    let subtotalCents = 0;
    let unavailableCount = 0;

    for (const item of items) {
        const qty = Math.max(0, Number.parseInt(item?.quantity, 10) || 0);
        const unitCents = Math.round((Number(item?.unitPrice) || 0) * 100);
        itemCount += qty;
        subtotalCents += unitCents * qty;
        if (item?.isAvailable === false) {
            unavailableCount += 1;
        }
    }

    return {
        itemCount,
        subtotal: Number((subtotalCents / 100).toFixed(2)),
        unavailableCount
    };
}

export async function initCartPage() {
    const user = await requireAuth();
    if (!user) return;

    initNavbar({ activePath: ROUTES.CART });
    initFooter();

    const itemsContainer = document.getElementById('cart-items-container');
    const summaryCard = document.getElementById('cart-summary-card');
    const summaryCount = document.getElementById('cart-summary-count');
    const summarySubtotal = document.getElementById('cart-summary-subtotal');
    const summaryTotal = document.getElementById('cart-summary-total');
    const checkoutBtn = document.getElementById('cart-checkout-btn');
    const clearBtn = document.getElementById('cart-clear-btn');
    const unavailableAlert = document.getElementById('cart-unavailable-alert');

    const setCheckoutEnabled = (enabled) => {
        if (!checkoutBtn) return;
        if (enabled) {
            checkoutBtn.removeAttribute('aria-disabled');
            checkoutBtn.removeAttribute('tabindex');
            checkoutBtn.style.pointerEvents = '';
            checkoutBtn.style.opacity = '';
        } else {
            checkoutBtn.setAttribute('aria-disabled', 'true');
            checkoutBtn.setAttribute('tabindex', '-1');
            checkoutBtn.style.pointerEvents = 'none';
            checkoutBtn.style.opacity = '0.5';
        }
    };

    checkoutBtn?.addEventListener('click', (event) => {
        if (checkoutBtn.getAttribute('aria-disabled') === 'true') {
            event.preventDefault();
        }
    });

    const renderEmptyCart = () => {
        itemsContainer.replaceChildren();
        summaryCard?.classList.add('hidden');
        clearBtn?.classList.add('hidden');
        unavailableAlert?.classList.add('hidden');

        const contentWrap = document.getElementById('cart-content');
        if (contentWrap) {
            contentWrap.className = '';
        }

        const empty = document.createElement('div');
        empty.className = 'empty-state';

        const title = document.createElement('h2');
        title.className = 'empty-state-title';
        title.textContent = 'Your shopping cart is empty';

        const text = document.createElement('p');
        text.className = 'empty-state-text';
        text.textContent = 'Browse our catalog and add items to get started.';

        const cta = document.createElement('a');
        cta.href = ROUTES.PRODUCTS;
        cta.className = 'btn btn-primary';
        cta.textContent = 'Browse Products';

        empty.append(title, text, cta);
        itemsContainer.appendChild(empty);
    };

    const renderCart = (items) => {
        const totals = calculateCartTotals(items);
        updateCartBadge(totals.itemCount);

        if (!items || items.length === 0) {
            renderEmptyCart();
            return;
        }

        const contentWrap = document.getElementById('cart-content');
        if (contentWrap) {
            contentWrap.className = 'two-column';
        }

        summaryCard?.classList.remove('hidden');
        clearBtn?.classList.remove('hidden');

        if (summaryCount) summaryCount.textContent = String(totals.itemCount);
        if (summarySubtotal) summarySubtotal.textContent = formatCurrency(totals.subtotal);
        if (summaryTotal) summaryTotal.textContent = formatCurrency(totals.subtotal);

        const blocked = hasUnavailableItems(items);
        if (blocked && unavailableAlert) {
            unavailableAlert.textContent =
                'One or more items in your cart are currently unavailable or out of stock. Remove unavailable items before proceeding to checkout.';
            unavailableAlert.classList.remove('hidden');
        } else {
            unavailableAlert?.classList.add('hidden');
        }
        setCheckoutEnabled(canProceedToCheckout(items));

        itemsContainer.replaceChildren();

        for (const item of items) {
            const isAvailable = item.isAvailable !== false;
            const lineTotal = Number((((Math.round((Number(item.unitPrice) || 0) * 100)) * item.quantity) / 100).toFixed(2));

            const card = document.createElement('article');
            card.className = isAvailable ? 'cart-item-card' : 'cart-item-card is-unavailable';

            // Thumbnail
            const thumb = document.createElement('div');
            thumb.className = 'cart-item-thumb';
            if (isSafeImageUrl(item.imageUrl)) {
                const img = document.createElement('img');
                img.src = item.imageUrl;
                img.alt = item.productName || 'Product image';
                img.addEventListener('error', () => {
                    thumb.innerHTML = PLACEHOLDER_SVG;
                });
                thumb.appendChild(img);
            } else {
                thumb.innerHTML = PLACEHOLDER_SVG;
            }

            // Info
            const info = document.createElement('div');
            info.className = 'cart-item-info';

            const title = document.createElement('h3');
            title.className = 'cart-item-title';
            const link = document.createElement('a');
            link.href = `${ROUTES.PRODUCT_DETAILS}?id=${encodeURIComponent(String(item.productId))}`;
            link.textContent = item.productName || `Product #${item.productId}`;
            title.appendChild(link);
            info.appendChild(title);

            const priceLine = document.createElement('span');
            priceLine.className = 'text-sm text-secondary';
            priceLine.textContent = `${formatCurrency(item.unitPrice)} each`;
            info.appendChild(priceLine);

            if (!isAvailable) {
                const badge = document.createElement('span');
                badge.className = 'badge badge-danger';
                badge.style.alignSelf = 'flex-start';
                badge.textContent = 'Unavailable \u2014 remove to checkout';
                info.appendChild(badge);
            }

            // Controls (stepper + line total + remove)
            const controls = document.createElement('div');
            controls.className = 'cart-item-controls';

            const lineTotalEl = document.createElement('span');
            lineTotalEl.className = 'cart-item-line-total';
            lineTotalEl.textContent = formatCurrency(lineTotal);

            const stepper = document.createElement('div');
            stepper.className = 'quantity-stepper';

            const decBtn = document.createElement('button');
            decBtn.type = 'button';
            decBtn.className = 'quantity-stepper-btn';
            decBtn.setAttribute('aria-label', 'Decrease quantity');
            decBtn.textContent = '\u2212';
            decBtn.disabled = !isAvailable || item.quantity <= 1;

            const qtyVal = document.createElement('span');
            qtyVal.className = 'quantity-stepper-value';
            qtyVal.textContent = String(item.quantity);

            const incBtn = document.createElement('button');
            incBtn.type = 'button';
            incBtn.className = 'quantity-stepper-btn';
            incBtn.setAttribute('aria-label', 'Increase quantity');
            incBtn.textContent = '+';
            incBtn.disabled = !isAvailable;

            const updateQty = async (nextQty, activeBtn) => {
                decBtn.disabled = true;
                incBtn.disabled = true;
                setButtonLoading(activeBtn, true);
                try {
                    await updateItemQuantity(item.cartItemId, { quantity: nextQty });
                    await loadCart();
                } catch (err) {
                    showApiError(err, 'Unable to update item quantity.');
                    await loadCart();
                } finally {
                    setButtonLoading(activeBtn, false);
                }
            };

            decBtn.addEventListener('click', () => updateQty(item.quantity - 1, decBtn));
            incBtn.addEventListener('click', () => updateQty(item.quantity + 1, incBtn));

            stepper.append(decBtn, qtyVal, incBtn);

            const removeBtn = document.createElement('button');
            removeBtn.type = 'button';
            removeBtn.className = 'btn btn-ghost btn-sm';
            removeBtn.style.color = 'var(--color-danger)';
            removeBtn.textContent = 'Remove';
            removeBtn.addEventListener('click', async () => {
                setButtonLoading(removeBtn, true, 'Removing...');
                try {
                    await removeItem(item.cartItemId);
                    showToast('Item removed from cart.', 'success');
                    await loadCart();
                } catch (err) {
                    showApiError(err, 'Unable to remove item.');
                } finally {
                    setButtonLoading(removeBtn, false);
                }
            });

            controls.append(lineTotalEl, stepper, removeBtn);
            card.append(thumb, info, controls);
            itemsContainer.appendChild(card);
        }
    };

    const loadCart = async () => {
        try {
            const items = await getItemsDetails();
            renderCart(Array.isArray(items) ? items : []);
        } catch (err) {
            showApiError(err, 'Unable to load shopping cart.');
        }
    };

    clearBtn?.addEventListener('click', async () => {
        const confirmed =
            typeof window.confirm === 'function'
                ? window.confirm('Remove all items from your shopping cart?')
                : true;
        if (!confirmed) return;

        setButtonLoading(clearBtn, true, 'Clearing...');
        try {
            await clearItems();
            showToast('Shopping cart cleared.', 'success');
            await loadCart();
        } catch (err) {
            showApiError(err, 'Unable to clear shopping cart.');
        } finally {
            setButtonLoading(clearBtn, false);
        }
    });

    await loadCart();
}

if (typeof document !== 'undefined') {
    initCartPage();
}
