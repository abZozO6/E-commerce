/**
 * Admin Categories & Brands management page controller.
 */

import { initAdminPage } from '../../components/admin-layout.js';
import { showApiError, showToast } from '../../components/toast.js';
import { ROUTES } from '../../config.js';
import {
    create as createBrand,
    getAll as getAllBrands,
    remove as removeBrand,
    update as updateBrand
} from '../../services/brands.service.js';
import {
    create as createCategory,
    getAll as getAllCategories,
    remove as removeCategory,
    update as updateCategory
} from '../../services/categories.service.js';
import { getStatusBadgeClass, setButtonLoading } from '../../utils.js';
import { clearFieldError, mapValidationErrors, setFieldError } from '../auth-shared.js';

/**
 * Generates a URL-safe slug preview from a display name.
 * @param {string} name
 * @returns {string}
 */
export function generateSlug(name) {
    if (!name || typeof name !== 'string') return '';
    return name
        .trim()
        .toLowerCase()
        .replace(/[\s_-]+/g, '-')
        .replace(/[^a-z0-9-]/g, '')
        .replace(/-+/g, '-')
        .replace(/^-+|-+$/g, '');
}

/**
 * Validates that an optional URL is either blank or an absolute http:// / https:// URL.
 * Blocks javascript:, data:, and relative paths (MED-03).
 * @param {string | null | undefined} url
 * @returns {boolean}
 */
export function isValidHttpUrl(url) {
    if (url === null || url === undefined || String(url).trim() === '') {
        return true;
    }

    const trimmed = String(url).trim();
    if (!trimmed.startsWith('http://') && !trimmed.startsWith('https://')) {
        return false;
    }

    try {
        const parsed = new URL(trimmed);
        return parsed.protocol === 'http:' || parsed.protocol === 'https:';
    } catch {
        return false;
    }
}

/**
 * Filters candidate parent categories to exclude the category being edited (self-parent guard).
 * @param {Array<{ categoryId: number, name: string }>} categories
 * @param {number | null} editingCategoryId
 */
export function getAvailableParentCategories(categories, editingCategoryId = null) {
    if (!Array.isArray(categories)) return [];
    if (editingCategoryId === null || editingCategoryId === undefined) return [...categories];
    return categories.filter((c) => Number(c.categoryId) !== Number(editingCategoryId));
}

/**
 * Validates category create/update form values.
 * @param {{ name: string, parentCategoryId?: number | string | null, isActive?: boolean }} values
 * @param {number | null} [editingCategoryId]
 */
export function validateCategoryForm({ name = '', parentCategoryId = null, isActive = true } = {}, editingCategoryId = null) {
    const errors = {};
    const trimmedName = typeof name === 'string' ? name.trim() : '';

    if (!trimmedName) {
        errors.name = 'Category name is required.';
    } else if (trimmedName.length > 100) {
        errors.name = 'Category name cannot exceed 100 characters.';
    }

    const parsedParent =
        parentCategoryId !== null && parentCategoryId !== undefined && String(parentCategoryId).trim() !== ''
            ? Number.parseInt(String(parentCategoryId), 10)
            : null;

    if (parsedParent !== null && editingCategoryId !== null && parsedParent === Number(editingCategoryId)) {
        errors.parentCategoryId = 'A category cannot be its own parent.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            name: trimmedName,
            parentCategoryId: parsedParent,
            isActive: Boolean(isActive)
        }
    };
}

/**
 * Validates brand create/update form values.
 * @param {{ name: string, logoUrl?: string | null, isActive?: boolean }} values
 */
export function validateBrandForm({ name = '', logoUrl = '', isActive = true } = {}) {
    const errors = {};
    const trimmedName = typeof name === 'string' ? name.trim() : '';
    const trimmedLogo = typeof logoUrl === 'string' ? logoUrl.trim() : '';

    if (!trimmedName) {
        errors.name = 'Brand name is required.';
    } else if (trimmedName.length > 100) {
        errors.name = 'Brand name cannot exceed 100 characters.';
    }

    if (trimmedLogo.length > 1000) {
        errors.logoUrl = 'Logo URL cannot exceed 1000 characters.';
    } else if (!isValidHttpUrl(trimmedLogo)) {
        errors.logoUrl = 'Logo URL must be an absolute http:// or https:// URL.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            name: trimmedName,
            logoUrl: trimmedLogo || null,
            isActive: Boolean(isActive)
        }
    };
}

function resolveTab(searchString) {
    const tab = new URLSearchParams(searchString).get('tab');
    return tab === 'brands' ? 'brands' : 'categories';
}

export async function initCategoriesBrandsPage() {
    const admin = await initAdminPage('categories-brands');
    if (!admin) return;

    const catTabBtn = document.getElementById('cb-tab-categories');
    const brandTabBtn = document.getElementById('cb-tab-brands');
    const addBtn = document.getElementById('cb-add-btn');
    const catPanel = document.getElementById('cb-panel-categories');
    const brandPanel = document.getElementById('cb-panel-brands');
    const catTableWrap = document.getElementById('cb-categories-table');
    const brandTableWrap = document.getElementById('cb-brands-table');

    // Category Modal elements
    const catBackdrop = document.getElementById('category-modal-backdrop');
    const catModalTitle = document.getElementById('category-modal-title');
    const catForm = document.getElementById('category-modal-form');
    const catAlert = document.getElementById('category-modal-alert');
    const catNameInput = document.getElementById('cat-name');
    const catSlugInput = document.getElementById('cat-slug');
    const catParentSelect = document.getElementById('cat-parent');
    const catActiveGroup = document.getElementById('cat-active-group');
    const catActiveCheck = document.getElementById('cat-active');
    const catNameErr = document.getElementById('cat-name-error');
    const catSaveBtn = document.getElementById('category-modal-save');

    // Brand Modal elements
    const brandBackdrop = document.getElementById('brand-modal-backdrop');
    const brandModalTitle = document.getElementById('brand-modal-title');
    const brandForm = document.getElementById('brand-modal-form');
    const brandAlert = document.getElementById('brand-modal-alert');
    const brandNameInput = document.getElementById('brand-name');
    const brandSlugInput = document.getElementById('brand-slug');
    const brandLogoInput = document.getElementById('brand-logo');
    const brandActiveGroup = document.getElementById('brand-active-group');
    const brandActiveCheck = document.getElementById('brand-active');
    const brandNameErr = document.getElementById('brand-name-error');
    const brandLogoErr = document.getElementById('brand-logo-error');
    const brandSaveBtn = document.getElementById('brand-modal-save');

    let activeTab = resolveTab(window.location.search);
    let categories = [];
    let brands = [];
    let editingCategory = null;
    let editingBrand = null;

    const switchTab = (tab, { syncUrl = true } = {}) => {
        activeTab = tab === 'brands' ? 'brands' : 'categories';
        catTabBtn?.classList.toggle('active', activeTab === 'categories');
        brandTabBtn?.classList.toggle('active', activeTab === 'brands');
        catTabBtn?.setAttribute('aria-selected', String(activeTab === 'categories'));
        brandTabBtn?.setAttribute('aria-selected', String(activeTab === 'brands'));

        catPanel?.classList.toggle('hidden', activeTab !== 'categories');
        brandPanel?.classList.toggle('hidden', activeTab !== 'brands');

        if (addBtn) {
            addBtn.textContent = activeTab === 'categories' ? 'Add Category' : 'Add Brand';
        }
        if (syncUrl) {
            const url = activeTab === 'brands' ? `${ROUTES.ADMIN_CATEGORIES_BRANDS}?tab=brands` : ROUTES.ADMIN_CATEGORIES_BRANDS;
            window.history.replaceState(null, '', url);
        }
    };

    const renderCategoriesTable = () => {
        if (!catTableWrap) return;
        catTableWrap.replaceChildren();

        if (categories.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'card-body text-sm text-muted';
            empty.textContent = 'No categories found.';
            catTableWrap.appendChild(empty);
            return;
        }

        const byId = new Map(categories.map((c) => [c.categoryId, c.name]));
        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const trHead = document.createElement('tr');
        for (const [hdr, isNum] of [
            ['ID', false],
            ['Name', false],
            ['Slug', false],
            ['Parent', false],
            ['Status', false],
            ['Actions', true]
        ]) {
            const th = document.createElement('th');
            th.scope = 'col';
            if (isNum) th.className = 'is-numeric';
            th.textContent = hdr;
            trHead.appendChild(th);
        }
        thead.appendChild(trHead);

        const tbody = document.createElement('tbody');
        for (const cat of categories) {
            const tr = document.createElement('tr');

            const idTd = document.createElement('td');
            idTd.textContent = `#${cat.categoryId}`;

            const nameTd = document.createElement('td');
            const nameStrong = document.createElement('strong');
            nameStrong.textContent = cat.name;
            nameTd.appendChild(nameStrong);

            const slugTd = document.createElement('td');
            const code = document.createElement('code');
            code.textContent = cat.slug;
            slugTd.appendChild(code);

            const parentTd = document.createElement('td');
            parentTd.textContent = cat.parentCategoryId ? (byId.get(cat.parentCategoryId) ?? `#${cat.parentCategoryId}`) : '\u2014';

            const statusTd = document.createElement('td');
            const badge = document.createElement('span');
            badge.className = `badge ${getStatusBadgeClass(cat.isActive ? 'Active' : 'Inactive')}`;
            badge.textContent = cat.isActive ? 'Active' : 'Inactive';
            statusTd.appendChild(badge);

            const actionsTd = document.createElement('td');
            const actionsWrap = document.createElement('div');
            actionsWrap.className = 'table-actions';

            const editBtn = document.createElement('button');
            editBtn.type = 'button';
            editBtn.className = 'btn btn-outline btn-sm';
            editBtn.textContent = 'Edit';
            editBtn.addEventListener('click', () => openCategoryModal(cat));

            const delBtn = document.createElement('button');
            delBtn.type = 'button';
            delBtn.className = 'btn btn-ghost btn-sm';
            delBtn.style.color = 'var(--color-danger)';
            delBtn.textContent = 'Delete';
            delBtn.addEventListener('click', async () => {
                const ok = typeof window.confirm === 'function' ? window.confirm(`Delete category "${cat.name}"?`) : true;
                if (!ok) return;
                setButtonLoading(delBtn, true, 'Deleting...');
                try {
                    await removeCategory(cat.categoryId);
                    showToast('Category deleted.', 'success');
                    await loadCategories();
                } catch (err) {
                    showApiError(err, 'Unable to delete category.');
                } finally {
                    setButtonLoading(delBtn, false);
                }
            });

            actionsWrap.append(editBtn, delBtn);
            actionsTd.appendChild(actionsWrap);

            tr.append(idTd, nameTd, slugTd, parentTd, statusTd, actionsTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        catTableWrap.appendChild(table);
    };

    const renderBrandsTable = () => {
        if (!brandTableWrap) return;
        brandTableWrap.replaceChildren();

        if (brands.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'card-body text-sm text-muted';
            empty.textContent = 'No brands found.';
            brandTableWrap.appendChild(empty);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const trHead = document.createElement('tr');
        for (const [hdr, isNum] of [
            ['ID', false],
            ['Logo', false],
            ['Name', false],
            ['Slug', false],
            ['Status', false],
            ['Actions', true]
        ]) {
            const th = document.createElement('th');
            th.scope = 'col';
            if (isNum) th.className = 'is-numeric';
            th.textContent = hdr;
            trHead.appendChild(th);
        }
        thead.appendChild(trHead);

        const tbody = document.createElement('tbody');
        for (const brand of brands) {
            const tr = document.createElement('tr');

            const idTd = document.createElement('td');
            idTd.textContent = `#${brand.brandId}`;

            const logoTd = document.createElement('td');
            if (brand.logoUrl && isValidHttpUrl(brand.logoUrl)) {
                const img = document.createElement('img');
                img.src = brand.logoUrl;
                img.alt = `${brand.name} logo`;
                img.style.width = '36px';
                img.style.height = '36px';
                img.style.objectFit = 'contain';
                img.style.borderRadius = '8px';
                img.addEventListener('error', () => {
                    logoTd.textContent = '\u2014';
                });
                logoTd.appendChild(img);
            } else {
                logoTd.className = 'text-muted';
                logoTd.textContent = '\u2014';
            }

            const nameTd = document.createElement('td');
            const nameStrong = document.createElement('strong');
            nameStrong.textContent = brand.name;
            nameTd.appendChild(nameStrong);

            const slugTd = document.createElement('td');
            const code = document.createElement('code');
            code.textContent = brand.slug;
            slugTd.appendChild(code);

            const statusTd = document.createElement('td');
            const badge = document.createElement('span');
            badge.className = `badge ${getStatusBadgeClass(brand.isActive ? 'Active' : 'Inactive')}`;
            badge.textContent = brand.isActive ? 'Active' : 'Inactive';
            statusTd.appendChild(badge);

            const actionsTd = document.createElement('td');
            const actionsWrap = document.createElement('div');
            actionsWrap.className = 'table-actions';

            const editBtn = document.createElement('button');
            editBtn.type = 'button';
            editBtn.className = 'btn btn-outline btn-sm';
            editBtn.textContent = 'Edit';
            editBtn.addEventListener('click', () => openBrandModal(brand));

            const delBtn = document.createElement('button');
            delBtn.type = 'button';
            delBtn.className = 'btn btn-ghost btn-sm';
            delBtn.style.color = 'var(--color-danger)';
            delBtn.textContent = 'Delete';
            delBtn.addEventListener('click', async () => {
                const ok = typeof window.confirm === 'function' ? window.confirm(`Delete brand "${brand.name}"?`) : true;
                if (!ok) return;
                setButtonLoading(delBtn, true, 'Deleting...');
                try {
                    await removeBrand(brand.brandId);
                    showToast('Brand deleted.', 'success');
                    await loadBrands();
                } catch (err) {
                    showApiError(err, 'Unable to delete brand.');
                } finally {
                    setButtonLoading(delBtn, false);
                }
            });

            actionsWrap.append(editBtn, delBtn);
            actionsTd.appendChild(actionsWrap);

            tr.append(idTd, logoTd, nameTd, slugTd, statusTd, actionsTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        brandTableWrap.appendChild(table);
    };

    const openCategoryModal = (cat = null) => {
        editingCategory = cat;
        catAlert?.classList.add('hidden');
        clearFieldError(catNameInput, catNameErr);

        if (catModalTitle) catModalTitle.textContent = cat ? 'Edit Category' : 'Add Category';
        if (catNameInput) catNameInput.value = cat?.name ?? '';
        if (catSlugInput) catSlugInput.value = cat ? cat.slug : '';

        if (catParentSelect) {
            catParentSelect.replaceChildren();
            const noneOpt = document.createElement('option');
            noneOpt.value = '';
            noneOpt.textContent = 'None (Root Category)';
            catParentSelect.appendChild(noneOpt);

            const candidates = getAvailableParentCategories(categories, cat?.categoryId ?? null);
            for (const c of candidates) {
                const opt = document.createElement('option');
                opt.value = String(c.categoryId);
                opt.textContent = c.name;
                if (cat && Number(cat.parentCategoryId) === Number(c.categoryId)) {
                    opt.selected = true;
                }
                catParentSelect.appendChild(opt);
            }
        }

        if (cat) {
            catActiveGroup?.classList.remove('hidden');
            if (catActiveCheck) catActiveCheck.checked = Boolean(cat.isActive);
        } else {
            catActiveGroup?.classList.add('hidden');
        }

        catBackdrop?.classList.remove('hidden');
        catNameInput?.focus();
    };

    const closeCategoryModal = () => {
        editingCategory = null;
        catBackdrop?.classList.add('hidden');
        catForm?.reset();
    };

    const openBrandModal = (brand = null) => {
        editingBrand = brand;
        brandAlert?.classList.add('hidden');
        clearFieldError(brandNameInput, brandNameErr);
        clearFieldError(brandLogoInput, brandLogoErr);

        if (brandModalTitle) brandModalTitle.textContent = brand ? 'Edit Brand' : 'Add Brand';
        if (brandNameInput) brandNameInput.value = brand?.name ?? '';
        if (brandSlugInput) brandSlugInput.value = brand ? brand.slug : '';
        if (brandLogoInput) brandLogoInput.value = brand?.logoUrl ?? '';

        if (brand) {
            brandActiveGroup?.classList.remove('hidden');
            if (brandActiveCheck) brandActiveCheck.checked = Boolean(brand.isActive);
        } else {
            brandActiveGroup?.classList.add('hidden');
        }

        brandBackdrop?.classList.remove('hidden');
        brandNameInput?.focus();
    };

    const closeBrandModal = () => {
        editingBrand = null;
        brandBackdrop?.classList.add('hidden');
        brandForm?.reset();
    };

    const loadCategories = async () => {
        try {
            const list = await getAllCategories();
            categories = Array.isArray(list) ? list : [];
            renderCategoriesTable();
        } catch (err) {
            showApiError(err, 'Unable to load categories.');
        }
    };

    const loadBrands = async () => {
        try {
            const list = await getAllBrands();
            brands = Array.isArray(list) ? list : [];
            renderBrandsTable();
        } catch (err) {
            showApiError(err, 'Unable to load brands.');
        }
    };

    catTabBtn?.addEventListener('click', () => switchTab('categories'));
    brandTabBtn?.addEventListener('click', () => switchTab('brands'));
    addBtn?.addEventListener('click', () => {
        if (activeTab === 'categories') openCategoryModal(null);
        else openBrandModal(null);
    });

    catNameInput?.addEventListener('input', () => {
        clearFieldError(catNameInput, catNameErr);
        catAlert?.classList.add('hidden');
        if (!editingCategory && catSlugInput) {
            catSlugInput.value = generateSlug(catNameInput.value);
        }
    });

    brandNameInput?.addEventListener('input', () => {
        clearFieldError(brandNameInput, brandNameErr);
        brandAlert?.classList.add('hidden');
        if (!editingBrand && brandSlugInput) {
            brandSlugInput.value = generateSlug(brandNameInput.value);
        }
    });
    brandLogoInput?.addEventListener('input', () => {
        clearFieldError(brandLogoInput, brandLogoErr);
        brandAlert?.classList.add('hidden');
    });

    document.getElementById('category-modal-close')?.addEventListener('click', closeCategoryModal);
    document.getElementById('category-modal-cancel')?.addEventListener('click', closeCategoryModal);
    document.getElementById('brand-modal-close')?.addEventListener('click', closeBrandModal);
    document.getElementById('brand-modal-cancel')?.addEventListener('click', closeBrandModal);

    catForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        catAlert?.classList.add('hidden');
        clearFieldError(catNameInput, catNameErr);

        const validation = validateCategoryForm(
            {
                name: catNameInput?.value ?? '',
                parentCategoryId: catParentSelect?.value ?? null,
                isActive: Boolean(catActiveCheck?.checked)
            },
            editingCategory?.categoryId ?? null
        );

        if (!validation.isValid) {
            if (validation.errors.name) setFieldError(catNameInput, catNameErr, validation.errors.name);
            if (validation.errors.parentCategoryId && catAlert) {
                catAlert.textContent = validation.errors.parentCategoryId;
                catAlert.classList.remove('hidden');
            }
            return;
        }

        setButtonLoading(catSaveBtn, true, 'Saving...');
        try {
            if (editingCategory) {
                await updateCategory(editingCategory.categoryId, validation.payload);
                showToast('Category updated.', 'success');
            } else {
                const { name, parentCategoryId } = validation.payload;
                await createCategory({ name, parentCategoryId });
                showToast('Category created.', 'success');
            }
            closeCategoryModal();
            await loadCategories();
        } catch (err) {
            if (err?.status === 400) {
                const mapped = mapValidationErrors(err.errors, ['name']);
                if (mapped.name) setFieldError(catNameInput, catNameErr, mapped.name);
                else if (catAlert) {
                    catAlert.textContent = err.detail || err.message || 'Validation failed.';
                    catAlert.classList.remove('hidden');
                }
            } else if (catAlert) {
                catAlert.textContent = err?.detail || err?.message || 'Unable to save category.';
                catAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(catSaveBtn, false);
        }
    });

    brandForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        brandAlert?.classList.add('hidden');
        clearFieldError(brandNameInput, brandNameErr);
        clearFieldError(brandLogoInput, brandLogoErr);

        const validation = validateBrandForm({
            name: brandNameInput?.value ?? '',
            logoUrl: brandLogoInput?.value ?? '',
            isActive: Boolean(brandActiveCheck?.checked)
        });

        if (!validation.isValid) {
            if (validation.errors.name) setFieldError(brandNameInput, brandNameErr, validation.errors.name);
            if (validation.errors.logoUrl) setFieldError(brandLogoInput, brandLogoErr, validation.errors.logoUrl);
            return;
        }

        setButtonLoading(brandSaveBtn, true, 'Saving...');
        try {
            if (editingBrand) {
                await updateBrand(editingBrand.brandId, validation.payload);
                showToast('Brand updated.', 'success');
            } else {
                const { name, logoUrl } = validation.payload;
                await createBrand({ name, logoUrl });
                showToast('Brand created.', 'success');
            }
            closeBrandModal();
            await loadBrands();
        } catch (err) {
            if (err?.status === 400) {
                const mapped = mapValidationErrors(err.errors, ['name', 'logoUrl']);
                if (mapped.name) setFieldError(brandNameInput, brandNameErr, mapped.name);
                if (mapped.logoUrl) setFieldError(brandLogoInput, brandLogoErr, mapped.logoUrl);
                if (Object.keys(mapped).length === 0 && brandAlert) {
                    brandAlert.textContent = err.detail || err.message || 'Validation failed.';
                    brandAlert.classList.remove('hidden');
                }
            } else if (brandAlert) {
                brandAlert.textContent = err?.detail || err?.message || 'Unable to save brand.';
                brandAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(brandSaveBtn, false);
        }
    });

    switchTab(activeTab, { syncUrl: false });
    await Promise.allSettled([loadCategories(), loadBrands()]);
}

if (typeof document !== 'undefined') {
    initCategoriesBrandsPage();
}
