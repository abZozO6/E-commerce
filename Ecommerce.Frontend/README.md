# Ecommerce Frontend

Static HTML, CSS, and ES Module JavaScript frontend for the Ecommerce System.

## Serving Over HTTP

`Ecommerce.Frontend/` must be served as the web root over HTTP because it uses root-relative asset paths (`/css/...`, `/js/...`) and ES modules (`<script type="module">`).

> **Warning:** Do **not** open `.html` files directly using `file://` URLs. Root-relative paths will fail to resolve and browsers block ES module imports over the `file://` protocol due to CORS restrictions.

### Option 1: VS Code Live Server
1. Open the `Ecommerce.Frontend/` folder in VS Code (or configure Live Server's root to `Ecommerce.Frontend`).
2. Start Live Server so the site is served at `http://127.0.0.1:5500`.
3. Visit `http://127.0.0.1:5500/index.html`.

### Option 2: Python HTTP Server
Run from the repository root:

```bash
python -m http.server 5500 --directory Ecommerce.Frontend
```

Then open `http://127.0.0.1:5500` in your browser.

## API Configuration

Default API base URL settings live in [`js/config.js`](./js/config.js):
- `https://localhost:7272` (default HTTPS profile)
- `http://localhost:5000` (when running `Ecommerce.Api` with `--launch-profile http`)
