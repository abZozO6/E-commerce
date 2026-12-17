import test from 'node:test';
import assert from 'node:assert/strict';

import {
    ADMIN_ORDER_STATUSES,
    doesOrderTransitionRequirePayment,
    getAllowedNextOrderStatuses,
    isOrderCancellableByAdmin,
    parseAdminOrdersQuery
} from '../js/pages/admin/orders.js';
import {
    canCollectCod,
    canRefundOnlinePayment,
    getAllowedNextPaymentStatuses,
    parseAdminPaymentsQuery
} from '../js/pages/admin/payments.js';
import { escapeHtml } from '../js/utils.js';

test('getAllowedNextOrderStatuses matches OrderRepository.AllowedTransitions across all 7 states', () => {
    assert.deepEqual(getAllowedNextOrderStatuses('Pending'), ['Confirmed', 'Cancelled']);
    assert.deepEqual(getAllowedNextOrderStatuses('Confirmed'), ['Processing', 'Cancelled']);
    assert.deepEqual(getAllowedNextOrderStatuses('Processing'), ['Shipped', 'Cancelled']);
    assert.deepEqual(getAllowedNextOrderStatuses('Shipped'), ['Delivered', 'Returned']);
    assert.deepEqual(getAllowedNextOrderStatuses('Delivered'), ['Returned']);
    assert.deepEqual(getAllowedNextOrderStatuses('Cancelled'), []);
    assert.deepEqual(getAllowedNextOrderStatuses('Returned'), []);

    // Case insensitivity and unknown status handling
    assert.deepEqual(getAllowedNextOrderStatuses('  shipped '), ['Delivered', 'Returned']);
    assert.deepEqual(getAllowedNextOrderStatuses('UnknownStatus'), []);
    assert.equal(ADMIN_ORDER_STATUSES.length, 7);
});

test('doesOrderTransitionRequirePayment and isOrderCancellableByAdmin align with OrderRepository rules', () => {
    const unpaidCard = { status: 'Pending', paymentMethod: 'Card', paymentStatus: 'Pending' };
    assert.equal(doesOrderTransitionRequirePayment(unpaidCard, 'Confirmed'), true);
    assert.equal(doesOrderTransitionRequirePayment(unpaidCard, 'Cancelled'), false);
    assert.equal(isOrderCancellableByAdmin(unpaidCard), true);

    const paidCard = { status: 'Processing', paymentMethod: 'Card', paymentStatus: 'Paid' };
    assert.equal(doesOrderTransitionRequirePayment(paidCard, 'Shipped'), false);
    assert.equal(isOrderCancellableByAdmin(paidCard), true);

    const unpaidCod = { status: 'Confirmed', paymentMethod: 'CashOnDelivery', paymentStatus: 'Pending' };
    assert.equal(doesOrderTransitionRequirePayment(unpaidCod, 'Processing'), false);
    assert.equal(doesOrderTransitionRequirePayment(unpaidCod, 'Shipped'), false);
    assert.equal(doesOrderTransitionRequirePayment(unpaidCod, 'Delivered'), true);

    const deliveredOrder = { status: 'Delivered', paymentMethod: 'Card', paymentStatus: 'Paid' };
    assert.equal(isOrderCancellableByAdmin(deliveredOrder), false);
});

test('canCollectCod, canRefundOnlinePayment, and getAllowedNextPaymentStatuses distinguish COD vs online and terminal states', () => {
    assert.equal(canCollectCod({ provider: 'CashOnDelivery', status: 'Pending', providerReference: null }), true);
    assert.equal(canCollectCod({ provider: 'CashOnDelivery', status: 'Succeeded', providerReference: null }), false);
    assert.equal(canCollectCod({ provider: 'Simulator', status: 'Pending', providerReference: 'sim_123' }), false);

    assert.equal(canRefundOnlinePayment({ provider: 'Simulator', status: 'Succeeded', providerReference: 'sim_123' }), true);
    assert.equal(canRefundOnlinePayment({ provider: 'CashOnDelivery', status: 'Succeeded', providerReference: null }), false);
    assert.equal(canRefundOnlinePayment({ provider: 'Simulator', status: 'Succeeded', providerReference: '   ' }), false);
    assert.equal(canRefundOnlinePayment({ provider: 'Simulator', status: 'Refunded', providerReference: 'sim_123' }), false);
    assert.equal(canRefundOnlinePayment({ provider: 'Simulator', status: 'Cancelled', providerReference: 'sim_123' }), false);

    assert.deepEqual(getAllowedNextPaymentStatuses('Pending'), ['Succeeded', 'Failed', 'Cancelled']);
    assert.deepEqual(getAllowedNextPaymentStatuses('Failed'), ['Cancelled']);
    assert.deepEqual(getAllowedNextPaymentStatuses('Succeeded'), ['Refunded']);
    assert.deepEqual(getAllowedNextPaymentStatuses('Cancelled'), []);
    assert.deepEqual(getAllowedNextPaymentStatuses('Refunded'), []);
});

test('Admin order/payment query param parsing and XSS escaping handle untrusted inputs safely', () => {
    assert.deepEqual(parseAdminOrdersQuery('?status=Shipped&page=3'), { status: 'Shipped', pageNumber: 3 });
    assert.deepEqual(parseAdminOrdersQuery('?status=cancelled&page=-2'), { status: 'Cancelled', pageNumber: 1 });
    assert.deepEqual(parseAdminOrdersQuery('?status=INVALID&page=abc'), { status: '', pageNumber: 1 });

    assert.deepEqual(parseAdminPaymentsQuery('?status=Succeeded&page=2'), { status: 'Succeeded', pageNumber: 2 });
    assert.deepEqual(parseAdminPaymentsQuery('?status=bogus&page=0'), { status: '', pageNumber: 1 });

    const xssAuditReason = '<img src=x onerror="alert(1)">Refund requested & approved';
    const xssShipping = '<script>alert("ship")</script>123 Main St';
    assert.equal(escapeHtml(xssAuditReason).includes('<img'), false);
    assert.equal(escapeHtml(xssAuditReason).includes('&lt;img'), true);
    assert.equal(escapeHtml(xssShipping).includes('<script>'), false);
});
