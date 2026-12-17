import test from 'node:test';
import assert from 'node:assert/strict';

const {
    buildCreateProductPayload,
    buildUpdateProductPayload,
    validateProductForm,
    validateStockAdjustmentForm,
    validateProductImageForm,
    validateSpecificationForm,
    getInventoryTransactionBadgeClass
} = await import('../js/pages/admin/products.js');
const { escapeHtml } = await import('../js/utils.js');

test('Create/Update product payload builders preserve rowVersion and null optional brandId & warrantyMonths', () => {
    const created = buildCreateProductPayload({
        name: '  Studio Mic Pro  ',
        categoryId: '4',
        brandId: '',
        price: '149.99',
        initialStockQuantity: '25',
        warrantyMonths: '',
        description: '   '
    });
    assert.deepEqual(created, {
        categoryId: 4,
        brandId: null,
        name: 'Studio Mic Pro',
        description: null,
        price: 149.99,
        initialStockQuantity: 25,
        warrantyMonths: null
    });

    const updated = buildUpdateProductPayload({
        name: 'Studio Mic Pro v2',
        categoryId: 4,
        brandId: '7',
        price: 159.5,
        warrantyMonths: '24',
        description: 'Condenser mic',
        isActive: false,
        rowVersion: 'AAAAAAAAB9E='
    });
    assert.deepEqual(updated, {
        categoryId: 4,
        brandId: 7,
        name: 'Studio Mic Pro v2',
        description: 'Condenser mic',
        price: 159.5,
        warrantyMonths: 24,
        isActive: false,
        rowVersion: 'AAAAAAAAB9E='
    });

    const missingRowVer = validateProductForm(
        { name: 'Item', categoryId: 1, price: 10, rowVersion: '' },
        { isEdit: true }
    );
    assert.equal(missingRowVer.isValid, false);
    assert.ok(missingRowVer.errors.rowVersion);
});

test('validateStockAdjustmentForm rejects 0 and negative Restock, accepts valid Adjustment, and requires rowVersion', () => {
    const zeroQty = validateStockAdjustmentForm({
        transactionType: 'Restock',
        quantityChange: 0,
        rowVersion: 'AQ=='
    });
    assert.equal(zeroQty.isValid, false);
    assert.ok(zeroQty.errors.quantityChange);

    const negRestock = validateStockAdjustmentForm({
        transactionType: 'Restock',
        quantityChange: -5,
        rowVersion: 'AQ=='
    });
    assert.equal(negRestock.isValid, false);
    assert.match(negRestock.errors.quantityChange, /positive/i);

    const validAdj = validateStockAdjustmentForm({
        transactionType: 'Adjustment',
        quantityChange: '-3',
        notes: '  Damaged in warehouse  ',
        rowVersion: 'AAAAAAAAB9E='
    });
    assert.equal(validAdj.isValid, true);
    assert.deepEqual(validAdj.payload, {
        quantityChange: -3,
        transactionType: 'Adjustment',
        notes: 'Damaged in warehouse',
        rowVersion: 'AAAAAAAAB9E='
    });

    assert.equal(getInventoryTransactionBadgeClass('Restock'), 'badge-success');
    assert.equal(getInventoryTransactionBadgeClass('Sale'), 'badge-info');
    assert.equal(getInventoryTransactionBadgeClass('Return'), 'badge-neutral');
    assert.equal(getInventoryTransactionBadgeClass('Adjustment'), 'badge-warning');
});

test('validateProductImageForm and validateSpecificationForm reject unsafe/invalid inputs', () => {
    const jsUrl = validateProductImageForm({ imageUrl: 'javascript:alert(1)' });
    assert.equal(jsUrl.isValid, false);
    assert.ok(jsUrl.errors.imageUrl);

    const relUrl = validateProductImageForm({ imageUrl: '/images/item.png' });
    assert.equal(relUrl.isValid, false);

    const validImg = validateProductImageForm({
        imageUrl: 'https://cdn.example.com/item.jpg',
        altText: 'Front view',
        isPrimary: true,
        displayOrder: 1
    });
    assert.equal(validImg.isValid, true);
    assert.equal(validImg.payload.isPrimary, true);

    const badSpec = validateSpecificationForm({ specName: '', specValue: '' });
    assert.equal(badSpec.isValid, false);
    assert.ok(badSpec.errors.specName);
    assert.ok(badSpec.errors.specValue);
});

test('XSS escaping neutralizes untrusted product name, SKU, spec values, and inventory notes', () => {
    const name = '<script>alert("p")</script>';
    const sku = 'SKU-"<svg onload=alert(1)>';
    const spec = '<img src=x onerror=alert(2)>';
    const notes = 'Note & <b>bold</b>';

    assert.equal(escapeHtml(name), '&lt;script&gt;alert(&quot;p&quot;)&lt;/script&gt;');
    assert.equal(escapeHtml(sku), 'SKU-&quot;&lt;svg onload=alert(1)&gt;');
    assert.equal(escapeHtml(spec), '&lt;img src=x onerror=alert(2)&gt;');
    assert.equal(escapeHtml(notes), 'Note &amp; &lt;b&gt;bold&lt;/b&gt;');
});
