namespace Cinemagic.ViewModels;

/// Used by the confirmation page and the cancelled page.
public class CheckoutResultViewModel
{
    public int OrderId { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal Total { get; set; }
    public int Attempt { get; set; }
}