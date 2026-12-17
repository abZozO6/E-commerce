import test from 'node:test';
import assert from 'node:assert/strict';

const {
    generateSlug,
    isValidHttpUrl,
    getAvailableParentCategories,
    validateCategoryForm,
    validateBrandForm
} = await import('../js/pages/admin/categories-brands.js');

const {
    toDateTimeLocalInput,
    fromDateTimeLocalInput,
    validateCouponForm,
    getCouponStatusInfo,
    filterCoupons
} = await import('../js/pages/admin/coupons.js');

test('generateSlug, getAvailableParentCategories, and validateCategoryForm enforce slug & self-parent guard', () => {
    assert.equal(generateSlug('  Audio & Studio Pro!  '), 'audio-studio-pro');
    assert.equal(generateSlug('Smart_Home  2026'), 'smart-home-2026');

    const cats = [
        { categoryId: 1, name: 'Electronics' },
        { categoryId: 2, name: 'Audio' },
        { categoryId: 3, name: 'Headphones' }
    ];
    assert.deepEqual(
        getAvailableParentCategories(cats, 2).map((c) => c.categoryId),
        [1, 3]
    );
    assert.deepEqual(
        getAvailableParentCategories(cats, null).map((c) => c.categoryId),
        [1, 2, 3]
    );

    const selfParent = validateCategoryForm({ name: 'Audio', parentCategoryId: 2, isActive: true }, 2);
    assert.equal(selfParent.isValid, false);
    assert.ok(selfParent.errors.parentCategoryId);

    const valid = validateCategoryForm({ name: '  Audio  ', parentCategoryId: '1', isActive: true }, 2);
    assert.equal(valid.isValid, true);
    assert.deepEqual(valid.payload, { name: 'Audio', parentCategoryId: 1, isActive: true });
});

test('isValidHttpUrl and validateBrandForm reject javascript: and relative URLs and accept https:// or empty', () => {
    assert.equal(isValidHttpUrl(''), true);
    assert.equal(isValidHttpUrl(null), true);
    assert.equal(isValidHttpUrl('https://cdn.example.com/logo.png'), true);
    assert.equal(isValidHttpUrl('http://localhost:5000/logo.png'), true);

    assert.equal(isValidHttpUrl('javascript:alert(1)'), false);
    assert.equal(isValidHttpUrl('data:image/png;base64,abc'), false);
    assert.equal(isValidHttpUrl('/assets/logo.png'), false);
    assert.equal(isValidHttpUrl('logo.png'), false);

    const invalidBrand = validateBrandForm({ name: 'BrandX', logoUrl: 'javascript:alert(1)' });
    assert.equal(invalidBrand.isValid, false);
    assert.ok(invalidBrand.errors.logoUrl);

    const validBrand = validateBrandForm({ name: '  SoundCraft ', logoUrl: ' https://example.com/sc.png ', isActive: true });
    assert.equal(validBrand.isValid, true);
    assert.deepEqual(validBrand.payload, {
        name: 'SoundCraft',
        logoUrl: 'https://example.com/sc.png',
        isActive: true
    });
});

test('validateCouponForm and datetime-local <-> UTC ISO conversion enforce bounds and window order', () => {
    const sampleUtc = '2026-12-20T14:30:00.000Z';
    const localStr = toDateTimeLocalInput(sampleUtc);
    assert.match(localStr, /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/);
    const roundTripIso = fromDateTimeLocalInput(localStr);
    assert.equal(Date.parse(roundTripIso), Date.parse(sampleUtc));

    const pctOver100 = validateCouponForm({
        code: 'save150',
        discountType: 'Percentage',
        discountValue: 150,
        minOrderAmount: 0,
        startsAt: '2026-12-01T10:00',
        expiresAt: '2026-12-31T10:00'
    });
    assert.equal(pctOver100.isValid, false);
    assert.ok(pctOver100.errors.discountValue);

    const invertedWindow = validateCouponForm({
        code: 'save20',
        discountType: 'Percentage',
        discountValue: 20,
        minOrderAmount: 50,
        startsAt: '2026-12-31T10:00',
        expiresAt: '2026-12-01T10:00'
    });
    assert.equal(invertedWindow.isValid, false);
    assert.ok(invertedWindow.errors.expiresAt);

    const validCoupon = validateCouponForm({
        code: '  winter25 ',
        discountType: 'Percentage',
        discountValue: 25,
        minOrderAmount: 100,
        maxDiscountAmount: 50,
        usageLimit: 10,
        startsAt: '2026-12-01T10:00',
        expiresAt: '2026-12-31T10:00',
        isActive: true
    });
    assert.equal(validCoupon.isValid, true);
    assert.equal(validCoupon.payload.code, 'WINTER25');
    assert.equal(validCoupon.payload.discountValue, 25);
    assert.equal(validCoupon.payload.maxDiscountAmount, 50);
    assert.equal(validCoupon.payload.usageLimit, 10);
    assert.ok(validCoupon.payload.startsAt.endsWith('Z'));
    assert.ok(validCoupon.payload.expiresAt.endsWith('Z'));

    const now = Date.parse('2026-12-17T12:00:00Z');
    const list = [
        { code: 'ACTIVE10', isActive: true, startsAt: '2026-12-01T00:00:00Z', expiresAt: '2026-12-30T00:00:00Z' },
        { code: 'EXPIRED5', isActive: true, startsAt: '2026-11-01T00:00:00Z', expiresAt: '2026-12-10T00:00:00Z' },
        { code: 'OFF20', isActive: false, startsAt: '2026-12-01T00:00:00Z', expiresAt: '2026-12-30T00:00:00Z' }
    ];
    assert.equal(getCouponStatusInfo(list[0], now).label, 'Active');
    assert.equal(getCouponStatusInfo(list[1], now).label, 'Expired');
    assert.equal(getCouponStatusInfo(list[2], now).label, 'Inactive');
    assert.equal(filterCoupons(list, { statusFilter: 'expired' }, now).length, 1);
    assert.equal(filterCoupons(list, { searchCode: 'active' }, now).length, 1);
});
