using System.Collections.Concurrent;

namespace Cinemagic.Services
{
    public sealed record SeatHoldInfo(
        string SeatCode,
        string HolderKey,
        DateTime ExpiresAtUtc);

    public sealed record TicketSeatSnapshot(
        int ScreeningId,
        string HallName,
        string CinemaName,
        string FilmTitle,
        DateTime StartTime,
        string Format,
        string Language,
        decimal UnitPrice,
        IReadOnlyList<string> SeatCodes);

    public sealed class SeatReservationResult
    {
        public bool Success { get; init; }
        public string? ErrorMessage { get; init; }
        public IReadOnlyList<string> ConflictingSeats { get; init; } = [];
    }

    public sealed class SeatReservationService
    {
        // Lock dedicat per proiecție (ScreeningId), ca să nu blocăm alte filme/săli
        private readonly ConcurrentDictionary<int, SemaphoreSlim> _screeningLocks = new();

        // Hold-uri active (neconfirmate, cu expirare) per ScreeningId -> SeatCode
        private readonly ConcurrentDictionary<int, ConcurrentDictionary<string, SeatHoldInfo>> _activeHolds = new();

        // Locuri confirmate (vândute) per ScreeningId
        private readonly ConcurrentDictionary<int, HashSet<string>> _confirmedSeats = new();

        // Snapshot-uri de bilete per OrderId (util la generarea PDF-ului fără modificări în DB)
        private readonly ConcurrentDictionary<int, List<TicketSeatSnapshot>> _orderTickets = new();

        // Durata unui hold temporar (de ex. 8 minute)
        public TimeSpan HoldDuration { get; set; } = TimeSpan.FromMinutes(8);

        // Timeout scurt la lock ca să prevenim starvation / blocaje
        private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(3);

        private SemaphoreSlim GetScreeningLock(int screeningId) =>
            _screeningLocks.GetOrAdd(screeningId, _ => new SemaphoreSlim(1, 1));

        private static void CleanupExpiredHolds(
            ConcurrentDictionary<string, SeatHoldInfo> holdsForScreening,
            DateTime utcNow)
        {
            foreach (var kvp in holdsForScreening)
            {
                if (kvp.Value.ExpiresAtUtc <= utcNow)
                {
                    holdsForScreening.TryRemove(kvp.Key, out _);
                }
            }
        }

        public static IReadOnlyList<string> NormalizeSeatCodes(string? rawSeats)
        {
            if (string.IsNullOrWhiteSpace(rawSeats))
                return [];

            return rawSeats
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => s.ToUpperInvariant())
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Returnează locurile indisponibile pentru un anumit HolderKey (cele confirmate + hold-urile altora).
        /// </summary>
        public async Task<HashSet<string>> GetUnavailableSeatsAsync(int screeningId, string holderKey)
        {
            var unavailable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var gate = GetScreeningLock(screeningId);

            bool acquired = await gate.WaitAsync(LockTimeout);
            if (!acquired)
                return unavailable;

            try
            {
                var now = DateTime.UtcNow;

                if (_confirmedSeats.TryGetValue(screeningId, out var confirmed))
                {
                    foreach (var code in confirmed)
                        unavailable.Add(code);
                }

                if (_activeHolds.TryGetValue(screeningId, out var holds))
                {
                    CleanupExpiredHolds(holds, now);
                    foreach (var kvp in holds)
                    {
                        if (!string.Equals(kvp.Value.HolderKey, holderKey, StringComparison.Ordinal))
                        {
                            unavailable.Add(kvp.Key);
                        }
                    }
                }

                return unavailable;
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>
        /// Returnează toate locurile indisponibile pentru o proiecție (cele confirmate + toate hold-urile active neexpirate),
        /// indiferent de HolderKey (pentru afișarea hărții locurilor către oricare utilizator).
        /// </summary>
        public async Task<HashSet<string>> GetAllUnavailableSeatsAsync(int screeningId)
        {
            var unavailable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var gate = GetScreeningLock(screeningId);

            bool acquired = await gate.WaitAsync(LockTimeout);
            if (!acquired)
                return unavailable;

            try
            {
                var now = DateTime.UtcNow;

                if (_confirmedSeats.TryGetValue(screeningId, out var confirmed))
                {
                    foreach (var code in confirmed)
                        unavailable.Add(code);
                }

                if (_activeHolds.TryGetValue(screeningId, out var holds))
                {
                    CleanupExpiredHolds(holds, now);
                    foreach (var code in holds.Keys)
                    {
                        unavailable.Add(code);
                    }
                }

                return unavailable;
            }
            finally
            {
                gate.Release();
            }
        }
        /// <summary>
        /// Returnează locurile reținute activ (neexpirate) chiar de către acest HolderKey,
        /// plus secundele rămase până la expirare.
        /// </summary>
        public async Task<(List<string> Seats, int SecondsRemaining)> GetActiveHeldSeatsForHolderAsync(
            int screeningId,
            string holderKey)
        {
            var gate = GetScreeningLock(screeningId);
            bool acquired = await gate.WaitAsync(LockTimeout);
            if (!acquired)
                return ([], 0);

            try
            {
                var now = DateTime.UtcNow;
                if (!_activeHolds.TryGetValue(screeningId, out var holds))
                    return ([], 0);

                CleanupExpiredHolds(holds, now);

                var ownedHolds = holds.Values
                    .Where(h => string.Equals(h.HolderKey, holderKey, StringComparison.Ordinal))
                    .OrderBy(h => h.SeatCode, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (ownedHolds.Count == 0)
                    return ([], 0);

                var maxExpiry = ownedHolds.Max(h => h.ExpiresAtUtc);
                int secondsLeft = Math.Max(0, (int)(maxExpiry - now).TotalSeconds);

                return (ownedHolds.Select(h => h.SeatCode).ToList(), secondsLeft);
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>
        /// Încearcă să rețină temporar locurile pentru HolderKey (folosit la Add to Cart).
        /// Înlocuiește hold-urile anterioare ale aceluiași HolderKey pe aceeași proiecție.
        /// </summary>
        public async Task<SeatReservationResult> TryHoldSeatsAsync(
            int screeningId,
            string holderKey,
            IEnumerable<string> seatCodes)
        {
            var normalized = seatCodes
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToUpperInvariant())
                .Distinct()
                .ToList();

            if (normalized.Count == 0)
            {
                return new SeatReservationResult
                {
                    Success = false,
                    ErrorMessage = "Selectează cel puțin un loc."
                };
            }

            var gate = GetScreeningLock(screeningId);
            bool acquired = await gate.WaitAsync(LockTimeout);
            if (!acquired)
            {
                return new SeatReservationResult
                {
                    Success = false,
                    ErrorMessage = "Sistemul este ocupat momentan. Încearcă din nou în câteva secunde."
                };
            }

            try
            {
                var now = DateTime.UtcNow;
                var holds = _activeHolds.GetOrAdd(screeningId, _ => new ConcurrentDictionary<string, SeatHoldInfo>());
                CleanupExpiredHolds(holds, now);

                _confirmedSeats.TryGetValue(screeningId, out var confirmed);

                var conflicts = new List<string>();
                foreach (var code in normalized)
                {
                    if (confirmed != null && confirmed.Contains(code))
                    {
                        conflicts.Add(code);
                        continue;
                    }

                    if (holds.TryGetValue(code, out var existingHold) &&
                        !string.Equals(existingHold.HolderKey, holderKey, StringComparison.Ordinal))
                    {
                        conflicts.Add(code);
                    }
                }

                if (conflicts.Count > 0)
                {
                    return new SeatReservationResult
                    {
                        Success = false,
                        ConflictingSeats = conflicts,
                        ErrorMessage = $"Locurile {string.Join(", ", conflicts)} nu mai sunt disponibile."
                    };
                }

                // Eliberăm hold-urile vechi ale acestui HolderKey pe proiecția respectivă înainte de a aplica noile locuri
                foreach (var kvp in holds)
                {
                    if (string.Equals(kvp.Value.HolderKey, holderKey, StringComparison.Ordinal))
                    {
                        holds.TryRemove(kvp.Key, out _);
                    }
                }

                var expiresAt = now.Add(HoldDuration);
                foreach (var code in normalized)
                {
                    holds[code] = new SeatHoldInfo(code, holderKey, expiresAt);
                }

                return new SeatReservationResult { Success = true };
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>
        /// Prelungește hold-urile active ale utilizatorului la intrarea în Checkout și verifică integritatea lor.
        /// </summary>
        public async Task<SeatReservationResult> ValidateAndExtendHoldAsync(
            int screeningId,
            string holderKey,
            IEnumerable<string> expectedSeats,
            TimeSpan? customExtension = null)
        {
            var normalized = expectedSeats
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToUpperInvariant())
                .Distinct()
                .ToList();

            var gate = GetScreeningLock(screeningId);
            bool acquired = await gate.WaitAsync(LockTimeout);
            if (!acquired)
            {
                return new SeatReservationResult
                {
                    Success = false,
                    ErrorMessage = "Nu am putut verifica disponibilitatea locurilor. Reîncearcă."
                };
            }

            try
            {
                var now = DateTime.UtcNow;
                var holds = _activeHolds.GetOrAdd(screeningId, _ => new ConcurrentDictionary<string, SeatHoldInfo>());
                CleanupExpiredHolds(holds, now);

                _confirmedSeats.TryGetValue(screeningId, out var confirmed);

                var missingOrTaken = new List<string>();
                foreach (var code in normalized)
                {
                    if (confirmed != null && confirmed.Contains(code))
                    {
                        missingOrTaken.Add(code);
                        continue;
                    }

                    if (!holds.TryGetValue(code, out var hold) ||
                        !string.Equals(hold.HolderKey, holderKey, StringComparison.Ordinal))
                    {
                        missingOrTaken.Add(code);
                    }
                }

                if (missingOrTaken.Count > 0)
                {
                    return new SeatReservationResult
                    {
                        Success = false,
                        ConflictingSeats = missingOrTaken,
                        ErrorMessage = $"Rezervarea a expirat sau locurile {string.Join(", ", missingOrTaken)} au fost luate."
                    };
                }

                var newExpiry = now.Add(customExtension ?? HoldDuration);
                foreach (var code in normalized)
                {
                    holds[code] = new SeatHoldInfo(code, holderKey, newExpiry);
                }

                return new SeatReservationResult { Success = true };
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>
        /// Confirmă definitiv locurile la finalizarea comenzii (cine finalizează primul câștigă).
        /// </summary>
        public async Task<SeatReservationResult> ConfirmSeatsForOrderAsync(
            int screeningId,
            string holderKey,
            IEnumerable<string> seatCodes)
        {
            var normalized = seatCodes
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToUpperInvariant())
                .Distinct()
                .ToList();

            if (normalized.Count == 0)
            {
                return new SeatReservationResult
                {
                    Success = false,
                    ErrorMessage = "Nu există locuri selectate pentru această comandă."
                };
            }

            var gate = GetScreeningLock(screeningId);
            bool acquired = await gate.WaitAsync(LockTimeout);
            if (!acquired)
            {
                return new SeatReservationResult
                {
                    Success = false,
                    ErrorMessage = "Cererea de confirmare a durat prea mult. Te rugăm să reîncerci."
                };
            }

            try
            {
                var now = DateTime.UtcNow;
                var holds = _activeHolds.GetOrAdd(screeningId, _ => new ConcurrentDictionary<string, SeatHoldInfo>());
                CleanupExpiredHolds(holds, now);

                var confirmed = _confirmedSeats.GetOrAdd(screeningId, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));

                var conflicts = new List<string>();
                foreach (var code in normalized)
                {
                    if (confirmed.Contains(code))
                    {
                        conflicts.Add(code);
                        continue;
                    }

                    // Dacă locul e ținut activ de altcineva, nu îl putem confirma
                    if (holds.TryGetValue(code, out var hold) &&
                        !string.Equals(hold.HolderKey, holderKey, StringComparison.Ordinal))
                    {
                        conflicts.Add(code);
                    }
                }

                if (conflicts.Count > 0)
                {
                    return new SeatReservationResult
                    {
                        Success = false,
                        ConflictingSeats = conflicts,
                        ErrorMessage = $"Locurile {string.Join(", ", conflicts)} tocmai au fost rezervate de altcineva."
                    };
                }

                foreach (var code in normalized)
                {
                    confirmed.Add(code);
                    holds.TryRemove(code, out _);
                }

                return new SeatReservationResult { Success = true };
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>
        /// Eliberează hold-urile unui HolderKey (ex. la golirea coșului sau anulare).
        /// </summary>
        public async Task ReleaseHolderSeatsAsync(int screeningId, string holderKey)
        {
            var gate = GetScreeningLock(screeningId);
            bool acquired = await gate.WaitAsync(LockTimeout);
            if (!acquired)
                return;

            try
            {
                if (_activeHolds.TryGetValue(screeningId, out var holds))
                {
                    foreach (var kvp in holds)
                    {
                        if (string.Equals(kvp.Value.HolderKey, holderKey, StringComparison.Ordinal))
                        {
                            holds.TryRemove(kvp.Key, out _);
                        }
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }

        public void SaveOrderTicketsSnapshot(int orderId, TicketSeatSnapshot snapshot)
        {
            var list = _orderTickets.GetOrAdd(orderId, _ => []);
            lock (list)
            {
                list.Add(snapshot);
            }
        }

        public IReadOnlyList<TicketSeatSnapshot> GetOrderTicketsSnapshot(int orderId)
        {
            if (!_orderTickets.TryGetValue(orderId, out var list))
                return [];

            lock (list)
            {
                return list.ToList();
            }
        }
    }
}