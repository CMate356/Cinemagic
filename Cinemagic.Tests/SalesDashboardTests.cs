using Cinemagic.Services;

namespace Cinemagic.Tests;

public class SalesDashboardTests
{
    private static readonly DateTime Day1 = new(2026, 12, 1);

    [Fact]
    public void Only_paid_shipped_and_delivered_orders_are_counted()
    {
        var orders = new[]
        {
            TestData.MemoryOrder(OrderStatus.Paid, Day1, 10m, ("A", 1, 90m)),       // 100
            TestData.MemoryOrder(OrderStatus.Delivered, Day1, 0m, ("B", 2, 25m)),   // 50
            TestData.MemoryOrder(OrderStatus.Pending, Day1, 0m, ("C", 1, 500m)),    // ignorata
            TestData.MemoryOrder(OrderStatus.Cancelled, Day1, 0m, ("D", 1, 500m))   // ignorata
        };

        var result = SalesDashboardService.Build(orders, Day1, Day1);

        Assert.Equal(2, result.OrderCount);
        Assert.Equal(150m, result.TotalRevenue);
        Assert.Equal(75m, result.AverageOrderValue);
    }

    [Fact]
    public void Every_day_of_the_interval_appears_even_without_sales()
    {
        var orders = new[] { TestData.MemoryOrder(OrderStatus.Paid, Day1.AddDays(2), 0m, ("A", 1, 20m)) };

        var result = SalesDashboardService.Build(orders, Day1, Day1.AddDays(6));

        Assert.Equal(7, result.Daily.Count);
        Assert.Equal(20m, result.Daily[2].Revenue);
        Assert.Equal(0m, result.Daily[0].Revenue);
    }

    [Fact]
    public void Top_products_are_ordered_by_units_and_limited_to_five()
    {
        var orders = new[]
        {
            TestData.MemoryOrder(OrderStatus.Paid, Day1, 0m,
                ("P1", 1, 1m), ("P2", 6, 1m), ("P3", 3, 1m), ("P4", 2, 1m), ("P5", 5, 1m), ("P6", 4, 1m))
        };

        var top = SalesDashboardService.Build(orders, Day1, Day1).TopProducts;

        Assert.Equal(5, top.Count);
        Assert.Equal(["P2", "P5", "P6", "P3", "P4"], top.Select(t => t.Name));
    }

    [Fact]
    public void Interval_defaults_to_30_days_and_reversed_dates_are_swapped()
    {
        var today = new DateTime(2026, 12, 31);

        var (from, to) = SalesDashboardService.NormalizeInterval(null, null, today);
        Assert.Equal(today.AddDays(-29), from);
        Assert.Equal(today, to);

        var (f2, t2) = SalesDashboardService.NormalizeInterval(new DateTime(2026, 12, 20), new DateTime(2026, 12, 1), today);
        Assert.Equal(new DateTime(2026, 12, 1), f2);
        Assert.Equal(new DateTime(2026, 12, 20), t2);
    }
}