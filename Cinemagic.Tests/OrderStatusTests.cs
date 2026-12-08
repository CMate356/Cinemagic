using Cinemagic.Services;

namespace Cinemagic.Tests;

// Fluxul statusurilor: Pending -> Paid -> Shipped -> Delivered, Cancelled din Pending sau Paid
public class OrderStatusTests
{
    [Theory]
    [InlineData(OrderStatus.Pending, OrderStatus.Paid)]
    [InlineData(OrderStatus.Pending, OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Paid, OrderStatus.Shipped)]
    [InlineData(OrderStatus.Paid, OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Shipped, OrderStatus.Delivered)]
    public void Allowed_transitions_are_accepted(string from, string to) =>
        Assert.True(OrderStatus.CanTransition(from, to));

    [Theory]
    [InlineData(OrderStatus.Pending, OrderStatus.Shipped)]
    [InlineData(OrderStatus.Pending, OrderStatus.Delivered)]
    [InlineData(OrderStatus.Paid, OrderStatus.Pending)]
    [InlineData(OrderStatus.Shipped, OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Delivered, OrderStatus.Pending)]
    [InlineData(OrderStatus.Cancelled, OrderStatus.Paid)]
    [InlineData("Unknown", OrderStatus.Paid)]
    public void Other_transitions_are_rejected(string from, string to) =>
        Assert.False(OrderStatus.CanTransition(from, to));

    [Fact]
    public void Admin_cannot_mark_an_order_as_paid()
    {
        Assert.False(OrderStatus.CanAdminTransition(OrderStatus.Pending, OrderStatus.Paid));
        Assert.Equal([OrderStatus.Cancelled], OrderStatus.AdminTargets(OrderStatus.Pending));
    }
}