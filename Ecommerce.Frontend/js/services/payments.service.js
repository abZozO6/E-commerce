/**
 * Payments API service: payment initiation/retry, lookup, COD collection, refunds, and audit logs.
 */

import { api } from '../api.js';

/**
 * Initiates a payment attempt for an order belonging to the authenticated user.
 * @param {number} orderId
 * @param {{ provider: string }} payload
 * @param {object} [options]
 */
export function initiateForOrder(orderId, payload, options = {}) {
    return api.post(`/api/Payments/order/${orderId}`, payload, options);
}

/**
 * Retries a failed payment attempt for an order belonging to the authenticated user.
 * @param {number} orderId
 * @param {{ provider: string }} payload
 * @param {object} [options]
 */
export function retryForOrder(orderId, payload, options = {}) {
    return api.post(`/api/Payments/order/${orderId}/retry`, payload, options);
}

/**
 * Gets a single payment belonging to the authenticated user.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Payments/${id}`, options);
}

/**
 * Gets all payment records for an order belonging to the authenticated user.
 * @param {number} orderId
 * @param {object} [options]
 */
export function getByOrderId(orderId, options = {}) {
    return api.get(`/api/Payments/order/${orderId}`, options);
}

/**
 * Admin-only paginated list of payments across orders with an optional status filter.
 * @param {{ status?: string | null, pageNumber?: number, pageSize?: number }} [filters]
 * @param {object} [options]
 */
export function getAll({ status = null, pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get('/api/Payments', {
        ...options,
        params: { status, pageNumber, pageSize }
    });
}

/**
 * Admin-only manual payment status update with audit logging.
 * @param {number} id
 * @param {{ newStatus: string, transactionReference?: string | null, reason: string }} payload
 * @param {object} [options]
 */
export function updateStatus(id, payload, options = {}) {
    return api.put(`/api/Payments/${id}/status`, payload, options);
}

/**
 * Admin-only Cash on Delivery payment collection for an order.
 * @param {number} orderId
 * @param {{ collectionReference?: string | null, reason: string }} payload
 * @param {object} [options]
 */
export function collectCod(orderId, payload, options = {}) {
    return api.post(`/api/Payments/order/${orderId}/collect-cod`, payload, options);
}

/**
 * Admin-only full refund initiation for a Succeeded payment.
 * @param {number} id
 * @param {{ reason: string }} payload
 * @param {object} [options]
 */
export function refund(id, payload, options = {}) {
    return api.post(`/api/Payments/${id}/refund`, payload, options);
}

/**
 * Admin-only payment status audit log trail.
 * @param {number} id
 * @param {object} [options]
 */
export function getAuditLogs(id, options = {}) {
    return api.get(`/api/Payments/${id}/audit-logs`, options);
}
