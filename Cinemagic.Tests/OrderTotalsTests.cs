using Cinemagic.Models;

namespace Cinemagic.Tests;

// Totalul comenzii se calculeaza: subtotal + livrare - reducere
public class OrderTotalsTests
{
    [Fact]
    public void Total_is_subtotal_plus_delivery_minus_discount()
    {
        var order = new Order { DeliveryCost = 19.99m, DiscountAmount = 5m };
        order.OrderItems.Add(new OrderItem { Quantity = 2, UnitPrice = 14.90m });
        order.OrderItems.Add(new OrderItem { Quantity = 1, UnitPrice = 39.90m });

        Assert.Equal(69.70m, order.Subtotal);
        Assert.Equal(84.69m, order.TotalAmount);
    }

    [Fact]
    public void Empty_order_costs_only_delivery()
    {
        var order = new Order { DeliveryCost = 34.99m };

        Assert.Equal(0m, order.Subtotal);
        Assert.Equal(34.99m, order.TotalAmount);
    }
}