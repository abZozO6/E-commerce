import test from 'node:test';
import assert from 'node:assert/strict';

const {
    hasUnavailableItems,
    canProceedToCheckout,
    calculateCartTotals
} = await import('../js/pages/cart.js');
const {
    calculateOrderTotals,
    selectDefaultAddressId,
    buildCreateOrderPayload
} = await import('../js/pages/checkout.js');
const { escapeHtml } = await import('../js/utils.js');

test('hasUnavailableItems and canProceedToCheckout block checkout on empty cart or unavailable items', () => {
    assert.equal(hasUnavailableItems([]), false);
    assert.equal(canProceedToCheckout([]), false);

    const validItems = [
        { cartItemId: 1, productId: 10, unitPrice: 19.99, quantity: 2, isAvailable: true },
        { cartItemId: 2, productId: 11, unitPrice: 5.5, quantity: 1, isAvailable: true }
    ];
    assert.equal(hasUnavailableItems(validItems), false);
    assert.equal(canProceedToCheckout(validItems), true);

    const withUnavailable = [
        ...validItems,
        { cartItemId: 3, productId: 12, unitPrice: 10, quantity: 1, isAvailable: false }
    ];
    assert.equal(hasUnavailableItems(withUnavailable), true);
    assert.equal(canProceedToCheckout(withUnavailable), false);
});

test('calculateCartTotals and calculateOrderTotals compute exact 2-decimal math and never go negative', () => {
    const items = [
        { unitPrice: 0.1, quantity: 3, isAvailable: true },
        { unitPrice: 19.99, quantity: 2, isAvailable: true }
    ];
    const cartTotals = calculateCartTotals(items);
    assert.deepEqual(cartTotals, {
        itemCount: 5,
        subtotal: 40.28,
        unavailableCount: 0
    });

    const withDiscount = calculateOrderTotals(items, 10.28);
    assert.deepEqual(withDiscount, {
        itemCount: 5,
        subtotal: 40.28,
        discountAmount: 10.28,
        shippingCost: 0,
        totalAmount: 30
    });

    // Discount exceeding subtotal is clamped so totalAmount is never negative
    const overDiscount = calculateOrderTotals(items, 999);
    assert.equal(overDiscount.discountAmount, 40.28);
    assert.equal(overDiscount.totalAmount, 0);
});

test('buildCreateOrderPayload and selectDefaultAddressId match backend CreateOrderDto contract', () => {
    assert.equal(selectDefaultAddressId([]), null);
    assert.equal(
        selectDefaultAddressId([
            { addressId: 4, isDefault: false },
            { addressId: 9, isDefault: true }
        ]),
        9
    );
    assert.equal(
        selectDefaultAddressId([
            { addressId: 4, isDefault: false },
            { addressId: 9, isDefault: false }
        ]),
        4
    );

    assert.deepEqual(
        buildCreateOrderPayload({ addressId: 9, couponCode: '  SAVE20  ', paymentMethod: 'Card' }),
        { addressId: 9, couponCode: 'SAVE20', paymentMethod: 'Card' }
    );
    assert.deepEqual(
        buildCreateOrderPayload({ addressId: 4, couponCode: '   ', paymentMethod: 'CashOnDelivery' }),
        { addressId: 4, couponCode: null, paymentMethod: 'CashOnDelivery' }
    );

    assert.throws(() => buildCreateOrderPayload({ addressId: null, paymentMethod: 'Card' }));
    assert.throws(() => buildCreateOrderPayload({ addressId: 4, paymentMethod: 'Bitcoin' }));
});

test('XSS escaping neutralizes malicious cart product names and shipping address fields', () => {
    const productName = '<script>alert("cart")</script>';
    const street = '<img src=x onerror=alert("addr")>';
    assert.equal(escapeHtml(productName), '&lt;script&gt;alert(&quot;cart&quot;)&lt;/script&gt;');
    assert.equal(escapeHtml(street), '&lt;img src=x onerror=alert(&quot;addr&quot;)&gt;');
});
