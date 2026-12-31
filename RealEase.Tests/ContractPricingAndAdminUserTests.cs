using System.Linq.Expressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using RealEase.API.Authentication;
using RealEase.Application.Contracts.Persistence;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Services;
using RealEase.Domain.Entities;
using RealEase.Domain.Models;
using RealEase.Infrastructure.Interfaces;
using RealEase.WebAPI.Controllers;
using Xunit;

namespace RealEase.Tests;

public sealed class ContractPricingAndAdminUserTests
{
    [Fact]
    public void ContractPricingCalculatesRentByNightsAndRejectsInvalidRangesOrRate()
    {
        var start = new DateTime(2026, 6, 1);
        var end = new DateTime(2026, 6, 6);

        var ok = ContractPricing.TryCalculate("rent", 125.50m, null, start, end, out var total, out var error);
        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(627.50m, total);

        Assert.False(ContractPricing.TryCalculate("rent", 125.50m, null, start, start, out _, out var dateErr));
        Assert.False(string.IsNullOrWhiteSpace(dateErr));

        Assert.False(ContractPricing.TryCalculate("rent", 0m, null, start, end, out _, out var rateErr));
        Assert.False(string.IsNullOrWhiteSpace(rateErr));
    }

    [Fact]
    public void ContractPricingCalculatesSaleFromSalePriceAndAllowsSameDayClose()
    {
        var agreementDate = new DateTime(2026, 7, 15);

        var ok = ContractPricing.TryCalculate("sale", 0m, 185000m, agreementDate, agreementDate, out var total, out var error);
        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(185000m, total);

        Assert.False(ContractPricing.TryCalculate("sale", 0m, 185000m, agreementDate, agreementDate.AddDays(-1), out _, out var dateErr));
        Assert.False(string.IsNullOrWhiteSpace(dateErr));

        Assert.False(ContractPricing.TryCalculate("sale", 0m, null, agreementDate, agreementDate.AddDays(30), out _, out var priceErr));
        Assert.False(string.IsNullOrWhiteSpace(priceErr));
    }

    [Fact]
    public async Task ContractServiceRejectsDuplicateActiveSaleContractAndEnrichesPropertyMetadata()
    {
        var saleProperty = new Property
        {
            Id = 55,
            Title = "Villa Brisa del Mar",
            City = "Punta Cana",
            ListingType = ContractTypes.Sale,
            SalePrice = 240000m,
            PricePerNight = 0m
        };

        var uow = new FakeUnitOfWork();
        var repo = new FakeContractRepository
        {
            Properties = new Dictionary<long, Property> { [55] = saleProperty },
            ActiveContractExists = true
        };
        var service = new ContractService(uow, repo, NullLogger<ContractService>.Instance);

        var conflict = await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddContractAsync(new ContractDto
        {
            ClientId = Guid.NewGuid(),
            PropertyId = 55,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddDays(30),
            TotalAmount = 240000m,
            Status = ContractStatuses.Pending
        }));
        Assert.True(conflict.IsConflict);
        Assert.Equal(1, uow.RolledBack);

        repo.ActiveContractExists = false;
        repo.AllContracts.Add(new Contract
        {
            Id = 10,
            ClientId = Guid.NewGuid(),
            PropertyId = 55,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddDays(30),
            TotalAmount = 240000m,
            Status = ContractStatuses.Pending
        });

        var contracts = await service.GetAllContractsAsync();
        var dto = Assert.Single(contracts);
        Assert.Equal(ContractTypes.Sale, dto.ContractType);
        Assert.Equal("Villa Brisa del Mar", dto.PropertyTitle);
        Assert.Equal("Punta Cana", dto.PropertyCity);
        Assert.Equal(240000m, dto.PropertyUnitPrice);
    }

    [Fact]
    public async Task UserServiceReflectsRealEmailConfirmationAndLastSignInFromAuthSchema()
    {
        var confirmedId = Guid.NewGuid();
        var unconfirmedId = Guid.NewGuid();
        var missingAuthId = Guid.NewGuid();
        var lastSignIn = new DateTime(2026, 12, 20, 14, 30, 0, DateTimeKind.Utc);

        var uow = new FakeUnitOfWork();
        var repo = new FakeUserRepository
        {
            Users =
            [
                new User { Id = confirmedId, FirstName = "Ana", LastName = "Confirmada", Email = "ana@realease.do", Role = "guest", IsActive = true },
                new User { Id = unconfirmedId, FirstName = "Luis", LastName = "Pendiente", Email = "luis@realease.do", Role = "guest", IsActive = true },
                new User { Id = missingAuthId, FirstName = "Sin", LastName = "Auth", Email = "sin@realease.do", Role = "guest", IsActive = true }
            ],
            AuthStatuses = new Dictionary<Guid, UserAuthStatus>
            {
                [confirmedId] = new UserAuthStatus(true, lastSignIn),
                [unconfirmedId] = new UserAuthStatus(false, null)
            }
        };
        var service = new UserService(uow, repo, NullLogger<UserService>.Instance);

        var all = await service.GetAllUsersAsync();

        var ana = Assert.Single(all, u => u.Id == confirmedId);
        Assert.True(ana.EmailConfirmed);
        Assert.Equal(lastSignIn, ana.LastSignInAt);

        var luis = Assert.Single(all, u => u.Id == unconfirmedId);
        Assert.False(luis.EmailConfirmed);
        Assert.Null(luis.LastSignInAt);

        var sinAuth = Assert.Single(all, u => u.Id == missingAuthId);
        Assert.False(sinAuth.EmailConfirmed);
    }

    [Fact]
    public async Task AdminUsersControllerChangePasswordInvalidatesTokenCacheAndHandlesUnconfiguredKey()
    {
        var userId = Guid.NewGuid();
        var uow = new FakeUnitOfWork();
        var repo = new FakeUserRepository
        {
            Users = [new User { Id = userId, FirstName = "Mario", LastName = "Test", Email = "mario@realease.do", Role = "guest", IsActive = true }]
        };
        var userService = new UserService(uow, repo, NullLogger<UserService>.Instance);

        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var tokenCache = new TokenValidationCache(memoryCache);
        tokenCache.Set("active-jwt", new ValidatedBearerUser(userId, "Mario Test", "mario@realease.do", UserRoles.Client), TimeSpan.FromMinutes(1));

        var adminAuth = new FakeAdminAuthService
        {
            PasswordResult = new AdminAuthResult(AdminAuthOutcome.Success, "Contraseña actualizada.")
        };
        var controller = new UsersController(userService, tokenCache, adminAuth);

        var okResult = await controller.ChangePassword(userId, new ChangeUserPasswordRequest { NewPassword = "NewSecurePassword1!" }, default);
        Assert.IsType<NoContentResult>(okResult);
        Assert.False(tokenCache.TryGet("active-jwt", out _));

        adminAuth.PasswordResult = new AdminAuthResult(AdminAuthOutcome.NotConfigured, "Configura ServiceRoleKey.");
        var unavailable = await controller.ChangePassword(userId, new ChangeUserPasswordRequest { NewPassword = "NewSecurePassword1!" }, default);
        var statusResult = Assert.IsType<ObjectResult>(unavailable);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, statusResult.StatusCode);

        adminAuth.ResetResult = new AdminAuthResult(AdminAuthOutcome.Success, "Correo enviado.");
        var resetResult = await controller.SendPasswordReset(userId, default);
        Assert.IsType<OkObjectResult>(resetResult);
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int RolledBack { get; private set; }
        public Task<int> CompleteAsync() => Task.FromResult(1);
        public Task BeginTransactionAsync() => Task.CompletedTask;
        public Task CommitTransactionAsync() => Task.CompletedTask;
        public Task RollbackTransactionAsync() { RolledBack++; return Task.CompletedTask; }
        public void Dispose() { }
    }

    private sealed class FakeContractRepository : IContractRepository
    {
        public List<Contract> AllContracts { get; } = [];
        public Dictionary<long, Property> Properties { get; set; } = new();
        public bool ActiveContractExists { get; set; }

        public Task<IEnumerable<Contract>> GetAllAsync() => Task.FromResult<IEnumerable<Contract>>(AllContracts);
        public Task AddAsync(Contract entity) { entity.Id = 1; AllContracts.Add(entity); return Task.CompletedTask; }
        public void Update(Contract entity) { }
        public void Remove(Contract entity) { }
        public Task<IEnumerable<Contract>> FindAsync(Expression<Func<Contract, bool>> predicate) => Task.FromResult<IEnumerable<Contract>>([]);
        public Task<Contract?> GetByIdAsync(long id) => Task.FromResult(AllContracts.FirstOrDefault(c => c.Id == id));
        public Task<Contract?> GetSnapshotAsync(long id) => Task.FromResult(AllContracts.FirstOrDefault(c => c.Id == id));
        public Task<Contract?> GetForUpdateAsync(long id) => Task.FromResult(AllContracts.FirstOrDefault(c => c.Id == id));
        public Task LockPropertyAsync(long propertyId) => Task.CompletedTask;
        public Task<bool> HasOverlapAsync(long propertyId, DateTime start, DateTime end, long? excludeId) => Task.FromResult(false);
        public Task<bool> HasActiveContractAsync(long propertyId, long? excludeId) => Task.FromResult(ActiveContractExists);
        public Task<bool> IsDateBlockedAsync(long propertyId, DateTime dateUtc) => Task.FromResult(false);
        public Task<List<(DateTime StartDate, DateTime EndDate)>> GetBookedRangesAsync(long propertyId) => Task.FromResult(new List<(DateTime, DateTime)>());
        public Task SetPropertyStatusAsync(long propertyId, string status) => Task.CompletedTask;
        public Task<bool> HasPaymentsAsync(long contractId) => Task.FromResult(false);
        public Task<Dictionary<long, Property>> GetPropertiesByIdsAsync(IEnumerable<long> propertyIds)
        {
            var set = propertyIds.ToHashSet();
            return Task.FromResult(Properties.Where(kv => set.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
        }
        public Task<List<Contract>> GetByClientIdAsync(Guid clientId) => Task.FromResult(new List<Contract>());
        public Task<List<Contract>> GetByAgentIdAsync(Guid agentId) => Task.FromResult(new List<Contract>());
        public Task<Contract> CreateAsync(Contract contract) => Task.FromResult(contract);
        public Task<Contract> UpdateAsync(Contract contract) => Task.FromResult(contract);
        public Task<bool> DeleteAsync(long id) => Task.FromResult(true);
        public Task<List<Contract>> GetFilteredContractsAsync(DateTime? startdate, long? propertyid, string? status) => Task.FromResult(new List<Contract>());
    }

    private sealed class FakeUserRepository : IUserRepository
    {
        public List<User> Users { get; set; } = [];
        public Dictionary<Guid, UserAuthStatus>? AuthStatuses { get; set; }

        public Task<IEnumerable<User>> GetAllAsync() => Task.FromResult<IEnumerable<User>>(Users);
        public Task AddAsync(User entity) => Task.CompletedTask;
        public void Update(User entity) { }
        public void Remove(User entity) { }
        public Task<IEnumerable<User>> FindAsync(Expression<Func<User, bool>> predicate) => Task.FromResult<IEnumerable<User>>([]);
        public Task<User?> GetByIdAsync(Guid id) => Task.FromResult(Users.FirstOrDefault(u => u.Id == id));
        public Task<User?> GetByEmailAsync(string email) => Task.FromResult(Users.FirstOrDefault(u => u.Email == email));
        public Task<User?> GetByUsernameAsync(string username) => Task.FromResult<User?>(null);
        public Task<bool> ExistsByEmailAsync(string email) => Task.FromResult(false);
        public Task<bool> ExistsByUsernameAsync(string username) => Task.FromResult(false);
        public Task<List<User>> GetActiveClientsAsync() => Task.FromResult(new List<User>());
        public Task<List<User>> GetFilteredAsync(string? name, IReadOnlyCollection<string>? storageRoles, bool? isActive) => Task.FromResult(Users);
        public Task<Dictionary<Guid, UserAuthStatus>?> GetAuthStatusesAsync(IEnumerable<Guid> userIds) => Task.FromResult(AuthStatuses);
    }

    private sealed class FakeAdminAuthService : ISupabaseAdminAuthService
    {
        public AdminAuthResult PasswordResult { get; set; } = new(AdminAuthOutcome.Success, "OK");
        public AdminAuthResult ResetResult { get; set; } = new(AdminAuthOutcome.Success, "OK");

        public Task<AdminAuthResult> UpdateUserPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken = default) =>
            Task.FromResult(PasswordResult);

        public Task<AdminAuthResult> SendPasswordResetEmailAsync(string email, CancellationToken cancellationToken = default) =>
            Task.FromResult(ResetResult);
    }
}
