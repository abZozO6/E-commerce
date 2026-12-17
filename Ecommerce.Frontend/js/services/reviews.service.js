/**
 * Product Reviews API service: paginated product reviews, summaries, and user review CRUD.
 */

import { api } from '../api.js';

/**
 * Gets paginated reviews for a product.
 * @param {number} productId
 * @param {{ pageNumber?: number, pageSize?: number }} [pagination]
 * @param {object} [options]
 */
export function getByProductId(productId, { pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get(`/api/products/${productId}/reviews`, {
        ...options,
        params: { pageNumber, pageSize }
    });
}

/**
 * Gets paginated detailed reviews (with reviewer fullName) for a product.
 * @param {number} productId
 * @param {{ pageNumber?: number, pageSize?: number }} [pagination]
 * @param {object} [options]
 */
export function getDetailsByProductId(productId, { pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get(`/api/products/${productId}/reviews/details`, {
        ...options,
        params: { pageNumber, pageSize }
    });
}

/**
 * Gets aggregate rating summary (averageRating, totalReviews) for a product.
 * @param {number} productId
 * @param {object} [options]
 */
export function getSummary(productId, options = {}) {
    return api.get(`/api/products/${productId}/reviews/summary`, options);
}

/**
 * Gets a single review by ID for a product.
 * @param {number} productId
 * @param {number} reviewId
 * @param {object} [options]
 */
export function getById(productId, reviewId, options = {}) {
    return api.get(`/api/products/${productId}/reviews/${reviewId}`, options);
}

/**
 * Gets paginated product reviews written by the authenticated user.
 * @param {{ pageNumber?: number, pageSize?: number }} [pagination]
 * @param {object} [options]
 */
export function getMyReviews({ pageNumber = 1, pageSize = 20 } = {}, options = {}) {
    return api.get('/api/reviews/my', {
        ...options,
        params: { pageNumber, pageSize }
    });
}

/**
 * Creates a review for a verified-purchase product as the authenticated user.
 * @param {number} productId
 * @param {{ rating: number, comment?: string | null }} payload
 * @param {object} [options]
 */
export function create(productId, { rating, comment }, options = {}) {
    return api.post(`/api/products/${productId}/reviews`, { rating, comment }, options);
}

/**
 * Updates a review written by the authenticated user.
 * @param {number} productId
 * @param {number} reviewId
 * @param {{ rating: number, comment?: string | null }} payload
 * @param {object} [options]
 */
export function update(productId, reviewId, { rating, comment }, options = {}) {
    return api.put(`/api/products/${productId}/reviews/${reviewId}`, { rating, comment }, options);
}

/**
 * Deletes a review owned by the authenticated user (or any review if Admin).
 * @param {number} productId
 * @param {number} reviewId
 * @param {object} [options]
 */
export function remove(productId, reviewId, options = {}) {
    return api.delete(`/api/products/${productId}/reviews/${reviewId}`, options);
}
