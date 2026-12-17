import test from 'node:test';
import assert from 'node:assert/strict';

const {
    resolveProfileTab,
    validateProfileForm,
    validatePasswordChangeForm,
    validateAddressForm
} = await import('../js/pages/profile.js');
const { escapeHtml } = await import('../js/utils.js');

test('resolveProfileTab resolves valid tabs and falls back to profile on invalid/missing params', () => {
    assert.equal(resolveProfileTab('?tab=addresses'), 'addresses');
    assert.equal(resolveProfileTab('?tab=SECURITY'), 'security');
    assert.equal(resolveProfileTab('?tab=reviews'), 'reviews');
    assert.equal(resolveProfileTab('?tab=unknown'), 'profile');
    assert.equal(resolveProfileTab(''), 'profile');
});

test('validateProfileForm rejects empty/short fullName and invalid email', () => {
    const empty = validateProfileForm({ fullName: '', email: '' });
    assert.equal(empty.isValid, false);
    assert.ok(empty.errors.fullName);
    assert.ok(empty.errors.email);

    const shortName = validateProfileForm({ fullName: 'Al', email: 'al@example.com' });
    assert.equal(shortName.isValid, false);
    assert.ok(shortName.errors.fullName);

    const badEmail = validateProfileForm({ fullName: 'Jane Doe', email: 'invalid-email' });
    assert.equal(badEmail.isValid, false);
    assert.ok(badEmail.errors.email);

    const valid = validateProfileForm({ fullName: '  Jane Doe  ', email: '  jane@example.com  ' });
    assert.equal(valid.isValid, true);
    assert.deepEqual(valid.payload, { fullName: 'Jane Doe', email: 'jane@example.com' });
});

test('validatePasswordChangeForm enforces >=8 chars, <=72 UTF-8 bytes, distinct from current, and confirm match', () => {
    const shortPw = validatePasswordChangeForm({
        currentPassword: 'OldPassword1!',
        newPassword: 'short',
        confirmNewPassword: 'short'
    });
    assert.equal(shortPw.isValid, false);
    assert.ok(shortPw.errors.newPassword);

    const over72Bytes = '🔐'.repeat(19);
    const byteErr = validatePasswordChangeForm({
        currentPassword: 'OldPassword1!',
        newPassword: over72Bytes,
        confirmNewPassword: over72Bytes
    });
    assert.equal(byteErr.isValid, false);
    assert.match(byteErr.errors.newPassword, /72 UTF-8 bytes/);

    const sameAsCurrent = validatePasswordChangeForm({
        currentPassword: 'SamePassword1!',
        newPassword: 'SamePassword1!',
        confirmNewPassword: 'SamePassword1!'
    });
    assert.equal(sameAsCurrent.isValid, false);
    assert.match(sameAsCurrent.errors.newPassword, /different/);

    const mismatch = validatePasswordChangeForm({
        currentPassword: 'OldPassword1!',
        newPassword: 'NewPassword1!',
        confirmNewPassword: 'DifferentPassword1!'
    });
    assert.equal(mismatch.isValid, false);
    assert.ok(mismatch.errors.confirmNewPassword);

    const valid = validatePasswordChangeForm({
        currentPassword: 'OldPassword1!',
        newPassword: 'NewPassword1!',
        confirmNewPassword: 'NewPassword1!'
    });
    assert.equal(valid.isValid, true);
});

test('validateAddressForm requires city, street, phone and trims optional label and buildingDetails', () => {
    const missing = validateAddressForm({ label: '', city: '', street: '', phone: '', buildingDetails: '' });
    assert.equal(missing.isValid, false);
    assert.ok(missing.errors.city);
    assert.ok(missing.errors.street);
    assert.ok(missing.errors.phone);

    const validMinimal = validateAddressForm({
        label: '   ',
        city: '  Cairo ',
        street: ' 10 Nile Corniche ',
        phone: ' +201012345678 ',
        buildingDetails: '   ',
        isDefault: true
    });
    assert.equal(validMinimal.isValid, true);
    assert.deepEqual(validMinimal.payload, {
        label: null,
        city: 'Cairo',
        street: '10 Nile Corniche',
        phone: '+201012345678',
        buildingDetails: null,
        isDefault: true
    });

    const validFull = validateAddressForm({
        label: ' Home ',
        city: 'Giza',
        street: '55 Sphinx Ave',
        phone: '+201099999999',
        buildingDetails: ' Apt 4B ',
        isDefault: false
    });
    assert.equal(validFull.isValid, true);
    assert.equal(validFull.payload.label, 'Home');
    assert.equal(validFull.payload.buildingDetails, 'Apt 4B');
});

test('XSS escaping neutralizes untrusted address fields and review comments', () => {
    const addrPayload = '<script>alert("addr")</script>';
    const reviewPayload = '<img src=x onerror=alert("rev")>';
    assert.equal(escapeHtml(addrPayload), '&lt;script&gt;alert(&quot;addr&quot;)&lt;/script&gt;');
    assert.equal(escapeHtml(reviewPayload), '&lt;img src=x onerror=alert(&quot;rev&quot;)&gt;');
});
