namespace Cinemagic.Services;

/// "Pending" is the "Unpaid" state. Flow: Pending -> Paid -> Shipped -> Delivered, or Cancelled before shipping.
public static class OrderStatus
{
    public const string Pending = "Pending";
    public const string Paid = "Paid";
    public const string Shipped = "Shipped";
    public const string Delivered = "Delivered";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Pending, Paid, Shipped, Delivered, Cancelled];

    // Statusurile care inseamna ca banii au intrat (folosite la recenzii si dashboard)
    public static readonly string[] PaidStatuses = [Paid, Shipped, Delivered];

    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        [Pending] = [Paid, Cancelled],
        [Paid] = [Shipped, Cancelled],
        [Shipped] = [Delivered],
        [Delivered] = [],
        [Cancelled] = []
    };

    public static bool CanTransition(string from, string to) =>
        Allowed.TryGetValue(from, out var next) && next.Contains(to);

    /// Adminul poate muta comanda pe flux, dar nu o poate marca Paid:
    /// Pending -> Paid se face doar din webhook-ul Stripe semnat.
    public static bool CanAdminTransition(string from, string to) =>
        CanTransition(from, to) && !(from == Pending && to == Paid);

    public static IReadOnlyList<string> AdminTargets(string from) =>
        Allowed.TryGetValue(from, out var next)
            ? next.Where(to => CanAdminTransition(from, to)).ToList()
            : [];

    public static string Label(string status) => status switch
    {
        Pending => "Neplătită",
        Paid => "Plătită",
        Shipped => "Expediată",
        Delivered => "Livrată",
        Cancelled => "Anulată",
        _ => status
    };

    public static string BadgeClass(string status) => status switch
    {
        Pending => "bg-secondary",
        Paid => "bg-info text-dark",
        Shipped => "bg-primary",
        Delivered => "bg-success",
        Cancelled => "bg-danger",
        _ => "bg-dark"
    };
}