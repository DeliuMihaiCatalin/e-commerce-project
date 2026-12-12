using System.Security.Claims;
using GunSlop.Data;
using GunSlop.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Controllers;

/// <summary>
/// Admin only: product management and stock. The role is checked on the server for every endpoint
/// (a normal user gets 403, no token gets 401). Every change of the stock is written to the stock log.
/// </summary>
[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/products")]
public class AdminProductsController : ControllerBase
{
    private readonly AppDbContext _db;
    public AdminProductsController(AppDbContext db) => _db = db;

    private int AdminId() => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static AdminProductDto ToDto(Product p) => new(
        p.Id, p.Name, p.Brand ?? "", p.Category.Name, p.CategoryId, p.Caliber, p.Description ?? "",
        p.ImageUrl, p.PriceCents / 100m, p.StockQuantity, p.IsActive, p.RequiresLicence);

    private async Task<AdminProductDto?> LoadDto(int id)
    {
        var p = await _db.Products.AsNoTracking().Include(x => x.Category).FirstOrDefaultAsync(x => x.Id == id);
        return p is null ? null : ToDto(p);
    }

    private Task LogMovement(int productId, int delta, string reason) =>
        _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO StockMovements (ProductId, Delta, NewQuantity, Reason, UserId) SELECT Id, {delta}, StockQuantity, {reason}, {AdminId()} FROM Products WHERE Id = {productId}");

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // GET /api/admin/products   (all products, also hidden ones, with their stock)
    [HttpGet]
    public async Task<ActionResult<List<AdminProductDto>>> List()
    {
        var items = await _db.Products.AsNoTracking().Include(p => p.Category)
            .OrderBy(p => p.Name).ToListAsync();
        return Ok(items.Select(ToDto).ToList());
    }

    // POST /api/admin/products
    [HttpPost]
    public async Task<ActionResult<AdminProductDto>> Create([FromBody] ProductEditRequest req)
    {
        var name = req.Name.Trim();
        if (name.Length == 0) return BadRequest(new { message = "The name is required." });
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId))
            return BadRequest(new { message = "This category does not exist." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var p = new Product
        {
            CategoryId = req.CategoryId,
            Name = name,
            Brand = Clean(req.Brand),
            Caliber = Clean(req.Caliber),
            Description = Clean(req.Description),
            ImageUrl = Clean(req.ImageUrl),
            PriceCents = (int)Math.Round(req.Price * 100, MidpointRounding.AwayFromZero),
            StockQuantity = req.StockQuantity,
            RequiresLicence = req.RequiresLicence,
            IsActive = req.IsActive
        };
        _db.Products.Add(p);
        await _db.SaveChangesAsync();
        if (p.StockQuantity > 0) await LogMovement(p.Id, p.StockQuantity, "Initial stock");
        await tx.CommitAsync();

        return CreatedAtAction(nameof(List), await LoadDto(p.Id));
    }

    // PUT /api/admin/products/5   (details; the stock is NOT changed here, so the stock log stays complete)
    [HttpPut("{id:int}")]
    public async Task<ActionResult<AdminProductDto>> Update(int id, [FromBody] ProductEditRequest req)
    {
        var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound(new { message = "Product not found." });

        var name = req.Name.Trim();
        if (name.Length == 0) return BadRequest(new { message = "The name is required." });
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId))
            return BadRequest(new { message = "This category does not exist." });

        p.Name = name;
        p.Brand = Clean(req.Brand);
        p.Caliber = Clean(req.Caliber);
        p.Description = Clean(req.Description);
        p.ImageUrl = Clean(req.ImageUrl);
        p.CategoryId = req.CategoryId;
        p.PriceCents = (int)Math.Round(req.Price * 100, MidpointRounding.AwayFromZero);
        p.RequiresLicence = req.RequiresLicence;
        p.IsActive = req.IsActive;
        await _db.SaveChangesAsync();
        return Ok(await LoadDto(id));
    }

    // PUT /api/admin/products/5/active   { "isActive": false }   (hide / show in the shop)
    [HttpPut("{id:int}/active")]
    public async Task<ActionResult<AdminProductDto>> SetActive(int id, [FromBody] SetActiveRequest req)
    {
        var n = await _db.Products.Where(p => p.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, req.IsActive));
        if (n == 0) return NotFound(new { message = "Product not found." });
        return Ok(await LoadDto(id));
    }

    // DELETE /api/admin/products/5   (only a product that was never ordered; otherwise hide it)
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (!await _db.Products.AnyAsync(p => p.Id == id)) return NotFound(new { message = "Product not found." });
        if (await _db.OrderItems.AnyAsync(i => i.ProductId == id))
            return Conflict(new { message = "This product is part of existing orders and cannot be deleted. Hide it instead." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        await _db.CartItems.Where(c => c.ProductId == id).ExecuteDeleteAsync();   // remove it from carts first
        await _db.Products.Where(p => p.Id == id).ExecuteDeleteAsync();           // reviews and stock log cascade
        await tx.CommitAsync();
        return NoContent();
    }

    // PUT /api/admin/products/5/stock   { "quantity": 20, "reason": "Stock count" }   (set the exact number)
    [HttpPut("{id:int}/stock")]
    public async Task<ActionResult<AdminProductDto>> SetStock(int id, [FromBody] SetStockRequest req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var old = await _db.Products.Where(p => p.Id == id).Select(p => (int?)p.StockQuantity).FirstOrDefaultAsync();
        if (old is null) return NotFound(new { message = "Product not found." });

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Products SET StockQuantity = {req.Quantity} WHERE Id = {id}");
        var delta = req.Quantity - old.Value;
        if (delta != 0) await LogMovement(id, delta, Clean(req.Reason) ?? "Stock set by admin");
        await tx.CommitAsync();
        return Ok(await LoadDto(id));
    }

    // POST /api/admin/products/5/stock/adjust   { "delta": 10, "reason": "Delivery" }
    // Relative change, safe while orders are being paid (the database does the arithmetic, never below zero).
    [HttpPost("{id:int}/stock/adjust")]
    public async Task<ActionResult<AdminProductDto>> AdjustStock(int id, [FromBody] AdjustStockRequest req)
    {
        if (req.Delta == 0) return BadRequest(new { message = "The change cannot be 0." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Products SET StockQuantity = StockQuantity + {req.Delta} WHERE Id = {id} AND StockQuantity + {req.Delta} >= 0");
        if (changed == 0)
        {
            await tx.RollbackAsync();
            return await _db.Products.AnyAsync(p => p.Id == id)
                ? BadRequest(new { message = "The stock cannot go below zero." })
                : NotFound(new { message = "Product not found." });
        }
        await LogMovement(id, req.Delta, Clean(req.Reason) ?? (req.Delta > 0 ? "Stock added by admin" : "Stock removed by admin"));
        await tx.CommitAsync();
        return Ok(await LoadDto(id));
    }
}

public class SetActiveRequest { public bool IsActive { get; set; } }
