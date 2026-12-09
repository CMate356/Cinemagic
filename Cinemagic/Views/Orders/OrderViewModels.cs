using Cinemagic.Models;
using Cinemagic.Services;

namespace Cinemagic.ViewModels;

public class OrdersIndexViewModel
{
    public List<Order> Orders { get; set; } = [];
    public string? Status { get; set; }
}

public class OrderDetailsViewModel
{
    public Order Order { get; set; } = null!;
    /// Seat codes per screening (kept in memory by SeatReservationService; empty after an app restart).
    public Dictionary<int, string> SeatsByScreening { get; set; } = [];
    public bool CanCancel => Order.Status is OrderStatus.Pending or OrderStatus.Paid;
}