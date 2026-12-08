using Cinemagic.Models;

namespace Cinemagic.Services
{
    public interface IScreeningScheduleService
    {
        bool IsKidsFilm(IEnumerable<string> genreNames);
        bool IsValidStartTime(IEnumerable<string> genreNames, TimeSpan startTime);
        List<Screening> BuildScreeningsForRange(
            IEnumerable<Product> filmProducts,
            IEnumerable<Cinema> cinemas,
            DateTime startDate,
            int daysCount,
            int seed = 42);
    }
}