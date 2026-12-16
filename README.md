# Gun Slop – Catalog, Search, Shopping Cart + User accounts (weeks 1–4)

ASP.NET Core 8 Web API + SQLite (EF Core) + plain HTML/CSS/JS frontend.

## Run
    dotnet restore
    dotnet run
Open the URL printed in the console (e.g. http://localhost:5000). Swagger: /swagger (Development).
The SQLite file `gunslop.db` is created and seeded automatically on first run.
(If you change the model later, delete gunslop.db to recreate it.)

## API
| Endpoint | Purpose |
|---|---|
| GET /api/products | list + search + filter + sort + paging |
| GET /api/products/{id} | product detail |
| GET /api/products/filters | categories, brands, calibers for dropdowns |

Query params: q, categoryId (a parent also matches its sub-categories), brand, caliber, minPrice, maxPrice, inStockOnly, sort (name|price_asc|price_desc|newest), page, pageSize

## Database (SQLite, created by EF Core from AppDbContext)
Tables: Users, Categories (tree), Products, CartItems, Orders, OrderItems, Payments, Reviews.
Models are in `Models/`, mapping and constraints in `Data/AppDbContext.cs`, sample data in `Data/SeedData.cs`.
**After changing a model, delete `gunslop.db` so it is recreated.**

## Cart API
The cart belongs to the logged-in user (CartItems.UserId). Every cart endpoint needs `Authorization: Bearer <token>`;
the user id is read from the token, never from the request.
| Endpoint | Purpose |
|---|---|
| GET /api/cart | current cart |
| POST /api/cart/items `{productId, quantity}` | add (checks stock) |
| PUT /api/cart/items/{productId} `{quantity}` | change quantity (0 = remove) |
| DELETE /api/cart/items/{productId} | remove a line |
| DELETE /api/cart | empty the cart |

## User accounts (week 4, A3)
| Endpoint | Purpose |
|---|---|
| POST /api/auth/register `{email, password, fullName, licenceNumber?, licenceCountry?}` | create a Customer account, returns a token |
| POST /api/auth/login `{email, password}` | check the password, returns `{token, expiresAt, user}` |
| GET /api/auth/me | profile of the logged-in user (needs the token) |

- Passwords are stored only as salted PBKDF2-SHA256 hashes (`Services/PasswordHasher.cs`).
- The JWT holds user id, e-mail and role (Customer or Admin) and is valid for 2 hours (`Services/TokenService.cs`).
- Register always creates a Customer; the Admin exists only in the seed data.
- No secret is stored in the repository. Without configuration a random signing key is made at every start (everybody logs
  in again after a restart). To keep a fixed key set an environment variable of at least 32 characters, e.g.
  `Jwt__Key=<long random text>` (PowerShell: `$env:Jwt__Key = "..."`).
- Demo accounts (seed): `customer@gunslop.test` / `Customer123!` and `admin@gunslop.test` / `Admin123!`.
  An older `gunslop.db` with placeholder hashes is repaired automatically on start.
- In the browser the token is kept in localStorage; the Login button opens the login / register dialog.

## Stock management (week 7, A7)
- `GET /api/admin/products` lists all products with their stock; `PUT /api/admin/products/{id}/stock {quantity}` sets it.
  Both are **Admin only** (`[Authorize(Roles = "Admin")]`, checked on the server: no token = 401, Customer = 403).
- Admin page: `/admin.html` (the **Admin** button in the header appears after logging in as `admin@gunslop.test`).
  Rows show OK / LOW (5 or fewer) / OUT; the quantity is edited and saved per product.
- `Services/StockService.cs`: `MarkPaidAndDecreaseStockAsync(orderId)` marks an order Paid and decreases the stock in
  ONE transaction. It is idempotent (a repeated Stripe webhook changes nothing) and never goes below zero
  (`StockQuantity >= qty` is checked in the same SQL statement, plus the CHECK constraint). The payment webhook (A6)
  will call it; until checkout exists nothing calls it yet.
- The cart already refuses out-of-stock products and quantities above the stock.

## Checkout (week 5/6, A5)
Two steps, both need the login token; the user id is read from the token.
| Endpoint | Purpose |
|---|---|
| POST /api/checkout `{shippingName, shippingAddress, shippingCity, shippingCountry, licenceConfirmed}` | turns the cart into a **Pending** order (prices copied into OrderItems) with a Pending Payment; the cart is kept |
| POST /api/orders/{id}/pay `{cardNumber}` | sandbox payment: order -> Paid and stock decreased in one transaction (`StockService`), payment Succeeded, cart emptied |
| GET /api/orders, GET /api/orders/{id} | the logged-in user's orders |

- Server re-checks stock, active products and the licence confirmation (needed when the cart has licensed items).
- A new checkout cancels the user's older unpaid order. A declined card leaves the order Pending.
- Sandbox card: only `4242 4242 4242 4242` succeeds, `4000 0000 0000 0002` is declined, any other number is refused,
  so a real card number is never accepted. Card data is not stored.
- With real Stripe, `/pay` is replaced by the `payment_intent.succeeded` webhook, which calls the same
  `StockService.MarkPaidAndDecreaseStockAsync`. `Payment.StripePaymentIntentId` already exists for that.

## Admin panel (`/admin.html`, Admin role only)
Tabs: **Dashboard** (revenue, units sold, orders by status, low / out of stock, latest orders), **Products** (create, edit,
hide / show, delete, stock), **Orders** (filter by status, details, ship / cancel), **Stock log**.
Every endpoint is `[Authorize(Roles = "Admin")]`: no token = 401, Customer = 403.
| Endpoint | Purpose |
|---|---|
| GET /api/admin/dashboard | numbers for the dashboard |
| GET /api/admin/products | all products (also hidden) |
| POST /api/admin/products | create a product (the starting stock is written to the stock log) |
| PUT /api/admin/products/{id} | change details (never the stock, so the log stays complete) |
| PUT /api/admin/products/{id}/active `{isActive}` | hide / show in the shop |
| DELETE /api/admin/products/{id} | delete; refused (409) when the product is in an order, hide it instead |
| POST /api/admin/products/{id}/stock/adjust `{delta, reason?}` | add / remove stock; never below zero; safe while orders are paid |
| PUT /api/admin/products/{id}/stock `{quantity, reason?}` | set the exact number |
| GET /api/admin/orders?status= , POST /api/admin/orders/{id}/ship , POST /api/admin/orders/{id}/cancel | order handling |
| GET /api/admin/stock-movements?productId=&take= | the stock log |

- Order flow: Pending -> Paid (customer) -> Shipped (admin). Only a Pending order can be cancelled; a Paid one cannot,
  because the sandbox payment has no refunds. Status changes are one conditional UPDATE each, so a double click or a
  click at the same moment as a payment cannot skip a step.
- **Stock log** (`StockMovements` table): every change is recorded with the change, the new quantity, a reason, who did it
  and the order number for sales. `StockService` writes the sale lines in the same transaction as the stock decrease.
- The `StockMovements` table is created automatically at start (`CREATE TABLE IF NOT EXISTS` in `SeedData`), so an
  existing `gunslop.db` keeps its data and does NOT need to be deleted.

## Brute-force protection (login / register)
Two layers, both answer **429 Too Many Requests** with a `message` and a `Retry-After` header:
1. **Per IP address** (`Program.cs`, ASP.NET rate limiter, policy `auth`): at most 10 requests per minute to
   `/api/auth/login` and `/api/auth/register`. Change it with `Security:AuthRequestsPerMinute` (env `Security__AuthRequestsPerMinute`).
2. **Per account** (`Services/LoginThrottle.cs`): 5 wrong passwords for the same e-mail within 15 minutes lock that e-mail
   for 15 minutes; during the lock even the right password is refused. A successful login resets the counter. Unknown
   e-mails are counted in the same way, so an attacker cannot learn which e-mails exist.
- Limits: the counters are in memory (a server restart clears them), and someone can lock a known e-mail for 15 minutes by
  typing wrong passwords on purpose (the usual trade-off of account lockout). Behind a reverse proxy the real client IP
  must be forwarded (`UseForwardedHeaders`), otherwise all users share one IP.

## Order history
Logged-in customers open **Account -> My orders**: all their orders, newest first, each one expandable (items with the
price paid at that time, total, status, shipping address). It uses `GET /api/orders`, which returns only the orders of the
user in the token. Admins see the orders of all customers in the admin panel (Orders tab, filter by status).

## Wishlist
The heart on every product (shop grid and product detail) saves it to the wishlist of the logged-in user; a click on a
filled heart removes it. The header shows a **Wishlist** button with the number of saved products and opens
`/wishlist.html`: all saved products (newest first) with price, stock, **ADD** (to the cart) and **Remove**.
| Endpoint | Purpose |
|---|---|
| GET /api/wishlist | the user's saved products (hidden products are left out) |
| PUT /api/wishlist/{productId} | add (already saved = fine, 404 for an unknown or hidden product, max 200 products) |
| DELETE /api/wishlist/{productId} | remove (not saved = fine) |
- Needs the login token; the user id comes from the token, so nobody can see or change another user's list.
- Table `WishlistItems` (unique per user + product, removed together with the user or the product). It is created
  automatically at start in an existing `gunslop.db`, no need to delete the database.

## Recommendations (bonus B2)
`GET /api/products/{id}/recommendations` (public) returns `{ similar: [...], boughtTogether: [...] }`, at most 4 each.
- **Similar products:** active products scored by same category (+3), same caliber (+3), same brand (+1) and a price within
  50% (+1); ties go to in-stock products, then the closest price.
- **Frequently bought together:** the products that appear most often in the same **Paid or Shipped** orders as this
  product. A new database has no paid orders yet, so this list stays empty (and is hidden) until customers have bought.
- Shown in the product detail dialog; clicking a recommendation opens that product. Nothing is stored: it is computed from
  `Products` and `OrderItems` on every request.

## Responsive design (A11)
Tested at 360 px (phone), 768 px (tablet) and 1280 px (laptop) on every page (shop, wishlist, admin) and every dialog
(product, cart, login/register, checkout, orders, admin forms). Nothing scrolls sideways at any of these widths.
- up to 900 px: compact header (search on its own row, category buttons in one swipeable row), filters in two columns;
- up to 600 px: two product cards per row, bigger touch targets, one-column forms, admin tables scroll inside the page;
- dialogs are never taller than the screen and scroll inside themselves.
All of it is in the last two blocks of `wwwroot/style.css`; no HTML or JavaScript changed.

## Security basics (week 10, A10)
See `SECURITY.md` for the OWASP Top 10 checklist. In short: HTTPS redirect and HSTS outside development (launch profile
"GunSlop (https)" to try it locally), security headers with a strict Content-Security-Policy, no-store API answers, request
size limit, no stack traces in production, login rate limit and lockout, security events in the log, and the token signing key
only from the environment variable `Jwt__Key` (required outside Development).
