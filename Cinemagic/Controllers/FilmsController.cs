using Cinemagic.Data;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers
{
    public class FilmsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IScreeningScheduleService _scheduleService;
        private readonly IRecommendationService _recommendations;

        public FilmsController(
            ApplicationDbContext context,
            IScreeningScheduleService scheduleService,
            IRecommendationService recommendations)
        {
            _context = context;
            _scheduleService = scheduleService;
            _recommendations = recommendations;
        }

        public async Task<IActionResult> SelectCinema(string name, int? id)
        {
            var lowerName = name?.Trim().ToLower();
            var cinema = await _context.Cinemas
                .FirstOrDefaultAsync(c => (id.HasValue && c.Id == id.Value) || (lowerName != null && c.Name != null && c.Name.ToLower().Contains(lowerName)));

            if (cinema != null)
            {
                HttpContext.Session.SetInt32("SelectedCinemaId", cinema.Id);
                HttpContext.Session.SetString("SelectedCinemaName", cinema.Name);
                return RedirectToAction("Index");
            }

            return RedirectToAction("Index", "Home");
        }

        public async Task<IActionResult> Index(DateTime? date, string? format, string? search, int? cinemaId, string? sortBy)
        {
            if (!cinemaId.HasValue)
            {
                cinemaId = HttpContext.Session.GetInt32("SelectedCinemaId");
            }

            if (!cinemaId.HasValue)
            {
                return RedirectToAction("Index", "Home", new { returnUrl = Request.Path });
            }

            var cinema = await _context.Cinemas.FindAsync(cinemaId.Value);
            if (cinema == null)
            {
                return RedirectToAction("Index", "Home");
            }

            HttpContext.Session.SetInt32("SelectedCinemaId", cinema.Id);
            HttpContext.Session.SetString("SelectedCinemaName", cinema.Name);

            var targetDate = date?.Date ?? DateTime.Today;

            var hasAnyOnTargetDate = await _context.Screenings
                .AnyAsync(s => s.CinemaId == cinemaId.Value && s.StartTime.Date == targetDate
                               && s.Product != null && s.Product.IsActive);

            if (!hasAnyOnTargetDate && !date.HasValue)
            {
                var nextScreeningDate = await _context.Screenings
                    .Where(s => s.CinemaId == cinemaId.Value && s.StartTime.Date >= DateTime.Today
                                && s.Product != null && s.Product.IsActive)
                    .OrderBy(s => s.StartTime)
                    .Select(s => (DateTime?)s.StartTime.Date)
                    .FirstOrDefaultAsync();

                if (nextScreeningDate.HasValue)
                {
                    targetDate = nextScreeningDate.Value;
                }
                else
                {
                    var fallbackDate = await _context.Screenings
                        .Where(s => s.CinemaId == cinemaId.Value && s.Product != null && s.Product.IsActive)
                        .OrderByDescending(s => s.StartTime)
                        .Select(s => (DateTime?)s.StartTime.Date)
                        .FirstOrDefaultAsync();

                    if (fallbackDate.HasValue)
                    {
                        targetDate = fallbackDate.Value;
                    }
                }
            }

            // Filmele dezactivate din admin nu mai apar in program
            var query = _context.Screenings
                .Include(s => s.Product)
                    .ThenInclude(p => p!.FilmDetails)
                        .ThenInclude(fd => fd!.FilmGenres)
                            .ThenInclude(fg => fg!.Genre)
                .Include(s => s.Cinema)
                .Where(s => s.CinemaId == cinemaId.Value && s.StartTime.Date == targetDate
                            && s.Product != null && s.Product.IsActive);

            if (!string.IsNullOrWhiteSpace(format))
            {
                query = query.Where(s => s.Format == format);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(s => s.Product != null
                                         && s.Product.Title != null
                                         && s.Product.Title.ToLower().Contains(term));
            }

            query = sortBy switch
            {
                "time_desc" => query.OrderByDescending(s => s.StartTime).ThenBy(s => s.Id),
                "price_asc" => query.OrderBy(s => s.Price).ThenBy(s => s.StartTime),
                "price_desc" => query.OrderByDescending(s => s.Price).ThenBy(s => s.StartTime),
                "title_asc" => query.OrderBy(s => s.Product!.Title).ThenBy(s => s.StartTime),
                _ => query.OrderBy(s => s.StartTime).ThenBy(s => s.Id)
            };

            var screeningsList = await query.ToListAsync();

            var formats = await _context.Screenings
                .Where(s => s.CinemaId == cinemaId.Value)
                .Select(s => s.Format)
                .Distinct()
                .ToListAsync();

            ViewData["SortBy"] = sortBy ?? string.Empty;

            var viewModel = new FilmIndexViewModel
            {
                SelectedCinema = cinema,
                Screenings = screeningsList,
                SelectedDate = targetDate,
                SelectedFormat = format,
                SearchQuery = search,
                AvailableFormats = formats
            };

            return View(viewModel);
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            // Un film dezactivat da 404 si prin link direct
            var film = await _context.Products
                .Include(p => p.Category)
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd!.FilmGenres)
                        .ThenInclude(fg => fg!.Genre)
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd!.Directors)
                        .ThenInclude(d => d!.Person)
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd!.CastMembers)
                        .ThenInclude(cm => cm!.Person)
                .FirstOrDefaultAsync(p => p.Id == id && p.FilmDetails != null && p.IsActive);

            if (film == null)
                return NotFound();

            var selectedCinemaId = HttpContext.Session.GetInt32("SelectedCinemaId");
            var rangeStart = DateTime.Now;
            var rangeEndExclusive = DateTime.Today.AddDays(7);

            var screeningsQuery = _context.Screenings
                .Include(s => s.Cinema)
                .Where(s => s.ProductId == film.Id
                            && s.StartTime >= rangeStart
                            && s.StartTime < rangeEndExclusive);

            if (selectedCinemaId.HasValue)
            {
                screeningsQuery = screeningsQuery.Where(s => s.CinemaId == selectedCinemaId.Value);
            }

            var screenings = await screeningsQuery
                .OrderBy(s => s.StartTime)
                .ToListAsync();

            if (screenings.Count == 0 && selectedCinemaId.HasValue)
            {
                screenings = await _context.Screenings
                    .Include(s => s.Cinema)
                    .Where(s => s.ProductId == film.Id
                                && s.StartTime >= rangeStart
                                && s.StartTime < rangeEndExclusive)
                    .OrderBy(s => s.StartTime)
                    .ToListAsync();
            }

            var similarFilms = await _recommendations.GetSimilarFilmsAsync(film.Id, count: 4);

            var viewModel = new FilmDetailsViewModel
            {
                Film = film,
                Screenings = screenings,
                SimilarFilms = similarFilms,
                SelectedCinemaId = selectedCinemaId
            };

            return View(viewModel);
        }
    }
}