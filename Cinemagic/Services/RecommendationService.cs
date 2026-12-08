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
                return await _context.Products
                    .Include(p => p.FilmDetails)
                        .ThenInclude(fd => fd.FilmGenres)
                    .Where(p => p.FilmDetails != null && p.Id != filmProductId)
                    .Take(count)
                    .ToListAsync();
            }

            var targetGenreIds = targetFilm.FilmDetails.FilmGenres
                .Select(fg => fg.GenreId)
                .ToHashSet();

            var targetDirectorIds = targetFilm.FilmDetails.Directors
                .Select(d => d.PersonId)
                .ToHashSet();

            var targetRating = targetFilm.FilmDetails.AgeRating;

            var candidates = await _context.Products
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd.FilmGenres)
                        .ThenInclude(fg => fg.Genre)
                .Include(p => p.FilmDetails)
                    .ThenInclude(fd => fd.Directors)
                .Where(p => p.FilmDetails != null && p.Id != filmProductId)
                .ToListAsync();

            return candidates
                .Select(p =>
                {
                    var details = p.FilmDetails!;
                    int sharedGenres = details.FilmGenres.Count(fg => targetGenreIds.Contains(fg.GenreId));
                    int sharedDirectors = details.Directors.Count(d => targetDirectorIds.Contains(d.PersonId));
                    int sameRating = string.Equals(details.AgeRating, targetRating, StringComparison.OrdinalIgnoreCase) ? 1 : 0;

                    int score = (sharedGenres * 3) + (sharedDirectors * 4) + sameRating;
                    return new { Product = p, Score = score };
                })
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

                var interactedIds = new HashSet<int>(wishlistProductIds);

                interactedIds.UnionWith(
                    orderedProductIds.Where(id => id.HasValue).Select(id => id!.Value));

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

                var preferredCategoryIds = interactedProducts
                    .Select(p => p.CategoryId)
                    .ToHashSet();

                var candidates = await _context.Products
                    .Include(p => p.Category)
                    .Include(p => p.FilmDetails)
                        .ThenInclude(fd => fd.FilmGenres)
                            .ThenInclude(fg => fg.Genre)
                    .Where(p => !interactedIds.Contains(p.Id))
                    .ToListAsync();

                if (candidates.Count > 0)
                {
                    return candidates
                        .Select(p =>
                        {
                            int genreMatches = p.FilmDetails?.FilmGenres.Count(fg => preferredGenreIds.Contains(fg.GenreId)) ?? 0;
                            int categoryMatch = preferredCategoryIds.Contains(p.CategoryId) ? 1 : 0;
                            int score = (genreMatches * 3) + (categoryMatch * 2);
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
                    .Where(p => topReviewedIds.Contains(p.Id))
                    .ToListAsync();

                if (reviewedProducts.Count >= count)
                {
                    return reviewedProducts.Take(count).ToList();
                }
            }

            return await _context.Products
                .Include(p => p.Category)
                .OrderBy(p => p.Id)
                .Take(count)
                .ToListAsync();
        }
    }
}