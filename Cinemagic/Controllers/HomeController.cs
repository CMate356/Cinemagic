using System.Diagnostics;
using System.Security.Claims;
using Cinemagic.Data;
using Cinemagic.Infrastructure;
using Cinemagic.Models;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers;

public class HomeController : Controller
{
    private readonly ApplicationDbContext _context;
    private readonly ICinemaService _cinemas;
    private readonly IRecommendationService _recommendations;

    public HomeController(
        ApplicationDbContext context,
        ICinemaService cinemas,
        IRecommendationService recommendations)
    {
        _context = context;
        _cinemas = cinemas;
        _recommendations = recommendations;
    }

    // GET /  or  /?q=cluj&filmSearch=dune
    [HttpGet]
    public async Task<IActionResult> Index(string? q, string? filmSearch)
    {
        int? userId = null;
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (int.TryParse(userIdClaim, out var parsedUserId))
        {
            userId = parsedUserId;
        }

        var recommended = await _recommendations.GetPersonalizedRecommendationsAsync(userId, count: 4);
        var filmResults = new List<FilmCinemaAvailabilityItem>();

        if (!string.IsNullOrWhiteSpace(filmSearch))
        {
            var term = filmSearch.Trim().ToLower();

            var matchingScreenings = await _context.Screenings
                .Include(s => s.Product)
                    .ThenInclude(p => p!.FilmDetails)
                .Include(s => s.Cinema)
                .Where(s => s.Product != null
                            && s.Product.IsActive
                            && s.Product.FilmDetails != null
                            && s.Product.Title != null
                            && s.Product.Title.ToLower().Contains(term)
                            && s.Cinema != null)
                .ToListAsync();

            filmResults = matchingScreenings
                .GroupBy(s => s.Product!.Id)
                .Select(g => new FilmCinemaAvailabilityItem
                {
                    Film = g.First().Product!,
                    AvailableCinemas = g
                        .Select(s => s.Cinema!)
                        .GroupBy(c => c.Id)
                        .Select(cg => cg.First())
                        .OrderBy(c => c.Name)
                        .ToList()
                })
                .OrderBy(x => x.Film.Title)
                .ToList();
        }

        var model = new CinemaSelectionViewModel
        {
            Query = q ?? string.Empty,
            SelectedCinemaId = SelectedCinema.Get(Request),
            Cinemas = (await _cinemas.SearchAsync(q)).ToList(),
            RecommendedProducts = recommended,
            IsPersonalizedRecommendations = userId.HasValue,
            FilmSearch = filmSearch,
            FilmSearchResults = filmResults
        };

        return View(model);
    }

    [HttpGet]
    public IActionResult Privacy() => View();

    [HttpGet]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() =>
        View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}