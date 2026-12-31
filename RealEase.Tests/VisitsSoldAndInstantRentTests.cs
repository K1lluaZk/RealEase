using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Services;
using RealEase.Domain.Entities;
using RealEase.Domain.Models;
using RealEase.Infrastructure.Interfaces;
using Xunit;

namespace RealEase.Tests;

public sealed class VisitsSoldAndInstantRentTests
{
    [Theory]
    [InlineData("sold", "Vendida")]
    [InlineData("vendida", "Vendida")]
    [InlineData("Vendido", "Vendida")]
    public void PropertyStatuses_NormalizesSold_AndExcludesFromPublic(string raw, string expected)
    {
        Assert.Equal(expected, PropertyStatuses.Normalize(raw));
        Assert.False(PropertyStatuses.IsPublic(raw));
    }

    [Fact]
    public async Task ContractService_RejectsNewContract_WhenPropertyIsAlreadySold()
    {
        var repo = new FakeContractRepo();
        repo.Properties[10] = new Property
        {
            Id = 10,
            Title = "Casa Vendida",
            ListingType = "rent",
            Status = PropertyStatuses.Sold,
            PricePerNight = 100
        };
        var service = new ContractService(new FakeUoW(), repo, NullLogger<ContractService>.Instance);

        var dto = new ContractDto
        {
            PropertyId = 10,
            ClientId = Guid.NewGuid(),
            StartDate = DateTime.UtcNow.AddDays(5),
            EndDate = DateTime.UtcNow.AddDays(8),
            TotalAmount = 300,
            ContractType = ContractTypes.Rent
        };

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddContractAsync(dto, "rent"));
        Assert.True(ex.IsConflict);
        Assert.Contains("vendida", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ContractService_MarksSalePropertyAsSold_WhenSigned()
    {
        var clientId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var repo = new FakeContractRepo();
        repo.Properties[20] = new Property
        {
            Id = 20,
            Title = "Villa en Venta",
            ListingType = "sale",
            Status = PropertyStatuses.Available,
            SalePrice = 250000
        };
        repo.Contracts.Add(new Contract
        {
            Id = 1,
            PropertyId = 20,
            ClientId = clientId,
            AgentId = agentId,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddDays(1),
            TotalAmount = 250000,
            Status = ContractStatuses.Pending
        });

        var service = new ContractService(new FakeUoW(), repo, NullLogger<ContractService>.Instance);
        var updated = await service.UpdateContractAsync(new ContractDto
        {
            Id = 1,
            PropertyId = 20,
            ClientId = clientId,
            AgentId = agentId,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddDays(1),
            TotalAmount = 250000,
            Status = ContractStatuses.Signed,
            ContractType = ContractTypes.Sale
        }, isAgent: false, listingType: "sale");

        Assert.True(updated);
        Assert.Equal(PropertyStatuses.Sold, repo.Properties[20].Status);
    }

    [Fact]
    public async Task ContractService_AllowsRentOnDifferentDates_WhenNoOverlap()
    {
        var repo = new FakeContractRepo
        {
            OverlapResult = false
        };
        repo.Properties[30] = new Property
        {
            Id = 30,
            Title = "Apto en Alquiler",
            ListingType = "rent",
            Status = PropertyStatuses.Available,
            PricePerNight = 150
        };

        var service = new ContractService(new FakeUoW(), repo, NullLogger<ContractService>.Instance);
        var id = await service.AddContractAsync(new ContractDto
        {
            PropertyId = 30,
            ClientId = Guid.NewGuid(),
            StartDate = DateTime.UtcNow.AddDays(10),
            EndDate = DateTime.UtcNow.AddDays(12),
            TotalAmount = 300,
            ContractType = ContractTypes.Rent
        }, "rent");

        Assert.True(id > 0);
        Assert.Equal(PropertyStatuses.Available, repo.Properties[30].Status);
    }

    private sealed class FakeUoW : IUnitOfWork
    {
        public Task BeginTransactionAsync() => Task.CompletedTask;
        public Task CommitTransactionAsync() => Task.CompletedTask;
        public Task RollbackTransactionAsync() => Task.CompletedTask;
        public Task<int> CompleteAsync() => Task.FromResult(1);
        public void Dispose() { }
    }

    private sealed class FakeContractRepo : IContractRepository
    {
        public List<Contract> Contracts { get; } = [];
        public Dictionary<long, Property> Properties { get; } = [];
        public bool OverlapResult { get; set; }

        public Task<IEnumerable<Contract>> GetAllAsync() => Task.FromResult<IEnumerable<Contract>>(Contracts);
        public Task AddAsync(Contract entity) { entity.Id = Contracts.Count + 1; Contracts.Add(entity); return Task.CompletedTask; }
        public void Update(Contract entity) { }
        public void Remove(Contract entity) { }
        public Task<IEnumerable<Contract>> FindAsync(Expression<Func<Contract, bool>> predicate) => Task.FromResult<IEnumerable<Contract>>([]);
        public Task<Contract?> GetByIdAsync(long id) => Task.FromResult(Contracts.FirstOrDefault(c => c.Id == id));
        public Task<Contract?> GetSnapshotAsync(long id) => Task.FromResult(Contracts.FirstOrDefault(c => c.Id == id));
        public Task<Contract?> GetForUpdateAsync(long id) => Task.FromResult(Contracts.FirstOrDefault(c => c.Id == id));
        public Task LockPropertyAsync(long propertyId) => Task.CompletedTask;
        public Task<bool> HasOverlapAsync(long propertyId, DateTime start, DateTime end, long? excludeId) => Task.FromResult(OverlapResult);
        public Task<bool> HasActiveContractAsync(long propertyId, long? excludeId) => Task.FromResult(false);
        public Task<bool> IsDateBlockedAsync(long propertyId, DateTime dateUtc) => Task.FromResult(false);
        public Task<List<(DateTime StartDate, DateTime EndDate)>> GetBookedRangesAsync(long propertyId) => Task.FromResult(new List<(DateTime, DateTime)>());
        public Task SetPropertyStatusAsync(long propertyId, string status)
        {
            if (Properties.TryGetValue(propertyId, out var property))
                property.Status = status;
            return Task.CompletedTask;
        }
        public Task<bool> HasPaymentsAsync(long contractId) => Task.FromResult(false);
        public Task<Dictionary<long, Property>> GetPropertiesByIdsAsync(IEnumerable<long> propertyIds)
        {
            var ids = propertyIds.ToHashSet();
            return Task.FromResult(Properties.Where(kv => ids.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
        }
        public Task<List<Contract>> GetByClientIdAsync(Guid clientId) => Task.FromResult(new List<Contract>());
        public Task<List<Contract>> GetByAgentIdAsync(Guid agentId) => Task.FromResult(new List<Contract>());
        public Task<Contract> CreateAsync(Contract contract) => Task.FromResult(contract);
        public Task<Contract> UpdateAsync(Contract contract) => Task.FromResult(contract);
        public Task<bool> DeleteAsync(long id) => Task.FromResult(true);
        public Task<List<Contract>> GetFilteredContractsAsync(DateTime? startdate, long? propertyid, string? status) => Task.FromResult(new List<Contract>());
    }
}
