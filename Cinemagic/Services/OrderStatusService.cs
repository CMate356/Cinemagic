using Cinemagic.Data;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

public enum StatusChangeResult { Changed, NotFound, NotAllowed }

/// Changes an order's status only along the allowed flow (see OrderStatus).
/// Cancelling a Paid order also puts its stock and seats back (in the same transaction).
public class OrderStatusService(ApplicationDbContext db)
{
    public async Task<StatusChangeResult> ChangeAsync(int orderId, string newStatus, CancellationToken ct = default)
    {
        var current = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => o.Status)
            .FirstOrDefaultAsync(ct);

        if (current is null) return StatusChangeResult.NotFound;
        if (!OrderStatus.CanTransition(current, newStatus)) return StatusChangeResult.NotAllowed;

        // Stock is only decreased when an order is Paid, so only Paid -> Cancelled has something to give back.
        var restoreStock = current == OrderStatus.Paid && newStatus == OrderStatus.Cancelled;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Conditional update: if someone changed the status in the meantime, nothing is updated.
        var rows = await db.Orders
            .Where(o => o.Id == orderId && o.Status == current)
            .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, newStatus), ct);
        if (rows == 0) return StatusChangeResult.NotAllowed;

        if (restoreStock)
        {
            var items = await db.OrderItems.AsNoTracking().Where(i => i.OrderId == orderId).ToListAsync(ct);
            foreach (var item in items)
            {
                var qty = item.Quantity;
                if (item.ProductId is int productId)
                {
                    await db.Products.Where(p => p.Id == productId)
                        .ExecuteUpdateAsync(set => set.SetProperty(p => p.StockQuantity, p => p.StockQuantity + qty), ct);
                }
                else if (item.ScreeningId is int screeningId)
                {
                    await db.Screenings.Where(s => s.Id == screeningId)
                        .ExecuteUpdateAsync(set => set.SetProperty(s => s.AvailableSeats, s => s.AvailableSeats + qty), ct);
                }
            }
        }

        await tx.CommitAsync(ct);
        return StatusChangeResult.Changed;
    }
}