using System.Security.Claims;
using System.Text.Json.Serialization;
using GunSlop.Data;
using GunSlop.Security;
using GunSlop.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// ---------- Hardening ----------
// JSON requests are small: refuse bodies above 100 KB, and do not announce the server software.
builder.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = 100 * 1024;
    o.AddServerHeader = false;
});

// Outside development the token signing key MUST come from configuration (environment variable Jwt__Key, 32+ characters).
// In development a random key is made at every start, so nothing secret is ever stored in the repository.
if (!builder.Environment.IsDevelopment() &&
    (builder.Configuration["Jwt:Key"] is not { Length: >= 32 }))
    throw new InvalidOperationException("Set the environment variable Jwt__Key (at least 32 characters) before running outside Development.");

builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=gunslop.db"));

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ---------- Authentication: JWT bearer (A3) ----------
var tokenService = new TokenService(TokenService.CreateKey(builder.Configuration["Jwt:Key"]));
builder.Services.AddSingleton(tokenService);
builder.Services.AddScoped<StockService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;   // keep the claim names exactly as TokenService writes them
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = TokenService.Issuer,
            ValidateAudience = true, ValidAudience = TokenService.Audience,
            ValidateIssuerSigningKey = true, IssuerSigningKey = tokenService.Key,
            ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = ClaimTypes.NameIdentifier,
            RoleClaimType = ClaimTypes.Role
        };
    });
builder.Services.AddAuthorization();

// ---------- Brute-force protection ----------
// Layer 1: at most 10 login / register requests per minute from one IP address (429 after that).
// Layer 2: LoginThrottle locks one e-mail for 15 minutes after 5 wrong passwords (see Services/LoginThrottle.cs).
var authPerMinute = builder.Configuration.GetValue("Security:AuthRequestsPerMinute", 10);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (ctx, ct) =>
    {
        if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            ctx.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString();
        await ctx.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many requests. Please wait a minute and try again." }, ct);
    };
});

var app = builder.Build();

// Create the SQLite database and seed the catalog on first run.
using (var scope = app.Services.CreateScope())
{
    SeedData.Initialize(scope.ServiceProvider.GetRequiredService<AppDbContext>());
}

// ---------- HTTPS, errors, headers ----------
// Outside development (or with Security:ForceHttps=true, see the "GunSlop (https)" launch profile):
// HSTS tells browsers to use only https for this site, and plain http requests are redirected to https.
if (!app.Environment.IsDevelopment() || app.Configuration.GetValue("Security:ForceHttps", false))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// In production an unexpected error gives a short message, never a stack trace (the details go to the log).
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(errorApp => errorApp.Run(async ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await ctx.Response.WriteAsJsonAsync(new { message = "Something went wrong. Please try again." });
    }));
}

app.UseSecurityHeaders();

app.UseDefaultFiles();   // serves wwwroot/index.html at "/"
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
