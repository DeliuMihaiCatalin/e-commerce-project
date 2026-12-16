using GunSlop.Data;
using GunSlop.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductsController : ControllerBase
{
    private const int MaxPageSize = 50;
    private readonly AppDbContext _db;

    public ProductsController(AppDbContext db) => _db = db;

    // GET /api/products?q=falcon&categoryId=2&brand=Falcon%20Arms&caliber=9mm&caliber=.308
    //                  &minPrice=100&maxPrice=900&inStockOnly=true&sort=price_asc&page=1&pageSize=12
    [HttpGet]
    public async Task<ActionResult<PagedResult<ProductDto>>> Get([FromQuery] ProductQuery query)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);

        IQueryable<Product> products = _db.Products
            .AsNoTracking()
            .Include(p => p.Category)
            .Where(p => p.IsActive);

        // ---- basic search: every word must match name, brand, caliber or description ----
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var words = query.Q.Trim()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Take(8);

            foreach (var word in words)
            {
                var w = word; // capture
                products = products.Where(p =>
                    EF.Functions.Like(p.Name, $"%{w}%") ||
                    (p.Brand != null && EF.Functions.Like(p.Brand, $"%{w}%")) ||
                    (p.Caliber != null && EF.Functions.Like(p.Caliber, $"%{w}%")) ||
                    (p.Description != null && EF.Functions.Like(p.Description, $"%{w}%")));
            }
        }

        // ---- filters ----
        if (query.CategoryId.HasValue)
        {
            var cid = query.CategoryId.Value;   // a parent category also matches its children
            products = products.Where(p => p.CategoryId == cid || p.Category.ParentId == cid);
        }

        if (!string.IsNullOrWhiteSpace(query.Brand))
        {
            var brand = query.Brand.Trim();
            products = products.Where(p => p.Brand == brand);
        }

        if (query.Caliber is { Count: > 0 })
        {
            var calibers = query.Caliber
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .ToList();

            if (calibers.Count > 0)
                products = products.Where(p => calibers.Contains(p.Caliber ?? ""));
        }

        if (query.MinPrice.HasValue)
        {
            var min = (int)Math.Round(query.MinPrice.Value * 100);
            products = products.Where(p => p.PriceCents >= min);
        }

        if (query.MaxPrice.HasValue)
        {
            var max = (int)Math.Round(query.MaxPrice.Value * 100);
            products = products.Where(p => p.PriceCents <= max);
        }

        if (query.InStockOnly)
            products = products.Where(p => p.StockQuantity > 0);

        // ---- sorting ----
        products = query.Sort?.ToLowerInvariant() switch
        {
            "price_asc"  => products.OrderBy(p => p.PriceCents).ThenBy(p => p.Name),
            "price_desc" => products.OrderByDescending(p => p.PriceCents).ThenBy(p => p.Name),
            "newest"     => products.OrderByDescending(p => p.Id),
            _            => products.OrderBy(p => p.Name)
        };

        // ---- paging ----
        var total = await products.CountAsync();
        var rows = await products
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new PagedResult<ProductDto>(rows.Select(ToDto).ToList(), page, pageSize, total));
    }

    // GET /api/products/5
    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProductDto>> GetById(int id)
    {
        var product = await _db.Products.AsNoTracking()
            .Include(p => p.Category)
            .FirstOrDefaultAsync(p => p.Id == id && p.IsActive);
        return product is null ? NotFound() : Ok(ToDto(product));
    }

    // GET /api/products/5/recommendations   (B2)
    // Similar:         same category / caliber / brand and a close price (scored, best first).
    // BoughtTogether:  products found in the same PAID or SHIPPED orders as this product, most orders first.
    [HttpGet("{id:int}/recommendations")]
    public async Task<ActionResult<RecommendationsDto>> GetRecommendations(int id)
    {
        var product = await _db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id && p.IsActive);
        if (product is null) return NotFound();

        // ---- similar products ----
        var candidates = await _db.Products.AsNoTracking()
            .Include(p => p.Category)
            .Where(p => p.IsActive && p.Id != id &&
                        (p.CategoryId == product.CategoryId ||
                         (product.Caliber != null && p.Caliber == product.Caliber) ||
                         (product.Brand != null && p.Brand == product.Brand)))
            .ToListAsync();

        var similar = candidates
            .Select(p => new
            {
                Product = p,
                Score = (p.CategoryId == product.CategoryId ? 3 : 0)
                      + (product.Caliber != null && p.Caliber == product.Caliber ? 3 : 0)
                      + (product.Brand != null && p.Brand == product.Brand ? 1 : 0)
                      + (Math.Abs(p.PriceCents - product.PriceCents) <= product.PriceCents / 2 ? 1 : 0)
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Product.StockQuantity > 0)                       // in stock first
            .ThenBy(x => Math.Abs(x.Product.PriceCents - product.PriceCents))
            .ThenBy(x => x.Product.Id)
            .Take(4)
            .Select(x => ToDto(x.Product))
            .ToList();

        // ---- frequently bought together ----
        var orderIds = _db.OrderItems
            .Where(i => i.ProductId == id &&
                        (i.Order.Status == OrderStatus.Paid || i.Order.Status == OrderStatus.Shipped))
            .Select(i => i.OrderId);

        var together = await _db.OrderItems
            .Where(i => orderIds.Contains(i.OrderId) && i.ProductId != id && i.Product.IsActive)
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Orders = g.Count() })
            .OrderByDescending(x => x.Orders).ThenBy(x => x.ProductId)
            .Take(4)
            .ToListAsync();

        var ids = together.Select(t => t.ProductId).ToList();
        var byId = await _db.Products.AsNoTracking().Include(p => p.Category)
            .Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var boughtTogether = ids.Where(byId.ContainsKey).Select(i => ToDto(byId[i])).ToList();

        return Ok(new RecommendationsDto(similar, boughtTogether));
    }

    // GET /api/products/filters
    [HttpGet("filters")]
    public async Task<ActionResult<FilterOptions>> GetFilters()
    {
        var categories = await _db.Categories.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.ParentId))
            .ToListAsync();

        var brands = await _db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.Brand != null)
            .Select(p => p.Brand ?? "").Distinct().OrderBy(b => b).ToListAsync();

        var calibers = await _db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.Caliber != null)
            .Select(p => p.Caliber ?? "").Distinct().OrderBy(c => c).ToListAsync();

        return Ok(new FilterOptions(categories, brands, calibers));
    }

    private static ProductDto ToDto(Product p) => new(
        p.Id, p.Name, p.Brand ?? "", p.Category.Name, p.Caliber,
        p.PriceCents / 100m, p.Description ?? "", p.ImageUrl,
        p.StockQuantity, p.StockQuantity > 0, p.RequiresLicence);
}
