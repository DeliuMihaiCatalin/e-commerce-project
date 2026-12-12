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
