using GunSlop.Data;
using GunSlop.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Controllers;

/// <summary>
/// Admin only. The role is checked on the server for every endpoint (a normal user gets 403, no token gets 401).
/// </summary>
[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/products")]
public class AdminProductsController : ControllerBase
{
    private readonly AppDbContext _db;
    public AdminProductsController(AppDbContext db) => _db = db;

    // GET /api/admin/products   (all products, also hidden ones, with their stock)
    [HttpGet]
    public async Task<ActionResult<List<AdminProductDto>>> List()
    {
        var items = await _db.Products.AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new AdminProductDto(p.Id, p.Name, p.Brand ?? "", p.Category.Name,
                p.PriceCents / 100m, p.StockQuantity, p.IsActive))
            .ToListAsync();
        return Ok(items);
    }

    // PUT /api/admin/products/5/stock   { "quantity": 20 }
    [HttpPut("{id:int}/stock")]
    public async Task<ActionResult<AdminProductDto>> SetStock(int id, [FromBody] SetStockRequest req)
    {
        var p = await _db.Products.Include(x => x.Category).FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound(new { message = "Product not found." });

        p.StockQuantity = req.Quantity;
        await _db.SaveChangesAsync();
        return Ok(new AdminProductDto(p.Id, p.Name, p.Brand ?? "", p.Category.Name,
            p.PriceCents / 100m, p.StockQuantity, p.IsActive));
    }
}
