using Cinemagic.Models;

namespace Cinemagic.Services
{
    public class ScreeningScheduleService : IScreeningScheduleService
    {
        private static readonly string[] KidsGenres = { "Animation", "Family" };
        private static readonly string[] AdultFormats = { "2D", "3D", "VIP 2D" };
        private static readonly string[] GeneralLanguages = { "Original, subtitled", "Dubbed (RO)", "English" };
        private static readonly int[] SeatOptions = { 80, 120, 150 };

        public bool IsKidsFilm(IEnumerable<string> genreNames)
        {
            return genreNames.Any(g => KidsGenres.Contains(g, StringComparer.OrdinalIgnoreCase));
        }

        public bool IsValidStartTime(IEnumerable<string> genreNames, TimeSpan startTime)
        {
            var earliestAllowed = new TimeSpan(10, 0, 0);
            var latestAllowed = new TimeSpan(23, 0, 0);

            if (startTime < earliestAllowed || startTime > latestAllowed)
            {
                return false;
            }

            if (IsKidsFilm(genreNames))
            {
                // Filmele pentru copii (Animation / Family) rulează în prima parte a zilei (10:00 - 14:30)
                return startTime >= new TimeSpan(10, 0, 0) && startTime <= new TimeSpan(14, 30, 0);
            }

            // Filmele generale rulează după-amiaza și seara (15:00 - 23:00)
            return startTime >= new TimeSpan(15, 0, 0);
        }

        public List<Screening> BuildScreeningsForRange(
            IEnumerable<Product> filmProducts,
            IEnumerable<Cinema> cinemas,
            DateTime startDate,
            int daysCount,
            int seed = 42)
        {
            var rng = new Random(seed);
            var filmsList = filmProducts.ToList();
            var cinemasList = cinemas.ToList();
            var screenings = new List<Screening>();

            for (int day = 0; day < daysCount; day++)
            {
                var targetDate = startDate.Date.AddDays(day);

                foreach (var cinema in cinemasList)
                {
                    for (int i = 0; i < filmsList.Count; i++)
                    {
                        var film = filmsList[i];
                        var genreNames = film.FilmDetails?.FilmGenres
                            .Select(fg => fg.Genre?.Name)
                            .Where(n => !string.IsNullOrWhiteSpace(n))
                            .Cast<string>()
                            .ToList() ?? new List<string>();

                        bool isKids = IsKidsFilm(genreNames);
                        var scheduledHours = new List<int>();

                        if (isKids)
                        {
                            scheduledHours.Add(11 + ((day + i) % 2)); // 11:00 sau 12:00
                            if ((day + i) % 2 == 0)
                            {
                                scheduledHours.Add(14); // 14:00
                            }
                        }
                        else
                        {
                            int baseHour = 15 + ((i + day + cinema.Name.Length) % 6); // 15:00 - 20:00
                            scheduledHours.Add(baseHour);

                            if ((i + day) % 2 == 0)
                            {
                                int lateHour = baseHour + 3 > 22 ? 22 : baseHour + 3;
                                if (!scheduledHours.Contains(lateHour))
                                {
                                    scheduledHours.Add(lateHour);
                                }
                            }
                        }

                        foreach (var hour in scheduledHours)
                        {
                            int minute = (i * 15) % 60;
                            var timeOfDay = new TimeSpan(hour, minute, 0);

                            if (!IsValidStartTime(genreNames, timeOfDay))
                            {
                                continue;
                            }

                            string format = isKids ? "2D" : AdultFormats[(i + day + hour) % AdultFormats.Length];
                            decimal extra = format == "VIP 2D" ? 15m : format == "3D" ? 5m : 0m;
                            int totalSeats = SeatOptions[rng.Next(SeatOptions.Length)];
                            string lang = isKids ? "Dubbed (RO)" : GeneralLanguages[(i + day) % GeneralLanguages.Length];

                            screenings.Add(new Screening
                            {
                                Product = film,
                                Cinema = cinema,
                                StartTime = targetDate.Add(timeOfDay),
                                Format = format,
                                Language = lang,
                                Price = film.Price + extra,
                                TotalSeats = totalSeats,
                                AvailableSeats = totalSeats
                            });
                        }
                    }
                }
            }

            return screenings;
        }
    }
}