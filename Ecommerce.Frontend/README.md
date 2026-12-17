# Ecommerce Frontend

Static HTML5, CSS3, and Vanilla ES Module JavaScript storefront and admin dashboard for the ASP.NET Core 8.0 Ecommerce API.

---

## 1. Starting the Backend API

From the repository root:

```bash
# Default HTTPS profile (https://localhost:7272 — matches js/config.js)
dotnet dev-certs https --trust
dotnet run --project Ecommerce.Api --launch-profile https

# Or HTTP profile (http://localhost:5000 — update API_BASE_URL in js/config.js if using HTTP)
dotnet run --project Ecommerce.Api --launch-profile http
```

API base URL and pagination defaults are configured in [`js/config.js`](./js/config.js) (`API_BASE_URL = 'https://localhost:7272'`). Ensure `Cors:AllowedOrigins` in `Ecommerce.Api/appsettings.Development.json` includes `http://127.0.0.1:5500` and `http://localhost:5500`.

---

## 2. Serving the Frontend Over HTTP

`Ecommerce.Frontend/` **must** be served as the web root over HTTP because all pages use root-relative paths (`/css/...`, `/js/...`) and ES modules (`<script type="module">`). Do **not** open `.html` files directly over `file://`.

### Option 1: VS Code Live Server (Recommended on Windows)
1. Set `"liveServer.settings.root": "/Ecommerce.Frontend"` in workspace settings (or open `Ecommerce.Frontend/` directly in VS Code).
2. Click **Go Live** so the site is served at `http://127.0.0.1:5500`.
3. Open `http://127.0.0.1:5500/index.html`.

### Option 2: Python HTTP Server
Run from the repository root:

```bash
python -m http.server 5500 --bind 127.0.0.1 --directory Ecommerce.Frontend
```

> **Windows Note:** Ensure `.js` serves as `application/javascript` or `text/javascript` (if Python picks up `text/plain` from the Windows Registry, use VS Code Live Server or `npx serve` below).

### Option 3: `npx serve`
```bash
npx serve Ecommerce.Frontend -l 5500
```

---

## 3. Running Verification Tests

From the repository root:

```bash
# Frontend Unit, Security & UX Tests (Node built-in runner)
node --test Ecommerce.Frontend/tests/*.test.mjs

# Backend Isolated Test Suite (uses ephemeral LocalDB / in-memory; never touches live EcommerceDb)
dotnet build EcommerceSystem.sln
dotnet run --project Ecommerce.Tests --no-build -- --all-isolated
```

---

## 4. Page Map (17 Pages)

### Public & Customer Storefront
| Page | Route | Auth Guard | Controller |
| :--- | :--- | :--- | :--- |
| Home | `/index.html` | Public | `js/pages/home.js` |
| Catalog | `/pages/products.html` | Public | `js/pages/products.js` |
| Product Details & Reviews | `/pages/product-details.html` | Public (`Add to Cart` / `Review` require Auth) | `js/pages/product-details.js` |
| Login | `/pages/login.html` | Redirects if authenticated | `js/pages/login.js` |
| Register | `/pages/register.html` | Redirects if authenticated | `js/pages/register.js` |
| Shopping Cart | `/pages/cart.html` | Customer / Admin (`requireAuth`) | `js/pages/cart.js` |
| Checkout | `/pages/checkout.html` | Customer / Admin (`requireAuth`) | `js/pages/checkout.js` |
| My Orders | `/pages/orders.html` | Customer / Admin (`requireAuth`) | `js/pages/orders.js` |
| Order Details | `/pages/order-details.html` | Customer / Admin (`requireAuth`) | `js/pages/order-details.js` |
| Account Settings | `/pages/profile.html` | Customer / Admin (`requireAuth`) | `js/pages/profile.js` |

### Admin Panel (`requireAdmin`)
| Page | Route | Controller |
| :--- | :--- | :--- |
| Dashboard KPIs | `/pages/admin/dashboard.html` | `js/pages/admin/dashboard.js` |
| Products, Media & Inventory | `/pages/admin/products.html` | `js/pages/admin/products.js` |
| Categories & Brands | `/pages/admin/categories-brands.html` | `js/pages/admin/categories-brands.js` |
| Coupons | `/pages/admin/coupons.html` | `js/pages/admin/coupons.js` |
| Orders & Audit Trails | `/pages/admin/orders.html` | `js/pages/admin/orders.js` |
| Payments, COD & Refunds | `/pages/admin/payments.html` | `js/pages/admin/payments.js` |
| Users Directory | `/pages/admin/users.html` | `js/pages/admin/users.js` |
