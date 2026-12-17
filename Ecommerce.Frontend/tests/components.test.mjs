import test, { beforeEach } from 'node:test';
import assert from 'node:assert/strict';

// Lightweight DOM & browser global mocks for component tests
function createMockElement(tagName) {
    const classes = new Set();
    const attrs = new Map();
    const listeners = new Map();
    const children = [];

    const el = {
        tagName: tagName.toUpperCase(),
        id: '',
        type: '',
        href: '',
        textContent: '',
        disabled: false,
        dataset: {},
        style: {},
        children,
        parentNode: null,
        get className() {
            return Array.from(classes).join(' ');
        },
        set className(val) {
            classes.clear();
            for (const c of String(val).split(/\s+/).filter(Boolean)) {
                classes.add(c);
            }
        },
        classList: {
            add(...names) {
                for (const n of names) classes.add(n);
            },
            remove(...names) {
                for (const n of names) classes.delete(n);
            },
            toggle(name, force) {
                if (force === true) {
                    classes.add(name);
                    return true;
                }
                if (force === false) {
                    classes.delete(name);
                    return false;
                }
                if (classes.has(name)) {
                    classes.delete(name);
                    return false;
                }
                classes.add(name);
                return true;
            },
            contains(name) {
                return classes.has(name);
            }
        },
        setAttribute(name, value) {
            attrs.set(name, String(value));
            if (name === 'id') el.id = String(value);
        },
        getAttribute(name) {
            if (name === 'id') return el.id || attrs.get('id') || null;
            return attrs.has(name) ? attrs.get(name) : null;
        },
        appendChild(child) {
            child.parentNode = el;
            children.push(child);
            return child;
        },
        replaceChildren(...newChildren) {
            children.length = 0;
            for (const c of newChildren) {
                c.parentNode = el;
                children.push(c);
            }
        },
        remove() {
            if (el.parentNode) {
                const idx = el.parentNode.children.indexOf(el);
                if (idx >= 0) el.parentNode.children.splice(idx, 1);
                el.parentNode = null;
            }
        },
        contains(target) {
            if (target === el) return true;
            return children.some((c) => c.contains(target));
        },
        addEventListener(type, fn) {
            if (!listeners.has(type)) listeners.set(type, []);
            listeners.get(type).push(fn);
        },
        dispatchEvent(evt) {
            for (const fn of listeners.get(evt.type) ?? []) {
                fn(evt);
            }
        },
        click() {
            el.dispatchEvent({ type: 'click', target: el, stopPropagation() {} });
        },
        querySelectorAll(selector) {
            const matches = [];
            const visit = (node) => {
                for (const child of node.children) {
                    if (selector.includes('#nav-cart-count') && child.id === 'nav-cart-count') {
                        matches.push(child);
                    } else if (selector.includes('[data-cart-badge]') && child.getAttribute('data-cart-badge') !== null) {
                        matches.push(child);
                    }
                    visit(child);
                }
            };
            visit(el);
            return matches;
        },
        findById(id) {
            if (el.id === id) return el;
            for (const c of children) {
                const found = c.findById(id);
                if (found) return found;
            }
            return null;
        },
        collect(predicate) {
            const res = [];
            if (predicate(el)) res.push(el);
            for (const c of children) {
                res.push(...c.collect(predicate));
            }
            return res;
        }
    };
    return el;
}

const memoryStorage = new Map();
const windowListeners = new Map();
const docListeners = new Map();

const mockBody = createMockElement('body');
const navbarRoot = createMockElement('header');
navbarRoot.id = 'navbar-root';
const footerRoot = createMockElement('footer');
footerRoot.id = 'footer-root';
mockBody.appendChild(navbarRoot);
mockBody.appendChild(footerRoot);

globalThis.document = {
    body: mockBody,
    createElement: createMockElement,
    getElementById(id) {
        return mockBody.findById(id);
    },
    querySelectorAll(selector) {
        return mockBody.querySelectorAll(selector);
    },
    addEventListener(type, fn, opts) {
        if (!docListeners.has(type)) docListeners.set(type, []);
        docListeners.get(type).push(fn);
        opts?.signal?.addEventListener?.('abort', () => {
            const list = docListeners.get(type) ?? [];
            const idx = list.indexOf(fn);
            if (idx >= 0) list.splice(idx, 1);
        });
    }
};

globalThis.window = {
    localStorage: {
        getItem: (k) => (memoryStorage.has(k) ? memoryStorage.get(k) : null),
        setItem: (k, v) => memoryStorage.set(k, String(v)),
        removeItem: (k) => memoryStorage.delete(k),
        clear: () => memoryStorage.clear()
    },
    location: {
        pathname: '/pages/products.html',
        search: '',
        href: 'http://127.0.0.1:5500/pages/products.html'
    },
    addEventListener(type, fn, opts) {
        if (!windowListeners.has(type)) windowListeners.set(type, []);
        windowListeners.get(type).push(fn);
        opts?.signal?.addEventListener?.('abort', () => {
            const list = windowListeners.get(type) ?? [];
            const idx = list.indexOf(fn);
            if (idx >= 0) list.splice(idx, 1);
        });
    },
    dispatchEvent(evt) {
        for (const fn of windowListeners.get(evt.type) ?? []) {
            fn(evt);
        }
    }
};
globalThis.localStorage = globalThis.window.localStorage;
globalThis.location = globalThis.window.location;

const { calculatePageWindow, renderPagination } = await import('../js/components/pagination.js');
const { formatApiErrorMessage, showApiError, showToast } = await import('../js/components/toast.js');
const { initNavbar, updateCartBadge, buildProductSearchUrl } = await import('../js/components/navbar.js');
const { initFooter } = await import('../js/components/footer.js');
const { ApiError } = await import('../js/api.js');
const { saveSession } = await import('../js/auth.js');
const { clearAuth } = await import('../js/storage.js');

beforeEach(() => {
    memoryStorage.clear();
    globalThis.window.location.pathname = '/pages/products.html';
    const existingToastContainer = mockBody.findById('toast-container');
    if (existingToastContainer) existingToastContainer.remove();
});

test('pagination calculatePageWindow handles 1/1, 1/3, 5/20, and 20/20', () => {
    assert.deepEqual(calculatePageWindow(1, 1), [1]);
    assert.deepEqual(calculatePageWindow(1, 3), [1, 2, 3]);
    assert.deepEqual(calculatePageWindow(5, 20), [1, '...', 4, 5, 6, '...', 20]);
    assert.deepEqual(calculatePageWindow(20, 20), [1, '...', 18, 19, 20]);
});

test('renderPagination aligns with PagedResult properties, summary text, aria-current, and hides on single page', () => {
    const container = createMockElement('div');
    let requestedPage = null;

    // Hide when totalPages <= 1
    renderPagination(
        container,
        {
            items: [1, 2],
            pageNumber: 1,
            pageSize: 20,
            totalCount: 2,
            totalPages: 1,
            hasPreviousPage: false,
            hasNextPage: false
        },
        (p) => { requestedPage = p; }
    );
    assert.equal(container.classList.contains('hidden'), true);
    assert.equal(container.children.length, 0);

    // Render page 5 of 20 (pageSize 20, totalCount 395)
    renderPagination(
        container,
        {
            items: [],
            pageNumber: 5,
            pageSize: 20,
            totalCount: 395,
            totalPages: 20,
            hasPreviousPage: true,
            hasNextPage: true
        },
        (p) => { requestedPage = p; }
    );
    assert.equal(container.classList.contains('hidden'), false);

    const summary = container.collect((el) => el.classList.contains('pagination-summary'))[0];
    assert.equal(summary.textContent, 'Showing 81\u2013100 of 395 items');

    const activeBtn = container.collect((el) => el.classList.contains('active'))[0];
    assert.equal(activeBtn.textContent, '5');
    assert.equal(activeBtn.getAttribute('aria-current'), 'page');
    assert.equal(activeBtn.disabled, true);

    const pageButtons = container.collect((el) => el.classList.contains('page-btn'));
    const nextBtn = pageButtons.find((b) => b.textContent === 'Next');
    assert.equal(nextBtn.disabled, false);
    nextBtn.click();
    assert.equal(requestedPage, 6);
});

test('showApiError formats 400 validation errors, 409 conflict detail, and 429 retryAfterSeconds', () => {
    const err400 = new ApiError('One or more validation errors occurred.', {
        status: 400,
        errors: { Password: ['Password must be at least 8 characters.'] }
    });
    assert.equal(formatApiErrorMessage(err400), 'Password must be at least 8 characters.');

    const err409 = new ApiError('Conflict', {
        status: 409,
        detail: 'Insufficient stock for SKU-1001.'
    });
    assert.equal(formatApiErrorMessage(err409), 'Insufficient stock for SKU-1001.');

    const err429 = new ApiError('Too Many Requests', {
        status: 429,
        detail: 'Too many requests. Please try again later.',
        retryAfterSeconds: 30
    });
    const renderedMsg = showApiError(err429);
    assert.equal(renderedMsg, 'Too many requests. Please try again later. Retry after 30s.');

    const toastContainer = mockBody.findById('toast-container');
    assert.ok(toastContainer);
    assert.equal(toastContainer.getAttribute('aria-live'), 'polite');
    assert.equal(toastContainer.children.length, 1);
    assert.equal(toastContainer.children[0].classList.contains('toast-error'), true);
});

test('showToast safely uses textContent against HTML injection', () => {
    const toast = showToast('<img src=x onerror=alert(1)>', 'success', { duration: 0 });
    const msgEl = toast.collect((el) => el.classList.contains('toast-message'))[0];
    assert.equal(msgEl.textContent, '<img src=x onerror=alert(1)>');
});

test('initNavbar renders role-appropriate links, updates cart badge on cart:updated, and initFooter mounts links', () => {
    clearAuth();
    initNavbar({ cartCount: 0 });
    const guestLinks = navbarRoot.collect((el) => el.tagName === 'A' && el.classList.contains('nav-link')).map((a) => a.href);
    assert.ok(guestLinks.includes('/pages/login.html'));
    assert.ok(!guestLinks.includes('/pages/admin/dashboard.html'));

    saveSession({
        userId: 1,
        fullName: 'Admin User',
        email: 'admin@example.com',
        role: 'Admin',
        token: 'jwt-admin'
    });
    initNavbar({ cartCount: 3 });
    const adminLinks = navbarRoot.collect((el) => el.tagName === 'A' && el.classList.contains('nav-link')).map((a) => a.href);
    assert.ok(adminLinks.includes('/pages/cart.html'));
    assert.ok(adminLinks.includes('/pages/admin/dashboard.html'));
    assert.equal(navbarRoot.findById('nav-cart-count').textContent, '3');

    globalThis.window.dispatchEvent({ type: 'cart:updated', detail: { count: 7 } });
    assert.equal(navbarRoot.findById('nav-cart-count').textContent, '7');

    updateCartBadge(2);
    assert.equal(navbarRoot.findById('nav-cart-count').textContent, '2');

    initFooter();
    assert.ok(footerRoot.classList.contains('footer'));
    const footerAnchors = footerRoot.collect((el) => el.tagName === 'A');
    assert.equal(footerAnchors.length, 5);
});

test('navbar search form exists and safely encodes searchTerm query submission', () => {
    clearAuth();
    initNavbar();

    assert.equal(buildProductSearchUrl('  wireless & ANC  '), '/pages/products.html?searchTerm=wireless%20%26%20ANC');
    assert.equal(buildProductSearchUrl('   '), '/pages/products.html');

    const searchForms = navbarRoot.collect((el) => el.tagName === 'FORM' && el.classList.contains('navbar-search'));
    assert.ok(searchForms.length >= 1);

    const desktopForm = searchForms[0];
    const searchInput = desktopForm.collect((el) => el.tagName === 'INPUT' && el.classList.contains('navbar-search-input'))[0];
    assert.ok(searchInput);
    searchInput.value = 'mechanical keyboard <pro>';

    let prevented = false;
    desktopForm.dispatchEvent({
        type: 'submit',
        preventDefault() {
            prevented = true;
        }
    });

    assert.equal(prevented, true);
    assert.equal(
        globalThis.window.location.href,
        '/pages/products.html?searchTerm=mechanical%20keyboard%20%3Cpro%3E'
    );
});
