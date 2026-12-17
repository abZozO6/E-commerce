import test from 'node:test';
import assert from 'node:assert/strict';

const {
    resolveProductIdentifier,
    validateQuantityInput,
    validateReviewForm,
    canEditReview,
    canDeleteReview,
    mapReviewSubmissionError,
    mapAddToCartError,
    sortProductImages,
    sortProductSpecifications
} = await import('../js/pages/product-details.js');
const { ApiError } = await import('../js/api.js');
const { escapeHtml } = await import('../js/utils.js');

test('resolveProductIdentifier resolves ?id=, ?slug=, and rejects missing/invalid params', () => {
    assert.deepEqual(resolveProductIdentifier('?id=5'), { mode: 'id', slug: null, id: 5 });
    assert.deepEqual(resolveProductIdentifier('?slug=laptop-pro'), { mode: 'slug', slug: 'laptop-pro', id: null });
    assert.deepEqual(resolveProductIdentifier('?id=5&slug=laptop-pro'), { mode: 'slug', slug: 'laptop-pro', id: null });
    assert.equal(resolveProductIdentifier('?id=abc'), null);
    assert.equal(resolveProductIdentifier('?id=0'), null);
    assert.equal(resolveProductIdentifier('?id=-3'), null);
    assert.equal(resolveProductIdentifier(''), null);
});

test('validateQuantityInput and validateReviewForm enforce rating 1..5 and comment <= 1000 chars', () => {
    assert.deepEqual(validateQuantityInput('3'), { valid: true, quantity: 3, error: null });
    assert.equal(validateQuantityInput('0').valid, false);
    assert.equal(validateQuantityInput('1.5').valid, false);
    assert.equal(validateQuantityInput('abc').valid, false);

    const validReview = validateReviewForm({ rating: 5, comment: '  Great sound quality!  ' });
    assert.equal(validReview.isValid, true);
    assert.deepEqual(validReview.payload, { rating: 5, comment: 'Great sound quality!' });

    const invalidRating = validateReviewForm({ rating: 6, comment: 'Too high' });
    assert.equal(invalidRating.isValid, false);
    assert.ok(invalidRating.errors.rating);

    const longComment = 'a'.repeat(1001);
    const overLimit = validateReviewForm({ rating: 4, comment: longComment });
    assert.equal(overLimit.isValid, false);
    assert.ok(overLimit.errors.comment);

    const exact1000 = validateReviewForm({ rating: 4, comment: 'a'.repeat(1000) });
    assert.equal(exact1000.isValid, true);
});

test('canEditReview allows owner-only and canDeleteReview allows owner or Admin', () => {
    const review = { reviewId: 10, userId: 42 };
    const owner = { userId: 42, role: 'Customer' };
    const otherCustomer = { userId: 99, role: 'Customer' };
    const admin = { userId: 1, role: 'Admin' };

    assert.equal(canEditReview(review, owner), true);
    assert.equal(canEditReview(review, otherCustomer), false);
    assert.equal(canEditReview(review, admin), false);
    assert.equal(canEditReview(review, null), false);

    assert.equal(canDeleteReview(review, owner), true);
    assert.equal(canDeleteReview(review, otherCustomer), false);
    assert.equal(canDeleteReview(review, admin), true);
    assert.equal(canDeleteReview(review, null), false);
});

test('mapReviewSubmissionError and mapAddToCartError format 403 and 409 clearly', () => {
    const err403 = new ApiError('Forbidden', { status: 403 });
    assert.equal(
        mapReviewSubmissionError(err403),
        'Only customers who have purchased this product can leave a review.'
    );

    const err409Review = new ApiError('Conflict', {
        status: 409,
        detail: 'You have already reviewed this product.'
    });
    assert.equal(mapReviewSubmissionError(err409Review), 'You have already reviewed this product.');

    const err409Cart = new ApiError('Conflict', {
        status: 409,
        detail: 'Requested quantity exceeds available stock.'
    });
    assert.equal(mapAddToCartError(err409Cart), 'Requested quantity exceeds available stock.');
});

test('sortProductImages, sortProductSpecifications, and XSS escaping handle untrusted payloads safely', () => {
    const sortedImgs = sortProductImages([
        { productImageId: 2, isPrimary: false, displayOrder: 1 },
        { productImageId: 3, isPrimary: true, displayOrder: 5 },
        { productImageId: 1, isPrimary: false, displayOrder: 0 }
    ]);
    assert.deepEqual(sortedImgs.map((i) => i.productImageId), [3, 1, 2]);

    const sortedSpecs = sortProductSpecifications([
        { specId: 2, specName: 'Weight', specValue: '250g', displayOrder: 2 },
        { specId: 1, specName: 'Driver', specValue: '<script>alert(1)</script>', displayOrder: 1 }
    ]);
    assert.deepEqual(sortedSpecs.map((s) => s.specId), [1, 2]);

    // Verify XSS escaping on description, specification value, and review comment
    const xssPayload = '<img src=x onerror="alert(\'xss\')"> & <b>bold</b>';
    const escaped = escapeHtml(xssPayload);
    assert.ok(!escaped.includes('<'));
    assert.ok(!escaped.includes('>'));
    assert.equal(
        escaped,
        '&lt;img src=x onerror=&quot;alert(&#39;xss&#39;)&quot;&gt; &amp; &lt;b&gt;bold&lt;/b&gt;'
    );
});
