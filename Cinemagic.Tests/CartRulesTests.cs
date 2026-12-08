using System.Security.Claims;
using Cinemagic.Controllers;
using Cinemagic.Data;
using Cinemagic.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Tests;

// A3: in cos nu poti pune mai mult decat stocul
public class CartRulesTests
{
    private static CartController CreateController(ApplicationDbContext db, int userId)
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "Test"))
        };
        return new CartController(db, new SeatReservationService(), new NoRecommendations())
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new InMemoryTempDataProvider())
        };
    }

    [Fact]
    public async Task Adding_more_than_stock_is_rejected()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db, stock: 2);

        await CreateController(db, user.Id).Add(product.Id, null, quantity: 3);

        Assert.Equal(0, await db.CartItems.CountAsync());
    }

    [Fact]
    public async Task Adding_within_stock_creates_a_cart_item()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db, stock: 5);

        await CreateController(db, user.Id).Add(product.Id, null, quantity: 2);

        var item = await db.CartItems.SingleAsync();
        Assert.Equal(2, item.Quantity);
    }

    [Fact]
    public async Task Adding_again_over_stock_keeps_the_previous_quantity()
    {
        using var testDb = new TestDb();
        using var db = testDb.NewContext();
        var user = await TestData.AddUserAsync(db);
        var product = await TestData.AddProductAsync(db, stock: 2);
        var controller = CreateController(db, user.Id);

        await controller.Add(product.Id, null, quantity: 2);
        await controller.Add(product.Id, null, quantity: 1);

        var item = await db.CartItems.AsNoTracking().SingleAsync();
        Assert.Equal(2, item.Quantity);
    }
}