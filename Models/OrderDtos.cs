using System.ComponentModel.DataAnnotations;

namespace GunSlop.Models;

public class CheckoutRequest
{
    [Required, StringLength(100)] public string ShippingName { get; set; } = "";
    [Required, StringLength(200)] public string ShippingAddress { get; set; } = "";
    [Required, StringLength(100)] public string ShippingCity { get; set; } = "";
    [Required, StringLength(56)] public string ShippingCountry { get; set; } = "";

    /// <summary>The buyer confirms that he or she holds a valid licence (needed when the cart has licensed items).</summary>
    public bool LicenceConfirmed { get; set; }
}

public class PayRequest
{
    /// <summary>Sandbox card number. It is only compared with the two test numbers and is never stored.</summary>
    [Required, StringLength(32)] public string CardNumber { get; set; } = "";
}

public record OrderItemDto(int ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineTotal);

public record OrderDto(
    int Id, string Status, decimal Total, DateTime CreatedAt,
    string ShippingName, string ShippingAddress, string ShippingCity, string ShippingCountry,
    bool LicenceConfirmed, IReadOnlyList<OrderItemDto> Items);
