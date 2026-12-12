using GunSlop.Data;
using GunSlop.Models;
using Microsoft.EntityFrameworkCore;

namespace GunSlop.Services;

public enum StockOutcome { Paid, AlreadyProcessed, NotEnoughStock }

/// <summary>
/// Stock management (A7). The payment webhook (A6) calls <see cref="MarkPaidAndDecreaseStockAsync"/> when Stripe
/// reports payment_intent.succeeded. The order status and the stock change in ONE database transaction:
/// either both happen or neither does.
/// </summary>
public class StockService
{
    private readonly AppDbContext _db;
    public StockService(AppDbContext db) => _db = db;

    public async Task<StockOutcome> MarkPaidAndDecreaseStockAsync(int orderId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();

        // 1. Pending -> Paid. Zero rows changed means the order was already processed (Stripe may send the same
        //    webhook twice), so the stock is never decreased twice.
        var changed = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Orders SET Status = 'Paid' WHERE Id = {orderId} AND Status = 'Pending'");
        if (changed == 0)
        {
            await tx.RollbackAsync();
            return StockOutcome.AlreadyProcessed;
        }

        // 2. Decrease the stock of every line. The condition StockQuantity >= qty is checked by the database in the
        //    same statement, so two buyers of the last item can never both succeed (the CHECK constraint
        //    StockQuantity >= 0 is a second safety net).
        var lines = await _db.OrderItems.Where(i => i.OrderId == orderId)
            .Select(i => new { i.ProductId, i.Quantity }).ToListAsync();

        foreach (var line in lines)
        {
            var ok = await _db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Products SET StockQuantity = StockQuantity - {line.Quantity} WHERE Id = {line.ProductId} AND StockQuantity >= {line.Quantity}");
            if (ok == 0)
            {
                await tx.RollbackAsync();      // order stays Pending, no stock was changed
                return StockOutcome.NotEnoughStock;
            }

            // 3. Stock log line, in the same transaction (the stock after the change is read by the database itself).
            var delta = -line.Quantity;
            var reason = $"Sold (order #{orderId})";
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO StockMovements (ProductId, Delta, NewQuantity, Reason, OrderId) SELECT Id, {delta}, StockQuantity, {reason}, {orderId} FROM Products WHERE Id = {line.ProductId}");
        }

        await tx.CommitAsync();
        return StockOutcome.Paid;
    }
}
