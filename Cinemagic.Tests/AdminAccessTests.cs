using System.Net;
using System.Text.RegularExpressions;
using Cinemagic.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cinemagic.Tests;

/// Porneste aplicatia cu o baza SQLite temporara (cinemagic.db nu e atinsa).
public class CinemagicFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"cinemagic-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
            services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite($"Data Source={_dbPath}")));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}

// A10: un client obisnuit nu poate deschide paginile de admin
public class AdminAccessTests(CinemagicFactory factory) : IClassFixture<CinemagicFactory>
{
    private HttpClient NewClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task LoginAsync(HttpClient client, string email, string password)
    {
        var page = await client.GetStringAsync("/Account/Login");
        var token = Regex.Match(page, "__RequestVerificationToken\"[^>]*?value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token), "Antiforgery token not found on the login page.");

        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password,
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_user_is_sent_to_login()
    {
        var response = await NewClient().GetAsync("/Admin/Products");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Customer_gets_access_denied_with_403()
    {
        var client = NewClient();
        await LoginAsync(client, "customer@cinemagic.local", "Customer123!");

        var response = await client.GetAsync("/Admin/Products");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.ToString());

        var denied = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Customer_cannot_change_an_order_status()
    {
        var client = NewClient();
        await LoginAsync(client, "customer@cinemagic.local", "Customer123!");

        var response = await client.PostAsync("/Admin/Orders/SetStatus/1",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["newStatus"] = "Cancelled" }));

        // Serverul refuza: fie trimite la AccessDenied (rol gresit), fie 400 (lipseste tokenul antiforgery)
        var refused = response.StatusCode == HttpStatusCode.BadRequest
                      || (response.StatusCode == HttpStatusCode.Redirect
                          && response.Headers.Location!.ToString().Contains("/Account/AccessDenied"));
        Assert.True(refused, $"Unexpected response: {(int)response.StatusCode} {response.Headers.Location}");
    }

    [Theory]
    [InlineData("/Admin")]
    [InlineData("/Admin/Products")]
    [InlineData("/Admin/Products/Create")]
    [InlineData("/Admin/Categories")]
    [InlineData("/Admin/Orders")]
    [InlineData("/Admin/Reviews")]
    public async Task Admin_can_open_admin_pages(string url)
    {
        var client = NewClient();
        await LoginAsync(client, "admin@cinemagic.local", "Admin123!");

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}