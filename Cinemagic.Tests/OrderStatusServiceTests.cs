using Cinemagic.Services;

namespace Cinemagic.Tests;

public class OrderStatusServiceTests
{
    private static async Task<int> CreateOrderAsync(TestDb testDb, string status)
    {
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var dm = await TestData.AddDeliveryAsync(db);
        var product = await TestData.AddProductAsync(db);
        var order = await TestData.AddOrderAsync(db, user, dm, status, (product, 1));
        return order.Id;
    }

    private static string StatusOf(TestDb testDb, int orderId)
    {
        using var db = testDb.NewContext();
        return db.Orders.Single(o => o.Id == orderId).Status;
    }

    [Fact]
    public async Task Admin_moves_a_paid_order_to_shipped()
    {
        using var testDb = new TestDb();
        var id = await CreateOrderAsync(testDb, OrderStatus.Paid);

        using var db = testDb.NewContext();
        var result = await new OrderStatusService(db).ChangeByAdminAsync(id, OrderStatus.Shipped);

        Assert.Equal(StatusChangeResult.Changed, result);
        Assert.Equal(OrderStatus.Shipped, StatusOf(testDb, id));
    }

    [Fact]
    public async Task Admin_cannot_set_pending_to_paid_and_status_stays_the_same()
    {
        using var testDb = new TestDb();
        var id = await CreateOrderAsync(testDb, OrderStatus.Pending);

        using var db = testDb.NewContext();
        var result = await new OrderStatusService(db).ChangeByAdminAsync(id, OrderStatus.Paid);

        Assert.Equal(StatusChangeResult.NotAllowed, result);
        Assert.Equal(OrderStatus.Pending, StatusOf(testDb, id));
    }

    [Fact]
    public async Task System_webhook_path_can_set_pending_to_paid()
    {
        using var testDb = new TestDb();
        var id = await CreateOrderAsync(testDb, OrderStatus.Pending);

        using var db = testDb.NewContext();
        var result = await new OrderStatusService(db).ChangeAsync(id, OrderStatus.Paid);

        Assert.Equal(StatusChangeResult.Changed, result);
        Assert.Equal(OrderStatus.Paid, StatusOf(testDb, id));
    }

    [Fact]
    public async Task Delivered_order_cannot_go_back()
    {
        using var testDb = new TestDb();
        var id = await CreateOrderAsync(testDb, OrderStatus.Delivered);

        using var db = testDb.NewContext();
        var result = await new OrderStatusService(db).ChangeByAdminAsync(id, OrderStatus.Pending);

        Assert.Equal(StatusChangeResult.NotAllowed, result);
        Assert.Equal(OrderStatus.Delivered, StatusOf(testDb, id));
    }

    [Fact]
    public async Task Missing_order_returns_not_found()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();

        var result = await new OrderStatusService(db).ChangeByAdminAsync(9999, OrderStatus.Shipped);

        Assert.Equal(StatusChangeResult.NotFound, result);
    }
}