using RealEase.Application.Services;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Interfaces;
using Xunit;

namespace RealEase.Tests;

public sealed class FavoriteServiceTests
{
    [Fact]
    public async Task AddFavoriteAsync_AddsOnce_AndIsIdempotent()
    {
        var userId = Guid.NewGuid();
        var repo = new FakeFavoriteRepository();
        var service = new FavoriteService(new FakeUoW(), repo);

        var first = await service.AddFavoriteAsync(userId, 42);
        var second = await service.AddFavoriteAsync(userId, 42);

        Assert.True(first);
        Assert.True(second);
        Assert.Single(repo.Items);
        Assert.Equal(42, repo.Items[0].PropertyId);
    }

    [Fact]
    public async Task RemoveFavoriteAsync_RemovesExistingFavorite()
    {
        var userId = Guid.NewGuid();
        var repo = new FakeFavoriteRepository();
        var service = new FavoriteService(new FakeUoW(), repo);

        await service.AddFavoriteAsync(userId, 99);
        var removed = await service.RemoveFavoriteAsync(userId, 99);
        var removedAgain = await service.RemoveFavoriteAsync(userId, 99);

        Assert.True(removed);
        Assert.False(removedAgain);
        Assert.Empty(repo.Items);
    }

    [Fact]
    public async Task GetFavoritePropertyIdsAsync_ReturnsOnlyRequestedUsersFavorites()
    {
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var repo = new FakeFavoriteRepository();
        var service = new FavoriteService(new FakeUoW(), repo);

        await service.AddFavoriteAsync(alice, 10);
        await service.AddFavoriteAsync(bob, 20);

        var aliceFavs = await service.GetFavoritePropertyIdsAsync(alice);

        Assert.Equal([10L], aliceFavs);
    }

    private sealed class FakeUoW : IUnitOfWork
    {
        public Task BeginTransactionAsync() => Task.CompletedTask;
        public Task CommitTransactionAsync() => Task.CompletedTask;
        public Task RollbackTransactionAsync() => Task.CompletedTask;
        public Task<int> CompleteAsync() => Task.FromResult(1);
        public void Dispose() { }
    }

    private sealed class FakeFavoriteRepository : IFavoriteRepository
    {
        public List<Favorite> Items { get; } = [];

        public Task<List<long>> GetPropertyIdsByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.Where(f => f.UserId == userId).Select(f => f.PropertyId).ToList());

        public Task<Favorite?> GetAsync(Guid userId, long propertyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(f => f.UserId == userId && f.PropertyId == propertyId));

        public Task AddAsync(Favorite favorite, CancellationToken cancellationToken = default)
        {
            favorite.Id = Items.Count + 1;
            Items.Add(favorite);
            return Task.CompletedTask;
        }

        public void Remove(Favorite favorite) => Items.Remove(favorite);
    }
}
