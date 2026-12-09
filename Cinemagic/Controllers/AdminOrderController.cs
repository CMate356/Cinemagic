using Cinemagic.Data;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers.Admin
{
    // A9: lista comenzilor filtrata dupa status si schimbarea statusului doar pe flux
    [Authorize(Roles = "Admin")]
    [Route("Admin/Orders")]
    public class AdminOrdersController(ApplicationDbContext db, OrderStatusService statusService) : Controller
    {
        private const int PageSize = 25;

        [HttpGet("")]
        public async Task<IActionResult> Index(string? status, int page = 1)
        {
            if (!string.IsNullOrEmpty(status) && !OrderStatus.All.Contains(status)) status = null;

            var query = db.Orders.AsNoTracking()
                .Include(o => o.User)
                .Include(o => o.OrderItems)
                .AsQueryable();
            if (status is not null) query = query.Where(o => o.Status == status);

            var total = await query.CountAsync();
            var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            page = Math.Clamp(page, 1, totalPages);

            var counts = await db.Orders.AsNoTracking()
                .GroupBy(o => o.Status)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

            return View(new AdminOrderListViewModel
            {
                Orders = await query.OrderByDescending(o => o.OrderDate)
                    .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(),
                Status = status,
                CountsByStatus = counts,
                Page = page,
                TotalPages = totalPages
            });
        }

        [HttpGet("Details/{id:int}")]
        public async Task<IActionResult> Details(int id)
        {
            var order = await db.Orders.AsNoTracking()
                .Include(o => o.User)
                .Include(o => o.DeliveryMethod)
                .Include(o => o.DiscountCode)
                .Include(o => o.OrderItems).ThenInclude(i => i.Product)
                .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Product)
                .Include(o => o.OrderItems).ThenInclude(i => i.Screening).ThenInclude(s => s!.Cinema)
                .FirstOrDefaultAsync(o => o.Id == id);
            if (order is null) return NotFound();

            return View(new AdminOrderDetailsViewModel
            {
                Order = order,
                NextStatuses = OrderStatus.AdminTargets(order.Status)
            });
        }

        [HttpPost("SetStatus/{id:int}"), ValidateAntiForgeryToken]
        public async Task<IActionResult> SetStatus(int id, string newStatus)
        {
            var result = await statusService.ChangeByAdminAsync(id, newStatus);
            switch (result)
            {
                case StatusChangeResult.NotFound:
                    return NotFound();
                case StatusChangeResult.NotAllowed:
                    TempData["WarningMessage"] = $"Order #{id}: this status change is not allowed.";
                    break;
                default:
                    TempData["SuccessMessage"] = $"Order #{id} is now {newStatus}.";
                    break;
            }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}