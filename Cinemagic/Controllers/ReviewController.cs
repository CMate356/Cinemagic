using Cinemagic.Data;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers
{
    // B3: recenzii si note. Verificarea "a cumparat produsul" se face pe server, in ReviewService.
    [Route("Reviews")]
    public class ReviewsController(ApplicationDbContext db, ReviewService reviews, CurrentUserService currentUser) : Controller
    {
        // Pagina de recenzii pentru produsele fara pagina proprie (snacks, merch)
        [HttpGet("Product/{id:int}")]
        public async Task<IActionResult> Product(int id)
        {
            var product = await db.Products.AsNoTracking()
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Id == id && p.IsActive);
            return product is null ? NotFound() : View(product);
        }

        [Authorize]
        [HttpPost("Create"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ReviewInputModel input)
        {
            var back = !string.IsNullOrEmpty(input.ReturnUrl) && Url.IsLocalUrl(input.ReturnUrl)
                ? input.ReturnUrl
                : Url.Action(nameof(Product), new { id = input.ProductId }) ?? "/";

            if (!ModelState.IsValid)
            {
                TempData["WarningMessage"] = "Choose a rating from 1 to 5 and keep the comment under 1000 characters.";
                return LocalRedirect(back);
            }

            var userId = await currentUser.GetUserIdAsync(User);
            if (userId is null) return Challenge();

            var result = await reviews.SaveAsync(userId.Value, input.ProductId, input.Rating, input.Comment);
            switch (result)
            {
                case ReviewSaveResult.ProductNotFound:
                    return NotFound();
                case ReviewSaveResult.NotAllowed:
                    TempData["WarningMessage"] = "Only customers with a paid order for this product can review it.";
                    break;
                case ReviewSaveResult.Invalid:
                    TempData["WarningMessage"] = "Choose a rating from 1 to 5 and keep the comment under 1000 characters.";
                    break;
                case ReviewSaveResult.Updated:
                    TempData["SuccessMessage"] = "Your review was updated.";
                    break;
                default:
                    TempData["SuccessMessage"] = "Thank you! Your review was added.";
                    break;
            }
            return LocalRedirect(back);
        }
    }
}