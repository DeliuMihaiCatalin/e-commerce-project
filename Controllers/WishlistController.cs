using System.Security.Claims;
using GunSlop.Data;
using GunSlop.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Controllers;

public record WishlistItemDto(
    int ProductId, string Name, string Brand, string Category, string? Caliber, decimal Price,
    string? ImageUrl, int StockQuantity, bool InStock, bool RequiresLicence, DateTime AddedAt);

/// <summary>
/// Wishlist of the logged-in user (one row per product in WishlistItems).
/// Like the cart, the user id always comes from the JWT, so nobody can read or change another user's wishlist.
/// Adding and removing are idempotent: doing it twice gives the same result and no error.
/// </summary>
[Authorize]
[ApiController]
[Route("api/wishlist")]
public class WishlistController : ControllerBase
{
    private const int MaxItems = 200;

    private readonly AppDbContext _db;
    public WishlistController(AppDbContext db) => _db = db;

    private int UserId() => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // GET /api/wishlist   (newest first; products an admin has hidden are not shown)
    [HttpGet]
    public async Task<ActionResult<List<WishlistItemDto>>> List()
    {
        var userId = UserId();
        var items = await _db.WishlistItems.AsNoTracking()
            .Where(w => w.UserId == userId && w.Product.IsActive)
            .OrderByDescending(w => w.AddedAt).ThenByDescending(w => w.Id)
            .Select(w => new WishlistItemDto(
                w.ProductId, w.Product.Name, w.Product.Brand ?? "", w.Product.Category.Name, w.Product.Caliber,
                w.Product.PriceCents / 100m, w.Product.ImageUrl, w.Product.StockQuantity,
                w.Product.StockQuantity > 0, w.Product.RequiresLicence, w.AddedAt))
            .ToListAsync();
        return Ok(items);
    }

    // PUT /api/wishlist/5   (add; already in the list = fine)
    [HttpPut("{productId:int}")]
    public async Task<IActionResult> Add(int productId)
    {
        var userId = UserId();
        if (!await _db.Products.AnyAsync(p => p.Id == productId && p.IsActive))
            return NotFound(new { message = "Product not found." });

        if (!await _db.WishlistItems.AnyAsync(w => w.UserId == userId && w.ProductId == productId)
            && await _db.WishlistItems.CountAsync(w => w.UserId == userId) >= MaxItems)
            return BadRequest(new { message = $"Your wishlist is full ({MaxItems} products). Remove something first." });

        // INSERT OR IGNORE: two quick clicks cannot create a duplicate row (unique index on user + product).
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT OR IGNORE INTO WishlistItems (UserId, ProductId) VALUES ({userId}, {productId})");
        return NoContent();
    }

    // DELETE /api/wishlist/5   (remove; not in the list = fine)
    [HttpDelete("{productId:int}")]
    public async Task<IActionResult> Remove(int productId)
    {
        var userId = UserId();
        await _db.WishlistItems.Where(w => w.UserId == userId && w.ProductId == productId).ExecuteDeleteAsync();
        return NoContent();
    }
}
