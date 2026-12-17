/**
 * Checkout page controller: shipping address selection/creation, coupon validation,
 * payment method selection (Card / CashOnDelivery), order creation, and Card payment initiation.
 */

import { requireAuth } from '../auth.js';
import { initFooter } from '../components/footer.js';
import { initNavbar, updateCartBadge } from '../components/navbar.js';
import { formatApiErrorMessage, showApiError, showToast } from '../components/toast.js';
import { ROUTES } from '../config.js';
import { create as createAddress, getAll as getAddresses } from '../services/addresses.service.js';
import { getItemsDetails, refreshNavbarCartCount } from '../services/cart.service.js';
import { validate as validateCoupon } from '../services/coupons.service.js';
import { create as createOrder } from '../services/orders.service.js';
import { initiateForOrder } from '../services/payments.service.js';
import { formatCurrency, setButtonLoading } from '../utils.js';
import { calculateCartTotals, canProceedToCheckout, hasUnavailableItems } from './cart.js';
import { validateAddressForm } from './profile.js';

export const SUPPORTED_PAYMENT_METHODS = Object.freeze(['Card', 'CashOnDelivery']);

/**
 * Calculates exact 2-decimal checkout subtotal, clamped discount, and total in cents.
 * @param {Array<{ unitPrice?: number, quantity?: number, isAvailable?: boolean }>} items
 * @param {number} [discountAmount=0]
 * @returns {{ itemCount: number, subtotal: number, discountAmount: number, shippingCost: number, totalAmount: number }}
 */
export function calculateOrderTotals(items, discountAmount = 0) {
    const cartTotals = calculateCartTotals(items);
    const subtotalCents = Math.round(cartTotals.subtotal * 100);
    const rawDiscountCents = Math.round((Number(discountAmount) || 0) * 100);
    const discountCents = Math.max(0, Math.min(subtotalCents, rawDiscountCents));
    const totalCents = Math.max(0, subtotalCents - discountCents);

    return {
        itemCount: cartTotals.itemCount,
        subtotal: cartTotals.subtotal,
        discountAmount: Number((discountCents / 100).toFixed(2)),
        shippingCost: 0,
        totalAmount: Number((totalCents / 100).toFixed(2))
    };
}

/**
 * Selects the user's default address ID, or falls back to the first saved address.
 * @param {Array<{ addressId: number, isDefault?: boolean }>} addresses
 * @returns {number | null}
 */
export function selectDefaultAddressId(addresses) {
    if (!Array.isArray(addresses) || addresses.length === 0) {
        return null;
    }
    const defaultAddr = addresses.find((a) => a?.isDefault === true);
    return (defaultAddr ?? addresses[0])?.addressId ?? null;
}

/**
 * Builds a validated CreateOrderDto payload matching the backend contract.
 * @param {{ addressId: number | null, couponCode?: string | null, paymentMethod: string }} input
 * @returns {{ addressId: number, couponCode: string | null, paymentMethod: string }}
 */
export function buildCreateOrderPayload({ addressId, couponCode = null, paymentMethod = 'Card' }) {
    const numericAddressId = Number(addressId);
    if (!Number.isInteger(numericAddressId) || numericAddressId <= 0) {
        throw new Error('Please select a shipping address.');
    }

    if (!SUPPORTED_PAYMENT_METHODS.includes(paymentMethod)) {
        throw new Error(`Unsupported payment method '${paymentMethod}'.`);
    }

    const trimmedCoupon = typeof couponCode === 'string' ? couponCode.trim() : '';

    return {
        addressId: numericAddressId,
        couponCode: trimmedCoupon.length > 0 ? trimmedCoupon : null,
        paymentMethod
    };
}

export async function initCheckoutPage() {
    const user = await requireAuth();
    if (!user) return;

    initNavbar({ activePath: ROUTES.CHECKOUT });
    initFooter();

    const blockingAlert = document.getElementById('checkout-blocking-alert');
    const layoutEl = document.getElementById('checkout-layout');
    const addressesGrid = document.getElementById('checkout-addresses-grid');
    const newAddrToggleBtn = document.getElementById('checkout-new-address-toggle');
    const inlineAddrCard = document.getElementById('checkout-inline-address-card');
    const inlineAddrCancel = document.getElementById('checkout-inline-address-cancel');
    const inlineAddrForm = document.getElementById('checkout-inline-address-form');
    const inlineAddrAlert = document.getElementById('checkout-address-alert');
    const inlineAddrSaveBtn = document.getElementById('checkout-inline-address-save');

    const couponInput = document.getElementById('checkout-coupon-input');
    const couponApplyBtn = document.getElementById('checkout-coupon-apply');
    const couponRemoveBtn = document.getElementById('checkout-coupon-remove');
    const couponFeedback = document.getElementById('checkout-coupon-feedback');

    const pmCardLabel = document.getElementById('pm-card-label');
    const pmCodLabel = document.getElementById('pm-cod-label');
    const paymentRadios = Array.from(document.querySelectorAll('input[name="paymentMethod"]'));

    const miniItemsEl = document.getElementById('checkout-mini-items');
    const subtotalEl = document.getElementById('checkout-subtotal');
    const discountRowEl = document.getElementById('checkout-discount-row');
    const discountLabelEl = document.getElementById('checkout-discount-label');
    const discountEl = document.getElementById('checkout-discount');
    const totalEl = document.getElementById('checkout-total');
    const submitErrorEl = document.getElementById('checkout-submit-error');
    const placeOrderBtn = document.getElementById('checkout-place-order');

    let cartItems = [];
    let addresses = [];
    let selectedAddressId = null;
    let appliedCoupon = null;
    let selectedPaymentMethod = 'Card';

    const showBlockingState = (message) => {
        layoutEl?.classList.add('hidden');
        if (!blockingAlert) return;

        blockingAlert.className = 'alert alert-warning inline-error-box';
        blockingAlert.replaceChildren();

        const msgSpan = document.createElement('span');
        msgSpan.textContent = message;

        const backLink = document.createElement('a');
        backLink.href = ROUTES.CART;
        backLink.className = 'btn btn-primary btn-sm';
        backLink.textContent = 'Return to Cart';

        blockingAlert.append(msgSpan, backLink);
    };

    const renderSummary = () => {
        if (miniItemsEl) {
            miniItemsEl.replaceChildren();
            for (const item of cartItems) {
                const row = document.createElement('div');
                row.className = 'checkout-mini-item';
                const left = document.createElement('span');
                left.textContent = `${item.quantity}\u00D7 ${item.productName}`;
                const right = document.createElement('span');
                const lineCents = Math.round((Number(item.unitPrice) || 0) * 100) * item.quantity;
                right.textContent = formatCurrency(lineCents / 100);
                row.append(left, right);
                miniItemsEl.appendChild(row);
            }
        }

        const totals = calculateOrderTotals(cartItems, appliedCoupon?.discountAmount ?? 0);
        if (subtotalEl) subtotalEl.textContent = formatCurrency(totals.subtotal);
        if (totalEl) totalEl.textContent = formatCurrency(totals.totalAmount);

        if (appliedCoupon && totals.discountAmount > 0) {
            discountRowEl?.classList.remove('hidden');
            if (discountLabelEl) discountLabelEl.textContent = `Discount (${appliedCoupon.code})`;
            if (discountEl) discountEl.textContent = `-${formatCurrency(totals.discountAmount)}`;
        } else {
            discountRowEl?.classList.add('hidden');
        }
    };

    const renderAddresses = () => {
        if (!addressesGrid) return;
        addressesGrid.replaceChildren();

        if (addresses.length === 0) {
            const empty = document.createElement('div');
            empty.className = 'alert alert-info';
            empty.style.gridColumn = '1 / -1';
            empty.textContent = 'No saved shipping addresses yet. Use "Add New Address" to add one.';
            addressesGrid.appendChild(empty);
            return;
        }

        for (const addr of addresses) {
            const isSelected = addr.addressId === selectedAddressId;
            const label = document.createElement('label');
            label.className = isSelected ? 'selectable-card is-selected' : 'selectable-card';

            const radio = document.createElement('input');
            radio.type = 'radio';
            radio.name = 'shippingAddressId';
            radio.value = String(addr.addressId);
            radio.checked = isSelected;
            radio.addEventListener('change', () => {
                selectedAddressId = addr.addressId;
                renderAddresses();
            });

            const body = document.createElement('div');
            body.className = 'selectable-card-body';

            const titleRow = document.createElement('div');
            titleRow.className = 'flex';
            const title = document.createElement('span');
            title.className = 'selectable-card-title';
            title.textContent = addr.label || 'Shipping Address';
            titleRow.appendChild(title);

            if (addr.isDefault) {
                const badge = document.createElement('span');
                badge.className = 'badge badge-success';
                badge.textContent = 'Default';
                titleRow.appendChild(badge);
            }

            const streetLine = document.createElement('span');
            streetLine.textContent = `${addr.street}, ${addr.city}`;
            const phoneLine = document.createElement('span');
            phoneLine.textContent = addr.phone;

            body.append(titleRow, streetLine);
            if (addr.buildingDetails) {
                const bldg = document.createElement('span');
                bldg.textContent = addr.buildingDetails;
                body.appendChild(bldg);
            }
            body.appendChild(phoneLine);

            label.append(radio, body);
            addressesGrid.appendChild(label);
        }
    };

    const showCouponFeedback = (message, isSuccess) => {
        if (!couponFeedback) return;
        couponFeedback.className = isSuccess ? 'text-sm' : 'text-sm';
        couponFeedback.style.color = isSuccess ? 'var(--color-success-text)' : 'var(--color-danger)';
        couponFeedback.textContent = message;
        couponFeedback.classList.remove('hidden');
    };

    // Initial parallel load
    try {
        const [items, savedAddresses] = await Promise.all([getItemsDetails(), getAddresses()]);
        cartItems = Array.isArray(items) ? items : [];
        addresses = Array.isArray(savedAddresses) ? savedAddresses : [];
    } catch (err) {
        showBlockingState(formatApiErrorMessage(err, 'Unable to load checkout information.'));
        return;
    }

    const totals = calculateCartTotals(cartItems);
    updateCartBadge(totals.itemCount);

    if (!canProceedToCheckout(cartItems)) {
        const msg =
            cartItems.length === 0
                ? 'Your shopping cart is empty. Add items before checking out.'
                : hasUnavailableItems(cartItems)
                    ? 'Your cart contains unavailable items. Please remove them in your cart before checking out.'
                    : 'Unable to proceed to checkout.';
        showBlockingState(msg);
        return;
    }

    selectedAddressId = selectDefaultAddressId(addresses);
    if (addresses.length === 0) {
        inlineAddrCard?.classList.remove('hidden');
    }
    renderAddresses();
    renderSummary();

    // Inline Address Creation
    newAddrToggleBtn?.addEventListener('click', () => {
        inlineAddrCard?.classList.toggle('hidden');
    });

    inlineAddrCancel?.addEventListener('click', () => {
        inlineAddrCard?.classList.add('hidden');
        inlineAddrForm?.reset();
        inlineAddrAlert?.classList.add('hidden');
    });

    inlineAddrForm?.addEventListener('submit', async (event) => {
        event.preventDefault();
        inlineAddrAlert?.classList.add('hidden');

        const validation = validateAddressForm({
            label: document.getElementById('chk-addr-label')?.value ?? '',
            phone: document.getElementById('chk-addr-phone')?.value ?? '',
            city: document.getElementById('chk-addr-city')?.value ?? '',
            street: document.getElementById('chk-addr-street')?.value ?? '',
            buildingDetails: document.getElementById('chk-addr-building')?.value ?? '',
            isDefault: addresses.length === 0
        });

        if (!validation.isValid) {
            const firstErr = Object.values(validation.errors)[0];
            if (inlineAddrAlert) {
                inlineAddrAlert.textContent = firstErr;
                inlineAddrAlert.classList.remove('hidden');
            }
            return;
        }

        setButtonLoading(inlineAddrSaveBtn, true, 'Saving...');
        try {
            const created = await createAddress(validation.payload);
            const refreshed = await getAddresses();
            addresses = Array.isArray(refreshed) ? refreshed : [];
            selectedAddressId = created?.addressId ?? selectDefaultAddressId(addresses);
            inlineAddrCard?.classList.add('hidden');
            inlineAddrForm.reset();
            renderAddresses();
            showToast('Address added and selected.', 'success');
        } catch (err) {
            if (inlineAddrAlert) {
                inlineAddrAlert.textContent = formatApiErrorMessage(err, 'Unable to save address.');
                inlineAddrAlert.classList.remove('hidden');
            }
        } finally {
            setButtonLoading(inlineAddrSaveBtn, false);
        }
    });

    // Coupon Validation & Removal
    couponApplyBtn?.addEventListener('click', async () => {
        const code = (couponInput?.value ?? '').trim();
        if (!code) {
            showCouponFeedback('Please enter a coupon code.', false);
            return;
        }

        const currentTotals = calculateCartTotals(cartItems);
        setButtonLoading(couponApplyBtn, true, 'Applying...');
        try {
            const res = await validateCoupon({ code, orderAmount: currentTotals.subtotal });
            if (res?.isValid) {
                appliedCoupon = {
                    code,
                    discountAmount: Number(res.discountAmount) || 0
                };
                if (couponInput) couponInput.disabled = true;
                couponApplyBtn.classList.add('hidden');
                couponRemoveBtn?.classList.remove('hidden');
                showCouponFeedback(
                    res.message || `Coupon applied! Saved ${formatCurrency(appliedCoupon.discountAmount)}.`,
                    true
                );
                renderSummary();
            } else {
                appliedCoupon = null;
                showCouponFeedback(res?.message || 'Coupon is invalid or cannot be applied.', false);
                renderSummary();
            }
        } catch (err) {
            appliedCoupon = null;
            showCouponFeedback(formatApiErrorMessage(err, 'Unable to validate coupon.'), false);
            renderSummary();
        } finally {
            setButtonLoading(couponApplyBtn, false);
        }
    });

    couponRemoveBtn?.addEventListener('click', () => {
        appliedCoupon = null;
        if (couponInput) {
            couponInput.value = '';
            couponInput.disabled = false;
        }
        couponRemoveBtn.classList.add('hidden');
        couponApplyBtn?.classList.remove('hidden');
        couponFeedback?.classList.add('hidden');
        renderSummary();
    });

    // Payment Method Radio Cards
    for (const radio of paymentRadios) {
        radio.addEventListener('change', () => {
            selectedPaymentMethod = radio.value;
            pmCardLabel?.classList.toggle('is-selected', selectedPaymentMethod === 'Card');
            pmCodLabel?.classList.toggle('is-selected', selectedPaymentMethod === 'CashOnDelivery');
        });
    }

    // Place Order Submission
    placeOrderBtn?.addEventListener('click', async () => {
        submitErrorEl?.classList.add('hidden');

        let payload;
        try {
            payload = buildCreateOrderPayload({
                addressId: selectedAddressId,
                couponCode: appliedCoupon?.code ?? null,
                paymentMethod: selectedPaymentMethod
            });
        } catch (validationErr) {
            if (submitErrorEl) {
                submitErrorEl.textContent = validationErr.message;
                submitErrorEl.classList.remove('hidden');
            }
            return;
        }

        setButtonLoading(placeOrderBtn, true, 'Placing order...');
        try {
            const order = await createOrder(payload);
            updateCartBadge(0);
            refreshNavbarCartCount();

            if (payload.paymentMethod === 'Card') {
                try {
                    const paymentSession = await initiateForOrder(order.orderId, { provider: 'Simulator' });
                    try {
                        globalThis.sessionStorage?.setItem(
                            `ecommerce_last_payment_${order.orderId}`,
                            JSON.stringify(paymentSession)
                        );
                    } catch {
                        // Ignore sessionStorage errors
                    }
                    showToast('Order placed! Payment session initiated.', 'success');
                    window.location.href = `${ROUTES.ORDER_DETAILS}?id=${encodeURIComponent(String(order.orderId))}&created=1`;
                } catch {
                    showToast(
                        'Order created, but payment session failed to start. You can retry payment on Order Details.',
                        'warning'
                    );
                    window.location.href = `${ROUTES.ORDER_DETAILS}?id=${encodeURIComponent(String(order.orderId))}&paymentError=1`;
                }
            } else {
                showToast('Order placed successfully!', 'success');
                window.location.href = `${ROUTES.ORDER_DETAILS}?id=${encodeURIComponent(String(order.orderId))}&created=1`;
            }
        } catch (err) {
            const msg = formatApiErrorMessage(err, 'Unable to place order.');
            if (submitErrorEl) {
                submitErrorEl.textContent = msg;
                submitErrorEl.classList.remove('hidden');
            }
            showApiError(err, 'Unable to place order.');
        } finally {
            setButtonLoading(placeOrderBtn, false);
        }
    });
}

if (typeof document !== 'undefined') {
    initCheckoutPage();
}
