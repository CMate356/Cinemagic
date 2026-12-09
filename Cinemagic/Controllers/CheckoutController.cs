using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Cinemagic.Controllers
{
    /// Checkout: contact and address, delivery method, summary, payment (Stripe), confirmation.
    /// Prices are always read from the database, never from the form.
    /// An order becomes Paid only in StripeWebhookController, never here.
    [Authorize]
    public class CheckoutController(
        ApplicationDbContext db,
        CheckoutCartService cartService,
        CurrentUserService currentUser,
        SeatReservationService seats,
        IPaymentGateway gateway,
        OrderStatusService orderStatus,
        DiscountService discounts,
        ILogger<CheckoutController> logger) : Controller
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
            // The applied code is checked again every time: it may have expired or been used up in the meantime.
            var discountAmount = 0m;
            string? discountCode = null;
            if (!string.IsNullOrEmpty(state.DiscountCode))
            {
                var d = await discounts.ValidateAsync(state.DiscountCode, cart.Subtotal, method.Cost);
                if (d.Ok) { discountAmount = d.Amount; discountCode = d.Code!.Code; }
                else
                {
                    state.DiscountCode = null;
                    SaveState(state);
                    TempData["WarningMessage"] = d.Error;
                }
            }
            return View(new CheckoutSummaryViewModel
            {
                Lines = cart.Lines,
                ContactEmail = state.ContactEmail,
                Phone = state.Phone,
                AddressText = cart.HasPhysicalItems ? $"{state.Street}, {state.City}" : null,
                DeliveryName = method.Name,
                Subtotal = cart.Subtotal,
                DeliveryCost = method.Cost,
                DiscountAmount = discountAmount,
                DiscountCode = discountCode
            });
        }

        // POST /Cart/ApplyDiscount: the route the specification asks for (B5), handled here because
        // the checkout state lives in this controller. The form is on the summary page.
        [HttpPost("Cart/ApplyDiscount"), ValidateAntiForgeryToken]
        public async Task<IActionResult> ApplyDiscount(string? code)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var cart = await cartService.LoadAsync(userId, HttpContext.Session);
            if (!cart.Ok) return BackToCart(cart);

            var state = LoadState(userId);
            if (string.IsNullOrEmpty(state.ContactEmail)) return RedirectToAction(nameof(Index));

            var methods = await AllowedMethodsAsync(cart.HasPhysicalItems);
            var method = methods.FirstOrDefault(m => m.Id == state.DeliveryMethodId);
            if (method is null) return RedirectToAction(nameof(Delivery));

            var d = await discounts.ValidateAsync(code, cart.Subtotal, method.Cost);
            if (!d.Ok)
            {
                TempData["WarningMessage"] = d.Error;
            }
            else
            {
                state.DiscountCode = d.Code!.Code;
                SaveState(state);
                TempData["SuccessMessage"] = $"Codul {d.Code.Code} a fost aplicat: -{d.Amount:0.00} RON.";
            }
            return RedirectToAction(nameof(Summary));
        }

        // POST /Cart/RemoveDiscount
        [HttpPost("Cart/RemoveDiscount"), ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveDiscount()
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var state = LoadState(userId);
            state.DiscountCode = null;
            SaveState(state);
            return RedirectToAction(nameof(Summary));
        }
        // Step 4: payment ----------------------------------------------------------------------

        // POST /Checkout/Pay: saves the order as Pending (Unpaid), then sends the customer to Stripe.
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Pay()
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();
            var cart = await cartService.LoadAsync(userId, HttpContext.Session);
            if (!cart.Ok) return BackToCart(cart);

            var state = LoadState(userId);
            if (string.IsNullOrEmpty(state.ContactEmail)) return RedirectToAction(nameof(Index));

            var methods = await AllowedMethodsAsync(cart.HasPhysicalItems);
            var method = methods.FirstOrDefault(m => m.Id == state.DeliveryMethodId);
            if (method is null) return RedirectToAction(nameof(Delivery));
            // The discount is validated again here, on the server, right before the order is saved.
            var discountAmount = 0m;
            int? discountCodeId = null;
            if (!string.IsNullOrEmpty(state.DiscountCode))
            {
                var d = await discounts.ValidateAsync(state.DiscountCode, cart.Subtotal, method.Cost);
                if (!d.Ok)
                {
                    state.DiscountCode = null;
                    SaveState(state);
                    TempData["WarningMessage"] = d.Error;
                    return RedirectToAction(nameof(Summary));
                }
                discountAmount = d.Amount;
                discountCodeId = d.Code!.Id;
            }
            // The customer will be on Stripe's page for a while: keep the seats held for 30 minutes.
            foreach (var line in cart.Lines.Where(l => l.IsTicket))
            {
                var hold = await seats.ValidateAndExtendHoldAsync(
                    line.ScreeningId!.Value, CheckoutCartService.HolderKey(userId),
                    SeatReservationService.NormalizeSeatCodes(line.Seats), TimeSpan.FromMinutes(30));
                if (!hold.Success)
                {
                    TempData["WarningMessage"] = hold.ErrorMessage ?? "Rezervarea locurilor a expirat.";
                    return RedirectToAction("Index", "Cart");
                }
            }

            // Orders keep a copy of the address, the delivery cost and the unit prices at the time of purchase.
            var hasAddress = !string.IsNullOrWhiteSpace(state.Street) && !string.IsNullOrWhiteSpace(state.City);
            var order = new Order
            {
                UserId = userId,
                DeliveryMethodId = method.Id,
                Status = OrderStatus.Pending,
                OrderDate = DateTime.Now,
                ContactEmail = state.ContactEmail,
                ShippingStreet = hasAddress
                    ? state.Street
                    : (DeliveryRules.IsETicket(method) ? "E-ticket (trimis pe email)" : "Ridicare de la casa de bilete"),
                ShippingCity = hasAddress ? state.City : "-",
                ShippingPhone = state.Phone,
                DeliveryCost = method.Cost,
                DiscountAmount = discountAmount,
                DiscountCodeId = discountCodeId // discount codes are added in week 10
            };
            foreach (var line in cart.Lines)
            {
                order.OrderItems.Add(new OrderItem
                {
                    ProductId = line.ProductId,
                    ScreeningId = line.ScreeningId,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice
                });
            }
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            // The seat codes live only in the session, so they are saved now for the webhook (step 3) and the e-mail.
            foreach (var line in cart.Lines.Where(l => l.IsTicket))
            {
                seats.SaveOrderTicketsSnapshot(order.Id, new TicketSeatSnapshot(
                    line.ScreeningId!.Value, "", line.CinemaName ?? "", line.Title,
                    line.StartTime ?? DateTime.MinValue, line.Format ?? "", line.Language ?? "",
                    line.UnitPrice, SeatReservationService.NormalizeSeatCodes(line.Seats)));
            }

            try
            {
                var successUrl = Url.Action(nameof(Confirmation), "Checkout", new { orderId = order.Id }, Request.Scheme)!;
                var cancelUrl = Url.Action(nameof(Cancelled), "Checkout", new { orderId = order.Id }, Request.Scheme)!;

                // order.OrderItems is loaded, so order.TotalAmount (used for the Stripe amount) is correct.
                var session = await gateway.CreateCheckoutSessionAsync(order, successUrl, cancelUrl);

                order.StripeSessionId = session.Id;
                await db.SaveChangesAsync();

                return Redirect(session.Url);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not create the Stripe session for order {OrderId}.", order.Id);
                await orderStatus.ChangeAsync(order.Id, OrderStatus.Cancelled);
                TempData["WarningMessage"] = "Plata nu a putut fi pornită. Încearcă din nou.";
                return RedirectToAction(nameof(Summary));
            }
        }

        // GET /Checkout/Confirmation/{orderId}: where Stripe sends the browser after payment.
        // This page does NOT mark the order Paid. It only shows the status the webhook has set.
        [HttpGet("Checkout/Confirmation/{orderId:int}")]
        public async Task<IActionResult> Confirmation(int orderId, int n = 0)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();

            var order = await db.Orders.AsNoTracking().Include(o => o.OrderItems)
                .FirstOrDefaultAsync(o => o.Id == orderId && o.UserId == userId);
            if (order is null) return NotFound();

            if (order.Status == OrderStatus.Paid)
            {
                // The order is finished: forget the checkout form and the seat codes of the old cart.
                HttpContext.Session.Remove(StateKey);
                var cartId = await db.Carts.AsNoTracking().Where(c => c.UserId == userId)
                    .Select(c => (int?)c.Id).FirstOrDefaultAsync();
                if (cartId.HasValue) HttpContext.Session.Remove(CheckoutCartService.SeatsKey(cartId.Value));
            }

            return View(new CheckoutResultViewModel
            {
                OrderId = order.Id,
                Status = order.Status,
                Total = order.TotalAmount,
                Attempt = n
            });
        }

        // GET /Checkout/Cancelled/{orderId}: the customer left Stripe's page. The order stays Pending (Unpaid).
        [HttpGet("Checkout/Cancelled/{orderId:int}")]
        public async Task<IActionResult> Cancelled(int orderId)
        {
            if (await currentUser.GetUserIdAsync(User) is not int userId) return Challenge();

            var order = await db.Orders.AsNoTracking().Include(o => o.OrderItems)
                .FirstOrDefaultAsync(o => o.Id == orderId && o.UserId == userId);
            if (order is null) return NotFound();

            return View(new CheckoutResultViewModel { OrderId = order.Id, Status = order.Status, Total = order.TotalAmount });
        }
    }
}