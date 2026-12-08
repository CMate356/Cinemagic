using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;

namespace Cinemagic.Controllers
{
    [Authorize]
    public class CartController(
        ApplicationDbContext context,
        SeatReservationService seatReservation,
        IRecommendationService recommendations) : Controller
    {
        private int GetCurrentUserId()
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier);
            return claim != null && int.TryParse(claim.Value, out var id) ? id : 0;
        }

        private string GetHolderKey() => $"user:{GetCurrentUserId()}";

        private string GetSeatsSessionKey(int cartId) => $"Cinemagic_CartSeats_{cartId}";

        private Dictionary<int, string> LoadScreeningSeatsMap(int cartId)
        {
            var json = HttpContext.Session.GetString(GetSeatsSessionKey(cartId));
            if (string.IsNullOrWhiteSpace(json))
                return new Dictionary<int, string>();

            try
            {
                return JsonSerializer.Deserialize<Dictionary<int, string>>(json)
                       ?? new Dictionary<int, string>();
            }
            catch
            {
                return new Dictionary<int, string>();
            }
        }

        private void SaveScreeningSeatsMap(int cartId, Dictionary<int, string> map)
        {
            HttpContext.Session.SetString(GetSeatsSessionKey(cartId), JsonSerializer.Serialize(map));
        }

        private async Task<Cart> GetOrCreateCartAsync(int userId)
        {
            var cart = await context.Carts
                .Include(c => c.CartItems)
                    .ThenInclude(i => i.Product)
                        .ThenInclude(p => p!.Category)
                .Include(c => c.CartItems)
                    .ThenInclude(i => i.Screening)
                        .ThenInclude(s => s!.Product)
                .Include(c => c.CartItems)
                    .ThenInclude(i => i.Screening)
                        .ThenInclude(s => s!.Cinema)
                .FirstOrDefaultAsync(c => c.UserId == userId);

            if (cart == null)
            {
                cart = new Cart
                {
                    UserId = userId,
                    UpdatedAt = DateTime.Now
                };
                context.Carts.Add(cart);
                await context.SaveChangesAsync();
            }

            return cart;
        }

        private static decimal GetItemUnitPrice(CartItem item)
        {
            if (item.Screening != null)
                return item.Screening.Price;

            return item.Product?.Price ?? 0m;
        }

        private IActionResult RedirectBackOrIndex()
        {
            var referer = Request.Headers["Referer"].ToString();
            return !string.IsNullOrEmpty(referer) && Url.IsLocalUrl(referer)
                ? LocalRedirect(referer)
                : RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Index()
        {
            var userId = GetCurrentUserId();
            var cart = await GetOrCreateCartAsync(userId);

            decimal grandTotal = cart.CartItems.Sum(item => GetItemUnitPrice(item) * item.Quantity);
            var seatsMap = LoadScreeningSeatsMap(cart.Id);
            var recommendedProducts = await recommendations.GetPersonalizedRecommendationsAsync(userId, count: 4);

            ViewData["GrandTotal"] = grandTotal;
            ViewData["SelectedSeatsByScreening"] = seatsMap;
            ViewData["RecommendedProducts"] = recommendedProducts;
            return View(cart.CartItems);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(int? productId, int? screeningId, int quantity = 1, string? selectedSeats = null)
        {
            if (quantity <= 0) quantity = 1;

            var userId = GetCurrentUserId();
            var cart = await GetOrCreateCartAsync(userId);

            if (productId.HasValue)
            {
                var product = await context.Products.FindAsync(productId.Value);
                if (product == null) return NotFound();

                var cartItem = cart.CartItems.FirstOrDefault(i => i.ProductId == productId.Value && i.ScreeningId == null);
                int requestedQuantity = (cartItem?.Quantity ?? 0) + quantity;

                if (product.StockQuantity <= 0 || requestedQuantity > product.StockQuantity)
                {
                    TempData["WarningMessage"] = $"Stocul disponibil pentru „{product.Title}” este de {product.StockQuantity} bucăți.";
                    return RedirectBackOrIndex();
                }

                if (cartItem == null)
                {
                    cartItem = new CartItem
                    {
                        CartId = cart.Id,
                        ProductId = productId.Value,
                        ScreeningId = null,
                        Quantity = quantity
                    };
                    context.CartItems.Add(cartItem);
                }
                else
                {
                    cartItem.Quantity = requestedQuantity;
                }
            }
            else if (screeningId.HasValue)
            {
                var screening = await context.Screenings
                    .Include(s => s.Product)
                    .FirstOrDefaultAsync(s => s.Id == screeningId.Value);

                if (screening == null) return NotFound();

                var normalizedSeats = SeatReservationService.NormalizeSeatCodes(selectedSeats);
                if (normalizedSeats.Count == 0)
                {
                    TempData["WarningMessage"] = "Selectează cel puțin un loc înainte de a adăuga în coș.";
                    return RedirectToAction("SelectSeats", "Screenings", new { screeningId = screeningId.Value });
                }

                var seatsMap = LoadScreeningSeatsMap(cart.Id);
                var currentCartSeats = seatsMap.TryGetValue(screeningId.Value, out var existingRaw)
                    ? SeatReservationService.NormalizeSeatCodes(existingRaw).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                var duplicateWithCart = normalizedSeats
                    .Where(s => currentCartSeats.Contains(s))
                    .ToList();

                if (duplicateWithCart.Count > 0 && currentCartSeats.SetEquals(normalizedSeats))
                {
                    TempData["WarningMessage"] =
                        $"Locurile {string.Join(", ", duplicateWithCart)} sunt deja în coșul tău pentru această proiecție. Alege alte locuri sau apasă Restore seats pentru a le ajusta.";
                    return RedirectToAction("SelectSeats", "Screenings", new { screeningId = screeningId.Value });
                }

                if (screening.AvailableSeats <= 0 || normalizedSeats.Count > screening.AvailableSeats)
                {
                    var filmName = screening.Product?.Title ?? "proiecție";
                    TempData["WarningMessage"] = $"Locurile disponibile pentru „{filmName}” sunt limitate la {screening.AvailableSeats}.";
                    return RedirectToAction("SelectSeats", "Screenings", new { screeningId = screeningId.Value });
                }

                var holdResult = await seatReservation.TryHoldSeatsAsync(
                    screeningId.Value,
                    GetHolderKey(),
                    normalizedSeats);

                if (!holdResult.Success)
                {
                    TempData["WarningMessage"] = holdResult.ErrorMessage ?? "Unele locuri selectate nu mai sunt disponibile.";
                    return RedirectToAction("SelectSeats", "Screenings", new { screeningId = screeningId.Value });
                }

                seatsMap[screeningId.Value] = string.Join(", ", normalizedSeats);
                SaveScreeningSeatsMap(cart.Id, seatsMap);

                var cartItem = cart.CartItems.FirstOrDefault(i => i.ScreeningId == screeningId.Value && i.ProductId == null);
                if (cartItem == null)
                {
                    cartItem = new CartItem
                    {
                        CartId = cart.Id,
                        ScreeningId = screeningId.Value,
                        ProductId = null,
                        Quantity = normalizedSeats.Count
                    };
                    context.CartItems.Add(cartItem);
                }
                else
                {
                    cartItem.Quantity = normalizedSeats.Count;
                }
            }
            else
            {
                return BadRequest();
            }

            cart.UpdatedAt = DateTime.Now;
            await context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Update(int id, int quantity)
        {
            var userId = GetCurrentUserId();
            var cartItem = await context.CartItems
                .Include(ci => ci.Cart)
                .Include(ci => ci.Product)
                .Include(ci => ci.Screening)
                .FirstOrDefaultAsync(ci => ci.Id == id && ci.Cart != null && ci.Cart.UserId == userId);

            if (cartItem == null) return NotFound();

            if (quantity <= 0)
            {
                if (cartItem.ScreeningId.HasValue && cartItem.Cart != null)
                {
                    await seatReservation.ReleaseHolderSeatsAsync(cartItem.ScreeningId.Value, GetHolderKey());
                    var seatsMap = LoadScreeningSeatsMap(cartItem.Cart.Id);
                    seatsMap.Remove(cartItem.ScreeningId.Value);
                    SaveScreeningSeatsMap(cartItem.Cart.Id, seatsMap);
                }

                context.CartItems.Remove(cartItem);
            }
            else if (cartItem.Screening != null)
            {
                if (quantity > cartItem.Screening.AvailableSeats)
                {
                    TempData["WarningMessage"] = $"Locuri maxime disponibile pentru această proiecție: {cartItem.Screening.AvailableSeats}.";
                }
                else
                {
                    cartItem.Quantity = quantity;
                }
            }
            else if (cartItem.Product != null)
            {
                if (quantity > cartItem.Product.StockQuantity)
                {
                    TempData["WarningMessage"] = $"Stoc maxim disponibil pentru „{cartItem.Product.Title}”: {cartItem.Product.StockQuantity}.";
                }
                else
                {
                    cartItem.Quantity = quantity;
                }
            }
            else
            {
                cartItem.Quantity = quantity;
            }

            if (cartItem.Cart != null)
            {
                cartItem.Cart.UpdatedAt = DateTime.Now;
            }

            await context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Remove(int id)
        {
            var userId = GetCurrentUserId();
            var cartItem = await context.CartItems
                .Include(ci => ci.Cart)
                .FirstOrDefaultAsync(ci => ci.Id == id && ci.Cart != null && ci.Cart.UserId == userId);

            if (cartItem != null)
            {
                if (cartItem.ScreeningId.HasValue && cartItem.Cart != null)
                {
                    await seatReservation.ReleaseHolderSeatsAsync(cartItem.ScreeningId.Value, GetHolderKey());
                    var seatsMap = LoadScreeningSeatsMap(cartItem.Cart.Id);
                    seatsMap.Remove(cartItem.ScreeningId.Value);
                    SaveScreeningSeatsMap(cartItem.Cart.Id, seatsMap);
                }

                if (cartItem.Cart != null)
                {
                    cartItem.Cart.UpdatedAt = DateTime.Now;
                }
                context.CartItems.Remove(cartItem);
                await context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(Index));
        }
    }
}