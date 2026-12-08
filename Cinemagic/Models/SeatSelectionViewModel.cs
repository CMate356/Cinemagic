namespace Cinemagic.ViewModels
{
    public class SeatItemViewModel
    {
        public string Code { get; set; } = string.Empty;
        public bool IsOccupied { get; set; }
    }

    public class SeatRowViewModel
    {
        public string RowLabel { get; set; } = string.Empty;
        public List<SeatItemViewModel> LeftSeats { get; set; } = [];
        public List<SeatItemViewModel> RightSeats { get; set; } = [];
    }

    public class SeatSelectionViewModel
    {
        public int ScreeningId { get; set; }
        public string FilmTitle { get; set; } = string.Empty;
        public string FilmImageUrl { get; set; } = string.Empty;
        public string CinemaName { get; set; } = string.Empty;
        public string HallName { get; set; } = string.Empty;
        public DateTime StartTime { get; set; }
        public string Format { get; set; } = string.Empty;
        public string Language { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int AvailableSeats { get; set; }
        public List<SeatRowViewModel> Rows { get; set; } = [];

        // UX: locurile deja reținute de utilizatorul curent pentru această proiecție
        public List<string> PreviouslySelectedSeats { get; set; } = [];
        public int HoldSecondsRemaining { get; set; }
    }
}