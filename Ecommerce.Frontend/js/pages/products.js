/**
 * Product Catalog page controller: category pill strip, price validation,
 * brand radio-checkbox filter, availability toggle, sort/pagination,
 * URL query sync (replaceState/popstate), and AbortController race protection.
 */

import { isAuthenticated } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar } from '../components/navbar.js';
import { renderPagination } from '../components/pagination.js';
import { createProductCard, createProductSkeletonCard } from '../components/product-card.js';
import { formatApiErrorMessage } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { getActive as getActiveBrands } from '../services/brands.service.js';
import { refreshNavbarCartCount } from '../services/cart.service.js';
import { getActive as getActiveCategories } from '../services/categories.service.js';
import { getCatalog } from '../services/products.service.js';
import { buildQueryString, debounce, formatCurrency } from '../utils.js';

export const VALID_SORT_MODES = Object.freeze([
    'newest',
    'price_asc',
    'price_desc',
    'name_asc',
    'name_desc'
]);

export const VALID_PAGE_SIZES = Object.freeze([12, 20, 40]);

export const DEFAULT_CATALOG_STATE = Object.freeze({
    categoryId: null,
    brandId: null,
    searchTerm: '',
    minPrice: null,
    maxPrice: null,
    inStock: null,
    sortBy: 'newest',
    pageNumber: 1,
    pageSize: 12
});

function parsePositiveInt(raw) {
    if (raw === null || raw === undefined || raw === '') return null;
    const parsed = Number.parseInt(String(raw), 10);
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null;
}

function parseNonNegativeNumber(raw) {
    if (raw === null || raw === undefined || String(raw).trim() === '') return null;
    const num = Number(raw);
    return Number.isFinite(num) && num >= 0 ? num : null;
}

/**
 * Parses URL query search string into normalized catalog filter state.
 * @param {string} [searchString]
 * @returns {typeof DEFAULT_CATALOG_STATE}
 */
export function parseCatalogQuery(searchString = '') {
    const params = new URLSearchParams(searchString);

    const categoryId = parsePositiveInt(params.get('categoryId'));
    const brandId = parsePositiveInt(params.get('brandId'));
    const searchTerm = (params.get('searchTerm') ?? '').trim().slice(0, 200);
    const rawMin = parseNonNegativeNumber(params.get('minPrice'));
    const rawMax = parseNonNegativeNumber(params.get('maxPrice'));
    const priceCheck = validatePriceRange(rawMin, rawMax);

    const inStockParam = params.get('inStock');
    const inStock = inStockParam === 'true' ? true : null;

    const rawSort = params.get('sortBy');
    const sortBy = VALID_SORT_MODES.includes(rawSort) ? rawSort : DEFAULT_CATALOG_STATE.sortBy;

    const pageNumber = parsePositiveInt(params.get('pageNumber')) ?? DEFAULT_CATALOG_STATE.pageNumber;
    const rawPageSize = parsePositiveInt(params.get('pageSize'));
    const pageSize = rawPageSize && VALID_PAGE_SIZES.includes(rawPageSize)
        ? rawPageSize
        : DEFAULT_CATALOG_STATE.pageSize;

    return {
        categoryId,
        brandId,
        searchTerm,
        minPrice: priceCheck.valid ? priceCheck.minPrice : null,
        maxPrice: priceCheck.valid ? priceCheck.maxPrice : null,
        inStock,
        sortBy,
        pageNumber,
        pageSize
    };
}

/**
 * Serializes catalog state into a URL query string (omitting defaults and null/empty values).
 * @param {Partial<typeof DEFAULT_CATALOG_STATE>} state
 * @returns {string}
 */
export function serializeCatalogQuery(state) {
    return buildQueryString({
        categoryId: state.categoryId,
        brandId: state.brandId,
        searchTerm: state.searchTerm ? state.searchTerm.trim() : null,
        minPrice: state.minPrice,
        maxPrice: state.maxPrice,
        inStock: state.inStock === true ? true : null,
        sortBy: state.sortBy && state.sortBy !== DEFAULT_CATALOG_STATE.sortBy ? state.sortBy : null,
        pageNumber: state.pageNumber && state.pageNumber > 1 ? state.pageNumber : null,
        pageSize: state.pageSize && state.pageSize !== DEFAULT_CATALOG_STATE.pageSize ? state.pageSize : null
    });
}

/**
 * Validates optional min/max price values before sending catalog queries.
 * @param {number | string | null | undefined} minRaw
 * @param {number | string | null | undefined} maxRaw
 * @returns {{ valid: boolean, minPrice: number | null, maxPrice: number | null, error: string | null }}
 */
export function validatePriceRange(minRaw, maxRaw) {
    const hasMin = minRaw !== null && minRaw !== undefined && String(minRaw).trim() !== '';
    const hasMax = maxRaw !== null && maxRaw !== undefined && String(maxRaw).trim() !== '';

    const minPrice = hasMin ? Number(minRaw) : null;
    const maxPrice = hasMax ? Number(maxRaw) : null;

    if (hasMin && (!Number.isFinite(minPrice) || minPrice < 0)) {
        return { valid: false, minPrice: null, maxPrice: null, error: 'Minimum price must be zero or greater.' };
    }

    if (hasMax && (!Number.isFinite(maxPrice) || maxPrice < 0)) {
        return { valid: false, minPrice: null, maxPrice: null, error: 'Maximum price must be zero or greater.' };
    }

    if (minPrice !== null && maxPrice !== null && minPrice > maxPrice) {
        return { valid: false, minPrice: null, maxPrice: null, error: 'Minimum price cannot exceed maximum price.' };
    }

    return { valid: true, minPrice, maxPrice, error: null };
}

/**
 * Produces the next catalog state, resetting pageNumber to 1 when any filter/sort changes.
 * @param {typeof DEFAULT_CATALOG_STATE} prevState
 * @param {Partial<typeof DEFAULT_CATALOG_STATE>} patch
 * @returns {typeof DEFAULT_CATALOG_STATE}
 */
export function applyCatalogFilterChange(prevState, patch) {
    const next = { ...prevState, ...patch };
    const filterKeys = ['categoryId', 'brandId', 'searchTerm', 'minPrice', 'maxPrice', 'inStock', 'sortBy', 'pageSize'];
    const filterChanged = filterKeys.some((key) => Object.prototype.hasOwnProperty.call(patch, key));
    if (filterChanged && !Object.prototype.hasOwnProperty.call(patch, 'pageNumber')) {
        next.pageNumber = 1;
    }
    return next;
}

export async function initProductsPage() {
    initNavbar({ activePath: ROUTES.PRODUCTS });
    initFooter();

    if (isAuthenticated()) {
        refreshNavbarCartCount();
    }

    const categoriesEl = document.getElementById('catalog-categories');
    const brandsListEl = document.getElementById('filter-brands-list');
    const searchInput = document.getElementById('filter-search-input');
    const searchResetBtn = document.getElementById('filter-search-reset');
    const minPriceInput = document.getElementById('filter-min-price');
    const maxPriceInput = document.getElementById('filter-max-price');
    const minBadgeEl = document.getElementById('filter-min-badge');
    const maxBadgeEl = document.getElementById('filter-max-badge');
    const priceErrorEl = document.getElementById('filter-price-error');
    const priceResetBtn = document.getElementById('filter-price-reset');
    const brandResetBtn = document.getElementById('filter-brand-reset');
    const availAllBtn = document.getElementById('availability-all-btn');
    const availInStockBtn = document.getElementById('availability-instock-btn');
    const sortSelect = document.getElementById('catalog-sort');
    const pageSizeSelect = document.getElementById('catalog-page-size');
    const resetAllBtn = document.getElementById('catalog-reset-all');
    const activeChipsEl = document.getElementById('catalog-active-chips');
    const countEl = document.getElementById('catalog-count');
    const errorEl = document.getElementById('catalog-error');
    const gridEl = document.getElementById('catalog-grid');
    const paginationEl = document.getElementById('catalog-pagination');
    const filterToggleBtn = document.getElementById('catalog-filter-toggle');
    const filterSidebarEl = document.getElementById('catalog-filter-sidebar');

    let state = parseCatalogQuery(window.location.search);
    let categories = [];
    let brands = [];
    let activeController = null;

    filterToggleBtn?.addEventListener('click', () => {
        const collapsed = filterSidebarEl?.classList.toggle('is-collapsed');
        filterToggleBtn.setAttribute('aria-expanded', String(!collapsed));
    });

    const syncUrl = () => {
        const qs = serializeCatalogQuery(state);
        const target = qs ? `${ROUTES.PRODUCTS}?${qs}` : ROUTES.PRODUCTS;
        window.history.replaceState(null, '', target);
    };

    const syncNavbarSearchValue = (value) => {
        const navInput = document.querySelector('.navbar-search-input');
        if (navInput) navInput.value = value ?? '';
    };

    const updatePriceBadges = (minVal, maxVal) => {
        if (minBadgeEl) {
            minBadgeEl.textContent = minVal !== null ? formatCurrency(minVal) : '$0';
        }
        if (maxBadgeEl) {
            maxBadgeEl.textContent = maxVal !== null ? formatCurrency(maxVal) : 'Any';
        }
    };

    const renderCategoryPills = () => {
        if (!categoriesEl) return;
        categoriesEl.replaceChildren();

        const allBtn = document.createElement('button');
        allBtn.type = 'button';
        allBtn.className = state.categoryId === null ? 'category-pill active' : 'category-pill';
        allBtn.textContent = 'All Categories';
        allBtn.addEventListener('click', () => updateStateAndLoad({ categoryId: null }));
        categoriesEl.appendChild(allBtn);

        for (const cat of categories) {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = state.categoryId === cat.categoryId ? 'category-pill active' : 'category-pill';
            btn.textContent = cat.name;
            btn.addEventListener('click', () => {
                const nextId = state.categoryId === cat.categoryId ? null : cat.categoryId;
                updateStateAndLoad({ categoryId: nextId });
            });
            categoriesEl.appendChild(btn);
        }
    };

    const renderBrandFilters = () => {
        if (!brandsListEl) return;
        brandsListEl.replaceChildren();

        const allRow = document.createElement('label');
        allRow.className = 'filter-check-row';
        const allLabel = document.createElement('span');
        allLabel.textContent = 'All Brands';
        const allCheck = document.createElement('input');
        allCheck.type = 'checkbox';
        allCheck.className = 'custom-checkbox';
        allCheck.checked = state.brandId === null;
        allCheck.addEventListener('change', () => updateStateAndLoad({ brandId: null }));
        allRow.appendChild(allLabel);
        allRow.appendChild(allCheck);
        brandsListEl.appendChild(allRow);

        for (const brand of brands) {
            const row = document.createElement('label');
            row.className = 'filter-check-row';
            const nameSpan = document.createElement('span');
            nameSpan.textContent = brand.name;

            const checkbox = document.createElement('input');
            checkbox.type = 'checkbox';
            checkbox.className = 'custom-checkbox';
            checkbox.checked = state.brandId === brand.brandId;
            checkbox.addEventListener('change', () => {
                const nextBrand = state.brandId === brand.brandId ? null : brand.brandId;
                updateStateAndLoad({ brandId: nextBrand });
            });

            row.appendChild(nameSpan);
            row.appendChild(checkbox);
            brandsListEl.appendChild(row);
        }
    };

    const renderActiveChips = () => {
        if (!activeChipsEl) return;
        activeChipsEl.replaceChildren();

        const chips = [];
        if (state.searchTerm) {
            chips.push({
                label: `Search: "${state.searchTerm}"`,
                onRemove: () => updateStateAndLoad({ searchTerm: '' })
            });
        }
        if (state.categoryId !== null) {
            const cat = categories.find((c) => c.categoryId === state.categoryId);
            chips.push({
                label: `Category: ${cat?.name ?? `#${state.categoryId}`}`,
                onRemove: () => updateStateAndLoad({ categoryId: null })
            });
        }
        if (state.brandId !== null) {
            const br = brands.find((b) => b.brandId === state.brandId);
            chips.push({
                label: `Brand: ${br?.name ?? `#${state.brandId}`}`,
                onRemove: () => updateStateAndLoad({ brandId: null })
            });
        }
        if (state.minPrice !== null || state.maxPrice !== null) {
            const minTxt = state.minPrice !== null ? formatCurrency(state.minPrice) : '$0';
            const maxTxt = state.maxPrice !== null ? formatCurrency(state.maxPrice) : 'Any';
            chips.push({
                label: `Price: ${minTxt} - ${maxTxt}`,
                onRemove: () => updateStateAndLoad({ minPrice: null, maxPrice: null })
            });
        }
        if (state.inStock === true) {
            chips.push({
                label: 'In Stock Only',
                onRemove: () => updateStateAndLoad({ inStock: null })
            });
        }

        if (chips.length === 0) {
            activeChipsEl.classList.add('hidden');
            return;
        }

        activeChipsEl.classList.remove('hidden');
        for (const chip of chips) {
            const el = document.createElement('span');
            el.className = 'filter-chip';

            const txt = document.createElement('span');
            txt.textContent = chip.label;

            const removeBtn = document.createElement('button');
            removeBtn.type = 'button';
            removeBtn.className = 'filter-chip-remove';
            removeBtn.setAttribute('aria-label', `Remove ${chip.label}`);
            removeBtn.textContent = '\u00D7';
            removeBtn.addEventListener('click', chip.onRemove);

            el.appendChild(txt);
            el.appendChild(removeBtn);
            activeChipsEl.appendChild(el);
        }
    };

    const syncControlsFromState = () => {
        if (searchInput) searchInput.value = state.searchTerm;
        syncNavbarSearchValue(state.searchTerm);
        if (minPriceInput) minPriceInput.value = state.minPrice !== null ? String(state.minPrice) : '';
        if (maxPriceInput) maxPriceInput.value = state.maxPrice !== null ? String(state.maxPrice) : '';
        updatePriceBadges(state.minPrice, state.maxPrice);
        if (priceErrorEl) priceErrorEl.textContent = '';
        minPriceInput?.classList.remove('is-invalid');
        maxPriceInput?.classList.remove('is-invalid');

        availAllBtn?.classList.toggle('active', state.inStock !== true);
        availInStockBtn?.classList.toggle('active', state.inStock === true);

        if (sortSelect) sortSelect.value = state.sortBy;
        if (pageSizeSelect) pageSizeSelect.value = String(state.pageSize);

        renderCategoryPills();
        renderBrandFilters();
        renderActiveChips();
    };

    const showGridSkeletons = () => {
        if (!gridEl) return;
        gridEl.replaceChildren();
        for (let i = 0; i < 6; i++) {
            gridEl.appendChild(createProductSkeletonCard());
        }
    };

    const renderEmptyCatalog = () => {
        if (!gridEl) return;
        gridEl.replaceChildren();

        const empty = document.createElement('div');
        empty.className = 'empty-state';
        empty.style.gridColumn = '1 / -1';

        const title = document.createElement('h3');
        title.className = 'empty-state-title';
        title.textContent = 'No matching products found';

        const text = document.createElement('p');
        text.className = 'empty-state-text';
        text.textContent = 'Try adjusting your search keywords, price bounds, or active filters.';

        const clearBtn = document.createElement('button');
        clearBtn.type = 'button';
        clearBtn.className = 'btn btn-primary btn-sm';
        clearBtn.textContent = 'Clear Filters';
        clearBtn.addEventListener('click', resetAllFilters);

        empty.appendChild(title);
        empty.appendChild(text);
        empty.appendChild(clearBtn);
        gridEl.appendChild(empty);
    };

    const loadCatalog = async () => {
        activeController?.abort();
        activeController = new AbortController();
        const { signal } = activeController;

        errorEl?.classList.add('hidden');
        showGridSkeletons();

        try {
            const paged = await getCatalog(state, { signal, skipAuthRedirect: true });
            const items = paged?.items ?? [];
            const totalCount = paged?.totalCount ?? 0;

            if (countEl) {
                countEl.textContent = `${totalCount} ${totalCount === 1 ? 'product' : 'products'} found`;
            }

            if (items.length === 0) {
                renderEmptyCatalog();
            } else if (gridEl) {
                gridEl.replaceChildren();
                for (const product of items) {
                    gridEl.appendChild(createProductCard(product));
                }
            }

            renderPagination(paginationEl, paged, (targetPage) => {
                updateStateAndLoad({ pageNumber: targetPage });
                window.scrollTo?.({ top: 0, behavior: 'smooth' });
            });
        } catch (err) {
            if (err?.name === 'AbortError') {
                return;
            }
            gridEl?.replaceChildren();
            paginationEl?.classList.add('hidden');
            if (countEl) countEl.textContent = 'Unable to load products';

            if (errorEl) {
                errorEl.className = 'alert alert-error inline-error-box';
                errorEl.replaceChildren();
                const msg = document.createElement('span');
                msg.textContent = formatApiErrorMessage(err, 'Unable to load product catalog.');
                const retryBtn = document.createElement('button');
                retryBtn.type = 'button';
                retryBtn.className = 'btn btn-outline btn-sm';
                retryBtn.textContent = 'Retry';
                retryBtn.addEventListener('click', loadCatalog);
                errorEl.appendChild(msg);
                errorEl.appendChild(retryBtn);
            }
        }
    };

    const updateStateAndLoad = (patch, { replaceUrl = true } = {}) => {
        state = applyCatalogFilterChange(state, patch);
        syncControlsFromState();
        if (replaceUrl) {
            syncUrl();
        }
        loadCatalog();
    };

    const resetAllFilters = () => {
        updateStateAndLoad({ ...DEFAULT_CATALOG_STATE });
    };

    // Debounced search & price inputs
    const handleSearchDebounced = debounce((value) => {
        updateStateAndLoad({ searchTerm: value.trim() });
    }, 350);

    const handlePriceDebounced = debounce(() => {
        const check = validatePriceRange(minPriceInput?.value, maxPriceInput?.value);
        if (!check.valid) {
            if (priceErrorEl) priceErrorEl.textContent = check.error;
            minPriceInput?.classList.add('is-invalid');
            maxPriceInput?.classList.add('is-invalid');
            return;
        }
        if (priceErrorEl) priceErrorEl.textContent = '';
        minPriceInput?.classList.remove('is-invalid');
        maxPriceInput?.classList.remove('is-invalid');
        updateStateAndLoad({ minPrice: check.minPrice, maxPrice: check.maxPrice });
    }, 350);

    searchInput?.addEventListener('input', (e) => {
        handleSearchDebounced(e.target.value);
    });

    searchResetBtn?.addEventListener('click', () => {
        handleSearchDebounced.cancel();
        updateStateAndLoad({ searchTerm: '' });
    });

    minPriceInput?.addEventListener('input', handlePriceDebounced);
    maxPriceInput?.addEventListener('input', handlePriceDebounced);

    priceResetBtn?.addEventListener('click', () => {
        handlePriceDebounced.cancel();
        updateStateAndLoad({ minPrice: null, maxPrice: null });
    });

    brandResetBtn?.addEventListener('click', () => {
        updateStateAndLoad({ brandId: null });
    });

    availAllBtn?.addEventListener('click', () => {
        updateStateAndLoad({ inStock: null });
    });

    availInStockBtn?.addEventListener('click', () => {
        updateStateAndLoad({ inStock: true });
    });

    sortSelect?.addEventListener('change', (e) => {
        updateStateAndLoad({ sortBy: e.target.value });
    });

    pageSizeSelect?.addEventListener('change', (e) => {
        const nextSize = Number.parseInt(e.target.value, 10) || 12;
        updateStateAndLoad({ pageSize: nextSize });
    });

    resetAllBtn?.addEventListener('click', resetAllFilters);

    window.addEventListener('popstate', () => {
        state = parseCatalogQuery(window.location.search);
        syncControlsFromState();
        loadCatalog();
    });

    syncControlsFromState();

    // Load categories, brands, and initial catalog concurrently
    const [catResult, brandResult] = await Promise.allSettled([
        getActiveCategories({ skipAuthRedirect: true }),
        getActiveBrands({ skipAuthRedirect: true }),
        loadCatalog()
    ]);

    if (catResult.status === 'fulfilled' && Array.isArray(catResult.value)) {
        categories = catResult.value;
    }
    if (brandResult.status === 'fulfilled' && Array.isArray(brandResult.value)) {
        brands = brandResult.value;
    }
    syncControlsFromState();
}

if (typeof document !== 'undefined') {
    initProductsPage();
}
