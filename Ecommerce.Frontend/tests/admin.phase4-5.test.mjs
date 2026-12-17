import test from 'node:test';
import assert from 'node:assert/strict';

import {
    applyAdminUsersFilterUpdate,
    isAccountLocked,
    isSelfUser,
    parseAdminUsersQuery,
    serializeAdminUsersQuery
} from '../js/pages/admin/users.js';
import { escapeHtml } from '../js/utils.js';

test('parseAdminUsersQuery and serializeAdminUsersQuery handle searchTerm, role, boolean isActive, and page reset cleanly', () => {
    const parsed = parseAdminUsersQuery('?searchTerm=alice&role=admin&isActive=true&page=4');
    assert.deepEqual(parsed, {
        searchTerm: 'alice',
        role: 'Admin',
        isActive: true,
        pageNumber: 4
    });

    const parsedFalse = parseAdminUsersQuery('?role=Customer&isActive=false&page=0');
    assert.deepEqual(parsedFalse, {
        searchTerm: '',
        role: 'Customer',
        isActive: false,
        pageNumber: 1
    });

    const parsedInvalid = parseAdminUsersQuery('?role=SuperUser&isActive=maybe&page=-5');
    assert.deepEqual(parsedInvalid, {
        searchTerm: '',
        role: '',
        isActive: null,
        pageNumber: 1
    });

    assert.equal(
        serializeAdminUsersQuery({ searchTerm: 'bob', role: 'Customer', isActive: false, pageNumber: 2 }),
        'searchTerm=bob&role=Customer&isActive=false&page=2'
    );
    assert.equal(
        serializeAdminUsersQuery({ searchTerm: '', role: '', isActive: null, pageNumber: 1 }),
        ''
    );

    // Filter changes must reset pageNumber to 1
    const afterRoleFilter = applyAdminUsersFilterUpdate(parsed, { role: 'Customer' });
    assert.equal(afterRoleFilter.pageNumber, 1);
    assert.equal(afterRoleFilter.role, 'Customer');

    const afterPageChange = applyAdminUsersFilterUpdate(parsed, { pageNumber: 5 });
    assert.equal(afterPageChange.pageNumber, 5);
});

test('isSelfUser and isAccountLocked enforce self-guard and past/future UTC lockout checks', () => {
    assert.equal(isSelfUser({ userId: 7 }, { userId: 7 }), true);
    assert.equal(isSelfUser({ userId: '7' }, { userId: 7 }), true);
    assert.equal(isSelfUser({ userId: 8 }, { userId: 7 }), false);
    assert.equal(isSelfUser(null, { userId: 7 }), false);

    const now = new Date('2026-12-17T12:00:00Z');
    assert.equal(isAccountLocked({ lockoutEnd: '2026-12-17T12:15:00Z' }, now), true);
    assert.equal(isAccountLocked({ lockoutEnd: '2026-12-17T11:59:59Z' }, now), false);
    assert.equal(isAccountLocked({ lockoutEnd: null, isLockedOut: false }, now), false);
    assert.equal(isAccountLocked({ lockoutEnd: null, isLockedOut: true }, now), true);
});

test('XSS escaping neutralizes malicious user full names and emails', () => {
    const evilName = '<script>alert("xss")</script>Alice & Co';
    const evilEmail = '"onmouseover="alert(1)"@example.com';

    const escapedName = escapeHtml(evilName);
    const escapedEmail = escapeHtml(evilEmail);

    assert.equal(escapedName.includes('<script>'), false);
    assert.equal(escapedName.includes('&lt;script&gt;'), true);
    assert.equal(escapedEmail.includes('&quot;onmouseover=&quot;'), true);
});
