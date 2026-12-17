import test from 'node:test';
import assert from 'node:assert/strict';

const { validateLoginForm, resolvePostLoginRedirect } = await import('../js/pages/login.js');
const { validateRegisterForm } = await import('../js/pages/register.js');
const { mapValidationErrors } = await import('../js/pages/auth-shared.js');
const { ROUTES } = await import('../js/config.js');

test('validateLoginForm rejects empty fields and invalid emails and accepts valid credentials', () => {
    const empty = validateLoginForm({ email: '', password: '' });
    assert.equal(empty.isValid, false);
    assert.ok(empty.errors.email);
    assert.ok(empty.errors.password);

    const badEmail = validateLoginForm({ email: 'not-an-email', password: 'Password123!' });
    assert.equal(badEmail.isValid, false);
    assert.ok(badEmail.errors.email);
    assert.equal(badEmail.errors.password, undefined);

    const valid = validateLoginForm({ email: '  user@example.com ', password: 'Password123!' });
    assert.equal(valid.isValid, true);
    assert.deepEqual(valid.errors, {});
});

test('validateRegisterForm enforces fullName length, email, >=8 chars, <=72 UTF-8 bytes (BCrypt ceiling), and confirmPassword match', () => {
    const shortName = validateRegisterForm({
        fullName: 'Jo',
        email: 'jo@example.com',
        password: 'Password123!',
        confirmPassword: 'Password123!'
    });
    assert.equal(shortName.isValid, false);
    assert.ok(shortName.errors.fullName);

    const shortPw = validateRegisterForm({
        fullName: 'Jane Doe',
        email: 'jane@example.com',
        password: '1234567',
        confirmPassword: '1234567'
    });
    assert.equal(shortPw.isValid, false);
    assert.ok(shortPw.errors.password);

    // 19 emoji chars = 76 UTF-8 bytes (> 72 byte ceiling despite 19 UTF-16 code units / 38 length)
    const multiByteOver72 = '🔒'.repeat(19);
    assert.ok(new TextEncoder().encode(multiByteOver72).length > 72);
    const overLimit = validateRegisterForm({
        fullName: 'Jane Doe',
        email: 'jane@example.com',
        password: multiByteOver72,
        confirmPassword: multiByteOver72
    });
    assert.equal(overLimit.isValid, false);
    assert.match(overLimit.errors.password, /72 UTF-8 bytes/);

    // Exactly 72 UTF-8 bytes (18 emoji * 4 bytes = 72 bytes) passes byte ceiling
    const multiByteExact72 = '🔒'.repeat(18);
    assert.equal(new TextEncoder().encode(multiByteExact72).length, 72);
    const exactLimit = validateRegisterForm({
        fullName: 'Jane Doe',
        email: 'jane@example.com',
        password: multiByteExact72,
        confirmPassword: multiByteExact72
    });
    assert.equal(exactLimit.isValid, true);

    const mismatch = validateRegisterForm({
        fullName: 'Jane Doe',
        email: 'jane@example.com',
        password: 'Password123!',
        confirmPassword: 'DifferentPassword123!'
    });
    assert.equal(mismatch.isValid, false);
    assert.ok(mismatch.errors.confirmPassword);
});

test('mapValidationErrors maps backend PascalCase and camelCase ProblemDetails keys case-insensitively', () => {
    const mappedPascal = mapValidationErrors(
        {
            FullName: ['Full name must be at least 3 characters.'],
            Email: ['Invalid email address.'],
            Password: ['Password must contain at least 8 characters.'],
            UnknownField: ['Ignored']
        },
        ['fullName', 'email', 'password']
    );
    assert.deepEqual(mappedPascal, {
        fullName: 'Full name must be at least 3 characters.',
        email: 'Invalid email address.',
        password: 'Password must contain at least 8 characters.'
    });

    const mappedCamel = mapValidationErrors(
        { email: 'Email is required.' },
        ['email', 'password']
    );
    assert.deepEqual(mappedCamel, { email: 'Email is required.' });
});

test('resolvePostLoginRedirect blocks open redirects and routes Admin vs Customer cleanly', () => {
    assert.equal(resolvePostLoginRedirect('https://evil.com/steal', false), ROUTES.HOME);
    assert.equal(resolvePostLoginRedirect('//evil.com/steal', true), ROUTES.ADMIN_DASHBOARD);
    assert.equal(resolvePostLoginRedirect(null, true), ROUTES.ADMIN_DASHBOARD);
    assert.equal(resolvePostLoginRedirect(null, false), ROUTES.HOME);
    assert.equal(resolvePostLoginRedirect('/pages/cart.html?promo=1', false), '/pages/cart.html?promo=1');
});
