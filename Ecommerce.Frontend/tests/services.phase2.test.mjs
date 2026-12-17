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
const windowListeners = new Map();
const mockLocation = {
    pathname: '/pages/products.html',
    search: '',
    href: 'http://127.0.0.1:5500/pages/products.html'
};

globalThis.window = {
    localStorage: mockStorage,
    location: mockLocation,
    addEventListener(type, fn) {
        if (!windowListeners.has(type)) windowListeners.set(type, []);
        windowListeners.get(type).push(fn);
    },
    dispatchEvent(evt) {
        for (const fn of windowListeners.get(evt.type) ?? []) {
            fn(evt);
        }
    }
};
globalThis.localStorage = mockStorage;
globalThis.location = mockLocation;

const { API_BASE_URL } = await import('../js/config.js');
const { setToken } = await import('../js/storage.js');
const { ApiError } = await import('../js/api.js');
const authService = await import('../js/services/auth.service.js');
const categoriesService = await import('../js/services/categories.service.js');
const brandsService = await import('../js/services/brands.service.js');
const productsService = await import('../js/services/products.service.js');
const reviewsService = await import('../js/services/reviews.service.js');
const cartService = await import('../js/services/cart.service.js');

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
    windowListeners.clear();
    mockLocation.pathname = '/pages/products.html';
    mockLocation.search = '';
    mockLocation.href = 'http://127.0.0.1:5500/pages/products.html';
});

test('auth.service.js login and register omit Authorization header and do not auto-redirect on 401', async () => {
    setToken('existing-token');
    const calls = captureFetch(() => ({
        status: 401,
        headers: { 'Content-Type': 'application/problem+json' },
        body: { status: 401, title: 'Unauthorized', detail: 'Invalid email or password.' }
    }));

    await assert.rejects(
        () => authService.login({ email: 'user@example.com', password: 'wrongpassword' }),
        (err) => err instanceof ApiError && err.status === 401
    );
    assert.equal(calls[0].url, `${API_BASE_URL}/api/Auth/login`);
    assert.equal(calls[0].init.method, 'POST');
    assert.equal(calls[0].init.headers.Authorization, undefined);
    assert.deepEqual(JSON.parse(calls[0].init.body), { email: 'user@example.com', password: 'wrongpassword' });
    assert.equal(mockLocation.href, 'http://127.0.0.1:5500/pages/products.html');

    await assert.rejects(
        () => authService.register({ fullName: 'Jane Doe', email: 'jane@example.com', password: 'Password123!' }),
        (err) => err instanceof ApiError && err.status === 401
    );
    assert.equal(calls[1].url, `${API_BASE_URL}/api/Auth/register`);
    assert.equal(calls[1].init.headers.Authorization, undefined);
    assert.deepEqual(JSON.parse(calls[1].init.body), {
        fullName: 'Jane Doe',
        email: 'jane@example.com',
        password: 'Password123!'
    });
    assert.equal(mockLocation.href, 'http://127.0.0.1:5500/pages/products.html');

    const meCalls = captureFetch(() => ({
        status: 200,
        body: { userId: 5, fullName: 'Jane Doe', email: 'jane@example.com', role: 'Customer' }
    }));
    const me = await authService.me();
    assert.equal(meCalls[0].url, `${API_BASE_URL}/api/Auth/me`);
    assert.equal(meCalls[0].init.headers.Authorization, 'Bearer existing-token');
    assert.equal(me.userId, 5);
});

test('categories.service.js and brands.service.js public methods hit /active & public paths, Admin methods hit Admin CRUD paths', async () => {
    setToken('admin-jwt');
    const calls = captureFetch(() => ({ status: 200, body: [] }));

    await categoriesService.getActive();
    await categoriesService.getRoot();
    await categoriesService.getSubcategories(12);
    await categoriesService.getById(12);
    await categoriesService.getBySlug('smart home');
    await categoriesService.getAll();
    await categoriesService.create({ name: 'Audio', parentCategoryId: null, isActive: true });
    await categoriesService.update(12, { name: 'Audio Pro', parentCategoryId: null, isActive: true });
    await categoriesService.remove(12);

    assert.equal(calls[0].url, `${API_BASE_URL}/api/Categories/active`);
    assert.equal(calls[1].url, `${API_BASE_URL}/api/Categories/root`);
    assert.equal(calls[2].url, `${API_BASE_URL}/api/Categories/12/subcategories`);
    assert.equal(calls[3].url, `${API_BASE_URL}/api/Categories/12`);
    assert.equal(calls[4].url, `${API_BASE_URL}/api/Categories/slug/smart%20home`);
    assert.equal(calls[5].url, `${API_BASE_URL}/api/Categories`);
    assert.equal(calls[6].init.method, 'POST');
    assert.equal(calls[7].init.method, 'PUT');
    assert.equal(calls[8].init.method, 'DELETE');

    const brandCalls = captureFetch(() => ({ status: 200, body: [] }));
    await brandsService.getActive();
    await brandsService.getById(3);
    await brandsService.getBySlug('sound-craft');
    await brandsService.getAll();
    await brandsService.create({ name: 'SoundCraft', logoUrl: 'https://example.com/logo.png', isActive: true });
    await brandsService.update(3, { name: 'SoundCraft', logoUrl: null, isActive: false });
    await brandsService.remove(3);

    assert.equal(brandCalls[0].url, `${API_BASE_URL}/api/Brands/active`);
    assert.equal(brandCalls[1].url, `${API_BASE_URL}/api/Brands/3`);
    assert.equal(brandCalls[2].url, `${API_BASE_URL}/api/Brands/slug/sound-craft`);
    assert.equal(brandCalls[3].url, `${API_BASE_URL}/api/Brands`);
    assert.equal(brandCalls[4].init.method, 'POST');
    assert.equal(brandCalls[5].init.method, 'PUT');
    assert.equal(brandCalls[6].init.method, 'DELETE');
});

test('products.service.js getCatalog omits empty/null filters and forwards all active catalog filters + AbortSignal', async () => {
    const controller = new AbortController();
    const calls = captureFetch(() => ({
        status: 200,
        body: { items: [], pageNumber: 2, pageSize: 12, totalCount: 0, totalPages: 0 }
    }));

    await productsService.getCatalog(
        {
            categoryId: 4,
            brandId: null,
            searchTerm: 'headphones',
            minPrice: 50,
            maxPrice: '',
            inStock: true,
            sortBy: 'price_asc',
            pageNumber: 2,
            pageSize: 12,
            ignoredExtra: 'should-not-appear'
        },
        { signal: controller.signal }
    );

    const parsed = new URL(calls[0].url);
    assert.equal(parsed.pathname, '/api/Products');
    assert.equal(parsed.searchParams.get('categoryId'), '4');
    assert.equal(parsed.searchParams.has('brandId'), false);
    assert.equal(parsed.searchParams.get('searchTerm'), 'headphones');
    assert.equal(parsed.searchParams.get('minPrice'), '50');
    assert.equal(parsed.searchParams.has('maxPrice'), false);
    assert.equal(parsed.searchParams.get('inStock'), 'true');
    assert.equal(parsed.searchParams.get('sortBy'), 'price_asc');
    assert.equal(parsed.searchParams.get('pageNumber'), '2');
    assert.equal(parsed.searchParams.get('pageSize'), '12');
    assert.equal(parsed.searchParams.has('ignoredExtra'), false);
    assert.equal(calls[0].init.signal, controller.signal);

    // Verify product detail, media, specs, and admin routes
    setToken('admin-jwt');
    const adminCalls = captureFetch(() => ({ status: 204 }));
    await productsService.getById(9);
    await productsService.getDetailsById(9);
    await productsService.getBySlug('studio-anc');
    await productsService.getImages(9);
    await productsService.getMainImage(9);
    await productsService.getSpecifications(9);
    await productsService.getAllAdmin({ pageNumber: 2, pageSize: 50 });
    await productsService.getAdminById(9);
    await productsService.getAdminDetailsById(9);
    await productsService.adjustStock(9, { quantityChange: 5, transactionType: 'Restock', rowVersion: 'AQ==' });
    await productsService.updateStatus(9, false);
    await productsService.setMainImage(9, 15);
    await productsService.replaceSpecifications(9, [{ specName: 'Driver', specValue: '40mm', displayOrder: 1 }]);

    assert.equal(adminCalls[0].url, `${API_BASE_URL}/api/Products/9`);
    assert.equal(adminCalls[1].url, `${API_BASE_URL}/api/Products/9/details`);
    assert.equal(adminCalls[2].url, `${API_BASE_URL}/api/Products/slug/studio-anc`);
    assert.equal(adminCalls[3].url, `${API_BASE_URL}/api/products/9/images`);
    assert.equal(adminCalls[4].url, `${API_BASE_URL}/api/products/9/images/main`);
    assert.equal(adminCalls[5].url, `${API_BASE_URL}/api/products/9/specifications`);
    assert.equal(adminCalls[6].url, `${API_BASE_URL}/api/Products/all?pageNumber=2&pageSize=50`);
    assert.equal(adminCalls[7].url, `${API_BASE_URL}/api/Products/admin/9`);
    assert.equal(adminCalls[8].url, `${API_BASE_URL}/api/Products/admin/9/details`);
    assert.equal(adminCalls[9].url, `${API_BASE_URL}/api/Products/9/stock`);
    assert.equal(adminCalls[9].init.method, 'PATCH');
    assert.equal(adminCalls[10].url, `${API_BASE_URL}/api/Products/9/status`);
    assert.equal(adminCalls[10].init.method, 'PATCH');
    assert.equal(adminCalls[10].init.body, 'false');
    assert.equal(adminCalls[10].init.headers['Content-Type'], 'application/json');
    assert.equal(adminCalls[11].url, `${API_BASE_URL}/api/products/9/images/15/main`);
    assert.equal(adminCalls[11].init.method, 'PATCH');
    assert.equal(adminCalls[12].url, `${API_BASE_URL}/api/products/9/specifications`);
    assert.equal(adminCalls[12].init.method, 'PUT');
});

test('reviews.service.js forwards pagination params to /reviews/details and /api/reviews/my and sends review CRUD payloads', async () => {
    setToken('cust-jwt');
    const calls = captureFetch(() => ({ status: 200, body: { items: [], pageNumber: 3, pageSize: 10, totalCount: 0, totalPages: 0 } }));

    await reviewsService.getByProductId(42, { pageNumber: 2, pageSize: 10 });
    await reviewsService.getDetailsByProductId(42, { pageNumber: 3, pageSize: 10 });
    await reviewsService.getSummary(42);
    await reviewsService.getById(42, 7);
    await reviewsService.getMyReviews({ pageNumber: 4, pageSize: 5 });
    await reviewsService.create(42, { rating: 5, comment: 'Great quality!' });
    await reviewsService.update(42, 7, { rating: 4, comment: 'Updated' });
    await reviewsService.remove(42, 7);

    assert.equal(calls[0].url, `${API_BASE_URL}/api/products/42/reviews?pageNumber=2&pageSize=10`);
    assert.equal(calls[1].url, `${API_BASE_URL}/api/products/42/reviews/details?pageNumber=3&pageSize=10`);
    assert.equal(calls[2].url, `${API_BASE_URL}/api/products/42/reviews/summary`);
    assert.equal(calls[3].url, `${API_BASE_URL}/api/products/42/reviews/7`);
    assert.equal(calls[4].url, `${API_BASE_URL}/api/reviews/my?pageNumber=4&pageSize=5`);
    assert.equal(calls[5].url, `${API_BASE_URL}/api/products/42/reviews`);
    assert.equal(calls[5].init.method, 'POST');
    assert.deepEqual(JSON.parse(calls[5].init.body), { rating: 5, comment: 'Great quality!' });
    assert.equal(calls[6].url, `${API_BASE_URL}/api/products/42/reviews/7`);
    assert.equal(calls[6].init.method, 'PUT');
    assert.equal(calls[7].url, `${API_BASE_URL}/api/products/42/reviews/7`);
    assert.equal(calls[7].init.method, 'DELETE');
});

test('cart.service.js uses canonical /api/cart and /api/cart/items routes and refreshNavbarCartCount dispatches cart:updated', async () => {
    setToken('cust-jwt');
    const calls = captureFetch((url) => {
        if (url.endsWith('/api/cart/items')) {
            return {
                status: 200,
                body: [
                    { cartItemId: 1, productId: 10, quantity: 2 },
                    { cartItemId: 2, productId: 11, quantity: 3 }
                ]
            };
        }
        return { status: 200, body: {} };
    });

    let dispatchedCount = null;
    globalThis.window.addEventListener('cart:updated', (evt) => {
        dispatchedCount = evt.detail.count;
    });

    await cartService.getCart();
    await cartService.touchCart();
    await cartService.clearCart();
    await cartService.getItems();
    await cartService.getItemsDetails();
    await cartService.addItem({ productId: 10, quantity: 2 });
    await cartService.updateItemQuantity(1, { quantity: 4 });
    await cartService.removeItem(1);
    await cartService.clearItems();

    assert.equal(calls[0].url, `${API_BASE_URL}/api/cart`);
    assert.equal(calls[0].init.method, 'GET');
    assert.equal(calls[1].url, `${API_BASE_URL}/api/cart/touch`);
    assert.equal(calls[1].init.method, 'POST');
    assert.equal(calls[2].url, `${API_BASE_URL}/api/cart`);
    assert.equal(calls[2].init.method, 'DELETE');
    assert.equal(calls[3].url, `${API_BASE_URL}/api/cart/items`);
    assert.equal(calls[3].init.method, 'GET');
    assert.equal(calls[4].url, `${API_BASE_URL}/api/cart/items/details`);
    assert.equal(calls[5].url, `${API_BASE_URL}/api/cart/items`);
    assert.equal(calls[5].init.method, 'POST');
    assert.deepEqual(JSON.parse(calls[5].init.body), { productId: 10, quantity: 2 });
    assert.equal(calls[6].url, `${API_BASE_URL}/api/cart/items/1`);
    assert.equal(calls[6].init.method, 'PUT');
    assert.deepEqual(JSON.parse(calls[6].init.body), { quantity: 4 });
    assert.equal(calls[7].url, `${API_BASE_URL}/api/cart/items/1`);
    assert.equal(calls[7].init.method, 'DELETE');
    assert.equal(calls[8].url, `${API_BASE_URL}/api/cart/items`);
    assert.equal(calls[8].init.method, 'DELETE');

    const count = await cartService.refreshNavbarCartCount();
    assert.equal(count, 5);
    assert.equal(dispatchedCount, 5);

    // Unauthenticated reset dispatches 0 cleanly without hitting API
    mockStorage.clear();
    const callsBefore = calls.length;
    const guestCount = await cartService.refreshNavbarCartCount();
    assert.equal(guestCount, 0);
    assert.equal(dispatchedCount, 0);
    assert.equal(calls.length, callsBefore);
});
