import test from 'node:test';
import assert from 'node:assert/strict';

const { parseOrdersPageParam, formatShortOrderNumber } = await import('../js/pages/orders.js');
const {
    parseOrderIdParam,
    canCustomerCancelOrder,
    getOrderPaymentAction
} = await import('../js/pages/order-details.js');
const { escapeHtml } = await import('../js/utils.js');

test('canCustomerCancelOrder enforces Pending and unpaid guard (Step 4 F-02)', () => {
    assert.equal(canCustomerCancelOrder({ status: 'Pending', paymentStatus: 'Pending', paymentMethod: 'Card' }), true);
    assert.equal(canCustomerCancelOrder({ status: 'Pending', paymentStatus: 'Pending', paymentMethod: 'CashOnDelivery' }), true);
    assert.equal(canCustomerCancelOrder({ status: 'Pending', paymentStatus: 'Failed', paymentMethod: 'Card' }), true);

    assert.equal(canCustomerCancelOrder({ status: 'Pending', paymentStatus: 'Paid', paymentMethod: 'Card' }), false);
    assert.equal(canCustomerCancelOrder({ status: 'Confirmed', paymentStatus: 'Pending' }), false);
    assert.equal(canCustomerCancelOrder({ status: 'Shipped', paymentStatus: 'Paid' }), false);
    assert.equal(canCustomerCancelOrder({ status: 'Delivered', paymentStatus: 'Paid' }), false);
    assert.equal(canCustomerCancelOrder({ status: 'Cancelled', paymentStatus: 'Cancelled' }), false);
    assert.equal(canCustomerCancelOrder({ status: 'Returned', paymentStatus: 'Refunded' }), false);
    assert.equal(canCustomerCancelOrder(null), false);
});

test('getOrderPaymentAction returns exact none/initiate/retry/pending across order and payment states', () => {
    const now = Date.parse('2026-12-17T15:00:00Z');
    const futureIso = '2026-12-17T15:15:00Z';
    const pastIso = '2026-12-17T14:45:00Z';

    // COD -> always none
    assert.equal(
        getOrderPaymentAction({ status: 'Pending', paymentStatus: 'Pending', paymentMethod: 'CashOnDelivery' }, [], now),
        'none'
    );

    // Already Paid -> none
    assert.equal(
        getOrderPaymentAction({ status: 'Pending', paymentStatus: 'Paid', paymentMethod: 'Card' }, [], now),
        'none'
    );

    // Cancelled -> none
    assert.equal(
        getOrderPaymentAction({ status: 'Cancelled', paymentStatus: 'Failed', paymentMethod: 'Card' }, [{ status: 'Failed' }], now),
        'none'
    );

    // Card Pending + no attempts yet -> initiate
    assert.equal(
        getOrderPaymentAction({ status: 'Pending', paymentStatus: 'Pending', paymentMethod: 'Card' }, [], now),
        'initiate'
    );

    // Active unexpired Pending attempt -> pending
    assert.equal(
        getOrderPaymentAction(
            { status: 'Pending', paymentStatus: 'Pending', paymentMethod: 'Card' },
            [{ status: 'Pending', expiresAt: futureIso }],
            now
        ),
        'pending'
    );

    // Failed / Cancelled / Expired Pending attempts -> retry
    assert.equal(
        getOrderPaymentAction(
            { status: 'Pending', paymentStatus: 'Failed', paymentMethod: 'Card' },
            [{ status: 'Failed', expiresAt: pastIso }],
            now
        ),
        'retry'
    );
    assert.equal(
        getOrderPaymentAction(
            { status: 'Pending', paymentStatus: 'Pending', paymentMethod: 'Card' },
            [{ status: 'Pending', expiresAt: pastIso }],
            now
        ),
        'retry'
    );
});

test('parseOrderIdParam, parseOrdersPageParam, formatShortOrderNumber, and XSS escaping work cleanly', () => {
    assert.equal(parseOrderIdParam('?id=42'), 42);
    assert.equal(parseOrderIdParam('?id=0'), null);
    assert.equal(parseOrderIdParam('?id=-5'), null);
    assert.equal(parseOrderIdParam('?id=abc'), null);
    assert.equal(parseOrderIdParam(''), null);

    assert.equal(parseOrdersPageParam('?page=3'), 3);
    assert.equal(parseOrdersPageParam('?page=0'), 1);
    assert.equal(parseOrdersPageParam('?page=bad'), 1);
    assert.equal(parseOrdersPageParam(''), 1);

    assert.equal(formatShortOrderNumber('a1b2c3d4-e5f6-7890-abcd-1234567890ab'), '#A1B2C3D4');
    assert.equal(formatShortOrderNumber(null), '#--------');

    assert.equal(escapeHtml('<script>alert(1)</script>'), '&lt;script&gt;alert(1)&lt;/script&gt;');
    assert.equal(escapeHtml('12 Nile St "Apt 4" & Co'), '12 Nile St &quot;Apt 4&quot; &amp; Co');
});
