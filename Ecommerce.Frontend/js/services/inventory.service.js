/**
 * Inventory Transactions API service using canonical /api/inventory-transactions routes (Admin only).
 */

import { api } from '../api.js';

/**
 * Gets a single inventory transaction by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/inventory-transactions/${id}`, options);
}

/**
 * Gets paginated inventory transactions for a specific product.
 * @param {number} productId
 * @param {{ pageNumber?: number, pageSize?: number }} [pagination]
 * @param {object} [options]
 */
export function getByProductId(productId, { pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get(`/api/inventory-transactions/product/${productId}`, {
        ...options,
        params: { pageNumber, pageSize }
    });
}

/**
 * Gets all inventory transactions linked to a specific order.
 * @param {number} orderId
 * @param {object} [options]
 */
export function getByOrderId(orderId, options = {}) {
    return api.get(`/api/inventory-transactions/order/${orderId}`, options);
}
