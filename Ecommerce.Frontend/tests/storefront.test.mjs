import test from 'node:test';
import assert from 'node:assert/strict';

function createMockElement(tagName) {
    const classes = new Set();
    const attrs = new Map();
    const children = [];

    const el = {
        tagName: tagName.toUpperCase(),
        id: '',
        type: '',
        href: '',
        src: '',
        alt: '',
        loading: '',
        textContent: '',
        disabled: false,
        style: {},
        children,
        get className() {
            return Array.from(classes).join(' ');
        },
        set className(val) {
            classes.clear();
            for (const c of String(val).split(/\s+/).filter(Boolean)) classes.add(c);
        },
        classList: {
            add: (...names) => names.forEach((n) => classes.add(n)),
            remove: (...names) => names.forEach((n) => classes.delete(n)),
            contains: (name) => classes.has(name)
        },
        setAttribute(k, v) {
            attrs.set(k, String(v));
        },
        getAttribute(k) {
            return attrs.get(k) ?? null;
        },
        appendChild(child) {
            children.push(child);
            return child;
        },
        replaceChildren(...newChildren) {
            children.length = 0;
            children.push(...newChildren);
        },
        addEventListener() {},
        collect(predicate) {
            const out = [];
            if (predicate(el)) out.push(el);
            for (const c of children) out.push(...c.collect(predicate));
            return out;
        }
    };
    return el;
}

const {
    parseCatalogQuery,
    serializeCatalogQuery,
    validatePriceRange,
    applyCatalogFilterChange,
    DEFAULT_CATALOG_STATE,
    VALID_SORT_MODES
} = await import('../js/pages/products.js');

// Provide lightweight document mock for createProductCard DOM construction
globalThis.document = {
    createElement: createMockElement
};

const { createProductCard, getProductDetailsUrl } = await import('../js/components/product-card.js');

test('parseCatalogQuery and serializeCatalogQuery handle filters, sort modes, defaults, and pageNumber resets', () => {
    const parsed = parseCatalogQuery(
        '?categoryId=4&brandId=9&searchTerm=%20anc%20headphones%20&minPrice=50&maxPrice=300&inStock=true&sortBy=price_desc&pageNumber=3&pageSize=20'
    );
    assert.deepEqual(parsed, {
        categoryId: 4,
        brandId: 9,
        searchTerm: 'anc headphones',
        minPrice: 50,
        maxPrice: 300,
        inStock: true,
        sortBy: 'price_desc',
        pageNumber: 3,
        pageSize: 20
    });

    // Invalid sort mode falls back to 'newest'; invalid negative/inverted prices ignored
    const sanitized = parseCatalogQuery('?sortBy=DROP_TABLE&minPrice=200&maxPrice=100&pageNumber=0&pageSize=999');
    assert.equal(sanitized.sortBy, 'newest');
    assert.equal(sanitized.minPrice, null);
    assert.equal(sanitized.maxPrice, null);
    assert.equal(sanitized.pageNumber, 1);
    assert.equal(sanitized.pageSize, 12);

    // Defaults are omitted in serialized query string
    assert.equal(serializeCatalogQuery(DEFAULT_CATALOG_STATE), '');
    assert.equal(
        serializeCatalogQuery({ ...DEFAULT_CATALOG_STATE, categoryId: 4, sortBy: 'name_asc', pageNumber: 2 }),
        'categoryId=4&sortBy=name_asc&pageNumber=2'
    );

    // All 5 backend sort modes supported
    assert.deepEqual(VALID_SORT_MODES, ['newest', 'price_asc', 'price_desc', 'name_asc', 'name_desc']);

    // Filter changes reset pageNumber to 1, while pure pagination preserves filter & updates pageNumber
    const afterFilter = applyCatalogFilterChange({ ...parsed, pageNumber: 5 }, { brandId: 12 });
    assert.equal(afterFilter.pageNumber, 1);
    assert.equal(afterFilter.brandId, 12);

    const afterPage = applyCatalogFilterChange(afterFilter, { pageNumber: 4 });
    assert.equal(afterPage.pageNumber, 4);
});

test('validatePriceRange rejects minPrice > maxPrice and negative values', () => {
    const inverted = validatePriceRange(250, 100);
    assert.equal(inverted.valid, false);
    assert.match(inverted.error, /cannot exceed/i);

    const negMin = validatePriceRange(-5, 100);
    assert.equal(negMin.valid, false);
    assert.match(negMin.error, /zero or greater/i);

    const negMax = validatePriceRange(10, -1);
    assert.equal(negMax.valid, false);

    const valid = validatePriceRange('25', '150');
    assert.deepEqual(valid, { valid: true, minPrice: 25, maxPrice: 150, error: null });

    const empty = validatePriceRange('', '');
    assert.deepEqual(empty, { valid: true, minPrice: null, maxPrice: null, error: null });
});

test('createProductCard renders signature classes, neutralizes XSS product names, and handles null images', () => {
    const maliciousName = '<img src=x onerror=alert(1)> Studio Mic';
    const card = createProductCard({
        productId: 42,
        categoryName: 'Audio',
        brandName: 'SoundCraft',
        name: maliciousName,
        slug: 'studio-mic',
        price: 199.5,
        inStock: true,
        imageUrl: null,
        averageRating: 4.8,
        totalReviews: 12
    });

    assert.ok(card.classList.contains('product-card'));

    // Title uses textContent so raw payload stays inert text (never parsed as HTML)
    const titleLinks = card.collect((el) => el.tagName === 'A' && el.textContent === maliciousName);
    assert.equal(titleLinks.length, 1);
    assert.equal(titleLinks[0].href, '/pages/product-details.html?slug=studio-mic');

    // No <img> emitted when imageUrl is null; fallback stage icon rendered instead
    assert.equal(card.collect((el) => el.tagName === 'IMG').length, 0);
    assert.equal(card.collect((el) => el.classList.contains('product-card-stage-icon')).length, 1);

    // Rating chip & Top rated pill rendered
    const ratingChip = card.collect((el) => el.classList.contains('rating-chip'))[0];
    assert.ok(ratingChip);
    const topBadge = card.collect((el) => el.classList.contains('product-badge-top'))[0];
    assert.equal(topBadge.textContent, 'Top rated');

    // Price pill button rendered
    const priceBtn = card.collect((el) => el.classList.contains('price-pill-btn'))[0];
    assert.ok(priceBtn);
    assert.ok(priceBtn.collect((el) => el.textContent === '$199.50').length === 1);

    // Out-of-stock card renders danger badge and fallback ID URL when slug missing
    const oosCard = createProductCard({
        productId: 99,
        name: 'Sold Out Item',
        price: 49,
        inStock: false,
        imageUrl: 'https://cdn.example.com/item.jpg',
        averageRating: 0,
        totalReviews: 0
    });
    assert.equal(getProductDetailsUrl({ productId: 99 }), '/pages/product-details.html?id=99');
    assert.equal(oosCard.collect((el) => el.tagName === 'IMG').length, 1);
    assert.equal(oosCard.collect((el) => el.classList.contains('badge-danger'))[0].textContent, 'Out of stock');
});
