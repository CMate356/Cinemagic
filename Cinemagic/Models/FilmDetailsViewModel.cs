using Cinemagic.Models;

namespace Cinemagic.ViewModels
{
    public class FilmDetailsViewModel
    {
        public Product Film { get; set; } = null!;
        public List<Screening> Screenings { get; set; } = new();
        public List<Product> SimilarFilms { get; set; } = new();
        public int? SelectedCinemaId { get; set; }
    }
}