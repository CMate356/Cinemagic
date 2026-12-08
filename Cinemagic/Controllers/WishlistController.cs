using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Cinemagic.Controllers
{
    [Authorize]
    public class WishlistController(ApplicationDbContext context) : Controller
    {
        private int GetCurrentUserId()
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier);
            return claim != null && int.TryParse(claim.Value, out var id) ? id : 0;
        }

        private IActionResult RedirectBackOrIndex()
        {
            var referer = Request.Headers["Referer"].ToString();
            return !string.IsNullOrEmpty(referer) && Url.IsLocalUrl(referer)
                ? LocalRedirect(referer)
                : RedirectToAction(nameof(Index));
        }

        // GET: /Wishlist
        public async Task<IActionResult> Index()
        {
            var userId = GetCurrentUserId();
            if (userId == 0) return Challenge();

            var items = await context.Wishlists
                .Include(w => w.Product)
                    .ThenInclude(p => p!.Category)
                .Where(w => w.UserId == userId)
                .ToListAsync();

            return View(items);
        }

        // POST: /Wishlist/Toggle
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Toggle(int productId, bool stayOnWishlist = false)
        {
            var userId = GetCurrentUserId();
            if (userId == 0) return Challenge();

            var productExists = await context.Products.AnyAsync(p => p.Id == productId);
            if (!productExists) return NotFound();

            var existing = await context.Wishlists
                .FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == productId);

            if (existing != null)
            {
                context.Wishlists.Remove(existing);
                TempData["WarningMessage"] = "Removed from wishlist.";
            }
            else
            {
                context.Wishlists.Add(new Wishlist
                {
                    UserId = userId,
                    ProductId = productId
                });
                TempData["WarningMessage"] = "Added to wishlist.";
            }

            await context.SaveChangesAsync();

            if (stayOnWishlist)
                return RedirectToAction(nameof(Index));

            return RedirectBackOrIndex();
        }

        // POST: /Wishlist/Remove
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Remove(int productId)
        {
            var userId = GetCurrentUserId();
            if (userId == 0) return Challenge();

            var existing = await context.Wishlists
                .FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == productId);

            if (existing != null)
            {
                context.Wishlists.Remove(existing);
                await context.SaveChangesAsync();
                TempData["WarningMessage"] = "Removed from wishlist.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}