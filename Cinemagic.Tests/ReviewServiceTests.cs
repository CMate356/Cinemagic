using Cinemagic.Models;
using Cinemagic.Services;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Tests;

// B3: recenzii doar cu comanda platita, una per client si produs, cele ascunse nu intra in medie
public class ReviewServiceTests
{
    [Fact]
    public async Task Customer_without_an_order_cannot_review()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db);

        var result = await new ReviewService(db).SaveAsync(user.Id, product.Id, 5, "Super");

        Assert.Equal(ReviewSaveResult.NotAllowed, result);
        Assert.Equal(0, await db.Reviews.CountAsync());
    }

    [Fact]
    public async Task Unpaid_order_does_not_allow_a_review()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db);
        var dm = await TestData.AddDeliveryAsync(db);
        await TestData.AddOrderAsync(db, user, dm, OrderStatus.Pending, (product, 1));

        var result = await new ReviewService(db).SaveAsync(user.Id, product.Id, 5, "Super");

        Assert.Equal(ReviewSaveResult.NotAllowed, result);
    }

    [Fact]
    public async Task Paid_order_allows_one_review_and_a_second_one_updates_it()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db);
        var dm = await TestData.AddDeliveryAsync(db);
        await TestData.AddOrderAsync(db, user, dm, OrderStatus.Paid, (product, 1));
        var service = new ReviewService(db);

        Assert.Equal(ReviewSaveResult.Created, await service.SaveAsync(user.Id, product.Id, 5, "Super"));
        Assert.Equal(ReviewSaveResult.Updated, await service.SaveAsync(user.Id, product.Id, 3, "OK"));

        var review = await db.Reviews.AsNoTracking().SingleAsync();
        Assert.Equal(3, review.Rating);
        Assert.Equal("OK", review.Comment);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task Rating_outside_1_to_5_is_invalid(int rating)
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db);

        var result = await new ReviewService(db).SaveAsync(user.Id, product.Id, rating, null);

        Assert.Equal(ReviewSaveResult.Invalid, result);
    }

    [Fact]
    public async Task Hidden_reviews_are_not_counted_in_the_average()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var u1 = await TestData.AddUserAsync(db, "a@test.ro");
        var u2 = await TestData.AddUserAsync(db, "b@test.ro");
        var product = await TestData.AddProductAsync(db);
        db.Reviews.Add(new Review { UserId = u1.Id, ProductId = product.Id, Rating = 5 });
        db.Reviews.Add(new Review { UserId = u2.Id, ProductId = product.Id, Rating = 1, IsHidden = true });
        await db.SaveChangesAsync();

        var ratings = await new ReviewService(db).GetRatingsAsync([product.Id]);

        Assert.Equal(5.0, ratings[product.Id].Average);
        Assert.Equal(1, ratings[product.Id].Count);
    }

    [Fact]
    public async Task Admin_toggle_hides_and_shows_a_review()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db);
        db.Reviews.Add(new Review { UserId = user.Id, ProductId = product.Id, Rating = 4 });
        await db.SaveChangesAsync();
        var service = new ReviewService(db);

        Assert.True(await service.ToggleHiddenAsync(user.Id, product.Id));
        Assert.False(await service.ToggleHiddenAsync(user.Id, product.Id));
        Assert.Null(await service.ToggleHiddenAsync(user.Id, 9999));
    }
}