using Cinemagic.Data;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers.Admin
{
    // B3: adminul poate ascunde o recenzie (nu o sterge)
    [Authorize(Roles = "Admin")]
    [Route("Admin/Reviews")]
    public class AdminReviewsController(ApplicationDbContext db, ReviewService reviews) : Controller
    {
        [HttpGet("")]
        public async Task<IActionResult> Index(bool? hidden)
        {
            var query = db.Reviews.AsNoTracking()
                .Include(r => r.User)
                .Include(r => r.Product)
                .AsQueryable();
            if (hidden.HasValue) query = query.Where(r => r.IsHidden == hidden.Value);

            return View(new AdminReviewListViewModel
            {
                Reviews = await query.OrderByDescending(r => r.CreatedAt).Take(200).ToListAsync(),
                Hidden = hidden
            });
        }

        [HttpPost("ToggleHidden/{productId:int}/{userId:int}"), ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleHidden(int productId, int userId)
        {
            var isHidden = await reviews.ToggleHiddenAsync(userId, productId);
            if (isHidden is null) return NotFound();

            TempData["SuccessMessage"] = isHidden.Value ? "The review is now hidden." : "The review is visible again.";
            return RedirectToAction(nameof(Index));
        }
    }
}