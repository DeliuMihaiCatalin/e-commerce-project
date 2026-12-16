# Gun Slop – security (week 10, A10)

Fictional school project; sandbox payments only. This page lists what is protected, where it is in the code and what is
still open. It follows the OWASP Top 10 (2021).

## Checklist

| OWASP | Risk | What Gun Slop does | Where |
|---|---|---|---|
| A01 | Broken access control | Every cart, wishlist, order and profile endpoint needs a valid token. The user id always comes from the token, never from the request, and every order query is filtered by that id (user A cannot read user B's order). All `/api/admin/*` endpoints are `[Authorize(Roles = "Admin")]`: no token = 401, Customer = 403. Register always creates a Customer. | `Controllers/*`, `AuthController.Register` |
| A02 | Cryptographic failures | Passwords: salted PBKDF2-SHA256, 210 000 rounds, constant-time compare, never stored in plain text. Tokens: HMAC-SHA256 signed JWT, 2 hours. HTTPS redirect and HSTS outside development. Signing key only from configuration (`Jwt__Key`), the app refuses to start without it outside development. No secret in the repository. | `Services/PasswordHasher.cs`, `TokenService.cs`, `Program.cs` |
| A03 | Injection (SQL, XSS) | SQL: Entity Framework with parameters only; the few raw statements use interpolated parameters or constant text. XSS: every value put into the page goes through `esc()`; toasts use `textContent`; a strict Content-Security-Policy (no inline scripts, no `eval`) blocks injected scripts even if one slipped through. Input is validated on the server (lengths, ranges, e-mail format, image URL must be http(s) or a local path). | `wwwroot/*.js`, `Security/SecurityHeaders.cs`, `Models/*Dtos.cs` |
| A04 | Insecure design | Prices and totals are calculated on the server from the database, never taken from the browser. Stock is checked at cart, at checkout and again at payment; the stock decrease and the Paid status happen in one transaction and cannot oversell or run twice (idempotent). A licence confirmation is required at checkout. | `OrdersController`, `Services/StockService.cs` |
| A05 | Security misconfiguration | Security headers on every response: CSP, `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, COOP. API answers are `no-store`. The server header is removed, request bodies are limited to 100 KB, and production errors show a short message without stack trace. No CORS: the site and API share one origin. | `Program.cs`, `Security/SecurityHeaders.cs` |
| A06 | Vulnerable components | Few packages (EF Core Sqlite, JwtBearer), all from NuGet. Check with `dotnet list package --vulnerable` and update before each release. No third-party JavaScript libraries; the only external resource is Google Fonts (CSS and fonts). | `GunSlop.csproj` |
| A07 | Identification and authentication failures | Login is limited to 10 requests per minute per IP and locks an e-mail for 15 minutes after 5 wrong passwords. The same message for unknown e-mail and wrong password, with the same response time. Passwords need 8+ characters. Tokens expire after 2 hours; an expired token logs the user out. | `Services/LoginThrottle.cs`, `Program.cs` |
| A08 | Software and data integrity | Tokens are signed and checked (issuer, audience, lifetime, signature). **Open:** the payment is a sandbox simulation; with real Stripe the webhook signature must be verified before an order is marked Paid. | `Program.cs` |
| A09 | Logging and monitoring | Failed logins, lockouts and admin logins are logged with e-mail and IP address (never passwords or tokens). Every stock change is stored in the stock log with the user and the reason. | `AuthController`, `StockMovements` table |
| A10 | Server-side request forgery | The server never fetches a URL given by a user; product image addresses are only written into the page and loaded by the browser. | n/a |

## Run it with HTTPS (optional)
Visual Studio: pick the launch profile **GunSlop (https)**. The first time run `dotnet dev-certs https --trust`.
Plain http is redirected to https in this profile. Production (`ASPNETCORE_ENVIRONMENT=Production`) always redirects and
sends HSTS, and needs `Jwt__Key` set to 32 or more random characters.

## Known limits (honest list)
- The token is kept in the browser's localStorage. A script running on the page could read it; the Content-Security-Policy
  and output escaping are the protection. (httpOnly cookies would need CSRF protection; not done.)
- The demo accounts (`customer@gunslop.test`, `admin@gunslop.test`) and their passwords are in the seed data and on the
  login dialog for the demo. Remove both before any real use.
- The lockout and rate-limit counters live in memory and reset when the server restarts; one server only.
- No two-factor login, no password reset by e-mail, no automated dependency scanning.
- Real Stripe payments (PaymentIntent and signed webhook) are not built.
