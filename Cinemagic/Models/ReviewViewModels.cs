using System.ComponentModel.DataAnnotations;
using Cinemagic.Models;

namespace Cinemagic.ViewModels
{
    public class ReviewSectionViewModel
    {
        public int ProductId { get; set; }
        public string ProductTitle { get; set; } = string.Empty;
        public List<Review> Reviews { get; set; } = new();
        public double Average { get; set; }
        public bool IsAuthenticated { get; set; }
        public bool CanReview { get; set; }
        public Review? MyReview { get; set; }
        public string ReturnUrl { get; set; } = "/";
    }

    public class ReviewInputModel
    {
        public int ProductId { get; set; }

        [Range(1, 5, ErrorMessage = "The rating must be between 1 and 5.")]
        public int Rating { get; set; }

        [StringLength(1000, ErrorMessage = "The comment can have at most 1000 characters.")]
        public string? Comment { get; set; }

        public string? ReturnUrl { get; set; }
    }

    public class AdminReviewListViewModel
    {
        public List<Review> Reviews { get; set; } = new();
        public bool? Hidden { get; set; }
    }
}