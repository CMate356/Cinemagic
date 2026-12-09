using System.ComponentModel.DataAnnotations;
using Cinemagic.Models;

namespace Cinemagic.ViewModels
{
    public class ProductFormViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Choose a category.")]
        [Display(Name = "Category")]
        public int? CategoryId { get; set; }

        [Required(ErrorMessage = "The title is required.")]
        [StringLength(150)]
        public string Title { get; set; } = string.Empty;

        [StringLength(2000)]
        public string? Description { get; set; }

        // Pretul e citit manual in controller (merge si cu "24.90" si cu "24,90")
        [Display(Name = "Price (RON)")]
        public decimal Price { get; set; }

        [Range(0, 100000, ErrorMessage = "The stock must be between 0 and 100000.")]
        [Display(Name = "Stock")]
        public int StockQuantity { get; set; }

        [Display(Name = "Active (visible in the store)")]
        public bool IsActive { get; set; } = true;

        public string? ImageUrl { get; set; }

        [Display(Name = "Image (JPG, PNG, WEBP, max 2 MB)")]
        public IFormFile? Image { get; set; }

        public bool IsFilm { get; set; }
    }

    public class AdminProductListViewModel
    {
        public List<Product> Products { get; set; } = new();
        public List<Category> Categories { get; set; } = new();
        public string? Query { get; set; }
        public int? CategoryId { get; set; }
        public int Page { get; set; }
        public int TotalPages { get; set; }
        public int TotalCount { get; set; }
    }
}