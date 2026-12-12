using System.Security.Claims;
using System.Text;
using GunSlop.Models;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace GunSlop.Services;

/// <summary>Creates the JWT returned by login: user id, e-mail and role, valid for 2 hours.</summary>
public class TokenService
{
    public const string Issuer = "gunslop";
    public const string Audience = "gunslop-web";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);

    public SymmetricSecurityKey Key { get; }

    public TokenService(SymmetricSecurityKey key) => Key = key;

    /// <summary>
    /// Key from configuration (Jwt:Key, set it with the environment variable Jwt__Key; at least 32 characters).
    /// Nothing secret is stored in the repository: without a configured key a random key is created on every
    /// start, which is fine for development (everybody just has to log in again after a restart).
    /// </summary>
    public static SymmetricSecurityKey CreateKey(string? configured)
    {
        var bytes = !string.IsNullOrWhiteSpace(configured) && configured.Length >= 32
            ? Encoding.UTF8.GetBytes(configured)
            : System.Security.Cryptography.RandomNumberGenerator.GetBytes(48);
        return new SymmetricSecurityKey(bytes);
    }

    public (string Token, DateTime ExpiresAt) Create(User user)
    {
        var expires = DateTime.UtcNow.Add(Lifetime);
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Role, user.Role.ToString())
            }),
            Issuer = Issuer,
            Audience = Audience,
            Expires = expires,
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256)
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
