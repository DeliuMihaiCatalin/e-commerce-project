using GunSlop.Data;
using GunSlop.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Controllers;

/// <summary>
/// Admin only: orders, stock log and dashboard.
/// Order flow: Pending -> (customer pays) Paid -> (admin ships) Shipped. A Pending order can be Cancelled.
/// A Paid order cannot be cancelled here because refunds are not part of the sandbox payment.
/// Status changes are single conditional UPDATEs, so two clicks (or a click and a payment at the same moment)
/// can never skip a step.
/// </summary>
[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin")]
public class AdminOrdersController : ControllerBase
{
    private readonly AppDbContext _db;
    public AdminOrdersController(AppDbContext db) => _db = db;

    private IQueryable<Order> OrdersFull() =>
        _db.Orders.AsNoTracking().Include(o => o.User).Include(o => o.Payments)
            .Include(o => o.Items).ThenInclude(i => i.Product);

    private static AdminOrderDto ToDto(Order o) => new(
        o.Id, o.Status.ToString(), o.TotalCents / 100m, o.CreatedAt,
        o.UserId, o.User.FullName, o.User.Email, o.User.LicenceNumber,
        o.ShippingName, o.ShippingAddress, o.ShippingCity, o.ShippingCountry, o.LicenceConfirmed,
        o.Payments.OrderByDescending(p => p.Id).Select(p => p.Status.ToString()).FirstOrDefault() ?? "None",
        o.Items.Select(i => new OrderItemDto(
            i.ProductId, i.Product.Name, i.Quantity, i.UnitPriceCents / 100m,
            (long)i.UnitPriceCents * i.Quantity / 100m)).ToList());

    // GET /api/admin/orders?status=Paid
    [HttpGet("orders")]
    public async Task<ActionResult<List<AdminOrderDto>>> List([FromQuery] string? status)
    {
        var q = OrdersFull();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status, true, out var st))
                return BadRequest(new { message = "Unknown status." });
            q = q.Where(o => o.Status == st);
        }
        var orders = await q.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).Take(500).ToListAsync();
        return Ok(orders.Select(ToDto).ToList());
    }

    // POST /api/admin/orders/5/ship    Paid -> Shipped
    [HttpPost("orders/{id:int}/ship")]
    public Task<ActionResult<AdminOrderDto>> Ship(int id) => Move(id, OrderStatus.Paid, OrderStatus.Shipped,
        "Only a paid order can be shipped.");

    // POST /api/admin/orders/5/cancel  Pending -> Cancelled
    [HttpPost("orders/{id:int}/cancel")]
    public Task<ActionResult<AdminOrderDto>> Cancel(int id) => Move(id, OrderStatus.Pending, OrderStatus.Cancelled,
        "Only an unpaid (Pending) order can be cancelled.");

    private async Task<ActionResult<AdminOrderDto>> Move(int id, OrderStatus from, OrderStatus to, string conflictMessage)
    {
        var changed = await _db.Orders.Where(o => o.Id == id && o.Status == from)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, to));
        if (changed == 0)
            return await _db.Orders.AnyAsync(o => o.Id == id)
                ? Conflict(new { message = conflictMessage })
                : NotFound(new { message = "Order not found." });

        return Ok(ToDto(await OrdersFull().FirstAsync(o => o.Id == id)));
    }

    // GET /api/admin/stock-movements?productId=3&take=100
    [HttpGet("stock-movements")]
    public async Task<ActionResult<List<StockMovementDto>>> Movements([FromQuery] int? productId, [FromQuery] int take = 100)
    {
        take = Math.Clamp(take, 1, 500);
        var q = _db.StockMovements.AsNoTracking().Include(m => m.Product).AsQueryable();
        if (productId.HasValue) q = q.Where(m => m.ProductId == productId.Value);
        var rows = await q.OrderByDescending(m => m.Id).Take(take).ToListAsync();

        var adminIds = rows.Where(r => r.UserId.HasValue).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => adminIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName);

        return Ok(rows.Select(m => new StockMovementDto(
            m.Id, m.ProductId, m.Product.Name, m.Delta, m.NewQuantity, m.Reason,
            m.UserId.HasValue ? names.GetValueOrDefault(m.UserId.Value, "admin #" + m.UserId) : "system",
            m.OrderId, m.CreatedAt)).ToList());
    }

    // GET /api/admin/dashboard
    [HttpGet("dashboard")]
    public async Task<ActionResult<DashboardDto>> Dashboard()
    {
        var low = StockRules.LowThreshold;
        var products = _db.Products.AsNoTracking();

        var byStatus = await _db.Orders.AsNoTracking().GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync();
        var statuses = Enum.GetValues<OrderStatus>().ToDictionary(s => s.ToString(),
            s => byStatus.FirstOrDefault(x => x.Status == s)?.Count ?? 0);

        long revenueCents = await _db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.Shipped)
            .SumAsync(o => (long)o.TotalCents);
        int units = await _db.OrderItems.AsNoTracking()
            .Where(i => i.Order.Status == OrderStatus.Paid || i.Order.Status == OrderStatus.Shipped)
            .SumAsync(i => i.Quantity);

        var lowStock = await products.Where(p => p.IsActive && p.StockQuantity <= low)
            .OrderBy(p => p.StockQuantity).ThenBy(p => p.Name).Take(10)
            .Select(p => new LowStockDto(p.Id, p.Name, p.StockQuantity)).ToListAsync();
        var recent = await OrdersFull().OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).Take(5).ToListAsync();

        return Ok(new DashboardDto(
            await products.CountAsync(),
            await products.CountAsync(p => p.IsActive),
            await products.CountAsync(p => p.IsActive && p.StockQuantity > 0 && p.StockQuantity <= low),
            await products.CountAsync(p => p.IsActive && p.StockQuantity == 0),
            low, statuses, revenueCents / 100m, units, lowStock, recent.Select(ToDto).ToList()));
    }
}
