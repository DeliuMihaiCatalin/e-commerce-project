using System.ComponentModel.DataAnnotations;

namespace GunSlop.Models;

public class RegisterRequest
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";

    [Required, StringLength(100, MinimumLength = 8, ErrorMessage = "The password must have at least 8 characters.")]
    public string Password { get; set; } = "";

    [Required, StringLength(100)]
    public string FullName { get; set; } = "";

    [StringLength(50)]
    public string? LicenceNumber { get; set; }

    [StringLength(56)]
    public string? LicenceCountry { get; set; }
}

public class LoginRequest
{
    [Required, StringLength(254)]
    public string Email { get; set; } = "";

    [Required, StringLength(100)]
    public string Password { get; set; } = "";
}

public record UserDto(int Id, string Email, string FullName, string Role, string? LicenceNumber, string? LicenceCountry);

public record AuthResponse(string Token, DateTime ExpiresAt, UserDto User);

// ---------- admin: stock (A7) ----------
public record AdminProductDto(int Id, string Name, string Brand, string Category, decimal Price, int StockQuantity, bool IsActive);

public class SetStockRequest
{
    [Range(0, 100000, ErrorMessage = "Stock must be between 0 and 100000.")]
    public int Quantity { get; set; }
}
