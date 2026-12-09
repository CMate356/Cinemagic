using Cinemagic.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace Cinemagic.Controllers
{
    /// POST /stripe/webhook: the ONLY place where an order becomes Paid.
    /// It does not use the login cookie. It is protected by the Stripe signature instead.
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    public class StripeWebhookController(
        IOptions<StripeOptions> options,
        PaymentConfirmationService confirmation,
        OrderEmailService emails,
        ILogger<StripeWebhookController> logger) : Controller
    {
        [HttpPost("stripe/webhook")]
        public async Task<IActionResult> Receive()
        {
            var secret = options.Value.WebhookSecret;
            if (string.IsNullOrWhiteSpace(secret))
            {
                logger.LogError("Stripe:WebhookSecret is not configured (use dotnet user-secrets).");
                return StatusCode(500);
            }

            string json;
            using (var reader = new StreamReader(Request.Body))
                json = await reader.ReadToEndAsync();

            Event stripeEvent;
            try
            {
                // Checks the Stripe-Signature header against the raw body. A forged request fails here.
                stripeEvent = EventUtility.ConstructEvent(
                    json, Request.Headers["Stripe-Signature"], secret, throwOnApiVersionMismatch: false);
            }
            catch (StripeException ex)
            {
                logger.LogWarning(ex, "Stripe webhook with an invalid signature was rejected.");
                return BadRequest();
            }

            if (stripeEvent.Type == "checkout.session.completed" && stripeEvent.Data.Object is Session session)
            {
                // A declined card never produces this event, so such an order stays Pending (Unpaid).
                if (session.PaymentStatus == "paid" && int.TryParse(session.ClientReferenceId, out var orderId))
                {
                    var result = await confirmation.ConfirmPaidAsync(
                        orderId, stripeEvent.Id, session.AmountTotal, session.PaymentIntentId);
                    logger.LogInformation("Stripe event {EventId} for order {OrderId}: {Result}", stripeEvent.Id, orderId, result);

                    // Only a newly confirmed order gets an email: repeated events are AlreadyProcessed, so no second email.
                    // SendConfirmationAsync never throws, so a mail problem cannot make Stripe retry the webhook.
                    if (result == PaymentConfirmResult.Confirmed)
                        await emails.SendConfirmationAsync(orderId);
                    // The customer paid but we could not refund an oversold order: answer 500 so Stripe tries again.
                    if (result == PaymentConfirmResult.RefundFailed) return StatusCode(500);
                }
            }

            // Always 200 for a valid signature, so Stripe does not keep retrying events we do not use.
            return Ok();
        }
    }
}