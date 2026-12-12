using System.Security.Claims;
using GunSlop.Data;
using GunSlop.Models;
using GunSlop.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Controllers;

/// <summary>
/// Checkout (A5/A6). Step 1: POST /api/checkout turns the cart into a Pending order (prices are copied, so later
/// price changes do not change the order). Step 2: POST /api/orders/{id}/pay pays it. The payment is a SANDBOX:
/// it accepts only the Stripe test card numbers, so a real card number can never be used. When real Stripe is
/// added, step 2 is replaced by the Stripe webhook, which calls the same StockService method.
/// The user id always comes from the JWT, so nobody can see or pay another user's order.
/// </summary>
[Authorize]
[ApiController]
[Route("api")]
public class OrdersController : ControllerBase
{
    private const string SuccessCard = "4242424242424242";
    private const string DeclinedCard = "4000000000000002";

    private readonly AppDbContext _db;
    private readonly StockService _stock;

    public OrdersController(AppDbContext db, StockService stock)
    {
        _db = db;
        _stock = stock;
    }

    private int UserId() => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private IQueryable<Order> OrdersWithItems() =>
        _db.Orders.AsNoTracking().Include(o => o.Items).ThenInclude(i => i.Product);

    // POST /api/checkout   -> creates a Pending order from the cart (the cart is kept until the payment succeeds)
    [HttpPost("checkout")]
    public async Task<ActionResult<OrderDto>> Checkout([FromBody] CheckoutRequest req)
    {
        var name = req.ShippingName.Trim();
        var address = req.ShippingAddress.Trim();
        var city = req.ShippingCity.Trim();
        var country = req.ShippingCountry.Trim();
        if (name.Length == 0 || address.Length == 0 || city.Length == 0 || country.Length == 0)
            return BadRequest(new { message = "Please fill in the shipping name, address, city and country." });

        var userId = UserId();
        var cart = await _db.CartItems.Include(i => i.Product)
            .Where(i => i.UserId == userId).OrderBy(i => i.Id).ToListAsync();
        if (cart.Count == 0) return BadRequest(new { message = "Your cart is empty." });

        // Re-check everything on the server: the cart may be old.
        foreach (var line in cart)
        {
            if (!line.Product.IsActive)
                return Conflict(new { message = $"{line.Product.Name} is no longer available. Please remove it from the cart." });
            if (line.Quantity > line.Product.StockQuantity)
                return Conflict(new { message = $"Only {line.Product.StockQuantity} of {line.Product.Name} in stock. Please change the quantity." });
        }

        var needsLicence = cart.Any(i => i.Product.RequiresLicence);
        if (needsLicence && !req.LicenceConfirmed)
            return BadRequest(new { message = "You must confirm that you hold a valid firearms licence." });

        var totalCents = cart.Sum(i => (long)i.Product.PriceCents * i.Quantity);
        if (totalCents > int.MaxValue) return BadRequest(new { message = "The order total is too large." });

        // An unpaid order from an earlier attempt is replaced by this one.
        var stale = await _db.Orders.Where(o => o.UserId == userId && o.Status == OrderStatus.Pending).ToListAsync();
        foreach (var s in stale) s.Status = OrderStatus.Cancelled;

        var order = new Order
        {
            UserId = userId,
            Status = OrderStatus.Pending,
            TotalCents = (int)totalCents,
            ShippingName = name,
            ShippingAddress = address,
            ShippingCity = city,
            ShippingCountry = country,
            LicenceConfirmed = needsLicence && req.LicenceConfirmed,
            Items = cart.Select(i => new OrderItem
            {
                ProductId = i.ProductId,
                Product = i.Product,
                Quantity = i.Quantity,
                UnitPriceCents = i.Product.PriceCents
            }).ToList()
        };
        order.Payments.Add(new Payment
        {
            AmountCents = order.TotalCents,
            StripePaymentIntentId = "sandbox_pi_" + Guid.NewGuid().ToString("N"),
            Status = PaymentStatus.Pending
        });

        _db.Orders.Add(order);
        await _db.SaveChangesAsync();
        return Ok(ToDto(order));
    }

    // POST /api/orders/5/pay   { "cardNumber": "4242 4242 4242 4242" }
    [HttpPost("orders/{id:int}/pay")]
    public async Task<ActionResult<OrderDto>> Pay(int id, [FromBody] PayRequest req)
    {
        var userId = UserId();
        var order = await OrdersWithItems().FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);
        if (order is null) return NotFound(new { message = "Order not found." });

        if (order.Status == OrderStatus.Paid) return Ok(ToDto(order));      // paying twice changes nothing
        if (order.Status != OrderStatus.Pending)
            return Conflict(new { message = "This order can no longer be paid." });

        var card = new string(req.CardNumber.Where(char.IsDigit).ToArray());
        if (card != SuccessCard && card != DeclinedCard)
            return BadRequest(new { message = "Sandbox payment: please use the test card 4242 4242 4242 4242." });

        var payment = await _db.Payments.Where(p => p.OrderId == id).OrderByDescending(p => p.Id).FirstAsync();

        if (card == DeclinedCard)
        {
            payment.Status = PaymentStatus.Failed;
            await _db.SaveChangesAsync();
            return BadRequest(new { message = "Your card was declined. The order is still open, try another card." });
        }

        // Order -> Paid and stock decrease happen in ONE transaction (see StockService).
        var outcome = await _stock.MarkPaidAndDecreaseStockAsync(id);

        if (outcome == StockOutcome.NotEnoughStock)
        {
            payment.Status = PaymentStatus.Failed;
            await _db.SaveChangesAsync();
            await _db.Orders.Where(o => o.Id == id && o.Status == OrderStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrderStatus.Cancelled));
            return Conflict(new { message = "Sorry, an item in your order just sold out. You were not charged. Please check your cart." });
        }

        if (outcome == StockOutcome.Paid)
        {
            payment.Status = PaymentStatus.Succeeded;
            await _db.CartItems.Where(c => c.UserId == userId).ExecuteDeleteAsync();
            await _db.SaveChangesAsync();
        }

        var fresh = await OrdersWithItems().FirstAsync(o => o.Id == id);
        return Ok(ToDto(fresh));
    }

    // GET /api/orders   (the logged-in user's orders, newest first)
    [HttpGet("orders")]
    public async Task<ActionResult<IReadOnlyList<OrderDto>>> List()
    {
        var userId = UserId();
        var orders = await OrdersWithItems().Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).ToListAsync();
        return Ok(orders.Select(ToDto).ToList());
    }

    // GET /api/orders/5
    [HttpGet("orders/{id:int}")]
    public async Task<ActionResult<OrderDto>> Get(int id)
    {
        var userId = UserId();
        var order = await OrdersWithItems().FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);
        return order is null ? NotFound(new { message = "Order not found." }) : Ok(ToDto(order));
    }

    private static OrderDto ToDto(Order o) => new(
        o.Id, o.Status.ToString(), o.TotalCents / 100m, o.CreatedAt,
        o.ShippingName, o.ShippingAddress, o.ShippingCity, o.ShippingCountry, o.LicenceConfirmed,
        o.Items.Select(i => new OrderItemDto(
            i.ProductId, i.Product.Name, i.Quantity,
            i.UnitPriceCents / 100m, (long)i.UnitPriceCents * i.Quantity / 100m)).ToList());
}
