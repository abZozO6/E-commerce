import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

import { getSafeRedirectPath } from '../js/auth.js';
import { resolvePostLoginRedirect } from '../js/pages/login.js';
import { isSafeHttpUrl } from '../js/utils.js';

const FRONTEND_ROOT = new URL('../', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');

function walkFiles(dir, ext) {
    const results = [];
    for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = join(dir, entry.name);
        if (entry.isDirectory()) {
            results.push(...walkFiles(full, ext));
        } else if (entry.name.endsWith(ext)) {
            results.push(full);
        }
    }
    return results;
}

test('isSafeHttpUrl enforces http/https and rejects obfuscated or dangerous schemes', () => {
    assert.equal(isSafeHttpUrl('https://cdn.example.com/item.png'), true);
    assert.equal(isSafeHttpUrl('http://localhost:5000/img.png'), true);
    assert.equal(isSafeHttpUrl('/assets/placeholder.png', { allowRelative: true }), true);

    assert.equal(isSafeHttpUrl('javascript:alert(1)'), false);
    assert.equal(isSafeHttpUrl('  JaVaScRiPt:alert(1)'), false);
    assert.equal(isSafeHttpUrl('   \tjavascript:alert(1)'), false);
    assert.equal(isSafeHttpUrl('vbscript:msgbox(1)'), false);
    assert.equal(isSafeHttpUrl('data:text/html,<script>alert(1)</script>'), false);
    assert.equal(isSafeHttpUrl('//evil.example.com/x.png'), false);
    assert.equal(isSafeHttpUrl('/\\evil.example.com/x.png', { allowRelative: true }), false);
    assert.equal(isSafeHttpUrl('https://example.com/\nfoo', { allowRelative: true }), false);
});

test('Open-redirect guards block external, protocol-relative, backslash, and control-char URLs', () => {
    assert.equal(getSafeRedirectPath('/pages/cart.html?x=1'), '/pages/cart.html?x=1');
    assert.equal(resolvePostLoginRedirect('/pages/cart.html?x=1', false), '/pages/cart.html?x=1');

    const maliciousTargets = [
        'https://evil.com',
        'http://evil.com/login',
        '//evil.com',
        '/\\evil.com',
        '/pages\\evil.com',
        '/\t/evil.com',
        '/pages/cart.html\r\nLocation: https://evil.com',
        'javascript:alert(1)',
        'data:text/html,<script>alert(1)</script>'
    ];

    for (const target of maliciousTargets) {
        assert.equal(getSafeRedirectPath(target), '/index.html', `Failed to block: ${target}`);
        assert.equal(resolvePostLoginRedirect(target, false), '/index.html', `Post-login failed to block: ${target}`);
        assert.equal(resolvePostLoginRedirect(target, true), '/pages/admin/dashboard.html', `Admin fallback failed: ${target}`);
    }
});

test('Static security scan finds zero eval, Function constructor, document.write, debugger, console.log, TODOs, or hardcoded secrets', () => {
    const jsFiles = walkFiles(join(FRONTEND_ROOT, 'js'), '.js');
    assert.ok(jsFiles.length >= 30);

    const forbiddenPatterns = [
        /\beval\s*\(/,
        /\bnew\s+Function\s*\(/,
        /\bdocument\.write\s*\(/,
        /\bouterHTML\b/,
        /\binsertAdjacentHTML\b/,
        /\bdebugger\b/,
        /\bconsole\.log\s*\(/,
        /\bTODO\b/,
        /\bFIXME\b/,
        /eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}/
    ];

    for (const file of jsFiles) {
        const src = readFileSync(file, 'utf8');
        for (const pattern of forbiddenPatterns) {
            assert.equal(pattern.test(src), false, `Forbidden pattern ${pattern} matched in ${file}`);
        }

        // Any .innerHTML assignment must only assign compile-time constant SVG helpers
        const innerHtmlLines = src.split(/\r?\n/).filter((line) => line.includes('.innerHTML'));
        for (const line of innerHtmlLines) {
            assert.match(
                line,
                /(PLACEHOLDER_SVG|ICONS\[iconKey\]|span\.innerHTML = markup;)/,
                `Unexpected innerHTML usage in ${file}: ${line.trim()}`
            );
        }
    }

    const htmlFiles = walkFiles(FRONTEND_ROOT, '.html');
    assert.equal(htmlFiles.length, 17);
    for (const file of htmlFiles) {
        const html = readFileSync(file, 'utf8');
        assert.equal(/\son[a-z]+\s*=/i.test(html), false, `Inline event handler in ${file}`);
        assert.equal(/javascript:/i.test(html), false, `javascript: URI in ${file}`);
    }
});
