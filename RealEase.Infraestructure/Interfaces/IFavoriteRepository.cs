using RealEase.Domain.Entities;

namespace RealEase.Infrastructure.Interfaces
{
    public interface IFavoriteRepository
    {
        Task<List<long>> GetPropertyIdsByUserAsync(Guid userId, CancellationToken cancellationToken = default);
        Task<Favorite?> GetAsync(Guid userId, long propertyId, CancellationToken cancellationToken = default);
        Task AddAsync(Favorite favorite, CancellationToken cancellationToken = default);
        void Remove(Favorite favorite);
    }
}
