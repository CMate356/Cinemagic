using System.Globalization;
using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers.Admin
{
    // A9: CRUD produse. Rolul e verificat pe server, nu doar ascuns in meniu.
    [Authorize(Roles = "Admin")]
    [Route("Admin/Products")]
    public class AdminProductsController(ApplicationDbContext db, ProductImageStorage images) : Controller
    {
        private const int PageSize = 20;

        [HttpGet("")]
        public async Task<IActionResult> Index(string? q, int? categoryId, int page = 1)
        {
            var query = db.Products.AsNoTracking().Include(p => p.Category).AsQueryable();

            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                query = query.Where(p => p.Title.Contains(term));
            }
            if (categoryId.HasValue)
                query = query.Where(p => p.CategoryId == categoryId.Value);

            var total = await query.CountAsync();
            var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            page = Math.Clamp(page, 1, totalPages);

            var model = new AdminProductListViewModel
            {
                Products = await query.OrderBy(p => p.Category!.Name).ThenBy(p => p.Title)
                    .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(),
                Categories = await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(),
                Query = q,
                CategoryId = categoryId,
                Page = page,
                TotalPages = totalPages,
                TotalCount = total
            };
            return View(model);
        }

        [HttpGet("Create")]
        public async Task<IActionResult> Create()
        {
            await LoadCategoriesAsync();
            return View(new ProductFormViewModel());
        }

        [HttpPost("Create"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ProductFormViewModel model)
        {
            await ValidateFormAsync(model);
            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync();
                return View(model);
            }

            var product = new Product
            {
                CategoryId = model.CategoryId!.Value,
                Title = model.Title.Trim(),
                Description = model.Description?.Trim() ?? string.Empty,
                Price = model.Price,
                StockQuantity = model.StockQuantity,
                IsActive = model.IsActive,
                CreatedAt = DateTime.Now,
                ImageUrl = model.Image is not null ? await images.SaveAsync(model.Image) : string.Empty
            };

            db.Products.Add(product);
            await db.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Product „{product.Title}” was created.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet("Edit/{id:int}")]
        public async Task<IActionResult> Edit(int id)
        {
            var p = await db.Products.AsNoTracking().Include(x => x.FilmDetails).FirstOrDefaultAsync(x => x.Id == id);
            if (p is null) return NotFound();

            await LoadCategoriesAsync();
            return View(new ProductFormViewModel
            {
                Id = p.Id,
                CategoryId = p.CategoryId,
                Title = p.Title,
                Description = p.Description,
                Price = p.Price,
                StockQuantity = p.StockQuantity,
                IsActive = p.IsActive,
                ImageUrl = p.ImageUrl,
                IsFilm = p.FilmDetails != null
            });
        }

        [HttpPost("Edit/{id:int}"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, ProductFormViewModel model)
        {
            var product = await db.Products.Include(x => x.FilmDetails).FirstOrDefaultAsync(x => x.Id == id);
            if (product is null) return NotFound();

            model.Id = id;
            model.ImageUrl = product.ImageUrl;
            model.IsFilm = product.FilmDetails != null;

            await ValidateFormAsync(model);
            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync();
                return View(model);
            }

            product.CategoryId = model.CategoryId!.Value;
            product.Title = model.Title.Trim();
            product.Description = model.Description?.Trim() ?? string.Empty;
            product.Price = model.Price;
            product.StockQuantity = model.StockQuantity;
            product.IsActive = model.IsActive;

            if (model.Image is not null)
            {
                var oldImage = product.ImageUrl;
                product.ImageUrl = await images.SaveAsync(model.Image);
                images.DeleteIfUploaded(oldImage);
            }

            await db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Product „{product.Title}” was updated.";
            return RedirectToAction(nameof(Index));
        }

        // Produsele din comenzi sau cu proiectii nu se sterg (istoricul comenzilor ramane intact):
        // le dezactivam, ca sa nu mai apara in magazin.
        [HttpPost("Delete/{id:int}"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id);
            if (product is null) return NotFound();

            var isReferenced = await db.OrderItems.AnyAsync(oi => oi.ProductId == id || oi.Screening!.ProductId == id)
                               || await db.Screenings.AnyAsync(s => s.ProductId == id)
                               || await db.FilmDetails.AnyAsync(f => f.ProductId == id);

            if (isReferenced)
            {
                product.IsActive = false;
                await db.SaveChangesAsync();
                TempData["SuccessMessage"] = $"„{product.Title}” is used by orders or screenings, so it was deactivated instead of deleted.";
                return RedirectToAction(nameof(Index));
            }

            await using var tx = await db.Database.BeginTransactionAsync();
            await db.CartItems.Where(ci => ci.ProductId == id).ExecuteDeleteAsync();
            await db.Wishlists.Where(w => w.ProductId == id).ExecuteDeleteAsync();
            await db.Reviews.Where(r => r.ProductId == id).ExecuteDeleteAsync();
            db.Products.Remove(product);
            await db.SaveChangesAsync();
            await tx.CommitAsync();

            images.DeleteIfUploaded(product.ImageUrl);
            TempData["SuccessMessage"] = $"Product „{product.Title}” was deleted.";
            return RedirectToAction(nameof(Index));
        }

        private async Task ValidateFormAsync(ProductFormViewModel model)
        {
            BindPriceInvariant(model);

            if (model.CategoryId.HasValue && !await db.Categories.AnyAsync(c => c.Id == model.CategoryId.Value))
                ModelState.AddModelError(nameof(model.CategoryId), "The selected category does not exist.");

            if (model.Image is not null && ProductImageStorage.Validate(model.Image) is { } imageError)
                ModelState.AddModelError(nameof(model.Image), imageError);
        }

        // Pretul se citeste la fel indiferent de cultura serverului: "24.90" si "24,90" sunt acceptate
        private void BindPriceInvariant(ProductFormViewModel model)
        {
            var raw = Request.HasFormContentType ? Request.Form[nameof(model.Price)].ToString() : string.Empty;
            ModelState.Remove(nameof(model.Price));

            if (decimal.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var price)
                && price >= 0 && price <= 100000)
            {
                model.Price = Math.Round(price, 2);
            }
            else
            {
                ModelState.AddModelError(nameof(model.Price), "Enter a price between 0 and 100000 RON, e.g. 24.90.");
            }
        }

        private async Task LoadCategoriesAsync()
        {
            var categories = await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
            ViewBag.Categories = new SelectList(categories, nameof(Category.Id), nameof(Category.Name));
        }
    }
}