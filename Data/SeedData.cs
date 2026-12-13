using GunSlop.Models;
using GunSlop.Services;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Data;

/// <summary>Fictional sample data (own text, no real products).</summary>
public static class SeedData
{
    // Demo accounts for the school project (fictional shop). Change or remove them before any real use.
    public const string AdminEmail = "admin@gunslop.test";
    public const string AdminPassword = "Admin123!";
    public const string CustomerEmail = "customer@gunslop.test";
    public const string CustomerPassword = "Customer123!";

    public static void Initialize(AppDbContext db)
    {
        db.Database.EnsureCreated();

        // EnsureCreated does not add tables to a database that already exists, so the stock log table is created
        // here if it is missing. Existing data (users, orders...) is kept.
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS StockMovements (
                Id INTEGER NOT NULL CONSTRAINT PK_StockMovements PRIMARY KEY AUTOINCREMENT,
                ProductId INTEGER NOT NULL,
                Delta INTEGER NOT NULL,
                NewQuantity INTEGER NOT NULL,
                Reason TEXT NOT NULL,
                UserId INTEGER NULL,
                OrderId INTEGER NULL,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                CONSTRAINT FK_StockMovements_Products_ProductId FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_StockMovements_Product ON StockMovements (ProductId);

            CREATE TABLE IF NOT EXISTS WishlistItems (
                Id INTEGER NOT NULL CONSTRAINT PK_WishlistItems PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER NOT NULL,
                ProductId INTEGER NOT NULL,
                AddedAt TEXT NOT NULL DEFAULT (datetime('now')),
                CONSTRAINT FK_WishlistItems_Users_UserId FOREIGN KEY (UserId) REFERENCES Users (Id) ON DELETE CASCADE,
                CONSTRAINT FK_WishlistItems_Products_ProductId FOREIGN KEY (ProductId) REFERENCES Products (Id) ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_WishlistItems_User_Product ON WishlistItems (UserId, ProductId);");

        // A database made before accounts existed still has placeholder hashes: give the demo users real ones.
        foreach (var u in db.Users.Where(w => w.PasswordHash == "REPLACE_WITH_HASH").ToList())
            u.PasswordHash = PasswordHasher.Hash(u.Email == AdminEmail ? AdminPassword : CustomerPassword);
        db.SaveChanges();

        if (db.Products.Any()) return;

        // ---------- Users ----------
        var admin = new User
        {
            Email = AdminEmail,
            PasswordHash = PasswordHasher.Hash(AdminPassword),
            FullName = "Store Admin",
            Role = UserRole.Admin
        };
        var customer = new User
        {
            Email = CustomerEmail,
            PasswordHash = PasswordHasher.Hash(CustomerPassword),
            FullName = "Test Customer",
            Role = UserRole.Customer,
            LicenceNumber = "LIC-0001",
            LicenceCountry = "RO"
        };
        db.Users.AddRange(admin, customer);

        // ---------- Categories ----------
        var firearms    = new Category { Name = "Firearms" };
        var ammunition  = new Category { Name = "Ammunition" };
        var accessories = new Category { Name = "Accessories" };

        var pistols  = new Category { Name = "Pistols",  Parent = firearms };
        var rifles   = new Category { Name = "Rifles",   Parent = firearms };
        var shotguns = new Category { Name = "Shotguns", Parent = firearms };
        var optics   = new Category { Name = "Optics",   Parent = accessories };
        var cleaning = new Category { Name = "Cleaning Kits", Parent = accessories };

        db.Categories.AddRange(firearms, ammunition, accessories, pistols, rifles, shotguns, optics, cleaning);

        // ---------- Products ----------
        Product P(Category cat, string name, string brand, string desc, string? caliber,
                  int priceCents, int stock, bool requiresLicence) => new()
        {
            Category = cat,
            Name = name,
            Brand = brand,
            Description = desc,
            Caliber = caliber,
            PriceCents = priceCents,
            StockQuantity = stock,
            RequiresLicence = requiresLicence,
            // placeholder picture (replace with licensed images later)
            ImageUrl = $"https://placehold.co/600x400?text={Uri.EscapeDataString(name)}"
        };

        var redDot = P(optics, "Red Dot Sight RD-1", "ClearView",
            "Fictional compact red dot optic.", null, 15900, 25, false);

        db.Products.AddRange(
            P(pistols,    "Falcon P9 Pistol",         "Falcon Arms", "Fictional compact 9mm pistol for sport shooting.", "9mm",      54900,  10, true),
            P(rifles,     "Ridge Hunter Rifle",       "Ridgeline",   "Fictional bolt-action hunting rifle.",              ".308",     89900,   6, true),
            P(shotguns,   "Stormfield Pump Shotgun",  "Stormfield",  "Fictional pump-action shotgun for clay shooting.",  "12 gauge", 42900,   8, true),
            P(ammunition, "Range Pack 9mm (50 rds)",  "Falcon Arms", "Fictional practice ammunition box.",                "9mm",       2900, 200, true),
            P(ammunition, "Hunter Pack .308 (20 rds)","Ridgeline",   "Fictional hunting ammunition box.",                 ".308",      3400, 150, true),
            redDot,
            P(cleaning,   "Universal Cleaning Kit",   "ClearView",   "Fictional multi-caliber cleaning kit.",             null,        2400,  60, false)
        );

        // ---------- Reviews ----------
        db.Reviews.Add(new Review
        {
            Product = redDot,
            User = customer,
            Rating = 5,
            Comment = "Sample review: clear dot, easy to mount."
        });

        db.SaveChanges();
    }
}
