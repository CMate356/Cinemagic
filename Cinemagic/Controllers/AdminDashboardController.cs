using Cinemagic.Data;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers.Admin
{
    // B4: dashboard de vanzari (Chart.js), doar pe comenzile platite
    [Authorize(Roles = "Admin")]
    [Route("Admin")]
    public class AdminDashboardController(ApplicationDbContext db, SalesDashboardService dashboard) : Controller
    {
        public const int LowStockLimit = 10;

        [HttpGet("")]
        [HttpGet("Dashboard")]
        public async Task<IActionResult> Index(DateTime? from, DateTime? to)
        {
            var data = await dashboard.GetAsync(from, to);

            return View(new DashboardViewModel
            {
                Data = data,
                PendingOrders = await db.Orders.CountAsync(o => o.Status == OrderStatus.Pending),
                // Biletele nu au stoc (au locuri pe proiectie), deci nu intra aici
                LowStockProducts = await db.Products.CountAsync(p =>
                    p.IsActive && p.FilmDetails == null && p.StockQuantity < LowStockLimit)
            });
        }
    }
}