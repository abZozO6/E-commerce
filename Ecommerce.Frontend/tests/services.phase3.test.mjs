import test, { beforeEach } from 'node:test';
import assert from 'node:assert/strict';

function createMemoryStorage() {
    const store = new Map();
    return {
        getItem: (k) => (store.has(k) ? store.get(k) : null),
        setItem: (k, v) => store.set(k, String(v)),
        removeItem: (k) => store.delete(k),
        clear: () => store.clear()
    };
}

const mockStorage = createMemoryStorage();
globalThis.window = {
    localStorage: mockStorage,
    location: { pathname: '/pages/orders.html', search: '', href: 'http://127.0.0.1:5500/pages/orders.html' }
};
globalThis.localStorage = mockStorage;
globalThis.location = globalThis.window.location;

const { API_BASE_URL } = await import('../js/config.js');
const { setToken } = await import('../js/storage.js');
const { ApiError } = await import('../js/api.js');
const usersService = await import('../js/services/users.service.js');
const addressesService = await import('../js/services/addresses.service.js');
const couponsService = await import('../js/services/coupons.service.js');
const ordersService = await import('../js/services/orders.service.js');
const paymentsService = await import('../js/services/payments.service.js');

function captureFetch(responseFactory) {
    const calls = [];
    globalThis.fetch = async (url, init = {}) => {
        calls.push({ url, init });
        const spec = await responseFactory(url, init, calls.length - 1);
        const status = spec?.status ?? 200;
        const headersMap = new Map(
            Object.entries(spec?.headers ?? { 'Content-Type': 'application/json' }).map(([k, v]) => [k.toLowerCase(), String(v)])
        );
        return {
            status,
            ok: status >= 200 && status < 300,
            headers: {
                get: (name) => headersMap.get(String(name).toLowerCase()) ?? null
            },
            async text() {
                if (spec?.body === undefined || spec?.body === null) return '';
                return typeof spec.body === 'string' ? spec.body : JSON.stringify(spec.body);
            }
        };
    };
    return calls;
}

beforeEach(() => {
    mockStorage.clear();
    setToken('jwt-token');
});

test('users.service.js calls exact self-service and Admin routes, query params, and payloads', async () => {
    const calls = captureFetch(() => ({ status: 200, body: {} }));

    await usersService.getMyProfile();
    await usersService.updateMyProfile({ fullName: 'Jane Doe', email: 'jane@example.com' });
    await usersService.changeMyPassword({ currentPassword: 'OldPassword1!', newPassword: 'NewPassword1!' });
    await usersService.getUsers({ role: 'Customer', isActive: true, searchTerm: '', pageNumber: 2, pageSize: 25 });
    await usersService.getById(8);
    await usersService.updateStatus(8, { isActive: false });
    await usersService.updateRole(8, { role: 'Admin' });

    assert.equal(calls[0].url, `${API_BASE_URL}/api/Users/me`);
    assert.equal(calls[0].init.method, 'GET');
    assert.equal(calls[1].url, `${API_BASE_URL}/api/Users/me`);
    assert.equal(calls[1].init.method, 'PUT');
    assert.deepEqual(JSON.parse(calls[1].init.body), { fullName: 'Jane Doe', email: 'jane@example.com' });
    assert.equal(calls[2].url, `${API_BASE_URL}/api/Users/me/password`);
    assert.equal(calls[2].init.method, 'PUT');

    const adminListUrl = new URL(calls[3].url);
    assert.equal(adminListUrl.pathname, '/api/Users');
    assert.equal(adminListUrl.searchParams.get('role'), 'Customer');
    assert.equal(adminListUrl.searchParams.get('isActive'), 'true');
    assert.equal(adminListUrl.searchParams.has('searchTerm'), false);
    assert.equal(adminListUrl.searchParams.get('pageNumber'), '2');
    assert.equal(adminListUrl.searchParams.get('pageSize'), '25');

    assert.equal(calls[4].url, `${API_BASE_URL}/api/Users/8`);
    assert.equal(calls[5].url, `${API_BASE_URL}/api/Users/8/status`);
    assert.equal(calls[5].init.method, 'PATCH');
    assert.deepEqual(JSON.parse(calls[5].init.body), { isActive: false });
    assert.equal(calls[6].url, `${API_BASE_URL}/api/Users/8/role`);
    assert.equal(calls[6].init.method, 'PATCH');
    assert.deepEqual(JSON.parse(calls[6].init.body), { role: 'Admin' });
});

test('addresses.service.js uses exact CRUD routes and PATCH /api/Addresses/{id}/default', async () => {
    const calls = captureFetch(() => ({ status: 204 }));

    await addressesService.getAll();
    await addressesService.getById(3);
    await addressesService.create({ label: 'Home', city: 'Cairo', street: '12 Nile St', phone: '+20100000000', isDefault: true });
    await addressesService.update(3, { label: 'Office', city: 'Giza', street: '55 Tech Rd', phone: '+20100000001' });
    await addressesService.setDefault(3);
    await addressesService.remove(3);

    assert.equal(calls[0].url, `${API_BASE_URL}/api/Addresses`);
    assert.equal(calls[0].init.method, 'GET');
    assert.equal(calls[1].url, `${API_BASE_URL}/api/Addresses/3`);
    assert.equal(calls[2].url, `${API_BASE_URL}/api/Addresses`);
    assert.equal(calls[2].init.method, 'POST');
    assert.equal(calls[3].url, `${API_BASE_URL}/api/Addresses/3`);
    assert.equal(calls[3].init.method, 'PUT');
    assert.equal(calls[4].url, `${API_BASE_URL}/api/Addresses/3/default`);
    assert.equal(calls[4].init.method, 'PATCH');
    assert.equal(calls[5].url, `${API_BASE_URL}/api/Addresses/3`);
    assert.equal(calls[5].init.method, 'DELETE');
});

test('coupons.service.js validate() hits POST /api/Coupons/validate with query params and preserves 429 retryAfterSeconds', async () => {
    const calls = captureFetch((_, __, idx) => {
        if (idx === 0) {
            return {
                status: 200,
                body: { isValid: true, message: 'Applied', couponId: 1, discountAmount: 20, finalAmount: 180 }
            };
        }
        if (idx === 1) {
            return {
                status: 429,
                headers: { 'Content-Type': 'application/problem+json', 'Retry-After': '58' },
                body: { status: 429, title: 'Too Many Requests', detail: 'Too many requests. Please try again later.' }
            };
        }
        return { status: 200, body: {} };
    });

    const validation = await couponsService.validate({ code: 'SAVE20', orderAmount: 200 });
    assert.equal(validation.discountAmount, 20);
    const valUrl = new URL(calls[0].url);
    assert.equal(calls[0].init.method, 'POST');
    assert.equal(valUrl.pathname, '/api/Coupons/validate');
    assert.equal(valUrl.searchParams.get('code'), 'SAVE20');
    assert.equal(valUrl.searchParams.get('orderAmount'), '200');

    await assert.rejects(
        () => couponsService.validate({ code: 'SAVE20', orderAmount: 200 }),
        (err) => err instanceof ApiError && err.status === 429 && err.retryAfterSeconds === 58
    );

    await couponsService.getAll();
    await couponsService.getById(5);
    await couponsService.getByCode('SAVE 20');
    await couponsService.create({ code: 'NEW10', discountType: 'Percentage', discountValue: 10 });
    await couponsService.update(5, { code: 'NEW10', discountType: 'Percentage', discountValue: 15, isActive: true });
    await couponsService.remove(5);

    assert.equal(calls[2].url, `${API_BASE_URL}/api/Coupons`);
    assert.equal(calls[3].url, `${API_BASE_URL}/api/Coupons/5`);
    assert.equal(calls[4].url, `${API_BASE_URL}/api/Coupons/code/SAVE%2020`);
    assert.equal(calls[5].init.method, 'POST');
    assert.equal(calls[6].init.method, 'PUT');
    assert.equal(calls[7].init.method, 'DELETE');
});

test('orders.service.js forwards pagination params, omits empty status, and uses exact customer/admin routes', async () => {
    const calls = captureFetch(() => ({ status: 200, body: {} }));

    await ordersService.getMyOrders({ pageNumber: 2, pageSize: 10 });
    await ordersService.getMyOrderById(77);
    await ordersService.create({ addressId: 3, couponCode: 'SAVE20', paymentMethod: 'Card' });
    await ordersService.cancelMyOrder(77);
    await ordersService.getAll({ status: '', pageNumber: 3, pageSize: 50 });
    await ordersService.getAll({ status: 'Pending', pageNumber: 1, pageSize: 20 });
    await ordersService.getById(77);
    await ordersService.updateStatus(77, { newStatus: 'Shipped', reason: 'Dispatched via courier' });
    await ordersService.cancelAdminOrder(77);
    await ordersService.getAuditLogs(77);

    assert.equal(calls[0].url, `${API_BASE_URL}/api/Orders/my?pageNumber=2&pageSize=10`);
    assert.equal(calls[1].url, `${API_BASE_URL}/api/Orders/my/77`);
    assert.equal(calls[2].url, `${API_BASE_URL}/api/Orders`);
    assert.equal(calls[2].init.method, 'POST');
    assert.deepEqual(JSON.parse(calls[2].init.body), { addressId: 3, couponCode: 'SAVE20', paymentMethod: 'Card' });
    assert.equal(calls[3].url, `${API_BASE_URL}/api/Orders/my/77/cancel`);
    assert.equal(calls[3].init.method, 'POST');
    assert.equal(calls[4].url, `${API_BASE_URL}/api/Orders?pageNumber=3&pageSize=50`);
    assert.equal(calls[5].url, `${API_BASE_URL}/api/Orders?status=Pending&pageNumber=1&pageSize=20`);
    assert.equal(calls[6].url, `${API_BASE_URL}/api/Orders/77`);
    assert.equal(calls[7].url, `${API_BASE_URL}/api/Orders/77/status`);
    assert.equal(calls[7].init.method, 'PUT');
    assert.equal(calls[8].url, `${API_BASE_URL}/api/Orders/77/cancel`);
    assert.equal(calls[8].init.method, 'POST');
    assert.equal(calls[9].url, `${API_BASE_URL}/api/Orders/77/audit-logs`);
    assert.equal(calls[9].init.method, 'GET');
});

test('payments.service.js hits initiate, retry, collect-cod, refund, and audit-logs with exact HTTP verbs', async () => {
    const controller = new AbortController();
    const calls = captureFetch(() => ({ status: 200, body: {} }));

    await paymentsService.initiateForOrder(55, { provider: 'Simulated' }, { signal: controller.signal });
    await paymentsService.retryForOrder(55, { provider: 'Simulated' });
    await paymentsService.getById(88);
    await paymentsService.getByOrderId(55);
    await paymentsService.getAll({ status: 'Succeeded', pageNumber: 2, pageSize: 15 });
    await paymentsService.updateStatus(88, { newStatus: 'Succeeded', transactionReference: 'TX-1', reason: 'Manual reconcile' });
    await paymentsService.collectCod(55, { collectionReference: 'COD-9', reason: 'Cash collected on delivery.' });
    await paymentsService.refund(88, { reason: 'Customer return approved' });
    await paymentsService.getAuditLogs(88);

    assert.equal(calls[0].url, `${API_BASE_URL}/api/Payments/order/55`);
    assert.equal(calls[0].init.method, 'POST');
    assert.equal(calls[0].init.signal, controller.signal);
    assert.deepEqual(JSON.parse(calls[0].init.body), { provider: 'Simulated' });

    assert.equal(calls[1].url, `${API_BASE_URL}/api/Payments/order/55/retry`);
    assert.equal(calls[1].init.method, 'POST');
    assert.equal(calls[2].url, `${API_BASE_URL}/api/Payments/88`);
    assert.equal(calls[3].url, `${API_BASE_URL}/api/Payments/order/55`);
    assert.equal(calls[4].url, `${API_BASE_URL}/api/Payments?status=Succeeded&pageNumber=2&pageSize=15`);
    assert.equal(calls[5].url, `${API_BASE_URL}/api/Payments/88/status`);
    assert.equal(calls[5].init.method, 'PUT');
    assert.equal(calls[6].url, `${API_BASE_URL}/api/Payments/order/55/collect-cod`);
    assert.equal(calls[6].init.method, 'POST');
    assert.equal(calls[7].url, `${API_BASE_URL}/api/Payments/88/refund`);
    assert.equal(calls[7].init.method, 'POST');
    assert.deepEqual(JSON.parse(calls[7].init.body), { reason: 'Customer return approved' });
    assert.equal(calls[8].url, `${API_BASE_URL}/api/Payments/88/audit-logs`);
    assert.equal(calls[8].init.method, 'GET');
});
