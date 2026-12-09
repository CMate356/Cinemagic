using Cinemagic.Data;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers
{
    /// Order history of the logged-in customer. Every query is filtered by the user's ID,
    /// so nobody can open another customer's order (A8). Customers can also cancel (A7).
    [Authorize]
    public class OrdersController(
        ApplicationDbContext db,
        CurrentUserService currentUser,
        OrderStatusService statusService,
        IPaymentGateway gateway,
        SeatReservationService seats,
        ILogger<OrdersController> logger) : Controller
    {
        // GET /Orders  (optional ?status=Paid)
        [HttpGet]
        public async Task<IActionResult> Index(string? status)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            if (!string.IsNullOrEmpty(status) && !OrderStatus.All.Contains(status)) status = null;

            var query = db.Orders.AsNoTracking()
                .Include(o => o.OrderItems).ThenInclude(i => i.Product)
                .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Product)
                .Where(o => o.UserId == userId);
            if (status is not null) query = query.Where(o => o.Status == status);

            var orders = await query.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id).ToListAsync();
            return View(new OrdersIndexViewModel { Orders = orders, Status = status });
        }

        // GET /Orders/Details/{id}
        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();

            var order = await db.Orders.AsNoTracking()
                .Include(o => o.DeliveryMethod)
                .Include(o => o.OrderItems).ThenInclude(i => i.Product)
                .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Product)
                .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Cinema)
                .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);
            if (order is null) return NotFound(); // also when the order belongs to someone else

            var seatsByScreening = seats.GetOrderTicketsSnapshot(order.Id)
                .GroupBy(t => t.ScreeningId)
                .ToDictionary(g => g.Key, g => string.Join(", ", g.SelectMany(t => t.SeatCodes)));

            return View(new OrderDetailsViewModel { Order = order, SeatsByScreening = seatsByScreening });
        }

        // POST /Orders/Cancel/{id}: allowed for Pending (unpaid) and Paid orders.
        // A Paid order is refunded first; then the status change gives the stock and seats back.
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(int id)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();

            var order = await db.Orders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);
            if (order is null) return NotFound();

            if (order.Status is not (OrderStatus.Pending or OrderStatus.Paid))
            {
                TempData["WarningMessage"] = $"Comanda #{id} nu mai poate fi anulată (status: {OrderStatus.Label(order.Status)}).";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (order.Status == OrderStatus.Paid)
            {
                try
                {
                    if (!string.IsNullOrEmpty(order.StripeSessionId))
                    {
                        var paymentIntentId = await gateway.GetPaymentIntentIdAsync(order.StripeSessionId);
                        if (paymentIntentId is null)
                            logger.LogWarning("Order {OrderId}: Stripe does not know session {SessionId}, so there is nothing to refund (demo data?).",
                                id, order.StripeSessionId);
                        else
                            await gateway.RefundAsync(paymentIntentId, $"cinemagic-cancel-order-{id}");
                    }
                }
                catch (Exception ex)
                {
                    // Not refunded, so the order is NOT cancelled: the customer keeps both the order and a clear message.
                    logger.LogError(ex, "Order {OrderId}: the refund failed, the order was not cancelled.", id);
                    TempData["WarningMessage"] = "Rambursarea nu a reușit, comanda nu a fost anulată. Încearcă din nou puțin mai târziu.";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }
            else if (!string.IsNullOrEmpty(order.StripeSessionId))
            {
                // Unpaid: close the open Stripe page so the order cannot be paid after it was cancelled.
                try { await gateway.ExpireCheckoutSessionAsync(order.StripeSessionId); }
                catch (Exception ex) { logger.LogInformation(ex, "Order {OrderId}: the Stripe session could not be expired (already finished?).", id); }
            }

            var result = await statusService.ChangeAsync(id, OrderStatus.Cancelled);
            if (result == StatusChangeResult.Changed)
            {
                TempData["SuccessMessage"] = order.Status == OrderStatus.Paid
                    ? $"Comanda #{id} a fost anulată. Suma se întoarce pe card în câteva zile."
                    : $"Comanda #{id} a fost anulată.";
            }
            else
            {
                TempData["WarningMessage"] = $"Comanda #{id} și-a schimbat statusul între timp și nu a mai putut fi anulată.";
            }

            return RedirectToAction(nameof(Details), new { id });
        }
    }
}