/**
 * Orders API service: customer checkout/orders/cancel and Admin order management/audit logs.
 */

import { api } from '../api.js';

/**
 * Gets paginated orders placed by the authenticated user.
 * @param {{ pageNumber?: number, pageSize?: number }} [pagination]
 * @param {object} [options]
 */
export function getMyOrders({ pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get('/api/Orders/my', {
        ...options,
        params: { pageNumber, pageSize }
    });
}

/**
 * Gets a specific order belonging to the authenticated user.
 * @param {number} id
 * @param {object} [options]
 */
export function getMyOrderById(id, options = {}) {
    return api.get(`/api/Orders/my/${id}`, options);
}

/**
 * Creates a new order from the authenticated user's cart.
 * @param {{ addressId: number, couponCode?: string | null, paymentMethod: string }} payload
 * @param {object} [options]
 */
export function create(payload, options = {}) {
    return api.post('/api/Orders', payload, options);
}

/**
 * Cancels a pending order belonging to the authenticated user.
 * @param {number} id
 * @param {object} [payload]
 * @param {object} [options]
 */
export function cancelMyOrder(id, payload = undefined, options = {}) {
    return api.post(`/api/Orders/my/${id}/cancel`, payload, options);
}

/**
 * Admin-only paginated list of orders with an optional status filter.
 * @param {{ status?: string | null, pageNumber?: number, pageSize?: number }} [filters]
 * @param {object} [options]
 */
export function getAll({ status = null, pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get('/api/Orders', {
        ...options,
        params: { status, pageNumber, pageSize }
    });
}

/**
 * Admin-only lookup of any order by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Orders/${id}`, options);
}

/**
 * Admin-only atomic order status update with payment validation and audit logging.
 * @param {number} id
 * @param {{ newStatus: string, reason?: string | null }} payload
 * @param {object} [options]
 */
export function updateStatus(id, payload, options = {}) {
    return api.put(`/api/Orders/${id}/status`, payload, options);
}

/**
 * Admin-only order cancellation with payment validation, inventory restoration, and audit logging.
 * @param {number} id
 * @param {object} [payload]
 * @param {object} [options]
 */
export function cancelAdminOrder(id, payload = undefined, options = {}) {
    return api.post(`/api/Orders/${id}/cancel`, payload, options);
}

/**
 * Admin-only status audit log trail for a specific order.
 * @param {number} id
 * @param {object} [options]
 */
export function getAuditLogs(id, options = {}) {
    return api.get(`/api/Orders/${id}/audit-logs`, options);
}
