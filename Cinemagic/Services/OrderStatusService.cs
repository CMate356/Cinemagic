using Cinemagic.Data;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

public enum StatusChangeResult { Changed, NotFound, NotAllowed }

/// Changes an order's status only along the allowed flow (see OrderStatus).
/// NOTE: restoring stock when a Paid order is cancelled is added with the stock logic (A7).
public class OrderStatusService(ApplicationDbContext db)
{
    /// Folosit de webhook (sistem): permite tot fluxul, inclusiv Pending -> Paid.
    public Task<StatusChangeResult> ChangeAsync(int orderId, string newStatus, CancellationToken ct = default) =>
        ChangeCoreAsync(orderId, newStatus, OrderStatus.CanTransition, ct);

    /// Folosit din panoul de administrare: fara Pending -> Paid.
    public Task<StatusChangeResult> ChangeByAdminAsync(int orderId, string newStatus, CancellationToken ct = default) =>
        ChangeCoreAsync(orderId, newStatus, OrderStatus.CanAdminTransition, ct);

    private async Task<StatusChangeResult> ChangeCoreAsync(
        int orderId, string newStatus, Func<string, string, bool> isAllowed, CancellationToken ct)
    {
        var current = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => o.Status)
            .FirstOrDefaultAsync(ct);

        if (current is null) return StatusChangeResult.NotFound;
        if (!isAllowed(current, newStatus)) return StatusChangeResult.NotAllowed;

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
            // A cancelled paid order gives its discount use back.
            var discountId = await db.Orders.AsNoTracking()
                .Where(o => o.Id == orderId).Select(o => o.DiscountCodeId).FirstOrDefaultAsync(ct);
            if (discountId is int did)
            {
                await db.DiscountCodes.Where(d => d.Id == did && d.UsedCount > 0)
                    .ExecuteUpdateAsync(set => set.SetProperty(d => d.UsedCount, d => d.UsedCount - 1), ct);
            }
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