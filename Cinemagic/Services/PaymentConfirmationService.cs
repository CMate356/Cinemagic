using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

public enum PaymentConfirmResult { Confirmed, AlreadyProcessed, OrderNotFound, NotPending, AmountMismatch }

/// Marks an order Paid. Called only from the signed Stripe webhook, never from a browser page.
/// Stock and seats are decreased here in step 3 (same transaction).
public class PaymentConfirmationService(ApplicationDbContext db, ILogger<PaymentConfirmationService> logger)
{
    public async Task<PaymentConfirmResult> ConfirmPaidAsync(
        int orderId, string eventId, long? amountTotal, CancellationToken ct = default)
    {
        // Stripe can send the same event more than once: an event ID that was already stored is ignored.
        if (await db.StripeEvents.AnyAsync(e => e.EventId == eventId, ct))
            return PaymentConfirmResult.AlreadyProcessed;

        var order = await db.Orders.AsNoTracking()
            .Include(o => o.OrderItems)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return PaymentConfirmResult.OrderNotFound;

        // The amount Stripe charged must be the total our server calculated.
        var expected = (long)Math.Round(order.TotalAmount * 100m, MidpointRounding.AwayFromZero);
        if (amountTotal != expected)
        {
            logger.LogError("Order {OrderId}: Stripe charged {Charged} but the order total is {Expected} (bani). Not marked Paid.",
                orderId, amountTotal, expected);
            return PaymentConfirmResult.AmountMismatch;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // EventId is the primary key: if the same event arrives twice at the same moment, the second insert fails.
        db.StripeEvents.Add(new StripeEvent { EventId = eventId, OrderId = orderId });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return PaymentConfirmResult.AlreadyProcessed; // the transaction is rolled back when it is disposed
        }

        // Conditional update: only a Pending order becomes Paid (Pending -> Paid is an allowed transition).
        var rows = await db.Orders
            .Where(o => o.Id == orderId && o.Status == OrderStatus.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, OrderStatus.Paid), ct);

        if (rows == 0)
        {
            await tx.CommitAsync(ct); // the event is recorded, the order was already cancelled or paid
            return PaymentConfirmResult.NotPending;
        }

        // The customer paid, so the items they bought leave their cart.
        var cartId = await db.Carts.Where(c => c.UserId == order.UserId)
            .Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
        if (cartId.HasValue)
        {
            var productIds = order.OrderItems.Where(i => i.ProductId.HasValue).Select(i => i.ProductId!.Value).ToList();
            var screeningIds = order.OrderItems.Where(i => i.ScreeningId.HasValue).Select(i => i.ScreeningId!.Value).ToList();
            await db.CartItems
                .Where(ci => ci.CartId == cartId.Value &&
                             ((ci.ProductId.HasValue && productIds.Contains(ci.ProductId.Value)) ||
                              (ci.ScreeningId.HasValue && screeningIds.Contains(ci.ScreeningId.Value))))
                .ExecuteDeleteAsync(ct);
        }

        await tx.CommitAsync(ct);
        return PaymentConfirmResult.Confirmed;
    }
}