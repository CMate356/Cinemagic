using System.ComponentModel.DataAnnotations;
using Cinemagic.Models;

namespace Cinemagic.ViewModels
{
    public class CategoryFormViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "The name is required.")]
        [StringLength(100)]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Description { get; set; }
    }

    public class AdminCategoryRow
    {
        public Category Category { get; set; } = null!;
        public int ProductCount { get; set; }
    }
}