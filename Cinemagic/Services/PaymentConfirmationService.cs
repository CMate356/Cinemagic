using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

public enum PaymentConfirmResult
{
    Confirmed, AlreadyProcessed, OrderNotFound, NotPending, AmountMismatch,
    OversoldRefunded,   // stock or seats ran out: the order was cancelled and the payment refunded
    RefundFailed        // oversold, but the refund did not work: the webhook answers 500 so Stripe retries
}

/// Marks an order Paid. Called only from the signed Stripe webhook, never from a browser page.
/// In ONE database transaction it: records the Stripe event, Pending -> Paid, decreases product stock
/// and free seats (conditional updates, so they never go below 0), and removes the bought items from the cart.
/// If something ran out, the transaction is rolled back, the order is cancelled and the money is refunded.
public class PaymentConfirmationService(
    ApplicationDbContext db,
    SeatReservationService seats,
    IPaymentGateway gateway,
    ILogger<PaymentConfirmationService> logger)
{
    public async Task<PaymentConfirmResult> ConfirmPaidAsync(
        int orderId, string eventId, long? amountTotal, string? paymentIntentId, CancellationToken ct = default)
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

        var holder = CheckoutCartService.HolderKey(order.UserId);
        var tickets = seats.GetOrderTicketsSnapshot(orderId);

        // 1) Seats: has someone else confirmed or held one of these seats in the meantime? (nothing is changed yet)
        foreach (var ticket in tickets)
        {
            var unavailable = await seats.GetUnavailableSeatsAsync(ticket.ScreeningId, holder);
            if (ticket.SeatCodes.Any(code => unavailable.Contains(code)))
            {
                logger.LogWarning("Order {OrderId}: seats of screening {ScreeningId} are no longer free.", orderId, ticket.ScreeningId);
                return await CancelAndRefundAsync(order, eventId, paymentIntentId, ct);
            }
        }

        // 2) Database: everything or nothing.
        var oversold = false;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // EventId is the primary key: if the same event arrives twice at the same moment, the second insert fails.
            db.StripeEvents.Add(new StripeEvent { EventId = eventId, OrderId = orderId });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                return PaymentConfirmResult.AlreadyProcessed; // the transaction is rolled back when it is disposed
            }

            // Only a Pending order becomes Paid (Pending -> Paid is an allowed transition).
            var rows = await db.Orders
                .Where(o => o.Id == orderId && o.Status == OrderStatus.Pending)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, OrderStatus.Paid), ct);
            if (rows == 0)
            {
                await tx.CommitAsync(ct); // the event is recorded, the order was already cancelled or paid
                return PaymentConfirmResult.NotPending;
            }
            // The discount code is counted as used only now that the order is paid (a use is never spent on an abandoned order).
            if (order.DiscountCodeId is int discountId)
            {
                var counted = await db.DiscountCodes
                    .Where(d => d.Id == discountId && d.UsedCount < d.MaxUses)
                    .ExecuteUpdateAsync(set => set.SetProperty(d => d.UsedCount, d => d.UsedCount + 1), ct);
                if (counted == 0)
                    logger.LogWarning("Order {OrderId}: discount code {DiscountId} reached its maximum uses while this order was being paid. The order keeps its discount.",
                        orderId, discountId);
            }
            foreach (var item in order.OrderItems)
            {
                var qty = item.Quantity;
                int changed;
                if (item.ProductId is int productId)
                {
                    // "StockQuantity >= qty" inside the UPDATE: two buyers of the last item cannot both succeed.
                    changed = await db.Products
                        .Where(p => p.Id == productId && p.StockQuantity >= qty)
                        .ExecuteUpdateAsync(set => set.SetProperty(p => p.StockQuantity, p => p.StockQuantity - qty), ct);
                }
                else if (item.ScreeningId is int screeningId)
                {
                    changed = await db.Screenings
                        .Where(s => s.Id == screeningId && s.AvailableSeats >= qty)
                        .ExecuteUpdateAsync(set => set.SetProperty(s => s.AvailableSeats, s => s.AvailableSeats - qty), ct);
                }
                else continue;

                if (changed == 0) { oversold = true; break; }
            }

            if (oversold)
            {
                await tx.RollbackAsync(ct); // undoes the event, the Paid status and the stock already decreased
            }
            else
            {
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
            }
        }

        if (oversold)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning("Order {OrderId}: stock or free seats ran out at payment time.", orderId);
            return await CancelAndRefundAsync(order, eventId, paymentIntentId, ct);
        }

        // 3) Seats are now bought for good (kept in memory by SeatReservationService).
        foreach (var ticket in tickets)
        {
            var confirmed = await seats.ConfirmSeatsForOrderAsync(ticket.ScreeningId, holder, ticket.SeatCodes);
            if (!confirmed.Success)
                logger.LogError("Order {OrderId}: could not confirm seats {Seats} of screening {ScreeningId}: {Error}",
                    orderId, string.Join(", ", ticket.SeatCodes), ticket.ScreeningId, confirmed.ErrorMessage);
        }
        if (tickets.Count == 0 && order.OrderItems.Any(i => i.ScreeningId.HasValue))
            logger.LogWarning("Order {OrderId}: no seat snapshot (the app was restarted after checkout?). Seat codes were not confirmed.", orderId);

        return PaymentConfirmResult.Confirmed;
    }

    /// Stock or seats ran out after the customer paid: refund first, then record the event and cancel the order.
    /// If the refund fails the event is NOT recorded, so Stripe's retry runs this again (the refund has an idempotency key).
    private async Task<PaymentConfirmResult> CancelAndRefundAsync(
        Order order, string eventId, string? paymentIntentId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(paymentIntentId))
        {
            logger.LogError("Order {OrderId}: oversold but the event has no payment intent: refund it by hand in the Stripe dashboard.", order.Id);
            return PaymentConfirmResult.RefundFailed;
        }

        try
        {
            await gateway.RefundAsync(paymentIntentId, $"cinemagic-oversell-order-{order.Id}", ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Order {OrderId}: the refund failed.", order.Id);
            return PaymentConfirmResult.RefundFailed;
        }

        db.ChangeTracker.Clear();
        db.StripeEvents.Add(new StripeEvent { EventId = eventId, OrderId = order.Id });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); }

        await db.Orders
            .Where(o => o.Id == order.Id && o.Status == OrderStatus.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, OrderStatus.Cancelled), ct);

        return PaymentConfirmResult.OversoldRefunded;
    }
}