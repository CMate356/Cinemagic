using Cinemagic.Data;
using Cinemagic.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Cinemagic.Controllers
{
    [Authorize]
    public class CartController(ApplicationDbContext context) : Controller
    {
        private int GetCurrentUserId()
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier);
            return claim != null && int.TryParse(claim.Value, out var id) ? id : 0;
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

            ViewData["GrandTotal"] = grandTotal;
            return View(cart.CartItems);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(int? productId, int? screeningId, int quantity = 1)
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

                var cartItem = cart.CartItems.FirstOrDefault(i => i.ScreeningId == screeningId.Value && i.ProductId == null);
                int requestedQuantity = (cartItem?.Quantity ?? 0) + quantity;

                if (screening.AvailableSeats <= 0 || requestedQuantity > screening.AvailableSeats)
                {
                    var filmName = screening.Product?.Title ?? "proiecție";
                    TempData["WarningMessage"] = $"Locurile disponibile pentru „{filmName}” sunt limitate la {screening.AvailableSeats}.";
                    return RedirectBackOrIndex();
                }

                if (cartItem == null)
                {
                    cartItem = new CartItem
                    {
                        CartId = cart.Id,
                        ScreeningId = screeningId.Value,
                        ProductId = null,
                        Quantity = quantity
                    };
                    context.CartItems.Add(cartItem);
                }
                else
                {
                    cartItem.Quantity = requestedQuantity;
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