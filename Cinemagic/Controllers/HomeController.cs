using System.Security.Claims;
using Cinemagic.Infrastructure;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Cinemagic.Controllers;

public class HomeController : Controller
{
    private readonly ICinemaService _cinemas;
    private readonly IRecommendationService _recommendations;

    public HomeController(ICinemaService cinemas, IRecommendationService recommendations)
    {
        _cinemas = cinemas;
        _recommendations = recommendations;
    }

    // GET /  or  /?q=cluj
    [HttpGet]
    public async Task<IActionResult> Index(string? q)
    {
        int? userId = null;
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (int.TryParse(userIdClaim, out var parsedUserId))
        {
            userId = parsedUserId;
        }

        var recommended = await _recommendations.GetPersonalizedRecommendationsAsync(userId, count: 4);

        var model = new CinemaSelectionViewModel
        {
            Query = q,
            SelectedCinemaId = SelectedCinema.Get(Request),
            Cinemas = (await _cinemas.SearchAsync(q)).ToList(),
            RecommendedProducts = recommended,
            IsPersonalizedRecommendations = userId.HasValue
        };

        return View(model);
    }
}