using System.Collections.Generic;
using Cinemagic.Models;

namespace Cinemagic.ViewModels
{
    public class CinemaSelectionViewModel
    {
        public List<Cinema> Cinemas { get; set; } = new();
        public int? SelectedCinemaId { get; set; }
        public string Query { get; set; } = string.Empty;
        public string ReturnUrl { get; set; } = string.Empty;
        public List<Product> RecommendedProducts { get; set; } = new();
        public bool IsPersonalizedRecommendations { get; set; }
        public string? FilmSearch { get; set; }
        public List<FilmCinemaAvailabilityItem> FilmSearchResults { get; set; } = new();
    }
}