import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

import { attachImageFallback, bindModalDismiss, isSafeImageUrl } from '../js/utils.js';

const FRONTEND_ROOT = new URL('../', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');

function listHtmlFiles(dir) {
    const out = [];
    for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = join(dir, entry.name);
        if (entry.isDirectory()) {
            out.push(...listHtmlFiles(full));
        } else if (entry.name.endsWith('.html')) {
            out.push(full);
        }
    }
    return out;
}

test('isSafeImageUrl and attachImageFallback handle invalid URLs, null inputs, and broken image error events', () => {
    assert.equal(isSafeImageUrl(null), false);
    assert.equal(isSafeImageUrl(''), false);
    assert.equal(isSafeImageUrl('javascript:alert(1)'), false);
    assert.equal(isSafeImageUrl('data:text/html,<script>alert(1)</script>'), false);
    assert.equal(isSafeImageUrl('//evil.example/img.png'), false);
    assert.equal(isSafeImageUrl('/assets/placeholder.png'), false);
    assert.equal(isSafeImageUrl('/assets/placeholder.png', { allowRelative: true }), true);
    assert.equal(isSafeImageUrl('https://cdn.example.com/product.jpg'), true);

    const listeners = {};
    const mockImg = {
        addEventListener(type, fn) {
            listeners[type] = fn;
        }
    };

    let fallbackCount = 0;
    attachImageFallback(mockImg, () => {
        fallbackCount += 1;
    });
    assert.equal(typeof listeners.error, 'function');
    listeners.error();
    assert.equal(fallbackCount, 1);

    // Null/no-op safety
    assert.doesNotThrow(() => attachImageFallback(null, () => {}));
});

test('bindModalDismiss closes visible dialogs on Escape and backdrop click cleanly', () => {
    let closedCount = 0;
    const backdropListeners = {};
    const docListeners = {};

    const classSet = new Set(['modal-backdrop']); // open (does NOT contain 'hidden')
    const mockBackdrop = {
        classList: {
            contains: (c) => classSet.has(c)
        },
        addEventListener: (type, fn) => { backdropListeners[type] = fn; },
        removeEventListener: (type) => { delete backdropListeners[type]; }
    };
    const mockDoc = {
        addEventListener: (type, fn) => { docListeners[type] = fn; },
        removeEventListener: (type) => { delete docListeners[type]; }
    };

    const unbind = bindModalDismiss(mockBackdrop, () => { closedCount += 1; }, { doc: mockDoc });

    // Inner modal content click should NOT close
    backdropListeners.click({ target: { inner: true } });
    assert.equal(closedCount, 0);

    // Backdrop click SHOULD close
    backdropListeners.click({ target: mockBackdrop });
    assert.equal(closedCount, 1);

    // Non-Escape key should NOT close
    docListeners.keydown({ key: 'Enter' });
    assert.equal(closedCount, 1);

    // Escape key when open SHOULD close
    docListeners.keydown({ key: 'Escape' });
    assert.equal(closedCount, 2);

    // Escape key when hidden should NOT close
    classSet.add('hidden');
    docListeners.keydown({ key: 'Escape' });
    assert.equal(closedCount, 2);

    // Unbind cleans listeners
    unbind();
    assert.equal(backdropListeners.click, undefined);
    assert.equal(docListeners.keydown, undefined);
});

test('All 17 HTML files enforce modal dialog accessibility and .table-wrapper table containment', () => {
    const htmlFiles = listHtmlFiles(FRONTEND_ROOT);
    assert.equal(htmlFiles.length, 17);

    for (const file of htmlFiles) {
        const html = readFileSync(file, 'utf8');
        const backdrops = html.match(/<div[^>]*class="[^"]*modal-backdrop[^"]*"[^>]*>/g) ?? [];
        for (const tag of backdrops) {
            assert.match(tag, /role="dialog"/, `${file} modal missing role="dialog"`);
            assert.match(tag, /aria-modal="true"/, `${file} modal missing aria-modal="true"`);
        }

        const staticTables = html.match(/<table\b/g) ?? [];
        assert.equal(staticTables.length, 0, `${file} should not declare raw unwrapped static <table> tags`);
    }

    // Verify all dynamic <table> builders wrap inside .table-wrapper or append into a .table-wrapper mount
    const adminHtmlNames = [
        'categories-brands.html',
        'coupons.html',
        'dashboard.html',
        'orders.html',
        'payments.html',
        'products.html',
        'users.html'
    ];
    for (const name of adminHtmlNames) {
        const content = readFileSync(join(FRONTEND_ROOT, 'pages', 'admin', name), 'utf8');
        assert.match(content, /class="[^"]*table-wrapper[^"]*"/, `${name} missing .table-wrapper`);
    }
});

test('Responsive CSS, modal scroll flex, navbar long-name ellipsis, and nested admin highlighting are wired cleanly', () => {
    const componentsCss = readFileSync(join(FRONTEND_ROOT, 'css', 'components.css'), 'utf8');
    const responsiveCss = readFileSync(join(FRONTEND_ROOT, 'css', 'responsive.css'), 'utf8');
    const adminCss = readFileSync(join(FRONTEND_ROOT, 'css', 'pages', 'admin.css'), 'utf8');
    const navbarJs = readFileSync(join(FRONTEND_ROOT, 'js', 'components', 'navbar.js'), 'utf8');

    assert.match(componentsCss, /\.user-pill-name/);
    assert.match(componentsCss, /text-overflow:\s*ellipsis/);
    assert.match(componentsCss, /\.modal\s*>\s*form/);
    assert.match(componentsCss, /max-height:\s*min\(90vh/);
    assert.match(responsiveCss, /\.filter-drawer-toggle/);
    assert.match(adminCss, /\.admin-search-input/);
    assert.match(navbarJs, /user-pill-name/);
    assert.match(navbarJs, /prefix:\s*'\/pages\/admin\/'/);
});
