using System.Globalization;
using System.Net;
using System.Text;
using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

/// Builds and sends the order confirmation (B6). Called by the Stripe webhook right after an order became Paid.
/// It never throws: the customer has already paid, so a mail problem is only logged.
public class OrderEmailService(
    ApplicationDbContext db,
    IEmailSender sender,
    SeatReservationService seats,
    ILogger<OrderEmailService> logger)
{
    public async Task<bool> SendConfirmationAsync(int orderId, CancellationToken ct = default)
    {
        try
        {
            var order = await db.Orders.AsNoTracking()
                .Include(o => o.DeliveryMethod)
                .Include(o => o.OrderItems).ThenInclude(i => i.Product)
                .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Product)
                .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Cinema)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null || string.IsNullOrWhiteSpace(order.ContactEmail)) return false;

            await sender.SendAsync(order.ContactEmail, $"Cinemagic - confirmare comandă #{order.Id}", BuildHtml(order), ct);
            logger.LogInformation("Confirmation e-mail for order {OrderId} sent.", orderId);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send the confirmation e-mail for order {OrderId}.", orderId);
            return false;
        }
    }

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture) + " RON";

    private string BuildHtml(Order order)
    {
        var seatsByScreening = seats.GetOrderTicketsSnapshot(order.Id)
            .GroupBy(t => t.ScreeningId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.SelectMany(t => t.SeatCodes)));

        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Arial,sans-serif;max-width:600px;margin:auto;color:#222;\">");
        sb.Append("<h2 style=\"color:#b8921f;\">Mulțumim pentru comandă!</h2>");
        sb.Append($"<p>Comanda <strong>#{order.Id}</strong> din {order.OrderDate:dd.MM.yyyy HH:mm} a fost plătită cu succes.</p>");

        sb.Append("<table style=\"width:100%;border-collapse:collapse;\">");
        sb.Append("<tr style=\"background:#f3f3f3;\"><th align=\"left\">Articol</th><th>Cant.</th><th align=\"right\">Total</th></tr>");
        foreach (var item in order.OrderItems)
        {
            sb.Append("<tr style=\"border-bottom:1px solid #ddd;\"><td>");
            if (item.Screening is { } s)
            {
                sb.Append($"<strong>{E(s.Product?.Title ?? "Bilet")}</strong><br/>");
                sb.Append($"<small>{E(s.Cinema?.Name)} · {s.StartTime:dd.MM.yyyy HH:mm} · {E(s.Format)}</small>");
                if (seatsByScreening.TryGetValue(s.Id, out var codes))
                    sb.Append($"<br/><small>Locuri: {E(codes)}</small>");
            }
            else
            {
                sb.Append(E(item.Product?.Title ?? "Produs"));
            }
            sb.Append($"</td><td align=\"center\">{item.Quantity}</td><td align=\"right\">{Money(item.Quantity * item.UnitPrice)}</td></tr>");
        }
        sb.Append("</table>");

        sb.Append("<p style=\"text-align:right;\">");
        sb.Append($"Subtotal: {Money(order.Subtotal)}<br/>");
        sb.Append($"Livrare ({E(order.DeliveryMethod?.Name)}): {Money(order.DeliveryCost)}<br/>");
        if (order.DiscountAmount > 0) sb.Append($"Reducere: -{Money(order.DiscountAmount)}<br/>");
        sb.Append($"<strong>Total plătit: {Money(order.TotalAmount)}</strong></p>");

        sb.Append($"<p><small>Livrare: {E(order.ShippingStreet)}, {E(order.ShippingCity)} · Telefon: {E(order.ShippingPhone)}</small></p>");
        sb.Append("<p><small>Poți vedea comanda oricând în contul tău, la „My orders”.</small></p>");
        sb.Append("</div>");
        return sb.ToString();
    }
}