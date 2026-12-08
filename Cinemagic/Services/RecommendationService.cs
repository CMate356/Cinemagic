using System.Linq;
using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services
{
    public class RecommendationService : IRecommendationService
    {
        private readonly ApplicationDbContext _context;

        public RecommendationService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<Product>> GetSimilarFilmsAsync(int filmProductId, int count = 4)
        {
            var targetFilm = await _context.Products
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd.FilmGenres)
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd.Directors)
                .FirstOrDefaultAsync(p => p.Id == filmProductId && p.FilmDetails != null);

            if (targetFilm?.FilmDetails == null)
            {
                return new List<Product>();
            }

            var targetGenreIds = targetFilm.FilmDetails.FilmGenres
                .Select(fg => fg.GenreId)
                .ToHashSet();

            var targetDirectorIds = targetFilm.FilmDetails.Directors
                .Select(d => d.PersonId)
                .ToHashSet();

            // Dacă filmul curent nu are nici genuri setate, nici regizori, nu putem garanta similitudine reală
            if (targetGenreIds.Count == 0 && targetDirectorIds.Count == 0)
            {
                return new List<Product>();
            }

            var targetRating = targetFilm.FilmDetails.AgeRating;

            // Doar filme active (cele dezactivate din admin nu se recomanda)
            var candidates = await _context.Products
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd.FilmGenres)
                        .ThenInclude(fg => fg.Genre)
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd.Directors)
                .Where(p => p.FilmDetails != null && p.Id != filmProductId && p.IsActive)
                .ToListAsync();

            return candidates
                .Select(p =>
                {
                    var details = p.FilmDetails!;
                    int sharedGenres = details.FilmGenres.Count(fg => targetGenreIds.Contains(fg.GenreId));
                    int sharedDirectors = details.Directors.Count(d => targetDirectorIds.Contains(d.PersonId));
                    bool hasRealMatch = sharedGenres > 0 || sharedDirectors > 0;

                    int sameRating = !string.IsNullOrWhiteSpace(targetRating) &&
                                     string.Equals(details.AgeRating, targetRating, StringComparison.OrdinalIgnoreCase)
                        ? 1
                        : 0;

                    int score = hasRealMatch
                        ? (sharedGenres * 5) + (sharedDirectors * 4) + sameRating
                        : 0;

                    return new { Product = p, Score = score, HasRealMatch = hasRealMatch };
                })
                .Where(x => x.HasRealMatch && x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Product.Title)
                .Take(count)
                .Select(x => x.Product)
                .ToList();
        }

        public async Task<List<Product>> GetPersonalizedRecommendationsAsync(int? userId, int count = 4)
        {
            if (userId.HasValue)
            {
                var wishlistProductIds = await _context.Wishlists
                    .Where(w => w.UserId == userId.Value)
                    .Select(w => w.ProductId)
                    .ToListAsync();

                var orderedProductIds = await _context.Orders
                    .Where(o => o.UserId == userId.Value)
                    .SelectMany(o => o.OrderItems)
                    .Select(oi => oi.ProductId)
                    .ToListAsync();

                var cartItems = await _context.Carts
                    .Where(c => c.UserId == userId.Value)
                    .SelectMany(c => c.CartItems)
                    .Include(ci => ci.Screening)
                        .ThenInclude(s => s!.Product)
                            .ThenInclude(p => p!.FilmDetails)
                                .ThenInclude(fd => fd!.FilmGenres)
                    .ToListAsync();

                var cartProductIds = cartItems
                    .Where(ci => ci.ProductId.HasValue)
                    .Select(ci => ci.ProductId!.Value)
                    .ToList();

                var cartTicketFilms = cartItems
                    .Where(ci => ci.Screening?.Product != null)
                    .Select(ci => ci.Screening!.Product!)
                    .DistinctBy(p => p.Id)
                    .ToList();

                int totalTicketsInCart = cartItems
                    .Where(ci => ci.ScreeningId.HasValue)
                    .Sum(ci => ci.Quantity);

                var interactedIds = new HashSet<int>(wishlistProductIds);
                interactedIds.UnionWith(orderedProductIds.Where(id => id.HasValue).Select(id => id!.Value));
                interactedIds.UnionWith(cartProductIds);
                interactedIds.UnionWith(cartTicketFilms.Select(f => f.Id));

                var interactedProducts = await _context.Products
                    .Include(p => p.FilmDetails)
                        .ThenInclude(fd => fd.FilmGenres)
                    .Where(p => interactedIds.Contains(p.Id))
                    .ToListAsync();

                var preferredGenreIds = interactedProducts
                    .Where(p => p.FilmDetails != null)
                    .SelectMany(p => p.FilmDetails!.FilmGenres)
                    .Select(fg => fg.GenreId)
                    .ToHashSet();

                // Adăugăm explicit genurile filmelor pentru care are bilete în coș
                foreach (var film in cartTicketFilms)
                {
                    if (film.FilmDetails != null)
                    {
                        foreach (var fg in film.FilmDetails.FilmGenres)
                        {
                            preferredGenreIds.Add(fg.GenreId);
                        }
                    }
                }

                var preferredCategoryIds = interactedProducts
                    .Select(p => p.CategoryId)
                    .ToHashSet();

                foreach (var film in cartTicketFilms)
                {
                    preferredCategoryIds.Add(film.CategoryId);
                }

                var candidates = await _context.Products
                    .Include(p => p.Category)
                    .Include(p => p.FilmDetails)
                        .ThenInclude(fd => fd.FilmGenres)
                            .ThenInclude(fg => fg.Genre)
                    .Where(p => !interactedIds.Contains(p.Id) && p.IsActive)
                    .ToListAsync();

                if (candidates.Count > 0)
                {
                    return candidates
                        .Select(p =>
                        {
                            int genreMatches = p.FilmDetails?.FilmGenres.Count(fg => preferredGenreIds.Contains(fg.GenreId)) ?? 0;
                            int categoryMatch = preferredCategoryIds.Contains(p.CategoryId) ? 1 : 0;

                            // Dacă utilizatorul are bilete în coș, ridicăm ușor produsele non-film disponibile în stoc (snacks/merch)
                            bool isCompanionItem = p.FilmDetails == null && totalTicketsInCart > 0 && p.StockQuantity > 0;
                            int companionBoost = isCompanionItem ? Math.Min(2, totalTicketsInCart) : 0;

                            int score = (genreMatches * 3) + (categoryMatch * 2) + companionBoost;
                            return new { Product = p, Score = score };
                        })
                        .OrderByDescending(x => x.Score)
                        .ThenBy(x => x.Product.Title)
                        .Take(count)
                        .Select(x => x.Product)
                        .ToList();
                }
            }

            // Fallback: produse bine recenzate sau catalog general
            var topReviewedIds = await _context.Reviews
                .Where(r => !r.IsHidden && r.Product != null && r.Product.IsActive)
                .GroupBy(r => r.ProductId)
                .OrderByDescending(g => g.Average(r => r.Rating))
                .ThenByDescending(g => g.Count())
                .Select(g => g.Key)
                .Take(count)
                .ToListAsync();

            if (topReviewedIds.Count > 0)
            {
                var reviewedProducts = await _context.Products
                    .Include(p => p.Category)
                    .Where(p => topReviewedIds.Contains(p.Id) && p.IsActive)
                    .ToListAsync();

                if (reviewedProducts.Count >= count)
                {
                    return reviewedProducts.Take(count).ToList();
                }
            }

            return await _context.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive)
                .OrderBy(p => p.Id)
                .Take(count)
                .ToListAsync();
        }
    }
}