import test, { beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

function createMockElement(tagName) {
    const classes = new Set();
    const attrs = new Map();
    const children = [];

    const el = {
        tagName: tagName.toUpperCase(),
        id: '',
        href: '',
        textContent: '',
        style: {},
        children,
        classList: {
            add: (...names) => names.forEach((n) => classes.add(n)),
            remove: (...names) => names.forEach((n) => classes.delete(n)),
            toggle(name, force) {
                if (force === true) { classes.add(name); return true; }
                if (force === false) { classes.delete(name); return false; }
                if (classes.has(name)) { classes.delete(name); return false; }
                classes.add(name);
                return true;
            },
            contains: (name) => classes.has(name)
        },
        set className(val) {
            classes.clear();
            for (const c of String(val).split(/\s+/).filter(Boolean)) classes.add(c);
        },
        get className() {
            return Array.from(classes).join(' ');
        },
        setAttribute(k, v) {
            attrs.set(k, String(v));
            if (k === 'id') el.id = String(v);
        },
        getAttribute(k) {
            if (k === 'id') return el.id || null;
            return attrs.get(k) ?? null;
        },
        appendChild(c) { children.push(c); return c; },
        append(...items) { children.push(...items); },
        replaceChildren(...items) { children.length = 0; children.push(...items); },
        addEventListener() {},
        contains(target) { return target === el || children.some((c) => c.contains(target)); },
        querySelectorAll(sel) {
            const out = [];
            for (const c of children) {
                if (sel.includes('#nav-cart-count') && c.id === 'nav-cart-count') out.push(c);
                out.push(...c.querySelectorAll(sel));
            }
            return out;
        },
        findById(id) {
            if (el.id === id) return el;
            for (const c of children) {
                const found = c.findById(id);
                if (found) return found;
            }
            return null;
        },
        collect(pred) {
            const out = [];
            if (pred(el)) out.push(el);
            for (const c of children) out.push(...c.collect(pred));
            return out;
        }
    };
    return el;
}

const memoryStorage = new Map();
const body = createMockElement('body');
const navbarRoot = createMockElement('header');
navbarRoot.id = 'navbar-root';
const sidebarRoot = createMockElement('aside');
sidebarRoot.id = 'admin-sidebar-root';
const footerRoot = createMockElement('footer');
footerRoot.id = 'footer-root';
body.append(navbarRoot, sidebarRoot, footerRoot);

globalThis.document = {
    body,
    createElement: createMockElement,
    getElementById: (id) => body.findById(id),
    querySelectorAll: (sel) => body.querySelectorAll(sel),
    addEventListener() {}
};

globalThis.window = {
    localStorage: {
        getItem: (k) => (memoryStorage.has(k) ? memoryStorage.get(k) : null),
        setItem: (k, v) => memoryStorage.set(k, String(v)),
        removeItem: (k) => memoryStorage.delete(k),
        clear: () => memoryStorage.clear()
    },
    location: {
        pathname: '/pages/admin/dashboard.html',
        search: '',
        href: 'http://127.0.0.1:5500/pages/admin/dashboard.html'
    },
    addEventListener() {},
    dispatchEvent() {}
};
globalThis.localStorage = globalThis.window.localStorage;
globalThis.location = globalThis.window.location;

const { API_BASE_URL, ROUTES } = await import('../js/config.js');
const { setToken } = await import('../js/storage.js');
const inventoryService = await import('../js/services/inventory.service.js');
const { initAdminPage, ADMIN_NAV_ITEMS } = await import('../js/components/admin-layout.js');

beforeEach(() => {
    memoryStorage.clear();
    navbarRoot.replaceChildren();
    sidebarRoot.replaceChildren();
    footerRoot.replaceChildren();
    globalThis.window.location.pathname = '/pages/admin/dashboard.html';
    globalThis.window.location.href = 'http://127.0.0.1:5500/pages/admin/dashboard.html';
});

test('inventory.service.js hits canonical /api/inventory-transactions endpoints and forwards pagination params', async () => {
    setToken('admin-jwt');
    const calls = [];
    globalThis.fetch = async (url, init = {}) => {
        calls.push({ url, init });
        return {
            status: 200,
            ok: true,
            headers: { get: () => 'application/json' },
            async text() { return JSON.stringify({ items: [], pageNumber: 2, pageSize: 15, totalCount: 0, totalPages: 0 }); }
        };
    };

    await inventoryService.getById(5);
    await inventoryService.getByProductId(10, { pageNumber: 2, pageSize: 15 });
    await inventoryService.getByOrderId(20);

    assert.equal(calls[0].url, `${API_BASE_URL}/api/inventory-transactions/5`);
    assert.equal(calls[0].init.method, 'GET');
    assert.equal(calls[1].url, `${API_BASE_URL}/api/inventory-transactions/product/10?pageNumber=2&pageSize=15`);
    assert.equal(calls[1].init.method, 'GET');
    assert.equal(calls[2].url, `${API_BASE_URL}/api/inventory-transactions/order/20`);
    assert.equal(calls[2].init.method, 'GET');
});

test('initAdminPage blocks rendering when requireAdmin fails and highlights activeKey when Admin authorized', async () => {
    // 1. Unauthenticated / non-admin -> returns null without mounting sidebar
    const blocked = await initAdminPage('dashboard');
    assert.equal(blocked, null);
    assert.equal(sidebarRoot.children.length, 0);

    // 2. Customer role on /api/Auth/me -> redirected to HOME, sidebar remains unmounted
    setToken('cust-jwt');
    globalThis.fetch = async () => ({
        status: 200,
        ok: true,
        headers: { get: () => 'application/json' },
        async text() {
            return JSON.stringify({ userId: 2, fullName: 'Cust', email: 'c@e.com', role: 'Customer' });
        }
    });
    const custResult = await initAdminPage('orders');
    assert.equal(custResult, null);
    assert.equal(globalThis.window.location.href, `${ROUTES.HOME}?unauthorized=1`);
    assert.equal(sidebarRoot.children.length, 0);

    // 3. Admin role -> mounts sidebar with all 7 links + Back to Store and marks active link with aria-current="page"
    setToken('admin-jwt');
    globalThis.fetch = async () => ({
        status: 200,
        ok: true,
        headers: { get: () => 'application/json' },
        async text() {
            return JSON.stringify({ userId: 1, fullName: 'Admin User', email: 'a@e.com', role: 'Admin' });
        }
    });
    const adminResult = await initAdminPage('orders');
    assert.equal(adminResult.role, 'Admin');

    const navLinks = sidebarRoot.collect((el) => el.tagName === 'A' && el.classList.contains('admin-nav-link'));
    assert.equal(navLinks.length, ADMIN_NAV_ITEMS.length + 1);

    const activeLinks = navLinks.filter((a) => a.classList.contains('active'));
    assert.equal(activeLinks.length, 1);
    assert.equal(activeLinks[0].href, ROUTES.ADMIN_ORDERS);
    assert.equal(activeLinks[0].getAttribute('aria-current'), 'page');
});

test('CSS hides .filter-drawer-toggle on desktop and enables it under @media (max-width: 860px)', () => {
    const componentsCss = fs.readFileSync(
        path.resolve(import.meta.dirname, '../css/components.css'),
        'utf-8'
    );
    const responsiveCss = fs.readFileSync(
        path.resolve(import.meta.dirname, '../css/responsive.css'),
        'utf-8'
    );

    assert.match(componentsCss, /\.btn\.filter-drawer-toggle,\s*\.filter-drawer-toggle\s*\{\s*display:\s*none;\s*\}/);
    const mobileIdx = responsiveCss.indexOf('@media (max-width: 860px)');
    assert.ok(mobileIdx !== -1);
    const mobileBlock = responsiveCss.slice(mobileIdx);
    assert.match(mobileBlock, /\.btn\.filter-drawer-toggle,\s*\.filter-drawer-toggle\s*\{\s*display:\s*inline-flex;/);
});
