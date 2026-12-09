using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

public record DiscountResult(bool Ok, string? Error, DiscountCode? Code, decimal Amount)
{
    public static DiscountResult Fail(string error) => new(false, error, null, 0m);
}

/// Validates discount codes on the server (B5): exists, not expired, not used up. The client only sends the text.
/// The discount applies to the items, never to the delivery cost, and the total never drops below MinimumTotal
/// (Stripe refuses very small amounts and a free order would skip the payment).
public class DiscountService(ApplicationDbContext db)
{
    public const string Percentage = "Percentage";
    public const string Fixed = "Fixed";
    public const decimal MinimumTotal = 2.00m;

    public static string Normalize(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public async Task<DiscountResult> ValidateAsync(
        string? rawCode, decimal subtotal, decimal deliveryCost, CancellationToken ct = default)
    {
        var code = Normalize(rawCode);
        if (code.Length == 0) return DiscountResult.Fail("Introdu un cod de reducere.");

        var discount = await db.DiscountCodes.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Code.ToUpper() == code, ct);
        if (discount is null) return DiscountResult.Fail("Codul de reducere nu există.");

        // ExpiresAt is a date: the code works until the end of that day.
        if (DateTime.Today > discount.ExpiresAt.Date) return DiscountResult.Fail("Codul de reducere a expirat.");
        if (discount.UsedCount >= discount.MaxUses) return DiscountResult.Fail("Codul de reducere a fost folosit de prea multe ori.");
        if (discount.Value <= 0) return DiscountResult.Fail("Codul de reducere nu este valid.");

        var amount = discount.Type == Percentage
            ? Math.Round(subtotal * discount.Value / 100m, 2, MidpointRounding.AwayFromZero)
            : discount.Value;

        amount = Math.Min(amount, subtotal);                                   // never more than the items cost
        amount = Math.Min(amount, Math.Max(0m, subtotal + deliveryCost - MinimumTotal)); // keep a payable total
        if (amount <= 0) return DiscountResult.Fail("Codul nu se poate aplica acestei comenzi.");

        return new DiscountResult(true, null, discount, amount);
    }
}