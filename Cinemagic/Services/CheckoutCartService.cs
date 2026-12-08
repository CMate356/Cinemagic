using System.Text.Json;
using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

/// One cart line, ready to show and later to copy into an OrderItem.
public record CheckoutLine(
    int CartItemId, int? ProductId, int? ScreeningId,
    string Title, string? Detail, int Quantity, decimal UnitPrice, string? Seats)
{
    // Screening details (tickets only), kept for the ticket snapshot and the confirmation email.
    public string? CinemaName { get; init; }
    public DateTime? StartTime { get; init; }
    public string? Format { get; init; }
    public string? Language { get; init; }

    public decimal Total => Quantity * UnitPrice;
    public bool IsTicket => ScreeningId.HasValue;
}

/// The cart after every check: stock, free seats, seat holds. Ok == false means "go back to the cart".
public class CheckoutCart
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public int CartId { get; init; }
    public List<CheckoutLine> Lines { get; init; } = [];
    public decimal Subtotal => Lines.Sum(l => l.Total);
    /// Merch and snacks need delivery or pickup. Tickets-only carts do not need an address.
    public bool HasPhysicalItems => Lines.Any(l => !l.IsTicket);

    public static CheckoutCart Fail(string error) => new() { Ok = false, Error = error };
}

/// Which delivery methods fit which cart (matched by the seeded names).
public static class DeliveryRules
{
    public static bool IsCourier(DeliveryMethod m) => m.Name.StartsWith("Courier", StringComparison.OrdinalIgnoreCase);
    public static bool IsETicket(DeliveryMethod m) => m.Name.StartsWith("E-ticket", StringComparison.OrdinalIgnoreCase);

    /// Merch/snacks: courier or box-office pickup. Tickets only: e-ticket or box-office pickup.
    public static bool IsAllowed(DeliveryMethod m, bool hasPhysicalItems) =>
        hasPhysicalItems ? !IsETicket(m) : !IsCourier(m);
}

public class CheckoutCartService(ApplicationDbContext db, SeatReservationService seats)
{
    // Same key as CartController.GetSeatsSessionKey: the seat codes of each screening are kept in the session.
    public static string SeatsKey(int cartId) => $"Cinemagic_CartSeats_{cartId}";

    public static string HolderKey(int userId) => $"user:{userId}";

    public async Task<CheckoutCart> LoadAsync(int userId, ISession session, CancellationToken ct = default)
    {
        var cart = await db.Carts.AsNoTracking()
            .Include(c => c.CartItems).ThenInclude(i => i.Product)
            .Include(c => c.CartItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Product)
            .Include(c => c.CartItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Cinema)
            .FirstOrDefaultAsync(c => c.UserId == userId, ct);

        if (cart is null || cart.CartItems.Count == 0)
            return CheckoutCart.Fail("Coșul este gol.");

        var seatsMap = ReadSeatsMap(session, cart.Id);
        var lines = new List<CheckoutLine>();

        foreach (var item in cart.CartItems.OrderBy(i => i.Id))
        {
            if (item.Quantity <= 0)
                return CheckoutCart.Fail("Coșul conține o cantitate invalidă.");

            if (item.Screening is { } s)
            {
                var film = s.Product?.Title ?? "Proiecție";
                if (s.StartTime <= DateTime.Now)
                    return CheckoutCart.Fail($"Proiecția „{film}” a început deja.");
                if (!seatsMap.TryGetValue(s.Id, out var raw))
                    return CheckoutCart.Fail($"Locurile pentru „{film}” nu mai sunt selectate. Alege-le din nou.");

                var codes = SeatReservationService.NormalizeSeatCodes(raw);
                if (codes.Count == 0 || codes.Count != item.Quantity)
                    return CheckoutCart.Fail($"Locurile pentru „{film}” nu corespund cu numărul de bilete. Alege-le din nou.");
                if (item.Quantity > s.AvailableSeats)
                    return CheckoutCart.Fail($"Pentru „{film}” mai sunt doar {s.AvailableSeats} locuri libere.");

                // Extends the 8-minute hold while the customer is in checkout.
                var hold = await seats.ValidateAndExtendHoldAsync(s.Id, HolderKey(userId), codes);
                if (!hold.Success)
                    return CheckoutCart.Fail(hold.ErrorMessage ?? "Rezervarea locurilor a expirat.");

                lines.Add(new CheckoutLine(item.Id, null, s.Id, film,
                    $"{s.Cinema?.Name} · {s.StartTime:dd.MM.yyyy HH:mm} · {s.Format}",
                    item.Quantity, s.Price, string.Join(", ", codes))
                {
                    CinemaName = s.Cinema?.Name,
                    StartTime = s.StartTime,
                    Format = s.Format,
                    Language = s.Language
                });
            }
            else if (item.Product is { } p)
            {
                if (!p.IsActive)
                    return CheckoutCart.Fail($"Produsul „{p.Title}” nu mai este disponibil.");
                if (item.Quantity > p.StockQuantity)
                    return CheckoutCart.Fail($"Din „{p.Title}” mai sunt doar {p.StockQuantity} bucăți.");

                lines.Add(new CheckoutLine(item.Id, p.Id, null, p.Title, null, item.Quantity, p.Price, null));
            }
            else
            {
                return CheckoutCart.Fail("Coșul conține un articol invalid.");
            }
        }

        return new CheckoutCart { Ok = true, CartId = cart.Id, Lines = lines };
    }

    private static Dictionary<int, string> ReadSeatsMap(ISession session, int cartId)
    {
        var json = session.GetString(SeatsKey(cartId));
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<int, string>>(json) ?? []; }
        catch { return []; }
    }
}