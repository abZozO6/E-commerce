/**
 * Global frontend configuration constants, storage keys, and root-relative routes.
 */

export const API_BASE_URL = 'https://localhost:7272'; // Use 'http://localhost:5000' when running the API with --launch-profile http
export const DEFAULT_PAGE_SIZE = 20;
export const MAX_PAGE_SIZE = 100;

export const STORAGE_KEYS = Object.freeze({
    TOKEN: 'ecommerce_auth_token',
    USER: 'ecommerce_auth_user'
});

export const ROUTES = Object.freeze({
    HOME: '/index.html',
    LOGIN: '/pages/login.html',
    REGISTER: '/pages/register.html',
    PRODUCTS: '/pages/products.html',
    PRODUCT_DETAILS: '/pages/product-details.html',
    CART: '/pages/cart.html',
    CHECKOUT: '/pages/checkout.html',
    ORDERS: '/pages/orders.html',
    ORDER_DETAILS: '/pages/order-details.html',
    PROFILE: '/pages/profile.html',
    ADMIN_DASHBOARD: '/pages/admin/dashboard.html',
    ADMIN_PRODUCTS: '/pages/admin/products.html',
    ADMIN_CATEGORIES_BRANDS: '/pages/admin/categories-brands.html',
    ADMIN_COUPONS: '/pages/admin/coupons.html',
    ADMIN_ORDERS: '/pages/admin/orders.html',
    ADMIN_PAYMENTS: '/pages/admin/payments.html',
    ADMIN_USERS: '/pages/admin/users.html'
});
