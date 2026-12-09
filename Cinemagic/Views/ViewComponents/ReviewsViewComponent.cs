using System.Security.Claims;
using Cinemagic.Services;
using Microsoft.AspNetCore.Mvc;

namespace Cinemagic.ViewComponents
{
    // Sectiunea de recenzii, refolosita pe pagina filmului si pe pagina de recenzii a produsului.
    // Se apeleaza din view cu: @await Component.InvokeAsync("Reviews", new { productId = ... })
    public class ReviewsViewComponent(ReviewService reviews) : ViewComponent
    {
        public async Task<IViewComponentResult> InvokeAsync(int productId)
        {
            int? userId = int.TryParse(UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                ? id
                : null;

            var returnUrl = $"{Request.Path}{Request.QueryString}#reviews";
            var section = await reviews.GetSectionAsync(productId, userId, returnUrl);

            return section is null ? Content(string.Empty) : View(section);
        }
    }
}