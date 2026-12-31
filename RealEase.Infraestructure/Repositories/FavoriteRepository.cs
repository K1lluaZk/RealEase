using Microsoft.EntityFrameworkCore;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Interfaces;
using RealEase.Persistence.Context;

namespace RealEase.Infrastructure.Repositories
{
    public sealed class FavoriteRepository(RealEaseDbContext context) : IFavoriteRepository
    {
        public Task<List<long>> GetPropertyIdsByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            context.Favorites.AsNoTracking()
                .Where(f => f.UserId == userId)
                .OrderByDescending(f => f.CreatedAt)
                .Select(f => f.PropertyId)
                .ToListAsync(cancellationToken);

        public Task<Favorite?> GetAsync(Guid userId, long propertyId, CancellationToken cancellationToken = default) =>
            context.Favorites.FirstOrDefaultAsync(f => f.UserId == userId && f.PropertyId == propertyId, cancellationToken);

        public async Task AddAsync(Favorite favorite, CancellationToken cancellationToken = default) =>
            await context.Favorites.AddAsync(favorite, cancellationToken);

        public void Remove(Favorite favorite) =>
            context.Favorites.Remove(favorite);
    }
}
