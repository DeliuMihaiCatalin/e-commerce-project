using System.Security.Claims;
using GunSlop.Data;
using GunSlop.Models;
using GunSlop.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Controllers;

/// <summary>User accounts (A3): register, login and the current profile.</summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    // Hash of a random password, checked when the e-mail is unknown so that an unknown e-mail and a wrong
    // password take the same time and give the same answer.
    private static readonly string DummyHash = PasswordHasher.Hash(Guid.NewGuid().ToString());

    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly LoginThrottle _throttle;
    private readonly ILogger<AuthController> _log;

    public AuthController(AppDbContext db, TokenService tokens, LoginThrottle throttle, ILogger<AuthController> log)
    {
        _db = db;
        _tokens = tokens;
        _throttle = throttle;
        _log = log;
    }

    // POST /api/auth/register   -> always creates a Customer (an Admin can never be created here)
    [EnableRateLimiting("auth")]
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == email))
            return Conflict(new { message = "An account with this e-mail already exists." });

        var user = new User
        {
            Email = email,
            PasswordHash = PasswordHasher.Hash(req.Password),
            FullName = req.FullName.Trim(),
            Role = UserRole.Customer,
            LicenceNumber = Clean(req.LicenceNumber),
            LicenceCountry = Clean(req.LicenceCountry)
        };
        _db.Users.Add(user);

        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict(new { message = "An account with this e-mail already exists." }); }

        return Ok(ToResponse(user));
    }

    // POST /api/auth/login
    [EnableRateLimiting("auth")]   // per IP address, see Program.cs
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest req)
    {
        var email = req.Email.Trim().ToLowerInvariant();

        // Locked e-mail (too many wrong passwords): refuse before any password is checked.
        if (_throttle.IsLocked(email, out var wait))
        {
            var minutes = (int)Math.Ceiling(wait.TotalMinutes);
            _log.LogWarning("Security: login refused, account locked: {Email} from {Ip}", email, HttpContext.Connection.RemoteIpAddress);
            Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                message = $"Too many failed login attempts. Please try again in {minutes} minute{(minutes == 1 ? "" : "s")}."
            });
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);

        var ok = PasswordHasher.Verify(req.Password, user?.PasswordHash ?? DummyHash);
        if (user is null || !ok)
        {
            _throttle.RegisterFailure(email);      // unknown e-mails are counted too
            _log.LogWarning("Security: failed login for {Email} from {Ip}", email, HttpContext.Connection.RemoteIpAddress);
            return Unauthorized(new { message = "Invalid e-mail or password." });
        }

        _throttle.Reset(email);
        if (user.Role == UserRole.Admin)
            _log.LogInformation("Security: admin login {Email} from {Ip}", email, HttpContext.Connection.RemoteIpAddress);
        return Ok(ToResponse(user));
    }

    // GET /api/auth/me   (needs a valid token)
    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> Me()
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await _db.Users.FindAsync(id);
        if (user is null) return Unauthorized();
        return Ok(ToDto(user));
    }

    private AuthResponse ToResponse(User user)
    {
        var (token, expires) = _tokens.Create(user);
        return new AuthResponse(token, expires, ToDto(user));
    }

    private static UserDto ToDto(User u) =>
        new(u.Id, u.Email, u.FullName, u.Role.ToString(), u.LicenceNumber, u.LicenceCountry);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
