using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.Services;
using Cinemagic.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Cinemagic.Controllers
{
    public class ScreeningsController(
        ApplicationDbContext context,
        SeatReservationService seatReservation) : Controller
    {
        private const int MaxHallSeats = 90;
        private const int TurnoverBufferMinutes = 35; // 20 min curățenie + 15 min reclame/trailere

        private sealed record HallDefinition(
            string HallName,
            bool IsVip,
            (int Left, int Right)[] RowSpecs);

        private string GetCurrentHolderKey()
        {
            if (User?.Identity?.IsAuthenticated == true)
            {
                var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!string.IsNullOrWhiteSpace(userId))
                    return $"user:{userId}";
            }

            const string sessionKey = "Cinemagic_SeatHolderKey";
            var existing = HttpContext.Session.GetString(sessionKey);
            if (!string.IsNullOrWhiteSpace(existing))
                return existing;

            var created = $"guest:{Guid.NewGuid():N}";
            HttpContext.Session.SetString(sessionKey, created);
            return created;
        }

        private static List<HallDefinition> GetBaseHallsForCinema(int cinemaId)
        {
            // Toate rândurile au număr par de locuri (Left == Right) ca culoarul să fie perfect drept
            var halls = new List<HallDefinition>
            {
                // Hall 1: sală principală (84 locuri)
                new("Hall 1", false, [
                    (5, 5), // A: 10
                    (6, 6), // B: 12
                    (6, 6), // C: 12
                    (7, 7), // D: 14
                    (7, 7), // E: 14
                    (6, 6), // F: 12
                    (5, 5)  // G: 10 -> 84 locuri
                ]),

                // Hall 2: sală medie (48 locuri)
                new("Hall 2", false, [
                    (4, 4), // A: 8
                    (4, 4), // B: 8
                    (5, 5), // C: 10
                    (6, 6), // D: 12
                    (5, 5)  // E: 10 -> 48 locuri
                ]),

                // Hall 3: sală medie-mare (64 locuri)
                new("Hall 3", false, [
                    (4, 4), // A: 8
                    (5, 5), // B: 10
                    (6, 6), // C: 12
                    (6, 6), // D: 12
                    (6, 6), // E: 12
                    (5, 5)  // F: 10 -> 64 locuri
                ]),

                // Hall 4: sală medie (52 locuri)
                new("Hall 4", false, [
                    (4, 4), // A: 8
                    (5, 5), // B: 10
                    (6, 6), // C: 12
                    (6, 6), // D: 12
                    (5, 5)  // E: 10 -> 52 locuri
                ]),

                // Hall 5: sală mai mică (44 locuri)
                new("Hall 5", false, [
                    (3, 3), // A: 6
                    (4, 4), // B: 8
                    (5, 5), // C: 10
                    (5, 5), // D: 10
                    (5, 5)  // E: 10 -> 44 locuri
                ]),

                // VIP Hall 1: exclusiv pentru proiecții VIP (36 locuri)
                new("VIP Hall 1", true, [
                    (3, 3), // A: 6
                    (4, 4), // B: 8
                    (5, 5), // C: 10
                    (6, 6)  // D: 12 -> 36 locuri
                ]),

                // VIP Hall 2: exclusiv pentru proiecții VIP (32 locuri)
                new("VIP Hall 2", true, [
                    (3, 3), // A: 6
                    (4, 4), // B: 8
                    (4, 4), // C: 8
                    (5, 5)  // D: 10 -> 32 locuri
                ])
            };

            foreach (var h in halls)
            {
                foreach (var (left, right) in h.RowSpecs)
                {
                    if (left != right)
                    {
                        throw new InvalidOperationException($"Hall '{h.HallName}' must have equal seats on both sides of the aisle.");
                    }
                }

                int sum = h.RowSpecs.Sum(r => r.Left + r.Right);
                if (sum > MaxHallSeats)
                {
                    throw new InvalidOperationException($"Hall '{h.HallName}' exceeds max capacity ({sum} > {MaxHallSeats}).");
                }
            }

            int offset = Math.Abs(cinemaId) % halls.Count;
            return halls.Skip(offset).Concat(halls.Take(offset)).ToList();
        }

        private static bool HasOverlap(
            DateTime startA, DateTime endA,
            DateTime startB, DateTime endB)
        {
            return startA < endB && startB < endA;
        }

        private static HallDefinition CreateOverflowHall(bool isVip, int index)
        {
            return isVip
                ? new HallDefinition($"VIP Hall {index}", true, [
                    (3, 3), // 6
                    (4, 4), // 8
                    (5, 5)  // 10 -> 24 locuri
                ])
                : new HallDefinition($"Hall {index}", false, [
                    (4, 4), // 8
                    (5, 5), // 10
                    (5, 5), // 10
                    (6, 6)  // 12 -> 40 locuri
                ]);
        }

        private async Task<HallDefinition> ResolveHallForScreeningAsync(Screening target)
        {
            var baseHalls = GetBaseHallsForCinema(target.CinemaId);
            bool targetIsVip = target.Format.Contains("VIP", StringComparison.OrdinalIgnoreCase);

            var windowStart = target.StartTime.Date.AddDays(-1);
            var windowEnd = target.StartTime.Date.AddDays(2);

            var nearbyScreenings = await context.Screenings
                .Include(s => s.Product)
                    .ThenInclude(p => p!.FilmDetails)
                .Where(s => s.CinemaId == target.CinemaId
                         && s.StartTime >= windowStart
                         && s.StartTime < windowEnd)
                .OrderBy(s => s.StartTime)
                .ThenBy(s => s.Id)
                .ToListAsync();

            var allHallsByName = baseHalls.ToDictionary(h => h.HallName, h => h);
            var occupiedIntervalsByHall = baseHalls.ToDictionary(
                h => h.HallName,
                _ => new List<(DateTime Start, DateTime End)>());

            var assignedHallByScreeningId = new Dictionary<int, string>();
            int nextNormalNumber = 6;
            int nextVipNumber = 3;

            foreach (var s in nearbyScreenings)
            {
                bool sIsVip = s.Format.Contains("VIP", StringComparison.OrdinalIgnoreCase);
                int durationMinutes = s.Product?.FilmDetails?.DurationMinutes ?? 120;
                var sStart = s.StartTime;
                var sEnd = sStart.AddMinutes(durationMinutes + TurnoverBufferMinutes);

                var candidatePool = allHallsByName.Values
                    .Where(h => h.IsVip == sIsVip)
                    .ToList();

                HallDefinition? freeHall = candidatePool.FirstOrDefault(h =>
                {
                    var intervals = occupiedIntervalsByHall[h.HallName];
                    return !intervals.Any(iv => HasOverlap(iv.Start, iv.End, sStart, sEnd));
                });

                if (freeHall == null)
                {
                    freeHall = sIsVip
                        ? CreateOverflowHall(true, nextVipNumber++)
                        : CreateOverflowHall(false, nextNormalNumber++);

                    allHallsByName[freeHall.HallName] = freeHall;
                    occupiedIntervalsByHall[freeHall.HallName] = new List<(DateTime Start, DateTime End)>();
                }

                occupiedIntervalsByHall[freeHall.HallName].Add((sStart, sEnd));
                assignedHallByScreeningId[s.Id] = freeHall.HallName;
            }

            if (assignedHallByScreeningId.TryGetValue(target.Id, out var resolvedName)
                && allHallsByName.TryGetValue(resolvedName, out var resolvedHall))
            {
                return resolvedHall;
            }

            return targetIsVip
                ? allHallsByName.Values.First(h => h.IsVip)
                : allHallsByName.Values.First(h => !h.IsVip);
        }

        [HttpGet]
        public async Task<IActionResult> SelectSeats(int screeningId)
        {
            var screening = await context.Screenings
                .Include(s => s.Product)
                    .ThenInclude(p => p!.FilmDetails)
                .Include(s => s.Cinema)
                .FirstOrDefaultAsync(s => s.Id == screeningId);

            if (screening == null)
                return NotFound();

            var hall = await ResolveHallForScreeningAsync(screening);
            int totalCapacity = hall.RowSpecs.Sum(r => r.Left + r.Right);

            var allCodes = new List<string>(totalCapacity);
            for (int r = 0; r < hall.RowSpecs.Length; r++)
            {
                char rowLetter = (char)('A' + r);
                var (leftCount, rightCount) = hall.RowSpecs[r];
                int seatNum = 1;

                for (int i = 0; i < leftCount; i++)
                    allCodes.Add($"{rowLetter}{seatNum++}");

                for (int i = 0; i < rightCount; i++)
                    allCodes.Add($"{rowLetter}{seatNum++}");
            }

            var validCodesSet = allCodes.ToHashSet(StringComparer.OrdinalIgnoreCase);

            // 1. Locurile confirmate + hold-urile active ale oricărui utilizator
            var occupiedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unavailableFromService = await seatReservation.GetAllUnavailableSeatsAsync(screening.Id);
            foreach (var code in unavailableFromService)
            {
                if (validCodesSet.Contains(code))
                    occupiedSet.Add(code);
            }

            // 2. Completare opțională din diferența TotalSeats - AvailableSeats (fără a depăși locurile deja ocupate)
            int targetOccupiedCount = 0;
            if (screening.TotalSeats > 0)
            {
                int rawOccupied = Math.Max(0, screening.TotalSeats - screening.AvailableSeats);
                targetOccupiedCount = (int)Math.Round((double)rawOccupied / screening.TotalSeats * totalCapacity);
                targetOccupiedCount = Math.Clamp(targetOccupiedCount, 0, totalCapacity);
            }

            int extraNeeded = Math.Max(0, targetOccupiedCount - occupiedSet.Count);
            if (extraNeeded > 0)
            {
                var rng = new Random(screening.Id * 7919);
                var extraSeats = allCodes
                    .Where(c => !occupiedSet.Contains(c))
                    .OrderBy(_ => rng.Next())
                    .Take(extraNeeded);

                foreach (var code in extraSeats)
                    occupiedSet.Add(code);
            }

            int effectiveAvailable = Math.Max(0, totalCapacity - occupiedSet.Count);
            if (screening.AvailableSeats > 0)
            {
                effectiveAvailable = Math.Min(effectiveAvailable, screening.AvailableSeats);
            }

            var rows = new List<SeatRowViewModel>();
            int cursor = 0;
            for (int r = 0; r < hall.RowSpecs.Length; r++)
            {
                char rowLetter = (char)('A' + r);
                var (leftCount, rightCount) = hall.RowSpecs[r];

                var leftSeats = allCodes.Skip(cursor).Take(leftCount)
                    .Select(code => new SeatItemViewModel { Code = code, IsOccupied = occupiedSet.Contains(code) })
                    .ToList();
                cursor += leftCount;

                var rightSeats = allCodes.Skip(cursor).Take(rightCount)
                    .Select(code => new SeatItemViewModel { Code = code, IsOccupied = occupiedSet.Contains(code) })
                    .ToList();
                cursor += rightCount;

                rows.Add(new SeatRowViewModel
                {
                    RowLabel = rowLetter.ToString(),
                    LeftSeats = leftSeats,
                    RightSeats = rightSeats
                });
            }

            var vm = new SeatSelectionViewModel
            {
                ScreeningId = screening.Id,
                FilmTitle = screening.Product?.Title ?? "Film",
                FilmImageUrl = screening.Product?.ImageUrl ?? "",
                CinemaName = screening.Cinema?.Name ?? "Cinemagic",
                HallName = hall.HallName,
                StartTime = screening.StartTime,
                Format = screening.Format,
                Language = screening.Language,
                Price = screening.Price,
                AvailableSeats = effectiveAvailable,
                Rows = rows
            };

            return View(vm);
        }
    }
}