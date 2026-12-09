using System.ComponentModel.DataAnnotations;
using Cinemagic.Models;
using Cinemagic.Services;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Cinemagic.ViewModels;

/// What the customer typed so far. Kept in the session between the checkout steps.
public class CheckoutState
{
    public int UserId { get; set; }
    public string ContactEmail { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Street { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public int? DeliveryMethodId { get; set; }
    public string? DiscountCode { get; set; }
}

public class CheckoutContactViewModel
{
    [Required(ErrorMessage = "Emailul este obligatoriu.")]
    [EmailAddress(ErrorMessage = "Email invalid.")]
    [StringLength(150)]
    public string ContactEmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Telefonul este obligatoriu.")]
    [StringLength(20)]
    [RegularExpression(@"^[0-9+\-\s().]*$", ErrorMessage = "Telefon invalid.")]
    public string Phone { get; set; } = string.Empty;

    [StringLength(200)]
    public string Street { get; set; } = string.Empty;

    [StringLength(100)]
    public string City { get; set; } = string.Empty;

    // Set by the server from the cart, never taken from the form.
    [BindNever] public bool NeedsAddress { get; set; }
    [BindNever] public List<Address> SavedAddresses { get; set; } = [];
}

public class CheckoutDeliveryViewModel
{
    public List<DeliveryMethod> Methods { get; set; } = [];
    public int SelectedId { get; set; }
    public string? Error { get; set; }
}

public class CheckoutSummaryViewModel
{
    public List<CheckoutLine> Lines { get; set; } = [];
    public string ContactEmail { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string? AddressText { get; set; }
    public string DeliveryName { get; set; } = string.Empty;
    public decimal Subtotal { get; set; }
    public decimal DeliveryCost { get; set; }
    public decimal DiscountAmount { get; set; }
    public string? DiscountCode { get; set; } // the applied code, if any
    public decimal Total => Subtotal + DeliveryCost - DiscountAmount;
}