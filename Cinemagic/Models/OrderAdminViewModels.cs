using Cinemagic.Models;

namespace Cinemagic.ViewModels
{
    public class AdminOrderListViewModel
    {
        public List<Order> Orders { get; set; } = new();
        public string? Status { get; set; }
        public Dictionary<string, int> CountsByStatus { get; set; } = new();
        public int Page { get; set; }
        public int TotalPages { get; set; }
    }

    public class AdminOrderDetailsViewModel
    {
        public Order Order { get; set; } = null!;
        public IReadOnlyList<string> NextStatuses { get; set; } = [];
    }
}