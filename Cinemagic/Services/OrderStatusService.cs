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

        // Update conditionat: daca altcineva a schimbat statusul intre timp, nu se modifica nimic
        var rows = await db.Orders
            .Where(o => o.Id == orderId && o.Status == current)
            .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, newStatus), ct);

        return rows > 0 ? StatusChangeResult.Changed : StatusChangeResult.NotAllowed;
    }
}