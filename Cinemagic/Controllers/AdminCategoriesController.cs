using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Controllers.Admin
{
    // A9: CRUD categorii. Rolul e verificat pe server, nu doar ascuns in meniu.
    [Authorize(Roles = "Admin")]
    [Route("Admin/Categories")]
    public class AdminCategoriesController(ApplicationDbContext db) : Controller
    {
        [HttpGet("")]
        public async Task<IActionResult> Index()
        {
            var rows = await db.Categories.AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new AdminCategoryRow { Category = c, ProductCount = c.Products.Count })
                .ToListAsync();
            return View(rows);
        }

        [HttpGet("Create")]
        public IActionResult Create() => View(new CategoryFormViewModel());

        [HttpPost("Create"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CategoryFormViewModel model)
        {
            await ValidateUniqueNameAsync(model);
            if (!ModelState.IsValid) return View(model);

            var category = new Category { Name = model.Name.Trim(), Description = model.Description?.Trim() ?? string.Empty };
            db.Categories.Add(category);
            await db.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Category „{category.Name}” was created.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet("Edit/{id:int}")]
        public async Task<IActionResult> Edit(int id)
        {
            var c = await db.Categories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (c is null) return NotFound();
            return View(new CategoryFormViewModel { Id = c.Id, Name = c.Name, Description = c.Description });
        }

        [HttpPost("Edit/{id:int}"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, CategoryFormViewModel model)
        {
            var category = await db.Categories.FirstOrDefaultAsync(x => x.Id == id);
            if (category is null) return NotFound();

            model.Id = id;
            await ValidateUniqueNameAsync(model);
            if (!ModelState.IsValid) return View(model);

            category.Name = model.Name.Trim();
            category.Description = model.Description?.Trim() ?? string.Empty;
            await db.SaveChangesAsync();

            TempData["SuccessMessage"] = $"Category „{category.Name}” was updated.";
            return RedirectToAction(nameof(Index));
        }

        // O categorie se poate sterge doar daca nu mai are produse
        [HttpPost("Delete/{id:int}"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var category = await db.Categories.FirstOrDefaultAsync(x => x.Id == id);
            if (category is null) return NotFound();

            if (await db.Products.AnyAsync(p => p.CategoryId == id))
            {
                TempData["WarningMessage"] = $"„{category.Name}” still has products. Move or delete them first.";
                return RedirectToAction(nameof(Index));
            }

            db.Categories.Remove(category);
            await db.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Category „{category.Name}” was deleted.";
            return RedirectToAction(nameof(Index));
        }

        private async Task ValidateUniqueNameAsync(CategoryFormViewModel model)
        {
            if (string.IsNullOrWhiteSpace(model.Name)) return;

            var name = model.Name.Trim().ToLower();
            if (await db.Categories.AnyAsync(c => c.Id != model.Id && c.Name.ToLower() == name))
                ModelState.AddModelError(nameof(model.Name), "A category with this name already exists.");
        }
    }
}