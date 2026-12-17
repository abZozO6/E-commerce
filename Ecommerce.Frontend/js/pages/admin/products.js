/**
 * Admin Products, Media, Specifications & Inventory Ledger management page controller.
 */

import { initAdminPage } from '../../components/admin-layout.js';
import { renderPagination } from '../../components/pagination.js';
import { showApiError, showToast } from '../../components/toast.js';
import { ROUTES } from '../../config.js';
import { getAll as getAllBrands } from '../../services/brands.service.js';
import { getAll as getAllCategories } from '../../services/categories.service.js';
import { getByProductId as getInventoryByProductId } from '../../services/inventory.service.js';
import {
    addImage,
    adjustStock,
    create as createProduct,
    getAdminById,
    getAllAdmin,
    getImages,
    getSpecifications,
    removeImage,
    removeSpecification,
    setMainImage,
    update as updateProduct,
    updateSpecification,
    updateStatus,
    upsertSpecification
} from '../../services/products.service.js';
import { attachImageFallback, bindModalDismiss, formatCurrency, formatDateTime, getStatusBadgeClass, isSafeImageUrl, setButtonLoading } from '../../utils.js';
import { clearFieldError, mapValidationErrors, setFieldError } from '../auth-shared.js';
import { parseOrdersPageParam } from '../orders.js';
import { sortProductImages, sortProductSpecifications } from '../product-details.js';
import { generateSlug, isValidHttpUrl } from './categories-brands.js';

const PRODUCTS_PAGE_SIZE = 15;
const LEDGER_PAGE_SIZE = 10;

function parseOptionalInt(raw) {
    if (raw === null || raw === undefined || String(raw).trim() === '') return null;
    const n = Number(raw);
    return Number.isInteger(n) ? n : Number.NaN;
}

/**
 * Builds a CreateProductDto payload matching backend expectations.
 * @param {object} values
 */
export function buildCreateProductPayload(values = {}) {
    const brandVal = parseOptionalInt(values.brandId);
    const warrantyVal = parseOptionalInt(values.warrantyMonths);
    const desc = typeof values.description === 'string' ? values.description.trim() : '';

    return {
        categoryId: Number.parseInt(String(values.categoryId), 10),
        brandId: brandVal !== null && !Number.isNaN(brandVal) && brandVal > 0 ? brandVal : null,
        name: typeof values.name === 'string' ? values.name.trim() : '',
        description: desc || null,
        price: Number(Number(values.price).toFixed(2)),
        initialStockQuantity: Number.parseInt(String(values.initialStockQuantity ?? 0), 10) || 0,
        warrantyMonths: warrantyVal !== null && !Number.isNaN(warrantyVal) && warrantyVal >= 0 ? warrantyVal : null
    };
}

/**
 * Builds an UpdateProductDto payload preserving optimistic concurrency RowVersion.
 * @param {object} values
 */
export function buildUpdateProductPayload(values = {}) {
    const brandVal = parseOptionalInt(values.brandId);
    const warrantyVal = parseOptionalInt(values.warrantyMonths);
    const desc = typeof values.description === 'string' ? values.description.trim() : '';

    return {
        categoryId: Number.parseInt(String(values.categoryId), 10),
        brandId: brandVal !== null && !Number.isNaN(brandVal) && brandVal > 0 ? brandVal : null,
        name: typeof values.name === 'string' ? values.name.trim() : '',
        description: desc || null,
        price: Number(Number(values.price).toFixed(2)),
        warrantyMonths: warrantyVal !== null && !Number.isNaN(warrantyVal) && warrantyVal >= 0 ? warrantyVal : null,
        isActive: values.isActive !== false,
        rowVersion: typeof values.rowVersion === 'string' ? values.rowVersion : ''
    };
}

/**
 * Validates create/edit product form fields.
 * @param {object} values
 * @param {{ isEdit?: boolean }} [options]
 */
export function validateProductForm(values = {}, { isEdit = false } = {}) {
    const errors = {};
    const name = typeof values.name === 'string' ? values.name.trim() : '';
    if (!name) {
        errors.name = 'Product name is required.';
    } else if (name.length > 200) {
        errors.name = 'Product name cannot exceed 200 characters.';
    }

    const categoryId = Number.parseInt(String(values.categoryId ?? ''), 10);
    if (!Number.isInteger(categoryId) || categoryId <= 0) {
        errors.categoryId = 'Please select a category.';
    }

    const price = Number(values.price);
    if (values.price === '' || values.price === null || values.price === undefined || !Number.isFinite(price) || price < 0) {
        errors.price = 'Price must be 0 or greater.';
    }

    const warranty = parseOptionalInt(values.warrantyMonths);
    if (Number.isNaN(warranty) || (warranty !== null && warranty < 0)) {
        errors.warrantyMonths = 'Warranty months must be a non-negative integer.';
    }

    if (!isEdit) {
        const stock = parseOptionalInt(values.initialStockQuantity);
        if (stock === null || Number.isNaN(stock) || stock < 0) {
            errors.initialStockQuantity = 'Opening stock must be 0 or greater.';
        }
    } else if (!values.rowVersion || typeof values.rowVersion !== 'string') {
        errors.rowVersion = 'Missing product RowVersion concurrency token.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: isEdit ? buildUpdateProductPayload(values) : buildCreateProductPayload(values)
    };
}

/**
 * Validates AdjustStockDto fields (non-zero integer, positive for Restock, RowVersion required).
 * @param {{ transactionType: string, quantityChange: number | string, notes?: string, rowVersion: string }} values
 */
export function validateStockAdjustmentForm({
    transactionType = 'Restock',
    quantityChange = '',
    notes = '',
    rowVersion = ''
} = {}) {
    const errors = {};
    const validType = transactionType === 'Restock' || transactionType === 'Adjustment' ? transactionType : '';
    if (!validType) {
        errors.transactionType = "TransactionType must be 'Restock' or 'Adjustment'.";
    }

    const qty = Number(quantityChange);
    if (quantityChange === '' || quantityChange === null || quantityChange === undefined || !Number.isInteger(qty) || qty === 0) {
        errors.quantityChange = 'Quantity change must be a non-zero whole number.';
    } else if (validType === 'Restock' && qty < 0) {
        errors.quantityChange = 'Restock transactions must increase stock (positive integer).';
    }

    const trimmedNotes = typeof notes === 'string' ? notes.trim() : '';
    if (trimmedNotes.length > 500) {
        errors.notes = 'Notes cannot exceed 500 characters.';
    }

    if (!rowVersion || typeof rowVersion !== 'string') {
        errors.rowVersion = 'Missing RowVersion concurrency token.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            quantityChange: qty,
            transactionType: validType || 'Restock',
            notes: trimmedNotes || null,
            rowVersion
        }
    };
}

/**
 * Validates CreateProductImageDto fields requiring a non-empty http/https URL.
 * @param {{ imageUrl: string, altText?: string, isPrimary?: boolean, displayOrder?: number | string }} values
 */
export function validateProductImageForm({
    imageUrl = '',
    altText = '',
    isPrimary = false,
    displayOrder = 0
} = {}) {
    const errors = {};
    const trimmedUrl = typeof imageUrl === 'string' ? imageUrl.trim() : '';

    if (!trimmedUrl) {
        errors.imageUrl = 'Image URL is required.';
    } else if (trimmedUrl.length > 1000) {
        errors.imageUrl = 'Image URL cannot exceed 1000 characters.';
    } else if (!isValidHttpUrl(trimmedUrl)) {
        errors.imageUrl = 'Image URL must start with http:// or https://.';
    }

    const trimmedAlt = typeof altText === 'string' ? altText.trim() : '';
    const order = Number.parseInt(String(displayOrder ?? 0), 10);

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            imageUrl: trimmedUrl,
            altText: trimmedAlt || null,
            isPrimary: Boolean(isPrimary),
            displayOrder: Number.isInteger(order) && order >= 0 ? order : 0
        }
    };
}

/**
 * Validates UpsertProductSpecificationDto fields.
 * @param {{ specName: string, specValue: string, displayOrder?: number | string }} values
 */
export function validateSpecificationForm({ specName = '', specValue = '', displayOrder = 0 } = {}) {
    const errors = {};
    const name = typeof specName === 'string' ? specName.trim() : '';
    const val = typeof specValue === 'string' ? specValue.trim() : '';
    const order = Number.parseInt(String(displayOrder ?? 0), 10);

    if (!name) {
        errors.specName = 'Specification name is required.';
    } else if (name.length > 100) {
        errors.specName = 'Specification name cannot exceed 100 characters.';
    }

    if (!val) {
        errors.specValue = 'Specification value is required.';
    } else if (val.length > 500) {
        errors.specValue = 'Specification value cannot exceed 500 characters.';
    }

    return {
        isValid: Object.keys(errors).length === 0,
        errors,
        payload: {
            specName: name,
            specValue: val,
            displayOrder: Number.isInteger(order) && order >= 0 ? order : 0
        }
    };
}

/**
 * Maps inventory transaction types to CSS badge classes.
 * @param {string} transactionType
 * @returns {string}
 */
export function getInventoryTransactionBadgeClass(transactionType) {
    switch (transactionType) {
        case 'Restock':
            return 'badge-success';
        case 'Sale':
            return 'badge-info';
        case 'Return':
            return 'badge-neutral';
        case 'Adjustment':
            return 'badge-warning';
        default:
            return 'badge-neutral';
    }
}

export async function initAdminProductsPage() {
    const admin = await initAdminPage('products');
    if (!admin) return;

    const addBtn = document.getElementById('prod-add-btn');
    const pageErrorEl = document.getElementById('prod-page-error');
    const tableWrap = document.getElementById('prod-table-wrap');
    const paginationEl = document.getElementById('prod-pagination');

    // Modal 1: Create / Edit Product
    const prodBackdrop = document.getElementById('product-modal-backdrop');
    const prodTitle = document.getElementById('product-modal-title');
    const prodForm = document.getElementById('product-modal-form');
    const prodAlert = document.getElementById('product-modal-alert');
    const conflictBanner = document.getElementById('product-conflict-banner');
    const conflictReloadBtn = document.getElementById('product-conflict-reload');
    const pfName = document.getElementById('pf-name');
    const pfSlug = document.getElementById('pf-slug');
    const pfCategory = document.getElementById('pf-category');
    const pfBrand = document.getElementById('pf-brand');
    const pfPrice = document.getElementById('pf-price');
    const pfWarranty = document.getElementById('pf-warranty');
    const pfStockGroup = document.getElementById('pf-stock-group');
    const pfStock = document.getElementById('pf-stock');
    const pfActiveGroup = document.getElementById('pf-active-group');
    const pfActive = document.getElementById('pf-active');
    const pfDesc = document.getElementById('pf-description');
    const pfSaveBtn = document.getElementById('product-modal-save');
    const pfErrs = {
        name: document.getElementById('pf-name-error'),
        categoryId: document.getElementById('pf-category-error'),
        price: document.getElementById('pf-price-error'),
        warrantyMonths: document.getElementById('pf-warranty-error'),
        initialStockQuantity: document.getElementById('pf-stock-error')
    };

    // Modal 2: Media & Specs
    const msBackdrop = document.getElementById('media-specs-backdrop');
    const msTitle = document.getElementById('ms-modal-title');
    const msTabImages = document.getElementById('ms-tab-images');
    const msTabSpecs = document.getElementById('ms-tab-specs');
    const msPanelImages = document.getElementById('ms-panel-images');
    const msPanelSpecs = document.getElementById('ms-panel-specs');
    const imgForm = document.getElementById('ms-image-form');
    const imgAlert = document.getElementById('ms-image-alert');
    const imgUrl = document.getElementById('img-url');
    const imgUrlErr = document.getElementById('img-url-error');
    const imgAlt = document.getElementById('img-alt');
    const imgOrder = document.getElementById('img-order');
    const imgPrimary = document.getElementById('img-primary');
    const imgSubmitBtn = document.getElementById('ms-image-submit');
    const imagesListEl = document.getElementById('ms-images-list');

    const specForm = document.getElementById('ms-spec-form');
    const specAlert = document.getElementById('ms-spec-alert');
    const specName = document.getElementById('spec-name');
    const specNameErr = document.getElementById('spec-name-error');
    const specValue = document.getElementById('spec-value');
    const specValueErr = document.getElementById('spec-value-error');
    const specOrder = document.getElementById('spec-order');
    const specSubmitBtn = document.getElementById('ms-spec-submit');
    const specCancelEditBtn = document.getElementById('ms-spec-cancel-edit');
    const specsListEl = document.getElementById('ms-specs-list');

    // Modal 3: Stock & Ledger
    const stockBackdrop = document.getElementById('stock-modal-backdrop');
    const stockProdLabel = document.getElementById('stock-product-label');
    const stockCurrentBadge = document.getElementById('stock-current-badge');
    const stockConflictBanner = document.getElementById('stock-conflict-banner');
    const stockConflictReloadBtn = document.getElementById('stock-conflict-reload');
    const stockForm = document.getElementById('stock-adjust-form');
    const stockAlert = document.getElementById('stock-form-alert');
    const stkType = document.getElementById('stk-type');
    const stkQty = document.getElementById('stk-qty');
    const stkQtyErr = document.getElementById('stk-qty-error');
    const stkNotes = document.getElementById('stk-notes');
    const stkSubmitBtn = document.getElementById('stk-submit');
    const ledgerTableWrap = document.getElementById('ledger-table-wrap');
    const ledgerPaginationEl = document.getElementById('ledger-pagination');

    let currentPage = parseOrdersPageParam(window.location.search);
    let categories = [];
    let brands = [];
    let editingProductId = null;
    let editingRowVersion = '';
    let activeMsProduct = null;
    let editingSpecId = null;
    let activeStockProduct = null;
    let ledgerPage = 1;

    const populateDropdowns = () => {
        if (pfCategory) {
            pfCategory.replaceChildren();
            const opt0 = document.createElement('option');
            opt0.value = '';
            opt0.textContent = 'Select category...';
            pfCategory.appendChild(opt0);
            for (const c of categories) {
                const opt = document.createElement('option');
                opt.value = String(c.categoryId);
                opt.textContent = c.isActive ? c.name : `${c.name} (Inactive)`;
                pfCategory.appendChild(opt);
            }
        }
        if (pfBrand) {
            pfBrand.replaceChildren();
            const opt0 = document.createElement('option');
            opt0.value = '';
            opt0.textContent = 'None';
            pfBrand.appendChild(opt0);
            for (const b of brands) {
                const opt = document.createElement('option');
                opt.value = String(b.brandId);
                opt.textContent = b.isActive ? b.name : `${b.name} (Inactive)`;
                pfBrand.appendChild(opt);
            }
        }
    };

    const clearProductModalErrors = () => {
        prodAlert?.classList.add('hidden');
        conflictBanner?.classList.add('hidden');
        clearFieldError(pfName, pfErrs.name);
        clearFieldError(pfCategory, pfErrs.categoryId);
        clearFieldError(pfPrice, pfErrs.price);
        clearFieldError(pfWarranty, pfErrs.warrantyMonths);
        clearFieldError(pfStock, pfErrs.initialStockQuantity);
    };

    const populateProductModalFields = (prod) => {
        editingProductId = prod.productId;
        editingRowVersion = prod.rowVersion;
        if (pfName) pfName.value = prod.name ?? '';
        if (pfSlug) pfSlug.value = prod.slug ?? '';
        if (pfCategory) pfCategory.value = String(prod.categoryId ?? '');
        if (pfBrand) pfBrand.value = prod.brandId ? String(prod.brandId) : '';
        if (pfPrice) pfPrice.value = String(prod.price ?? 0);
        if (pfWarranty) pfWarranty.value = prod.warrantyMonths !== null && prod.warrantyMonths !== undefined ? String(prod.warrantyMonths) : '';
        if (pfActive) pfActive.checked = Boolean(prod.isActive);
        if (pfDesc) pfDesc.value = prod.description ?? '';
    };

    const openProductModal = async (productId = null) => {
        clearProductModalErrors();
        populateDropdowns();

        if (productId) {
            if (prodTitle) prodTitle.textContent = `Edit Product #${productId}`;
            pfStockGroup?.classList.add('hidden');
            pfActiveGroup?.classList.remove('hidden');
            prodBackdrop?.classList.remove('hidden');
            try {
                const fresh = await getAdminById(productId);
                populateProductModalFields(fresh);
            } catch (err) {
                showApiError(err, 'Unable to load product details.');
                prodBackdrop?.classList.add('hidden');
            }
        } else {
            editingProductId = null;
            editingRowVersion = '';
            if (prodTitle) prodTitle.textContent = 'Add Product';
            prodForm?.reset();
            if (pfSlug) pfSlug.value = '';
            pfStockGroup?.classList.remove('hidden');
            pfActiveGroup?.classList.add('hidden');
            prodBackdrop?.classList.remove('hidden');
            pfName?.focus();
        }
    };

    const closeProductModal = () => {
        editingProductId = null;
        editingRowVersion = '';
        prodBackdrop?.classList.add('hidden');
        prodForm?.reset();
    };

    // Media & Specs Modal
    const switchMsTab = (tab) => {
        const isImg = tab === 'images';
        msTabImages?.classList.toggle('active', isImg);
        msTabSpecs?.classList.toggle('active', !isImg);
        msTabImages?.setAttribute('aria-selected', String(isImg));
        msTabSpecs?.setAttribute('aria-selected', String(!isImg));
        msPanelImages?.classList.toggle('hidden', !isImg);
        msPanelSpecs?.classList.toggle('hidden', isImg);
    };

    const renderImagesList = (images) => {
        if (!imagesListEl) return;
        imagesListEl.replaceChildren();
        const sorted = sortProductImages(images);

        if (sorted.length === 0) {
            const p = document.createElement('div');
            p.className = 'card-body text-sm text-muted';
            p.textContent = 'No images uploaded for this product yet.';
            imagesListEl.appendChild(p);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';
        const thead = document.createElement('thead');
        const trH = document.createElement('tr');
        for (const h of ['Preview', 'Alt Text', 'Order', 'Primary', 'Actions']) {
            const th = document.createElement('th');
            th.textContent = h;
            trH.appendChild(th);
        }
        thead.appendChild(trH);

        const tbody = document.createElement('tbody');
        for (const imgObj of sorted) {
            const tr = document.createElement('tr');

            const prevTd = document.createElement('td');
            if (isSafeImageUrl(imgObj.imageUrl, { allowRelative: true }) || isValidHttpUrl(imgObj.imageUrl)) {
                const img = document.createElement('img');
                img.src = imgObj.imageUrl;
                img.alt = imgObj.altText || activeMsProduct?.name || 'Product';
                img.style.width = '56px';
                img.style.height = '42px';
                img.style.objectFit = 'cover';
                img.style.borderRadius = '8px';
                attachImageFallback(img, () => {
                    prevTd.replaceChildren();
                    prevTd.className = 'text-muted';
                    prevTd.textContent = '\u2014';
                });
                prevTd.appendChild(img);
            } else {
                prevTd.className = 'text-muted';
                prevTd.textContent = '\u2014';
            }

            const altTd = document.createElement('td');
            altTd.textContent = imgObj.altText || '\u2014';

            const ordTd = document.createElement('td');
            ordTd.textContent = String(imgObj.displayOrder);

            const primTd = document.createElement('td');
            if (imgObj.isPrimary) {
                const b = document.createElement('span');
                b.className = 'badge badge-success';
                b.textContent = 'Primary';
                primTd.appendChild(b);
            } else {
                primTd.textContent = '\u2014';
            }

            const actTd = document.createElement('td');
            const wrap = document.createElement('div');
            wrap.className = 'table-actions';

            if (!imgObj.isPrimary) {
                const setPrimBtn = document.createElement('button');
                setPrimBtn.type = 'button';
                setPrimBtn.className = 'btn btn-outline btn-sm';
                setPrimBtn.textContent = 'Set Primary';
                setPrimBtn.addEventListener('click', async () => {
                    setButtonLoading(setPrimBtn, true, 'Setting...');
                    try {
                        await setMainImage(activeMsProduct.productId, imgObj.productImageId);
                        showToast('Primary image updated.', 'success');
                        await reloadMediaAndSpecs();
                    } catch (err) {
                        showApiError(err, 'Unable to update primary image.');
                    } finally {
                        setButtonLoading(setPrimBtn, false);
                    }
                });
                wrap.appendChild(setPrimBtn);
            }

            const delBtn = document.createElement('button');
            delBtn.type = 'button';
            delBtn.className = 'btn btn-ghost btn-sm';
            delBtn.style.color = 'var(--color-danger)';
            delBtn.textContent = 'Delete';
            delBtn.addEventListener('click', async () => {
                setButtonLoading(delBtn, true, 'Deleting...');
                try {
                    await removeImage(activeMsProduct.productId, imgObj.productImageId);
                    showToast('Image removed.', 'success');
                    await reloadMediaAndSpecs();
                } catch (err) {
                    showApiError(err, 'Unable to remove image.');
                } finally {
                    setButtonLoading(delBtn, false);
                }
            });
            wrap.appendChild(delBtn);
            actTd.appendChild(wrap);

            tr.append(prevTd, altTd, ordTd, primTd, actTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        imagesListEl.appendChild(table);
    };

    const renderSpecsList = (specs) => {
        if (!specsListEl) return;
        specsListEl.replaceChildren();
        const sorted = sortProductSpecifications(specs);

        if (sorted.length === 0) {
            const p = document.createElement('div');
            p.className = 'card-body text-sm text-muted';
            p.textContent = 'No specifications added yet.';
            specsListEl.appendChild(p);
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';
        const thead = document.createElement('thead');
        const trH = document.createElement('tr');
        for (const h of ['Order', 'Name', 'Value', 'Actions']) {
            const th = document.createElement('th');
            th.textContent = h;
            trH.appendChild(th);
        }
        thead.appendChild(trH);

        const tbody = document.createElement('tbody');
        for (const spec of sorted) {
            const tr = document.createElement('tr');

            const ordTd = document.createElement('td');
            ordTd.textContent = String(spec.displayOrder);

            const nameTd = document.createElement('td');
            const strong = document.createElement('strong');
            strong.textContent = spec.specName;
            nameTd.appendChild(strong);

            const valTd = document.createElement('td');
            valTd.textContent = spec.specValue;

            const actTd = document.createElement('td');
            const wrap = document.createElement('div');
            wrap.className = 'table-actions';

            const editBtn = document.createElement('button');
            editBtn.type = 'button';
            editBtn.className = 'btn btn-outline btn-sm';
            editBtn.textContent = 'Edit';
            editBtn.addEventListener('click', () => {
                editingSpecId = spec.specId;
                if (specName) specName.value = spec.specName;
                if (specValue) specValue.value = spec.specValue;
                if (specOrder) specOrder.value = String(spec.displayOrder);
                if (specSubmitBtn) specSubmitBtn.textContent = 'Update Specification';
                specCancelEditBtn?.classList.remove('hidden');
            });

            const delBtn = document.createElement('button');
            delBtn.type = 'button';
            delBtn.className = 'btn btn-ghost btn-sm';
            delBtn.style.color = 'var(--color-danger)';
            delBtn.textContent = 'Delete';
            delBtn.addEventListener('click', async () => {
                setButtonLoading(delBtn, true, 'Deleting...');
                try {
                    await removeSpecification(activeMsProduct.productId, spec.specId);
                    showToast('Specification removed.', 'success');
                    await reloadMediaAndSpecs();
                } catch (err) {
                    showApiError(err, 'Unable to remove specification.');
                } finally {
                    setButtonLoading(delBtn, false);
                }
            });

            wrap.append(editBtn, delBtn);
            actTd.appendChild(wrap);

            tr.append(ordTd, nameTd, valTd, actTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        specsListEl.appendChild(table);
    };

    const reloadMediaAndSpecs = async () => {
        if (!activeMsProduct) return;
        const [imgsRes, specsRes] = await Promise.allSettled([
            getImages(activeMsProduct.productId),
            getSpecifications(activeMsProduct.productId)
        ]);
        if (imgsRes.status === 'fulfilled') renderImagesList(imgsRes.value);
        if (specsRes.status === 'fulfilled') renderSpecsList(specsRes.value);
    };

    const openMediaSpecsModal = async (prod) => {
        activeMsProduct = prod;
        editingSpecId = null;
        if (msTitle) msTitle.textContent = `Media & Specs \u2014 ${prod.name}`;
        imgForm?.reset();
        specForm?.reset();
        specCancelEditBtn?.classList.add('hidden');
        if (specSubmitBtn) specSubmitBtn.textContent = 'Add Specification';
        switchMsTab('images');
        msBackdrop?.classList.remove('hidden');
        await reloadMediaAndSpecs();
    };

    // Stock & Ledger Modal
    const renderLedgerTable = (paged) => {
        if (!ledgerTableWrap) return;
        ledgerTableWrap.replaceChildren();
        const items = paged?.items ?? [];

        if (items.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'card-body text-sm text-muted';
            empty.textContent = 'No inventory transactions recorded for this product.';
            ledgerTableWrap.appendChild(empty);
            renderPagination(ledgerPaginationEl, paged, () => {});
            return;
        }

        const table = document.createElement('table');
        table.className = 'table';
        const thead = document.createElement('thead');
        const trH = document.createElement('tr');
        for (const [h, isNum] of [
            ['Type', false],
            ['Change', true],
            ['Order Ref', false],
            ['Notes', false],
            ['Date', false]
        ]) {
            const th = document.createElement('th');
            if (isNum) th.className = 'is-numeric';
            th.textContent = h;
            trH.appendChild(th);
        }
        thead.appendChild(trH);

        const tbody = document.createElement('tbody');
        for (const tx of items) {
            const tr = document.createElement('tr');

            const typeTd = document.createElement('td');
            const badge = document.createElement('span');
            badge.className = `badge ${getInventoryTransactionBadgeClass(tx.transactionType)}`;
            badge.textContent = tx.transactionType;
            typeTd.appendChild(badge);

            const qtyTd = document.createElement('td');
            qtyTd.className = 'is-numeric';
            const sign = tx.quantityChange > 0 ? `+${tx.quantityChange}` : String(tx.quantityChange);
            qtyTd.style.fontWeight = '700';
            qtyTd.style.color = tx.quantityChange > 0 ? 'var(--color-success-text)' : 'var(--color-danger-text)';
            qtyTd.textContent = sign;

            const refTd = document.createElement('td');
            refTd.textContent = tx.referenceOrderId ? `Order #${tx.referenceOrderId}` : '\u2014';

            const notesTd = document.createElement('td');
            notesTd.textContent = tx.notes || '\u2014';

            const dateTd = document.createElement('td');
            dateTd.className = 'text-xs text-muted';
            dateTd.textContent = formatDateTime(tx.createdAt);

            tr.append(typeTd, qtyTd, refTd, notesTd, dateTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        ledgerTableWrap.appendChild(table);
        renderPagination(ledgerPaginationEl, paged, (targetPage) => loadLedger(targetPage));
    };

    const loadLedger = async (page = 1) => {
        if (!activeStockProduct) return;
        ledgerPage = page;
        try {
            const paged = await getInventoryByProductId(activeStockProduct.productId, {
                pageNumber: ledgerPage,
                pageSize: LEDGER_PAGE_SIZE
            });
            renderLedgerTable(paged);
        } catch (err) {
            showApiError(err, 'Unable to load inventory transactions.');
        }
    };

    const refreshStockHeader = async () => {
        if (!activeStockProduct) return;
        const fresh = await getAdminById(activeStockProduct.productId);
        activeStockProduct = fresh;
        if (stockProdLabel) stockProdLabel.textContent = `${fresh.name} (${fresh.sku})`;
        if (stockCurrentBadge) {
            stockCurrentBadge.className = fresh.stockQuantity <= 0 ? 'badge badge-danger' : 'badge badge-info';
            stockCurrentBadge.textContent = `Stock: ${fresh.stockQuantity}`;
        }
    };

    const openStockModal = async (productId) => {
        stockAlert?.classList.add('hidden');
        stockConflictBanner?.classList.add('hidden');
        clearFieldError(stkQty, stkQtyErr);
        stockForm?.reset();
        stockBackdrop?.classList.remove('hidden');

        try {
            activeStockProduct = await getAdminById(productId);
            if (stockProdLabel) stockProdLabel.textContent = `${activeStockProduct.name} (${activeStockProduct.sku})`;
            if (stockCurrentBadge) {
                stockCurrentBadge.className = activeStockProduct.stockQuantity <= 0 ? 'badge badge-danger' : 'badge badge-info';
                stockCurrentBadge.textContent = `Stock: ${activeStockProduct.stockQuantity}`;
            }
            await loadLedger(1);
        } catch (err) {
            showApiError(err, 'Unable to load product stock.');
            stockBackdrop?.classList.add('hidden');
        }
    };

    const renderProductsTable = (paged) => {
        if (!tableWrap) return;
        tableWrap.replaceChildren();
        const items = paged?.items ?? [];

        if (items.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'card-body text-sm text-muted';
            empty.textContent = 'No products found.';
            tableWrap.appendChild(empty);
            renderPagination(paginationEl, paged, () => {});
            return;
        }

        const catMap = new Map(categories.map((c) => [c.categoryId, c.name]));
        const brandMap = new Map(brands.map((b) => [b.brandId, b.name]));

        const table = document.createElement('table');
        table.className = 'table';

        const thead = document.createElement('thead');
        const trH = document.createElement('tr');
        for (const [hdr, isNum] of [
            ['ID', false],
            ['Product / SKU', false],
            ['Category / Brand', false],
            ['Price', true],
            ['Stock', true],
            ['Status', false],
            ['Actions', true]
        ]) {
            const th = document.createElement('th');
            th.scope = 'col';
            if (isNum) th.className = 'is-numeric';
            th.textContent = hdr;
            trH.appendChild(th);
        }
        thead.appendChild(trH);

        const tbody = document.createElement('tbody');
        for (const prod of items) {
            const tr = document.createElement('tr');

            const idTd = document.createElement('td');
            idTd.textContent = `#${prod.productId}`;

            const nameTd = document.createElement('td');
            const nameStrong = document.createElement('strong');
            nameStrong.textContent = prod.name;
            const skuSub = document.createElement('div');
            skuSub.className = 'text-xs text-muted';
            skuSub.textContent = prod.sku || prod.slug;
            nameTd.append(nameStrong, skuSub);

            const catTd = document.createElement('td');
            const catName = catMap.get(prod.categoryId) ?? `Cat #${prod.categoryId}`;
            const brandName = prod.brandId ? (brandMap.get(prod.brandId) ?? `Brand #${prod.brandId}`) : 'No brand';
            catTd.textContent = `${catName} \u2022 ${brandName}`;

            const priceTd = document.createElement('td');
            priceTd.className = 'is-numeric';
            priceTd.textContent = formatCurrency(prod.price);

            const stockTd = document.createElement('td');
            stockTd.className = 'is-numeric';
            const stockBadge = document.createElement('span');
            stockBadge.className =
                prod.stockQuantity <= 0
                    ? 'badge badge-danger'
                    : prod.stockQuantity <= 5
                        ? 'badge badge-warning'
                        : 'badge badge-neutral';
            stockBadge.textContent = String(prod.stockQuantity);
            stockTd.appendChild(stockBadge);

            const statusTd = document.createElement('td');
            const stBadge = document.createElement('span');
            stBadge.className = `badge ${getStatusBadgeClass(prod.isActive ? 'Active' : 'Inactive')}`;
            stBadge.textContent = prod.isActive ? 'Active' : 'Inactive';
            statusTd.appendChild(stBadge);

            const actTd = document.createElement('td');
            const wrap = document.createElement('div');
            wrap.className = 'table-actions';

            const editBtn = document.createElement('button');
            editBtn.type = 'button';
            editBtn.className = 'btn btn-outline btn-sm';
            editBtn.textContent = 'Edit';
            editBtn.addEventListener('click', () => openProductModal(prod.productId));

            const msBtn = document.createElement('button');
            msBtn.type = 'button';
            msBtn.className = 'btn btn-secondary btn-sm';
            msBtn.textContent = 'Media & Specs';
            msBtn.addEventListener('click', () => openMediaSpecsModal(prod));

            const stkBtn = document.createElement('button');
            stkBtn.type = 'button';
            stkBtn.className = 'btn btn-secondary btn-sm';
            stkBtn.textContent = 'Stock & Ledger';
            stkBtn.addEventListener('click', () => openStockModal(prod.productId));

            const toggleBtn = document.createElement('button');
            toggleBtn.type = 'button';
            toggleBtn.className = 'btn btn-ghost btn-sm';
            toggleBtn.textContent = prod.isActive ? 'Deactivate' : 'Activate';
            toggleBtn.addEventListener('click', async () => {
                setButtonLoading(toggleBtn, true, '...');
                try {
                    await updateStatus(prod.productId, !prod.isActive);
                    showToast(`Product ${!prod.isActive ? 'activated' : 'deactivated'}.`, 'success');
                    await loadProducts(currentPage);
                } catch (err) {
                    showApiError(err, 'Unable to update product status.');
                } finally {
                    setButtonLoading(toggleBtn, false);
                }
            });

            wrap.append(editBtn, msBtn, stkBtn, toggleBtn);
            actTd.appendChild(wrap);

            tr.append(idTd, nameTd, catTd, priceTd, stockTd, statusTd, actTd);
            tbody.appendChild(tr);
        }

        table.append(thead, tbody);
        tableWrap.appendChild(table);

        renderPagination(paginationEl, paged, (targetPage) => {
            loadProducts(targetPage, { syncUrl: true });
        });
    };

    const loadProducts = async (page = 1, { syncUrl = false } = {}) => {
        currentPage = page;
        if (syncUrl) {
            const url = page > 1 ? `${ROUTES.ADMIN_PRODUCTS}?page=${page}` : ROUTES.ADMIN_PRODUCTS;
            window.history.replaceState(null, '', url);
        }
        pageErrorEl?.classList.add('hidden');

        try {
            const paged = await getAllAdmin({ pageNumber: currentPage, pageSize: PRODUCTS_PAGE_SIZE });
            renderProductsTable(paged);
        } catch (err) {
            showApiError(err, 'Unable to load products.');
        }
    };

    // Event Wiring
    addBtn?.addEventListener('click', () => openProductModal(null));
    document.getElementById('product-modal-close')?.addEventListener('click', closeProductModal);
    document.getElementById('product-modal-cancel')?.addEventListener('click', closeProductModal);
    bindModalDismiss(prodBackdrop, closeProductModal);

    pfName?.addEventListener('input', () => {
        clearFieldError(pfName, pfErrs.name);
        if (!editingProductId && pfSlug) pfSlug.value = generateSlug(pfName.value);
    });

    conflictReloadBtn?.addEventListener('click', async () => {
        if (!editingProductId) return;
        conflictBanner?.classList.add('hidden');
        try {
            const latest = await getAdminById(editingProductId);
            populateProductModalFields(latest);
            showToast('Loaded latest product data and RowVersion.', 'info');
        } catch (err) {
            showApiError(err, 'Unable to reload latest product.');
        }
    });

    prodForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        clearProductModalErrors();

        const isEdit = editingProductId !== null;
        const validation = validateProductForm(
            {
                name: pfName?.value ?? '',
                categoryId: pfCategory?.value ?? '',
                brandId: pfBrand?.value ?? '',
                price: pfPrice?.value ?? '',
                warrantyMonths: pfWarranty?.value ?? '',
                initialStockQuantity: pfStock?.value ?? '0',
                description: pfDesc?.value ?? '',
                isActive: Boolean(pfActive?.checked),
                rowVersion: editingRowVersion
            },
            { isEdit }
        );

        if (!validation.isValid) {
            if (validation.errors.name) setFieldError(pfName, pfErrs.name, validation.errors.name);
            if (validation.errors.categoryId) setFieldError(pfCategory, pfErrs.categoryId, validation.errors.categoryId);
            if (validation.errors.price) setFieldError(pfPrice, pfErrs.price, validation.errors.price);
            if (validation.errors.warrantyMonths) setFieldError(pfWarranty, pfErrs.warrantyMonths, validation.errors.warrantyMonths);
            if (validation.errors.initialStockQuantity) setFieldError(pfStock, pfErrs.initialStockQuantity, validation.errors.initialStockQuantity);
            return;
        }

        setButtonLoading(pfSaveBtn, true, 'Saving...');
        try {
            if (isEdit) {
                await updateProduct(editingProductId, validation.payload);
                showToast('Product updated.', 'success');
            } else {
                await createProduct(validation.payload);
                showToast('Product created.', 'success');
            }
            closeProductModal();
            await loadProducts(currentPage);
        } catch (err) {
            if (err?.status === 409) {
                const msg = err.detail || err.message || 'Conflict detected.';
                if (isEdit && conflictBanner) {
                    const txt = document.getElementById('product-conflict-text');
                    if (txt) txt.textContent = msg;
                    conflictBanner.classList.remove('hidden');
                } else if (prodAlert) {
                    prodAlert.textContent = msg;
                    prodAlert.classList.remove('hidden');
                }
            } else if (err?.status === 400) {
                const mapped = mapValidationErrors(err.errors, Object.keys(pfErrs));
                if (mapped.name) setFieldError(pfName, pfErrs.name, mapped.name);
                if (mapped.categoryId) setFieldError(pfCategory, pfErrs.categoryId, mapped.categoryId);
                if (mapped.price) setFieldError(pfPrice, pfErrs.price, mapped.price);
                if (Object.keys(mapped).length === 0 && prodAlert) {
                    prodAlert.textContent = err.detail || err.message || 'Validation failed.';
                    prodAlert.classList.remove('hidden');
                }
            } else if (prodAlert) {
                prodAlert.textContent = err?.detail || err?.message || 'Unable to save product.';
                prodAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(pfSaveBtn, false);
        }
    });

    // Media & Specs Modal Events
    msTabImages?.addEventListener('click', () => switchMsTab('images'));
    msTabSpecs?.addEventListener('click', () => switchMsTab('specs'));
    document.getElementById('ms-modal-close')?.addEventListener('click', () => msBackdrop?.classList.add('hidden'));
    document.getElementById('ms-modal-done')?.addEventListener('click', () => msBackdrop?.classList.add('hidden'));
    bindModalDismiss(msBackdrop, () => msBackdrop?.classList.add('hidden'));

    imgForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        imgAlert?.classList.add('hidden');
        clearFieldError(imgUrl, imgUrlErr);

        const check = validateProductImageForm({
            imageUrl: imgUrl?.value ?? '',
            altText: imgAlt?.value ?? '',
            displayOrder: imgOrder?.value ?? 0,
            isPrimary: Boolean(imgPrimary?.checked)
        });

        if (!check.isValid) {
            setFieldError(imgUrl, imgUrlErr, check.errors.imageUrl);
            return;
        }

        setButtonLoading(imgSubmitBtn, true, 'Adding...');
        try {
            await addImage(activeMsProduct.productId, check.payload);
            imgForm.reset();
            showToast('Image added.', 'success');
            await reloadMediaAndSpecs();
        } catch (err) {
            if (imgAlert) {
                imgAlert.textContent = err?.detail || err?.message || 'Unable to add image.';
                imgAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(imgSubmitBtn, false);
        }
    });

    specCancelEditBtn?.addEventListener('click', () => {
        editingSpecId = null;
        specForm?.reset();
        specCancelEditBtn.classList.add('hidden');
        if (specSubmitBtn) specSubmitBtn.textContent = 'Add Specification';
    });

    specForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        specAlert?.classList.add('hidden');
        clearFieldError(specName, specNameErr);
        clearFieldError(specValue, specValueErr);

        const check = validateSpecificationForm({
            specName: specName?.value ?? '',
            specValue: specValue?.value ?? '',
            displayOrder: specOrder?.value ?? 0
        });

        if (!check.isValid) {
            if (check.errors.specName) setFieldError(specName, specNameErr, check.errors.specName);
            if (check.errors.specValue) setFieldError(specValue, specValueErr, check.errors.specValue);
            return;
        }

        setButtonLoading(specSubmitBtn, true, 'Saving...');
        try {
            if (editingSpecId !== null) {
                await updateSpecification(activeMsProduct.productId, editingSpecId, check.payload);
                showToast('Specification updated.', 'success');
            } else {
                await upsertSpecification(activeMsProduct.productId, check.payload);
                showToast('Specification saved.', 'success');
            }
            editingSpecId = null;
            specForm.reset();
            specCancelEditBtn?.classList.add('hidden');
            if (specSubmitBtn) specSubmitBtn.textContent = 'Add Specification';
            await reloadMediaAndSpecs();
        } catch (err) {
            if (specAlert) {
                specAlert.textContent = err?.detail || err?.message || 'Unable to save specification.';
                specAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(specSubmitBtn, false);
        }
    });

    // Stock Modal Events
    document.getElementById('stock-modal-close')?.addEventListener('click', () => stockBackdrop?.classList.add('hidden'));
    document.getElementById('stock-modal-done')?.addEventListener('click', () => stockBackdrop?.classList.add('hidden'));
    bindModalDismiss(stockBackdrop, () => stockBackdrop?.classList.add('hidden'));

    stockConflictReloadBtn?.addEventListener('click', async () => {
        stockConflictBanner?.classList.add('hidden');
        await refreshStockHeader();
        await loadLedger(1);
        showToast('Reloaded latest stock and RowVersion.', 'info');
    });

    stockForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        stockAlert?.classList.add('hidden');
        stockConflictBanner?.classList.add('hidden');
        clearFieldError(stkQty, stkQtyErr);

        const check = validateStockAdjustmentForm({
            transactionType: stkType?.value ?? 'Restock',
            quantityChange: stkQty?.value ?? '',
            notes: stkNotes?.value ?? '',
            rowVersion: activeStockProduct?.rowVersion ?? ''
        });

        if (!check.isValid) {
            if (check.errors.quantityChange) setFieldError(stkQty, stkQtyErr, check.errors.quantityChange);
            else if (stockAlert) {
                stockAlert.textContent = Object.values(check.errors)[0];
                stockAlert.classList.remove('hidden');
            }
            return;
        }

        setButtonLoading(stkSubmitBtn, true, 'Applying...');
        try {
            await adjustStock(activeStockProduct.productId, check.payload);
            stockForm.reset();
            showToast('Stock adjusted successfully.', 'success');
            await Promise.all([refreshStockHeader(), loadLedger(1), loadProducts(currentPage)]);
        } catch (err) {
            if (err?.status === 409) {
                const msg = err.detail || err.message || 'Stock conflict detected.';
                const txt = document.getElementById('stock-conflict-text');
                if (txt) txt.textContent = msg;
                stockConflictBanner?.classList.remove('hidden');
            } else if (stockAlert) {
                stockAlert.textContent = err?.detail || err?.message || 'Unable to adjust stock.';
                stockAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(stkSubmitBtn, false);
        }
    });

    // Initial load: categories, brands, and page 1 of products
    const [catRes, brandRes] = await Promise.allSettled([getAllCategories(), getAllBrands()]);
    if (catRes.status === 'fulfilled' && Array.isArray(catRes.value)) categories = catRes.value;
    if (brandRes.status === 'fulfilled' && Array.isArray(brandRes.value)) brands = brandRes.value;

    await loadProducts(currentPage, { syncUrl: false });
}

if (typeof document !== 'undefined') {
    initAdminProductsPage();
}
