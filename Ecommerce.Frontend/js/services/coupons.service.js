/**
 * Coupons API service: customer coupon validation and Admin coupon CRUD.
 */

import { api } from '../api.js';

/**
 * Validates a coupon code against the supplied order amount.
 * CouponsController.ValidateCoupon binds `code` and `orderAmount` via [FromQuery].
 * @param {{ code: string, orderAmount: number }} payload
 * @param {object} [options]
 */
export function validate({ code, orderAmount }, options = {}) {
    return api.post('/api/Coupons/validate', undefined, {
        ...options,
        params: { code, orderAmount }
    });
}

/**
 * Admin-only listing of all coupons.
 * @param {object} [options]
 */
export function getAll(options = {}) {
    return api.get('/api/Coupons', options);
}

/**
 * Admin-only lookup of a coupon by ID.
 * @param {number} id
 * @param {object} [options]
 */
export function getById(id, options = {}) {
    return api.get(`/api/Coupons/${id}`, options);
}

/**
 * Admin-only lookup of a coupon by code.
 * @param {string} code
 * @param {object} [options]
 */
export function getByCode(code, options = {}) {
    return api.get(`/api/Coupons/code/${encodeURIComponent(code)}`, options);
}

/**
 * Admin-only coupon creation.
 * @param {object} payload - CreateCouponDto
 * @param {object} [options]
 */
export function create(payload, options = {}) {
    return api.post('/api/Coupons', payload, options);
}

/**
 * Admin-only coupon update.
 * @param {number} id
 * @param {object} payload - UpdateCouponDto
 * @param {object} [options]
 */
export function update(id, payload, options = {}) {
    return api.put(`/api/Coupons/${id}`, payload, options);
}

/**
 * Admin-only coupon deletion.
 * @param {number} id
 * @param {object} [options]
 */
export function remove(id, options = {}) {
    return api.delete(`/api/Coupons/${id}`, options);
}
