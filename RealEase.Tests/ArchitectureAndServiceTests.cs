using System.Linq.Expressions;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using RealEase.API.Authentication;
using RealEase.Application.Contracts.Persistence;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Payment;
using RealEase.Application.Dtos.User;
using RealEase.Application.Dtos.Visit;
using RealEase.Application.Services;
using RealEase.Domain.Entities;
using RealEase.Domain.Models;
using RealEase.Infrastructure.Interfaces;
using RealEase.Web.Controllers;
using RealEase.Web.Models;
using RealEase.Web.Services;
using RealEase.Web.ViewsModels;
using Xunit;

namespace RealEase.Tests;

public sealed class ArchitectureAndServiceTests
{
    [Fact]
    public void TokenValidationCacheCachesAndInvalidatesPerUserImmediately()
    {
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var tokenCache = new TokenValidationCache(memoryCache);
        var userA = new ValidatedBearerUser(Guid.NewGuid(), "Agente A", "a@example.com", UserRoles.Agent);
        var userB = new ValidatedBearerUser(Guid.NewGuid(), "Admin B", "b@example.com", UserRoles.Admin);

        tokenCache.Set("token-a-1", userA, TimeSpan.FromSeconds(30));
        tokenCache.Set("token-a-2", userA, TimeSpan.FromSeconds(30));
        tokenCache.Set("token-b-1", userB, TimeSpan.FromSeconds(30));

        Assert.True(tokenCache.TryGet("token-a-1", out var hitA1));
        Assert.Equal(userA, hitA1);

        tokenCache.InvalidateUser(userA.UserId);

        Assert.False(tokenCache.TryGet("token-a-1", out _));
        Assert.False(tokenCache.TryGet("token-a-2", out _));
        Assert.True(tokenCache.TryGet("token-b-1", out var hitB));
        Assert.Equal(userB, hitB);
    }

    [Fact]
    public async Task GetCurrentUserWithTokenSendsBearerHeaderAndHandlesUnauthorized()
    {
        string? observedAuth = null;
        using var client = new HttpClient(new DelegateHandler(request =>
        {
            observedAuth = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }))
        {
            BaseAddress = new Uri("https://localhost/")
        };
        var api = new RealEaseApiClient(client);

        var result = await api.GetCurrentUserWithTokenAsync("jwt-abc-123");

        Assert.Null(result);
        Assert.Equal("Bearer jwt-abc-123", observedAuth);
    }

    [Fact]
    public async Task AgentDashboardLoadsProfileFromApiWithoutDatabase()
    {
        var agentId = Guid.NewGuid();
        var meJson = JsonSerializer.Serialize(new CurrentUserModel
        {
            UserId = agentId,
            Email = "agente@realease.do",
            FullName = "Carlos Gómez",
            Role = UserRoles.Agent,
            ServiceArea = "Santo Domingo, Punta Cana"
        });

        using var client = new HttpClient(new DelegateHandler(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            var body = path.EndsWith("/api/Auth/me", StringComparison.OrdinalIgnoreCase) ? meJson : "[]";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }))
        {
            BaseAddress = new Uri("https://localhost/")
        };

        var controller = new AgentController(new RealEaseApiClient(client), NullLogger<AgentController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, agentId.ToString()),
                        new Claim(ClaimTypes.Role, UserRoles.Agent)
                    ], "Cookies"))
                }
            }
        };

        var result = await controller.Dashboard(default);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<AgentDashboardViewModel>(view.Model);
        Assert.Equal("Carlos Gómez", model.AgentName);
        Assert.Equal("agente@realease.do", model.AgentEmail);
        Assert.Equal("Santo Domingo, Punta Cana", model.ServiceArea);
    }

    [Fact]
    public async Task ContractServiceRejectsOverlappingDatesAndRollsBack()
    {
        var uow = new FakeUnitOfWork();
        var repo = new FakeContractRepository { OverlapResult = true };
        var service = new ContractService(uow, repo, NullLogger<ContractService>.Instance);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddContractAsync(new ContractDto
        {
            ClientId = Guid.NewGuid(),
            PropertyId = 10,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddMonths(6),
            TotalAmount = 12000m,
            Status = "active"
        }));

        Assert.True(ex.IsConflict);
        Assert.Equal(1, uow.Begun);
        Assert.Equal(1, uow.RolledBack);
        Assert.Equal(0, uow.Committed);
    }

    [Fact]
    public async Task ContractServiceForcesPendingStatusAndCommitsOnCreate()
    {
        var uow = new FakeUnitOfWork();
        var repo = new FakeContractRepository { OverlapResult = false };
        var service = new ContractService(uow, repo, NullLogger<ContractService>.Instance);

        var id = await service.AddContractAsync(new ContractDto
        {
            ClientId = Guid.NewGuid(),
            PropertyId = 5,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddMonths(3),
            TotalAmount = 9000m,
            Status = "active"
        });

        Assert.True(id > 0);
        Assert.Equal(ContractStatuses.Pending, repo.LastAdded?.Status);
        Assert.Equal(1, uow.Committed);
        Assert.Equal(0, uow.RolledBack);
    }

    [Fact]
    public async Task PaymentServiceRejectsPaymentExceedingRemainingBalance()
    {
        var tenantId = Guid.NewGuid();
        var uow = new FakeUnitOfWork();
        var contractRepo = new FakeContractRepository
        {
            StoredContract = new Contract
            {
                Id = 42,
                ClientId = tenantId,
                PropertyId = 1,
                TotalAmount = 1000m,
                Status = ContractStatuses.Active
            }
        };
        var paymentRepo = new FakePaymentRepository { CompletedTotal = 800m };
        var service = new PaymentService(uow, paymentRepo, contractRepo, NullLogger<PaymentService>.Instance);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddPaymentAsync(new PaymentDto
        {
            ContractId = 42,
            TenantId = tenantId,
            Amount = 300m,
            PaymentMethod = "Transferencia",
            Status = PaymentStatuses.Completed
        }));

        Assert.True(ex.IsConflict);
        Assert.Equal(1, uow.RolledBack);
        Assert.Equal(0, uow.Committed);
    }

    [Fact]
    public async Task VisitServiceRejectsConflictingScheduleAndRollsBack()
    {
        var uow = new FakeUnitOfWork();
        var repo = new FakeVisitRepository { HasConflict = true };
        var service = new VisitService(uow, repo, NullLogger<VisitService>.Instance);

        await Assert.ThrowsAsync<VisitScheduleConflictException>(() => service.AddVisitAsync(new VisitDto
        {
            PropertyId = 7,
            UserId = Guid.NewGuid(),
            VisitDate = DateTime.UtcNow.AddDays(2),
            Status = VisitStatuses.Pending
        }));

        Assert.Equal(1, uow.RolledBack);
        Assert.Equal(0, uow.Committed);
    }

    [Fact]
    public async Task UserServiceRejectsEmptyGuidAndMapsAgentFilterRoles()
    {
        var uow = new FakeUnitOfWork();
        var repo = new FakeUserRepository();
        var service = new UserService(uow, repo, NullLogger<UserService>.Instance);

        var emptyResult = await service.AddUserAsync(new UserDto
        {
            Id = Guid.Empty,
            FirstName = "Test",
            LastName = "User",
            Email = "test@example.com",
            Role = UserRoles.Client
        });
        Assert.Equal(Guid.Empty, emptyResult);
        Assert.Equal(0, uow.Begun);

        await service.GetFilteredUsersAsync("Ana", "agent", true);
        Assert.NotNull(repo.LastRolesFilter);
        Assert.Contains("host", repo.LastRolesFilter);
        Assert.Contains("agent", repo.LastRolesFilter);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Begun { get; private set; }
        public int Committed { get; private set; }
        public int RolledBack { get; private set; }
        public Task<int> CompleteAsync() => Task.FromResult(1);
        public Task BeginTransactionAsync() { Begun++; return Task.CompletedTask; }
        public Task CommitTransactionAsync() { Committed++; return Task.CompletedTask; }
        public Task RollbackTransactionAsync() { RolledBack++; return Task.CompletedTask; }
        public void Dispose() { }
    }

    private sealed class FakeContractRepository : IContractRepository
    {
        public bool OverlapResult { get; set; }
        public Contract? StoredContract { get; set; }
        public Contract? LastAdded { get; private set; }
        public Task<IEnumerable<Contract>> GetAllAsync() => Task.FromResult<IEnumerable<Contract>>([]);
        public Task AddAsync(Contract entity) { entity.Id = 99; LastAdded = entity; return Task.CompletedTask; }
        public void Update(Contract entity) { }
        public void Remove(Contract entity) { }
        public Task<IEnumerable<Contract>> FindAsync(Expression<Func<Contract, bool>> predicate) => Task.FromResult<IEnumerable<Contract>>([]);
        public Task<Contract?> GetByIdAsync(long id) => Task.FromResult(StoredContract);
        public Task<Contract?> GetSnapshotAsync(long id) => Task.FromResult(StoredContract);
        public Task<Contract?> GetForUpdateAsync(long id) => Task.FromResult(StoredContract);
        public Task LockPropertyAsync(long propertyId) => Task.CompletedTask;
        public Task<bool> HasOverlapAsync(long propertyId, DateTime start, DateTime end, long? excludeId) => Task.FromResult(OverlapResult);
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

    private sealed class FakePaymentRepository : IPaymentRepository
    {
        public decimal CompletedTotal { get; set; }
        public decimal ReservedTotal { get; set; }
        public Task<IEnumerable<Payment>> GetAllAsync() => Task.FromResult<IEnumerable<Payment>>([]);
        public Task AddAsync(Payment entity) { entity.Id = 1; return Task.CompletedTask; }
        public void Update(Payment entity) { }
        public void Remove(Payment entity) { }
        public Task<IEnumerable<Payment>> FindAsync(Expression<Func<Payment, bool>> predicate) => Task.FromResult<IEnumerable<Payment>>([]);
        public Task<Payment?> GetByIdAsync(long id) => Task.FromResult<Payment?>(null);
        public Task<Payment?> GetForUpdateAsync(long id) => Task.FromResult<Payment?>(null);
        public Task<List<Payment>> GetByTenantIdAsync(Guid tenantId) => Task.FromResult(new List<Payment>());
        public Task<decimal> GetCompletedTotalAsync(long contractId, long? excludeId = null) => Task.FromResult(CompletedTotal);
        public Task<decimal> GetReservedTotalAsync(long contractId, long? excludeId = null) => Task.FromResult(Math.Max(CompletedTotal, ReservedTotal));
        public Task<List<Payment>> GetByAgentIdAsync(Guid agentId) => Task.FromResult(new List<Payment>());
        public Task<bool> BelongsToAgentAsync(long paymentId, Guid agentId) => Task.FromResult(false);
        public Task<Payment> CreateAsync(Payment payment) => Task.FromResult(payment);
        public Task<Payment> UpdateAsync(Payment payment) => Task.FromResult(payment);
        public Task<bool> DeleteAsync(long id) => Task.FromResult(true);
        public Task<List<Payment>> GetFilteredPaymentsAsync(DateTime? paymentDate, long? contractId, Guid? clientId) => Task.FromResult(new List<Payment>());
    }

    private sealed class FakeVisitRepository : IVisitRepository
    {
        public bool HasConflict { get; set; }
        public Task<IEnumerable<Visit>> GetAllAsync() => Task.FromResult<IEnumerable<Visit>>([]);
        public Task AddAsync(Visit entity) { entity.Id = 1; return Task.CompletedTask; }
        public void Update(Visit entity) { }
        public void Remove(Visit entity) { }
        public Task<IEnumerable<Visit>> FindAsync(Expression<Func<Visit, bool>> predicate) => Task.FromResult<IEnumerable<Visit>>([]);
        public Task<Visit?> GetByIdAsync(long id) => Task.FromResult<Visit?>(null);
        public Task<Visit?> GetSnapshotAsync(long id) => Task.FromResult<Visit?>(null);
        public Task<Visit?> GetForUpdateAsync(long id) => Task.FromResult<Visit?>(null);
        public Task<List<Visit>> GetByUserIdAsync(Guid userId) => Task.FromResult(new List<Visit>());
        public Task LockScheduleAsync(long propertyId) => Task.CompletedTask;
        public Task<List<Visit>> GetByPropertyOwnerIdAsync(Guid ownerId) => Task.FromResult(new List<Visit>());
        public Task<bool> HasConflictAsync(long propertyId, DateTime visitDate, TimeSpan window, long? excludeVisitId = null) => Task.FromResult(HasConflict);
        public Task<Visit> CreateAsync(Visit visit) => Task.FromResult(visit);
        public Task<Visit> UpdateAsync(Visit visit) => Task.FromResult(visit);
        public Task<bool> DeleteAsync(long id) => Task.FromResult(true);
        public Task<List<Visit>> GetFilteredVisitsAsync(DateTime? visitdate, long? propertyid, Guid? clientid, string? status) => Task.FromResult(new List<Visit>());
    }

    private sealed class FakeUserRepository : IUserRepository
    {
        public IReadOnlyCollection<string>? LastRolesFilter { get; private set; }
        public Task<IEnumerable<User>> GetAllAsync() => Task.FromResult<IEnumerable<User>>([]);
        public Task AddAsync(User entity) => Task.CompletedTask;
        public void Update(User entity) { }
        public void Remove(User entity) { }
        public Task<IEnumerable<User>> FindAsync(Expression<Func<User, bool>> predicate) => Task.FromResult<IEnumerable<User>>([]);
        public Task<User?> GetByIdAsync(Guid id) => Task.FromResult<User?>(null);
        public Task<User?> GetByEmailAsync(string email) => Task.FromResult<User?>(null);
        public Task<User?> GetByUsernameAsync(string username) => Task.FromResult<User?>(null);
        public Task<bool> ExistsByEmailAsync(string email) => Task.FromResult(false);
        public Task<bool> ExistsByUsernameAsync(string username) => Task.FromResult(false);
        public Task<List<User>> GetActiveClientsAsync() => Task.FromResult(new List<User>());
        public Task<List<User>> GetFilteredAsync(string? name, IReadOnlyCollection<string>? storageRoles, bool? isActive)
        {
            LastRolesFilter = storageRoles;
            return Task.FromResult(new List<User>());
        }
        public Task<Dictionary<Guid, UserAuthStatus>?> GetAuthStatusesAsync(IEnumerable<Guid> userIds) =>
            Task.FromResult<Dictionary<Guid, UserAuthStatus>?>(null);
    }
}
