using System.ComponentModel.DataAnnotations;

namespace GunSlop.Models;

/// <summary>Stock at or below this number is shown as LOW.</summary>
public static class StockRules { public const int LowThreshold = 5; }

// ---------- products ----------
public record AdminProductDto(
    int Id, string Name, string Brand, string Category, int CategoryId, string? Caliber, string Description,
    string? ImageUrl, decimal Price, int StockQuantity, bool IsActive, bool RequiresLicence);

public class ProductEditRequest : IValidatableObject
{
    [Required, StringLength(150)] public string Name { get; set; } = "";
    [StringLength(80)] public string? Brand { get; set; }
    [StringLength(40)] public string? Caliber { get; set; }
    [StringLength(2000)] public string? Description { get; set; }
    [StringLength(500)] public string? ImageUrl { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Please choose a category.")] public int CategoryId { get; set; }
    [Range(0, 1000000, ErrorMessage = "The price must be between 0 and 1000000.")] public decimal Price { get; set; }
    /// <summary>Only used when a product is created; afterwards stock changes go through the stock endpoints (so they are logged).</summary>
    [Range(0, 100000, ErrorMessage = "Stock must be between 0 and 100000.")] public int StockQuantity { get; set; }
    public bool RequiresLicence { get; set; }
    public bool IsActive { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext ctx)
    {
        var url = ImageUrl?.Trim();
        if (!string.IsNullOrEmpty(url) &&
            !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
              url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
              (url.StartsWith("/") && !url.StartsWith("//"))))
            yield return new ValidationResult("The image address must start with https://, http:// or /.", new[] { nameof(ImageUrl) });
    }
}

public class AdjustStockRequest
{
    [Range(-100000, 100000, ErrorMessage = "The change must be between -100000 and 100000.")]
    public int Delta { get; set; }
    [StringLength(200)] public string? Reason { get; set; }
}

// ---------- stock log ----------
public record StockMovementDto(
    int Id, int ProductId, string ProductName, int Delta, int NewQuantity, string Reason,
    string? ByUser, int? OrderId, DateTime CreatedAt);

// ---------- orders ----------
public record AdminOrderDto(
    int Id, string Status, decimal Total, DateTime CreatedAt,
    int UserId, string CustomerName, string CustomerEmail, string? CustomerLicence,
    string ShippingName, string ShippingAddress, string ShippingCity, string ShippingCountry,
    bool LicenceConfirmed, string PaymentStatus, IReadOnlyList<OrderItemDto> Items);

// ---------- dashboard ----------
public record LowStockDto(int Id, string Name, int StockQuantity);

public record DashboardDto(
    int ProductCount, int ActiveProductCount, int LowStockCount, int OutOfStockCount, int LowThreshold,
    Dictionary<string, int> OrdersByStatus, decimal Revenue, int UnitsSold,
    IReadOnlyList<LowStockDto> LowStock, IReadOnlyList<AdminOrderDto> RecentOrders);
