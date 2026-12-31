using RealEase.Domain.Entities;
using RealEase.Infrastructure.Interfaces;

namespace RealEase.Application.Services
{
    public sealed class FavoriteService(IUnitOfWork unitOfWork, IFavoriteRepository favoriteRepository)
    {
        public Task<List<long>> GetFavoritePropertyIdsAsync(Guid userId, CancellationToken cancellationToken = default) =>
            favoriteRepository.GetPropertyIdsByUserAsync(userId, cancellationToken);

        public async Task<bool> AddFavoriteAsync(Guid userId, long propertyId, CancellationToken cancellationToken = default)
        {
            if (userId == Guid.Empty || propertyId <= 0)
                return false;

            var existing = await favoriteRepository.GetAsync(userId, propertyId, cancellationToken);
            if (existing is not null)
                return true;

            await favoriteRepository.AddAsync(new Favorite
            {
                UserId = userId,
                PropertyId = propertyId,
                CreatedAt = DateTime.UtcNow
            }, cancellationToken);

            await unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> RemoveFavoriteAsync(Guid userId, long propertyId, CancellationToken cancellationToken = default)
        {
            var existing = await favoriteRepository.GetAsync(userId, propertyId, cancellationToken);
            if (existing is null)
                return false;

            favoriteRepository.Remove(existing);
            await unitOfWork.CompleteAsync();
            return true;
        }
    }
}
