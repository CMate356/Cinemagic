using System.Text.Json;
using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers
{
    /// Checkout steps 1-3: contact and address, delivery method, summary.
    /// Step 4 (POST /Checkout/Pay), the confirmation page and the Stripe webhook come next.
    /// Prices are always read from the database, never from the form.
    [Authorize]
    public class CheckoutController(
        ApplicationDbContext db,
        CheckoutCartService cartService,
        CurrentUserService currentUser) : Controller
    {
        private const string StateKey = "Cinemagic_Checkout";

        // The state belongs to one user: if another user logs in on the same browser session, it starts empty.
        private CheckoutState LoadState(int userId)
        {
            var json = HttpContext.Session.GetString(StateKey);
            if (string.IsNullOrWhiteSpace(json)) return new CheckoutState { UserId = userId };
            try
            {
                var state = JsonSerializer.Deserialize<CheckoutState>(json);
                return state is not null && state.UserId == userId ? state : new CheckoutState { UserId = userId };
            }
            catch { return new CheckoutState { UserId = userId }; }
        }

        private void SaveState(CheckoutState state) =>
            HttpContext.Session.SetString(StateKey, JsonSerializer.Serialize(state));

        private IActionResult BackToCart(CheckoutCart cart)
        {
            TempData["WarningMessage"] = cart.Error;
            return RedirectToAction("Index", "Cart");
        }

        // Step 1 -------------------------------------------------------------------------------

        // GET /Checkout  (optional ?addressId=5 fills the form from a saved address)
        [HttpGet]
        public async Task<IActionResult> Index(int? addressId)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var cart = await cartService.LoadAsync(userId, HttpContext.Session);
            if (!cart.Ok) return BackToCart(cart);

            var state = LoadState(userId);
            var saved = await db.Addresses.AsNoTracking()
                .Where(a => a.UserId == userId)
                .OrderByDescending(a => a.IsDefault).ThenBy(a => a.Id)
                .ToListAsync();

            var vm = new CheckoutContactViewModel
            {
                NeedsAddress = cart.HasPhysicalItems,
                SavedAddresses = saved,
                ContactEmail = state.ContactEmail,
                Phone = state.Phone,
                Street = state.Street,
                City = state.City
            };

            if (string.IsNullOrEmpty(vm.ContactEmail))
                vm.ContactEmail = await db.Users.AsNoTracking()
                    .Where(u => u.Id == userId).Select(u => u.Email).FirstAsync();

            // A chosen saved address wins; otherwise the default one fills an empty form.
            var pick = addressId.HasValue
                ? saved.FirstOrDefault(a => a.Id == addressId.Value)
                : (string.IsNullOrEmpty(vm.Street) ? saved.FirstOrDefault(a => a.IsDefault) : null);
            if (pick is not null)
            {
                vm.Street = pick.Street;
                vm.City = pick.City;
                vm.Phone = pick.Phone;
            }

            return View(vm);
        }

        // POST /Checkout/Contact
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Contact(CheckoutContactViewModel model)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var cart = await cartService.LoadAsync(userId, HttpContext.Session);
            if (!cart.Ok) return BackToCart(cart);

            model.NeedsAddress = cart.HasPhysicalItems;
            if (model.NeedsAddress)
            {
                if (string.IsNullOrWhiteSpace(model.Street))
                    ModelState.AddModelError(nameof(model.Street), "Strada este obligatorie.");
                if (string.IsNullOrWhiteSpace(model.City))
                    ModelState.AddModelError(nameof(model.City), "Orașul este obligatoriu.");
            }

            if (!ModelState.IsValid)
            {
                model.SavedAddresses = await db.Addresses.AsNoTracking()
                    .Where(a => a.UserId == userId)
                    .OrderByDescending(a => a.IsDefault).ThenBy(a => a.Id).ToListAsync();
                return View(nameof(Index), model);
            }

            var state = LoadState(userId);
            state.ContactEmail = model.ContactEmail.Trim();
            state.Phone = model.Phone.Trim();
            state.Street = model.NeedsAddress ? model.Street.Trim() : string.Empty;
            state.City = model.NeedsAddress ? model.City.Trim() : string.Empty;
            SaveState(state);

            return RedirectToAction(nameof(Delivery));
        }

        // Step 2 -------------------------------------------------------------------------------

        private async Task<List<DeliveryMethod>> AllowedMethodsAsync(bool hasPhysicalItems)
        {
            // SQLite cannot ORDER BY a decimal column, so the (tiny) list is sorted in memory.
            var all = await db.DeliveryMethods.AsNoTracking().ToListAsync();
            return all.Where(m => DeliveryRules.IsAllowed(m, hasPhysicalItems))
                      .OrderBy(m => m.Cost).ThenBy(m => m.Name).ToList();
        }

        // GET /Checkout/Delivery
        [HttpGet]
        public async Task<IActionResult> Delivery()
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var cart = await cartService.LoadAsync(userId, HttpContext.Session);
            if (!cart.Ok) return BackToCart(cart);

            var state = LoadState(userId);
            if (string.IsNullOrEmpty(state.ContactEmail)) return RedirectToAction(nameof(Index));

            var methods = await AllowedMethodsAsync(cart.HasPhysicalItems);
            var selected = methods.Any(m => m.Id == state.DeliveryMethodId)
                ? state.DeliveryMethodId!.Value
                : methods.FirstOrDefault()?.Id ?? 0;

            return View(new CheckoutDeliveryViewModel { Methods = methods, SelectedId = selected });
        }

        // POST /Checkout/Delivery
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delivery(int deliveryMethodId)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var cart = await cartService.LoadAsync(userId, HttpContext.Session);
            if (!cart.Ok) return BackToCart(cart);

            var state = LoadState(userId);
            if (string.IsNullOrEmpty(state.ContactEmail)) return RedirectToAction(nameof(Index));

            var methods = await AllowedMethodsAsync(cart.HasPhysicalItems);
            if (!methods.Any(m => m.Id == deliveryMethodId))
            {
                return View(new CheckoutDeliveryViewModel
                {
                    Methods = methods,
                    SelectedId = methods.FirstOrDefault()?.Id ?? 0,
                    Error = "Alege o metodă de livrare."
                });
            }

            state.DeliveryMethodId = deliveryMethodId;
            SaveState(state);
            return RedirectToAction(nameof(Summary));
        }

        // Step 3 -------------------------------------------------------------------------------

        // GET /Checkout/Summary  (all totals computed here, on the server)
        [HttpGet]
        public async Task<IActionResult> Summary()
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var cart = await cartService.LoadAsync(userId, HttpContext.Session);
            if (!cart.Ok) return BackToCart(cart);

            var state = LoadState(userId);
            if (string.IsNullOrEmpty(state.ContactEmail)) return RedirectToAction(nameof(Index));

            var methods = await AllowedMethodsAsync(cart.HasPhysicalItems);
            var method = methods.FirstOrDefault(m => m.Id == state.DeliveryMethodId);
            if (method is null) return RedirectToAction(nameof(Delivery));

            return View(new CheckoutSummaryViewModel
            {
                Lines = cart.Lines,
                ContactEmail = state.ContactEmail,
                Phone = state.Phone,
                AddressText = cart.HasPhysicalItems ? $"{state.Street}, {state.City}" : null,
                DeliveryName = method.Name,
                Subtotal = cart.Subtotal,
                DeliveryCost = method.Cost,
                DiscountAmount = 0m
            });
        }
    }
}