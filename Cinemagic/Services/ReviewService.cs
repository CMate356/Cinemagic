using Cinemagic.Data;
using Cinemagic.Models;
using Cinemagic.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace Cinemagic.Services;

public enum ReviewSaveResult { Created, Updated, NotAllowed, Invalid, ProductNotFound }

public record RatingSummary(double Average, int Count);

/// B3: recenzii doar pentru clientii cu o comanda platita care contine produsul
/// (pentru filme conteaza si biletele cumparate la o proiectie a filmului).
public class ReviewService(ApplicationDbContext db)
{
    public const int MaxCommentLength = 1000;

    public Task<bool> HasPaidPurchaseAsync(int userId, int productId, CancellationToken ct = default) =>
        db.OrderItems.AnyAsync(oi =>
            oi.Order!.UserId == userId
            && OrderStatus.PaidStatuses.Contains(oi.Order.Status)
            && (oi.ProductId == productId || (oi.Screening != null && oi.Screening.ProductId == productId)), ct);

    public async Task<ReviewSaveResult> SaveAsync(int userId, int productId, int rating, string? comment,
        CancellationToken ct = default)
    {
        comment = (comment ?? string.Empty).Trim();
        if (rating is < 1 or > 5 || comment.Length > MaxCommentLength) return ReviewSaveResult.Invalid;
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct)) return ReviewSaveResult.ProductNotFound;
        if (!await HasPaidPurchaseAsync(userId, productId, ct)) return ReviewSaveResult.NotAllowed;

        // Cheie compusa (UserId, ProductId): a doua trimitere actualizeaza recenzia existenta
        var existing = await db.Reviews.FindAsync([userId, productId], ct);
        if (existing is null)
        {
            db.Reviews.Add(new Review
            {
                UserId = userId,
                ProductId = productId,
                Rating = rating,
                Comment = comment,
                CreatedAt = DateTime.Now
            });
            await db.SaveChangesAsync(ct);
            return ReviewSaveResult.Created;
        }

        // IsHidden ramane cum l-a setat adminul: clientul nu isi poate reafisa singur recenzia
        existing.Rating = rating;
        existing.Comment = comment;
        existing.CreatedAt = DateTime.Now;
        await db.SaveChangesAsync(ct);
        return ReviewSaveResult.Updated;
    }

    /// Media si numarul recenziilor vizibile, pentru cardurile din catalog.
    public async Task<Dictionary<int, RatingSummary>> GetRatingsAsync(IEnumerable<int> productIds,
        CancellationToken ct = default)
    {
        var ids = productIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<int, RatingSummary>();

        var rows = await db.Reviews.AsNoTracking()
            .Where(r => ids.Contains(r.ProductId) && !r.IsHidden)
            .GroupBy(r => r.ProductId)
            .Select(g => new { ProductId = g.Key, Average = g.Average(r => (double)r.Rating), Count = g.Count() })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.ProductId, r => new RatingSummary(Math.Round(r.Average, 1), r.Count));
    }

    public async Task<ReviewSectionViewModel?> GetSectionAsync(int productId, int? userId, string returnUrl,
        CancellationToken ct = default)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.Id == productId)
            .Select(p => new { p.Id, p.Title })
            .FirstOrDefaultAsync(ct);
        if (product is null) return null;

        var visible = await db.Reviews.AsNoTracking()
            .Include(r => r.User)
            .Where(r => r.ProductId == productId && !r.IsHidden)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        Review? mine = null;
        var canReview = false;
        if (userId.HasValue)
        {
            mine = await db.Reviews.AsNoTracking()
                .FirstOrDefaultAsync(r => r.ProductId == productId && r.UserId == userId.Value, ct);
            canReview = await HasPaidPurchaseAsync(userId.Value, productId, ct);
        }

        return new ReviewSectionViewModel
        {
            ProductId = product.Id,
            ProductTitle = product.Title,
            Reviews = visible,
            Average = visible.Count == 0 ? 0 : Math.Round(visible.Average(r => r.Rating), 1),
            IsAuthenticated = userId.HasValue,
            CanReview = canReview,
            MyReview = mine,
            ReturnUrl = returnUrl
        };
    }

    /// Adminul ascunde/reafiseaza o recenzie. Intoarce noua valoare sau null daca nu exista.
    public async Task<bool?> ToggleHiddenAsync(int userId, int productId, CancellationToken ct = default)
    {
        var review = await db.Reviews.FindAsync([userId, productId], ct);
        if (review is null) return null;

        review.IsHidden = !review.IsHidden;
        await db.SaveChangesAsync(ct);
        return review.IsHidden;
    }
}