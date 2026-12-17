/**
 * Shopping Cart API service using canonical /api/cart and /api/cart/items endpoints.
 */

import { api } from '../api.js';
import { isAuthenticated } from '../auth.js';

function dispatchCartUpdated(count) {
    if (typeof globalThis.window?.dispatchEvent !== 'function') {
        return;
    }

    const evt =
        typeof globalThis.CustomEvent === 'function'
            ? new globalThis.CustomEvent('cart:updated', { detail: { count } })
            : { type: 'cart:updated', detail: { count } };

    globalThis.window.dispatchEvent(evt);
}

/**
 * Gets or creates the authenticated user's active shopping cart.
 * @param {object} [options]
 */
export function getCart(options = {}) {
    return api.get('/api/cart', options);
}

/**
 * Refreshes the UpdatedAt timestamp on the authenticated user's cart.
 * @param {object} [options]
 */
export function touchCart(options = {}) {
    return api.post('/api/cart/touch', undefined, options);
}

/**
 * Deletes the authenticated user's shopping cart and all items.
 * @param {object} [options]
 */
export function clearCart(options = {}) {
    return api.delete('/api/cart', options);
}

/**
 * Returns all line items in the authenticated user's shopping cart.
 * @param {object} [options]
 */
export function getItems(options = {}) {
    return api.get('/api/cart/items', options);
}

/**
 * Returns enriched cart item details (productName, unitPrice, imageUrl, isAvailable).
 * @param {object} [options]
 */
export function getItemsDetails(options = {}) {
    return api.get('/api/cart/items/details', options);
}

/**
 * Adds a product to the cart or increments its quantity within available stock.
 * @param {{ productId: number, quantity: number }} payload
 * @param {object} [options]
 */
export function addItem({ productId, quantity }, options = {}) {
    return api.post('/api/cart/items', { productId, quantity }, options);
}

/**
 * Updates the quantity of an existing cart item within available stock.
 * @param {number} cartItemId
 * @param {{ quantity: number }} payload
 * @param {object} [options]
 */
export function updateItemQuantity(cartItemId, { quantity }, options = {}) {
    return api.put(`/api/cart/items/${cartItemId}`, { quantity }, options);
}

/**
 * Removes a specific item from the authenticated user's shopping cart.
 * @param {number} cartItemId
 * @param {object} [options]
 */
export function removeItem(cartItemId, options = {}) {
    return api.delete(`/api/cart/items/${cartItemId}`, options);
}

/**
 * Removes all items from the authenticated user's shopping cart.
 * @param {object} [options]
 */
export function clearItems(options = {}) {
    return api.delete('/api/cart/items', options);
}

/**
 * Fetches /api/cart/items when authenticated, sums item quantities, and dispatches
 * the 'cart:updated' window event so the navbar badge stays in sync.
 * Swallows non-fatal errors cleanly.
 * @param {object} [options]
 * @returns {Promise<number>}
 */
export async function refreshNavbarCartCount(options = {}) {
    if (!isAuthenticated()) {
        dispatchCartUpdated(0);
        return 0;
    }

    try {
        const items = await getItems({ skipAuthRedirect: true, ...options });
        const count = Array.isArray(items)
            ? items.reduce((sum, item) => sum + (Number(item?.quantity) || 0), 0)
            : 0;
        dispatchCartUpdated(count);
        return count;
    } catch {
        return 0;
    }
}
