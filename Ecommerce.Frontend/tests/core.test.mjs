import test, { beforeEach } from 'node:test';
import assert from 'node:assert/strict';

// Set up clean global mocks for localStorage, window.location, and fetch before importing modules
function createMemoryStorage() {
    const store = new Map();
    return {
        getItem(key) {
            return store.has(key) ? store.get(key) : null;
        },
        setItem(key, value) {
            store.set(key, String(value));
        },
        removeItem(key) {
            store.delete(key);
        },
        clear() {
            store.clear();
        }
    };
}

const mockStorage = createMemoryStorage();
const mockLocation = {
    pathname: '/pages/products.html',
    search: '?page=2',
    href: 'http://127.0.0.1:5500/pages/products.html?page=2'
};

globalThis.window = {
    localStorage: mockStorage,
    location: mockLocation
};
globalThis.localStorage = mockStorage;
globalThis.location = mockLocation;

const { API_BASE_URL, DEFAULT_PAGE_SIZE, MAX_PAGE_SIZE, STORAGE_KEYS, ROUTES } = await import('../js/config.js');
const { getToken, setToken, removeToken, getUser, setUser, removeUser, clearAuth } = await import('../js/storage.js');
const {
    escapeHtml,
    formatCurrency,
    formatDateTime,
    formatDate,
    debounce,
    getQueryParam,
    buildQueryString,
    setButtonLoading,
    getStatusBadgeClass
} = await import('../js/utils.js');
const { ApiError, request, api } = await import('../js/api.js');
const {
    isAuthenticated,
    getCurrentUser,
    isAdmin,
    saveSession,
    syncCurrentUser,
    logout,
    requireAuth,
    requireAdmin,
    redirectIfAuthenticated,
    getSafeRedirectPath
} = await import('../js/auth.js');

function resetMocks() {
    mockStorage.clear();
    mockLocation.pathname = '/pages/products.html';
    mockLocation.search = '?page=2';
    mockLocation.href = 'http://127.0.0.1:5500/pages/products.html?page=2';
}

function makeMockResponse({ status = 200, headers = {}, body = '' } = {}) {
    const lowerMap = new Map(
        Object.entries(headers).map(([k, v]) => [k.toLowerCase(), String(v)])
    );
    return {
        status,
        ok: status >= 200 && status < 300,
        headers: {
            get(name) {
                return lowerMap.get(String(name).toLowerCase()) ?? null;
            }
        },
        async text() {
            return typeof body === 'string' ? body : JSON.stringify(body);
        }
    };
}

beforeEach(() => {
    resetMocks();
});

test('config.js exports expected API_BASE_URL, page sizes, storage keys, and routes', () => {
    assert.equal(API_BASE_URL, 'https://localhost:7272');
    assert.equal(DEFAULT_PAGE_SIZE, 20);
    assert.equal(MAX_PAGE_SIZE, 100);
    assert.equal(STORAGE_KEYS.TOKEN, 'ecommerce_auth_token');
    assert.equal(STORAGE_KEYS.USER, 'ecommerce_auth_user');
    assert.equal(ROUTES.HOME, '/index.html');
    assert.equal(ROUTES.LOGIN, '/pages/login.html');
    assert.equal(ROUTES.ADMIN_DASHBOARD, '/pages/admin/dashboard.html');
});

test('utils.escapeHtml neutralizes XSS vectors and safely handles null/undefined', () => {
    assert.equal(escapeHtml('<script>alert("x")</script>'), '&lt;script&gt;alert(&quot;x&quot;)&lt;/script&gt;');
    assert.equal(escapeHtml("O'Reilly & Co"), 'O&#39;Reilly &amp; Co');
    assert.equal(escapeHtml(null), '');
    assert.equal(escapeHtml(undefined), '');
    assert.equal(escapeHtml(42), '42');
});

test('utils.formatDateTime and formatDate parse trailing-Z UTC ISO timestamps without Invalid Date', () => {
    const formattedDt = formatDateTime('2026-12-17T14:30:00Z');
    const formattedD = formatDate('2026-12-17T14:30:00Z');
    assert.notEqual(formattedDt, '-');
    assert.ok(!formattedDt.includes('Invalid Date'));
    assert.notEqual(formattedD, '-');
    assert.ok(!formattedD.includes('Invalid Date'));
    assert.equal(formatDateTime(null), '-');
    assert.equal(formatDateTime('not-a-date'), '-');
    assert.equal(formatDate(undefined), '-');
});

test('utils.formatCurrency, buildQueryString, getQueryParam, debounce, setButtonLoading, and getStatusBadgeClass work cleanly', async () => {
    assert.equal(formatCurrency(129.5), '$129.50');
    assert.equal(formatCurrency(null), '-');
    assert.equal(buildQueryString({ pageNumber: 1, searchTerm: '', categoryId: null, brandId: undefined, inStock: true }), 'pageNumber=1&inStock=true');
    assert.equal(getQueryParam('page'), '2');

    let calls = 0;
    const debounced = debounce(() => { calls += 1; }, 20);
    debounced();
    debounced();
    await new Promise((r) => setTimeout(r, 45));
    assert.equal(calls, 1);

    const classes = new Set();
    const attrs = new Map();
    const btn = {
        disabled: false,
        textContent: 'Place Order',
        dataset: {},
        classList: {
            add(c) { classes.add(c); },
            remove(c) { classes.delete(c); }
        },
        setAttribute(k, v) { attrs.set(k, v); },
        removeAttribute(k) { attrs.delete(k); }
    };
    setButtonLoading(btn, true, 'Submitting...');
    assert.equal(btn.disabled, true);
    assert.equal(classes.has('is-loading'), true);
    assert.equal(btn.textContent, 'Submitting...');
    setButtonLoading(btn, false);
    assert.equal(btn.disabled, false);
    assert.equal(classes.has('is-loading'), false);
    assert.equal(btn.textContent, 'Place Order');

    assert.equal(getStatusBadgeClass('Pending'), 'badge-warning');
    assert.equal(getStatusBadgeClass('Confirmed'), 'badge-info');
    assert.equal(getStatusBadgeClass('Delivered'), 'badge-success');
    assert.equal(getStatusBadgeClass('Cancelled'), 'badge-danger');
    assert.equal(getStatusBadgeClass('PartiallyRefunded'), 'badge-neutral');
});

test('storage.js handles corrupted JSON gracefully and auto-clears broken entry', () => {
    mockStorage.setItem(STORAGE_KEYS.USER, '{broken-json');
    const user = getUser();
    assert.equal(user, null);
    assert.equal(mockStorage.getItem(STORAGE_KEYS.USER), null);

    setToken('jwt-token-123');
    setUser({ userId: 7, fullName: 'Jane Doe', email: 'jane@example.com', role: 'Customer' });
    assert.equal(getToken(), 'jwt-token-123');
    assert.equal(getUser().userId, 7);

    removeUser();
    assert.equal(getUser(), null);
    removeToken();
    assert.equal(getToken(), null);
});

test('api.js attaches Authorization Bearer token and builds query params', async () => {
    setToken('abc.def.ghi');
    let capturedUrl = null;
    let capturedInit = null;

    globalThis.fetch = async (url, init) => {
        capturedUrl = url;
        capturedInit = init;
        return makeMockResponse({
            status: 200,
            headers: { 'Content-Type': 'application/json' },
            body: { items: [], pageNumber: 1, pageSize: 20, totalCount: 0, totalPages: 0 }
        });
    };

    const data = await api.get('/api/Products', { params: { pageNumber: 1, search: '' } });
    assert.equal(capturedUrl, `${API_BASE_URL}/api/Products?pageNumber=1`);
    assert.equal(capturedInit.headers.Authorization, 'Bearer abc.def.ghi');
    assert.equal(data.pageNumber, 1);
});

test('api.js handles 204 No Content without calling response.json and returns null', async () => {
    globalThis.fetch = async () => makeMockResponse({ status: 204 });
    const res = await api.delete('/api/Cart/items/5');
    assert.equal(res, null);
});

test('api.js parses 400 ValidationProblemDetails with errors dictionary', async () => {
    globalThis.fetch = async () => makeMockResponse({
        status: 400,
        headers: { 'Content-Type': 'application/problem+json' },
        body: {
            type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
            title: 'One or more validation errors occurred.',
            status: 400,
            errors: {
                Email: ['The Email field is not a valid e-mail address.']
            }
        }
    });

    await assert.rejects(
        () => api.post('/api/Auth/register', { email: 'bad' }),
        (err) => {
            assert.ok(err instanceof ApiError);
            assert.equal(err.status, 400);
            assert.deepEqual(err.errors, { Email: ['The Email field is not a valid e-mail address.'] });
            assert.equal(err.message, 'The Email field is not a valid e-mail address.');
            return true;
        }
    );
});

test('api.js parses 409 Conflict ProblemDetails detail', async () => {
    globalThis.fetch = async () => makeMockResponse({
        status: 409,
        headers: { 'Content-Type': 'application/problem+json' },
        body: {
            status: 409,
            title: 'Conflict',
            detail: 'Email is already registered.',
            traceId: 'trace-123'
        }
    });

    await assert.rejects(
        () => api.post('/api/Auth/register', { email: 'dup@example.com' }),
        (err) => {
            assert.ok(err instanceof ApiError);
            assert.equal(err.status, 409);
            assert.equal(err.detail, 'Email is already registered.');
            assert.equal(err.message, 'Email is already registered.');
            return true;
        }
    );
});

test('api.js parses 429 Too Many Requests ProblemDetails and Retry-After header into retryAfterSeconds', async () => {
    globalThis.fetch = async () => makeMockResponse({
        status: 429,
        headers: {
            'Content-Type': 'application/problem+json',
            'Retry-After': '45'
        },
        body: {
            status: 429,
            title: 'Too Many Requests',
            detail: 'Too many requests. Please try again later.'
        }
    });

    await assert.rejects(
        () => api.post('/api/Auth/login', { email: 'a@b.com', password: 'pw' }),
        (err) => {
            assert.ok(err instanceof ApiError);
            assert.equal(err.status, 429);
            assert.equal(err.retryAfterSeconds, 45);
            assert.equal(err.detail, 'Too many requests. Please try again later.');
            return true;
        }
    );
});

test('api.js clears auth and redirects on 401, and respects skipAuthRedirect: true', async () => {
    setToken('expired-token');
    setUser({ userId: 1, fullName: 'User', email: 'u@e.com', role: 'Customer' });

    globalThis.fetch = async () => makeMockResponse({
        status: 401,
        headers: { 'Content-Type': 'application/problem+json' },
        body: { status: 401, title: 'Unauthorized', detail: 'Invalid token.' }
    });

    await assert.rejects(
        () => request('/api/Orders', { skipAuthRedirect: true }),
        (err) => err instanceof ApiError && err.status === 401
    );
    assert.equal(getToken(), 'expired-token');
    assert.equal(mockLocation.href, 'http://127.0.0.1:5500/pages/products.html?page=2');

    await assert.rejects(
        () => request('/api/Orders'),
        (err) => err instanceof ApiError && err.status === 401
    );
    assert.equal(getToken(), null);
    assert.equal(getUser(), null);
    assert.equal(
        mockLocation.href,
        '/pages/login.html?redirect=%2Fpages%2Fproducts.html%3Fpage%3D2'
    );
});

test('api.js wraps network TypeError as ApiError with status 0', async () => {
    globalThis.fetch = async () => {
        throw new TypeError('Failed to fetch');
    };

    await assert.rejects(
        () => api.get('/health'),
        (err) => {
            assert.ok(err instanceof ApiError);
            assert.equal(err.status, 0);
            assert.equal(err.title, 'Network Error');
            return true;
        }
    );
});

test('auth.js open-redirect guard rejects external and protocol-relative redirect targets', () => {
    assert.equal(getSafeRedirectPath('https://evil.com/phish'), ROUTES.HOME);
    assert.equal(getSafeRedirectPath('http://evil.com'), ROUTES.HOME);
    assert.equal(getSafeRedirectPath('//evil.com/path'), ROUTES.HOME);
    assert.equal(getSafeRedirectPath('javascript:alert(1)'), ROUTES.HOME);
    assert.equal(getSafeRedirectPath('/pages/cart.html?promo=1'), '/pages/cart.html?promo=1');

    saveSession({
        userId: 9,
        fullName: 'Admin User',
        email: 'admin@example.com',
        role: 'Admin',
        token: 'valid-jwt'
    });
    assert.equal(isAuthenticated(), true);
    assert.equal(isAdmin(), true);
    assert.equal(getCurrentUser().userId, 9);

    mockLocation.pathname = '/pages/login.html';
    mockLocation.search = '?redirect=https://evil.com';
    const redirected = redirectIfAuthenticated();
    assert.equal(redirected, true);
    assert.equal(mockLocation.href, ROUTES.HOME);
});

test('auth.js syncCurrentUser, requireAuth, requireAdmin, and logout enforce live roles', async () => {
    saveSession({
        userId: 10,
        fullName: 'Customer User',
        email: 'cust@example.com',
        role: 'Customer',
        token: 'cust-jwt'
    });

    globalThis.fetch = async () => makeMockResponse({
        status: 200,
        headers: { 'Content-Type': 'application/json' },
        body: { userId: 10, fullName: 'Customer User', email: 'cust@example.com', role: 'Admin' }
    });

    const synced = await syncCurrentUser();
    assert.equal(synced.role, 'Admin');
    assert.equal(isAdmin(), true);

    // Demote back to Customer on server and verify requireAdmin redirects to HOME
    globalThis.fetch = async () => makeMockResponse({
        status: 200,
        headers: { 'Content-Type': 'application/json' },
        body: { userId: 10, fullName: 'Customer User', email: 'cust@example.com', role: 'Customer' }
    });

    mockLocation.pathname = '/pages/admin/dashboard.html';
    mockLocation.search = '';
    const adminCheck = await requireAdmin();
    assert.equal(adminCheck, null);
    assert.equal(mockLocation.href, `${ROUTES.HOME}?unauthorized=1`);

    logout();
    assert.equal(isAuthenticated(), false);
    assert.equal(mockLocation.href, ROUTES.LOGIN);

    const authCheck = await requireAuth();
    assert.equal(authCheck, null);
});
