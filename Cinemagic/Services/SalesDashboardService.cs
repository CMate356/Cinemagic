using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

public record DailySales(DateTime Day, decimal Revenue, int Orders);
public record TopProduct(string Name, int Quantity, decimal Revenue);

public class SalesDashboard
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public decimal TotalRevenue { get; init; }
    public int OrderCount { get; init; }
    public decimal AverageOrderValue { get; init; }
    public List<DailySales> Daily { get; init; } = [];
    public List<TopProduct> TopProducts { get; init; } = [];
}

/// B4: vanzari zilnice, top 5 produse si valoarea medie a comenzii, doar pe comenzi platite.
public class SalesDashboardService(ApplicationDbContext db)
{
    public const int MaxDays = 366;

    public async Task<SalesDashboard> GetAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var (start, end) = NormalizeInterval(from, to, DateTime.Today);
        var endExclusive = end.AddDays(1);

        var orders = await db.Orders.AsNoTracking()
            .Include(o => o.OrderItems).ThenInclude(i => i.Product)
            .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Product)
            .Where(o => OrderStatus.PaidStatuses.Contains(o.Status)
                        && o.OrderDate >= start && o.OrderDate < endExclusive)
            .ToListAsync(ct);

        // Agregarile se fac in memorie: SQLite nu stie SUM pe decimal.
        return Build(orders, start, end);
    }

    /// Implicit: ultimele 30 de zile. Intervalul inversat se intoarce, cel prea lung se taie.
    public static (DateTime From, DateTime To) NormalizeInterval(DateTime? from, DateTime? to, DateTime today)
    {
        var end = (to ?? today).Date;
        var start = (from ?? end.AddDays(-29)).Date;
        if (start > end) (start, end) = (end, start);
        if ((end - start).TotalDays >= MaxDays) start = end.AddDays(-(MaxDays - 1));
        return (start, end);
    }

    public static SalesDashboard Build(IEnumerable<Order> orders, DateTime from, DateTime to)
    {
        var start = from.Date;
        var end = to.Date;

        var paid = orders
            .Where(o => OrderStatus.PaidStatuses.Contains(o.Status)
                        && o.OrderDate.Date >= start && o.OrderDate.Date <= end)
            .ToList();

        var byDay = paid
            .GroupBy(o => o.OrderDate.Date)
            .ToDictionary(g => g.Key, g => (Revenue: g.Sum(o => o.TotalAmount), Count: g.Count()));

        // O intrare pentru fiecare zi, si pentru zilele fara vanzari (graficul nu sare zile)
        var daily = new List<DailySales>();
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            daily.Add(byDay.TryGetValue(day, out var d)
                ? new DailySales(day, d.Revenue, d.Count)
                : new DailySales(day, 0m, 0));
        }

        var top = paid
            .SelectMany(o => o.OrderItems)
            .GroupBy(ItemName)
            .Select(g => new TopProduct(g.Key, g.Sum(i => i.Quantity), g.Sum(i => i.Quantity * i.UnitPrice)))
            .OrderByDescending(t => t.Quantity)
            .ThenByDescending(t => t.Revenue)
            .ThenBy(t => t.Name)
            .Take(5)
            .ToList();

        var revenue = paid.Sum(o => o.TotalAmount);
        return new SalesDashboard
        {
            From = start,
            To = end,
            TotalRevenue = revenue,
            OrderCount = paid.Count,
            AverageOrderValue = paid.Count == 0 ? 0m : Math.Round(revenue / paid.Count, 2),
            Daily = daily,
            TopProducts = top
        };
    }

    private static string ItemName(OrderItem item) =>
        item.Product?.Title
        ?? (item.Screening?.Product?.Title is { } film ? $"{film} (ticket)" : $"Item #{item.ProductId ?? item.ScreeningId}");
}