namespace GunSlop.Security;

/// <summary>
/// Adds browser security headers to every response (OWASP A05 Security Misconfiguration, A03 Injection/XSS).
/// </summary>
public static class SecurityHeaders
{
    // Content-Security-Policy: the browser only runs scripts from this site (no inline scripts, no eval), so an
    // injected &lt;script&gt; would not run. Styles: this site + Google Fonts. Images: this site, data: and https
    // (product pictures come from https addresses). The page can only call its own API, cannot be put in a frame
    // by another site and cannot be used as a form target elsewhere.
    public const string Csp =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' https://fonts.googleapis.com; " +
        "font-src https://fonts.gstatic.com; " +
        "img-src 'self' data: https:; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            ctx.Response.OnStarting(() =>
            {
                var h = ctx.Response.Headers;
                h["Content-Security-Policy"] = Csp;
                h["X-Content-Type-Options"] = "nosniff";                 // the browser must not guess file types
                h["X-Frame-Options"] = "DENY";                           // no clickjacking (old browsers)
                h["Referrer-Policy"] = "no-referrer";
                h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
                h["Cross-Origin-Opener-Policy"] = "same-origin";
                // answers of the API contain personal data (orders, cart, profile): never cache them
                if (ctx.Request.Path.StartsWithSegments("/api"))
                    h["Cache-Control"] = "no-store";
                return Task.CompletedTask;
            });
            await next();
        });
}
