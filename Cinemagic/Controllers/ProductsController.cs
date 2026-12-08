using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Cinemagic.Controllers
{
    public class ProductsController : Controller
    {
        private readonly ApplicationDbContext _context;

        public ProductsController(ApplicationDbContext context)
        {
            _context = context;
        }

        private async Task LoadWishlistIdsAsync()
        {
            var wishlistIds = new HashSet<int>();
            if (User.Identity?.IsAuthenticated == true)
            {
                var claim = User.FindFirst(ClaimTypes.NameIdentifier);
                if (claim != null && int.TryParse(claim.Value, out var userId))
                {
                    var ids = await _context.Wishlists
                        .Where(w => w.UserId == userId)
                        .Select(w => w.ProductId)
                        .ToListAsync();
                    wishlistIds = ids.ToHashSet();
                }
            }
            ViewData["WishlistIds"] = wishlistIds;
        }

        private async Task<List<Product>> QueryFilteredProductsAsync(
            string defaultCategory,
            List<string>? categories,
            decimal? minPrice,
            decimal? maxPrice,
            bool inStockOnly,
            string? sortBy)
        {
            if (minPrice.HasValue && minPrice.Value < 0m)
            {
                minPrice = 0m;
            }

            if (maxPrice.HasValue && maxPrice.Value < 0m)
            {
                maxPrice = 0m;
            }

            var query = _context.Products
                .Include(p => p.Category)
                .Include(p => p.FilmDetails)
                .AsQueryable();

            if (categories != null && categories.Any())
            {
                query = query.Where(p => p.Category != null && categories.Contains(p.Category.Name));
            }
            else if (string.Equals(defaultCategory, "Snacks", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(p => p.Category != null &&
                    (p.Category.Name == "Snacks & Gift Cards" || p.Category.Name == "Snacks"));
            }
            else
            {
                query = query.Where(p => p.Category != null && p.Category.Name == defaultCategory);
            }

            if (minPrice.HasValue)
            {
                query = query.Where(p => p.Price >= minPrice.Value);
            }

            if (maxPrice.HasValue)
            {
                query = query.Where(p => p.Price <= maxPrice.Value);
            }

            if (inStockOnly)
            {
                query = query.Where(p => p.StockQuantity > 0);
            }

            query = sortBy switch
            {
                "price_asc" => query.OrderBy(p => p.Price).ThenBy(p => p.Id),
                "price_desc" => query.OrderByDescending(p => p.Price).ThenBy(p => p.Id),
                "date_desc" => query.OrderByDescending(p => p.FilmDetails != null ? p.FilmDetails.ReleaseDate : DateTime.MinValue)
                                    .ThenByDescending(p => p.Id),
                "date_asc" => query.OrderBy(p => p.FilmDetails != null ? p.FilmDetails.ReleaseDate : DateTime.MaxValue)
                                   .ThenBy(p => p.Id),
                _ => query.OrderBy(p => p.Id)
            };

            ViewData["CurrentCategories"] = categories ?? new List<string>();
            ViewData["MinPrice"] = minPrice;
            ViewData["MaxPrice"] = maxPrice;
            ViewData["InStockOnly"] = inStockOnly;
            ViewData["SortBy"] = sortBy ?? string.Empty;

            return await query.ToListAsync();
        }

        // Acțiune dedicată pentru Snacks
        public async Task<IActionResult> Snacks(
            List<string> categories,
            decimal? minPrice,
            decimal? maxPrice,
            bool inStockOnly,
            string? sortBy)
        {
            await LoadWishlistIdsAsync();
            var products = await QueryFilteredProductsAsync("Snacks", categories, minPrice, maxPrice, inStockOnly, sortBy);
            return View(products);
        }

        // Acțiune dedicată pentru Merch
        public async Task<IActionResult> Merch(
            List<string> categories,
            decimal? minPrice,
            decimal? maxPrice,
            bool inStockOnly,
            string? sortBy)
        {
            await LoadWishlistIdsAsync();
            var products = await QueryFilteredProductsAsync("Merch", categories, minPrice, maxPrice, inStockOnly, sortBy);
            return View(products);
        }
    }
}