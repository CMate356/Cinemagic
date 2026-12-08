using Cinemagic.Models;

namespace Cinemagic.Services
{
    public interface IRecommendationService
    {
        Task<List<Product>> GetSimilarFilmsAsync(int filmProductId, int count = 4);
        Task<List<Product>> GetPersonalizedRecommendationsAsync(int? userId, int count = 4);
    }
}