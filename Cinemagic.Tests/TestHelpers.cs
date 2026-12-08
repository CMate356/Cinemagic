using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Tests;

/// Baza SQLite in memorie, noua pentru fiecare test (aceleasi constrangeri ca baza reala).
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<ApplicationDbContext> _options;

    public TestDb()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options;

        using var db = NewContext();
        db.Database.EnsureCreated();
    }

    public ApplicationDbContext NewContext() => new(_options);

    public void Dispose() => _connection.Dispose();
}

/// Date de test minime.
public static class TestData
{
    public static async Task<User> AddUserAsync(ApplicationDbContext db, string email = "client@test.ro")
    {
        var user = new User { Email = email, FullName = "Client Test", PasswordHash = "x", Role = "Customer" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public static async Task<Product> AddProductAsync(ApplicationDbContext db, string title = "Popcorn", decimal price = 10m, int stock = 100)
    {
        var category = await db.Categories.FirstOrDefaultAsync() ?? new Category { Name = "Snacks" };
        var product = new Product { Category = category, Title = title, Price = price, StockQuantity = stock };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return product;
    }

    public static async Task<DeliveryMethod> AddDeliveryAsync(ApplicationDbContext db, decimal cost = 19.99m)
    {
        var dm = new DeliveryMethod { Name = "Courier", Cost = cost };
        db.DeliveryMethods.Add(dm);
        await db.SaveChangesAsync();
        return dm;
    }

    public static async Task<Order> AddOrderAsync(ApplicationDbContext db, User user, DeliveryMethod dm, string status,
        params (Product Product, int Qty)[] items)
    {
        var order = new Order
        {
            UserId = user.Id,
            DeliveryMethodId = dm.Id,
            Status = status,
            ContactEmail = user.Email,
            ShippingStreet = "Str. Test 1",
            ShippingCity = "Craiova",
            ShippingPhone = "0700000000",
            DeliveryCost = dm.Cost
        };
        foreach (var (product, qty) in items)
            order.OrderItems.Add(new OrderItem { ProductId = product.Id, Quantity = qty, UnitPrice = product.Price });

        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    /// Comanda construita doar in memorie (pentru calcule, fara baza de date).
    public static Order MemoryOrder(string status, DateTime date, decimal delivery, params (string Name, int Qty, decimal Price)[] items)
    {
        var order = new Order { Status = status, OrderDate = date, DeliveryCost = delivery };
        foreach (var (name, qty, price) in items)
            order.OrderItems.Add(new OrderItem { Product = new Product { Title = name }, Quantity = qty, UnitPrice = price });
        return order;
    }
}

/// TempData fara sesiune, pentru testele pe controllere.
public sealed class InMemoryTempDataProvider : ITempDataProvider
{
    private IDictionary<string, object> _data = new Dictionary<string, object>();
    public IDictionary<string, object> LoadTempData(HttpContext context) => _data;
    public void SaveTempData(HttpContext context, IDictionary<string, object> values) => _data = values;
}

/// Recomandari goale (CartController le cere in constructor).
public sealed class NoRecommendations : IRecommendationService
{
    public Task<List<Product>> GetSimilarFilmsAsync(int filmProductId, int count = 4) => Task.FromResult(new List<Product>());
    public Task<List<Product>> GetPersonalizedRecommendationsAsync(int? userId, int count = 4) => Task.FromResult(new List<Product>());
}