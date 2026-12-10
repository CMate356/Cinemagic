namespace Cinemagic.Models
{
    public class FilmCinemaAvailabilityItem
    {
        public Product Film { get; set; } = null!;
        public List<Cinema> AvailableCinemas { get; set; } = new();
    }

    public class HomeIndexViewModel
    {
        public string? SearchQuery { get; set; }
        public List<FilmCinemaAvailabilityItem> SearchResults { get; set; } = new();
    }
}