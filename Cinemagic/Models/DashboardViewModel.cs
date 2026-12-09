using Cinemagic.Services;

namespace Cinemagic.ViewModels
{
    public class DashboardViewModel
    {
        public SalesDashboard Data { get; set; } = null!;
        public int PendingOrders { get; set; }
        public int LowStockProducts { get; set; }
    }
}