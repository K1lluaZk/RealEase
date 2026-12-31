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

    [Fact]
    public void ContractBalance_CalculatesAvailableToPay_WithPendingPayments()
    {
        var balance = RealEase.Application.Dtos.Contract.ContractBalanceDto.Calculate(1, 3000m, paid: 1000m, pending: 1500m);
        Assert.Equal(2000m, balance.Outstanding);
        Assert.Equal(500m, balance.AvailableToPay);
    }

    [Fact]
    public async Task PaymentService_RejectsDuplicatePendingPayment_WhenTotalAlreadyCovered()
    {
        var clientId = Guid.NewGuid();
        var contractRepo = new FakeContractRepoForPay(new Contract
        {
            Id = 10,
            ClientId = clientId,
            TotalAmount = 3000m,
            Status = RealEase.Domain.Models.ContractStatuses.Pending
        });
        var paymentRepo = new FakePaymentRepoForPay { Reserved = 3000m, Completed = 0m };
        var service = new PaymentService(new FakeUoW(), paymentRepo, contractRepo, Microsoft.Extensions.Logging.Abstractions.NullLogger<PaymentService>.Instance);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddPaymentAsync(new RealEase.Application.Dtos.Payment.PaymentDto
        {
            ContractId = 10,
            TenantId = clientId,
            Amount = 500m,
            PaymentMethod = "Transferencia bancaria",
            Status = RealEase.Domain.Models.PaymentStatuses.Pending
        }));

        Assert.True(ex.IsConflict);
        Assert.Contains("cubren el total", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PaymentService_AllowsPartialInstallment_UpToAvailableBalance()
    {
        var clientId = Guid.NewGuid();
        var contractRepo = new FakeContractRepoForPay(new Contract
        {
            Id = 11,
            ClientId = clientId,
            TotalAmount = 3000m,
            Status = RealEase.Domain.Models.ContractStatuses.Pending
        });
        var paymentRepo = new FakePaymentRepoForPay { Reserved = 1000m, Completed = 1000m };
        var service = new PaymentService(new FakeUoW(), paymentRepo, contractRepo, Microsoft.Extensions.Logging.Abstractions.NullLogger<PaymentService>.Instance);

        var id = await service.AddPaymentAsync(new RealEase.Application.Dtos.Payment.PaymentDto
        {
            ContractId = 11,
            TenantId = clientId,
            Amount = 2000m,
            PaymentMethod = "Tarjeta",
            Status = RealEase.Domain.Models.PaymentStatuses.Pending
        });

        Assert.True(id > 0);
    }

    private sealed class FakeContractRepoForPay(Contract stored) : IContractRepository
    {
        public Task<IEnumerable<Contract>> GetAllAsync() => Task.FromResult<IEnumerable<Contract>>([stored]);
        public Task AddAsync(Contract entity) => Task.CompletedTask;
        public void Update(Contract entity) { }
        public void Remove(Contract entity) { }
        public Task<IEnumerable<Contract>> FindAsync(System.Linq.Expressions.Expression<Func<Contract, bool>> predicate) => Task.FromResult<IEnumerable<Contract>>([]);
        public Task<Contract?> GetByIdAsync(long id) => Task.FromResult<Contract?>(stored);
        public Task<Contract?> GetSnapshotAsync(long id) => Task.FromResult<Contract?>(stored);
        public Task<Contract?> GetForUpdateAsync(long id) => Task.FromResult<Contract?>(stored);
        public Task LockPropertyAsync(long propertyId) => Task.CompletedTask;
        public Task<bool> HasOverlapAsync(long propertyId, DateTime start, DateTime end, long? excludeId) => Task.FromResult(false);
        public Task<bool> HasActiveContractAsync(long propertyId, long? excludeId) => Task.FromResult(false);
        public Task<bool> IsDateBlockedAsync(long propertyId, DateTime dateUtc) => Task.FromResult(false);
        public Task<List<(DateTime StartDate, DateTime EndDate)>> GetBookedRangesAsync(long propertyId) => Task.FromResult(new List<(DateTime, DateTime)>());
        public Task SetPropertyStatusAsync(long propertyId, string status) => Task.CompletedTask;
        public Task<bool> HasPaymentsAsync(long contractId) => Task.FromResult(false);
        public Task<Dictionary<long, Property>> GetPropertiesByIdsAsync(IEnumerable<long> propertyIds) => Task.FromResult(new Dictionary<long, Property>());
        public Task<List<Contract>> GetByClientIdAsync(Guid clientId) => Task.FromResult(new List<Contract>());
        public Task<List<Contract>> GetByAgentIdAsync(Guid agentId) => Task.FromResult(new List<Contract>());
        public Task<Contract> CreateAsync(Contract contract) => Task.FromResult(contract);
        public Task<Contract> UpdateAsync(Contract contract) => Task.FromResult(contract);
        public Task<bool> DeleteAsync(long id) => Task.FromResult(true);
        public Task<List<Contract>> GetFilteredContractsAsync(DateTime? startdate, long? propertyid, string? status) => Task.FromResult(new List<Contract>());
    }

    private sealed class FakePaymentRepoForPay : IPaymentRepository
    {
        public decimal Completed { get; set; }
        public decimal Reserved { get; set; }
        public Task<IEnumerable<Payment>> GetAllAsync() => Task.FromResult<IEnumerable<Payment>>([]);
        public Task AddAsync(Payment entity) { entity.Id = 1; return Task.CompletedTask; }
        public void Update(Payment entity) { }
        public void Remove(Payment entity) { }
        public Task<IEnumerable<Payment>> FindAsync(System.Linq.Expressions.Expression<Func<Payment, bool>> predicate) => Task.FromResult<IEnumerable<Payment>>([]);
        public Task<Payment?> GetByIdAsync(long id) => Task.FromResult<Payment?>(null);
        public Task<Payment?> GetForUpdateAsync(long id) => Task.FromResult<Payment?>(null);
        public Task<List<Payment>> GetByTenantIdAsync(Guid tenantId) => Task.FromResult(new List<Payment>());
        public Task<decimal> GetCompletedTotalAsync(long contractId, long? excludeId = null) => Task.FromResult(Completed);
        public Task<decimal> GetReservedTotalAsync(long contractId, long? excludeId = null) => Task.FromResult(Reserved);
        public Task<List<Payment>> GetByAgentIdAsync(Guid agentId) => Task.FromResult(new List<Payment>());
        public Task<bool> BelongsToAgentAsync(long paymentId, Guid agentId) => Task.FromResult(false);
        public Task<Payment> CreateAsync(Payment payment) => Task.FromResult(payment);
        public Task<Payment> UpdateAsync(Payment payment) => Task.FromResult(payment);
        public Task<bool> DeleteAsync(long id) => Task.FromResult(true);
        public Task<List<Payment>> GetFilteredPaymentsAsync(DateTime? paymentDate, long? contractId, Guid? clientId) => Task.FromResult(new List<Payment>());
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
