using System.Linq.Expressions;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Payment;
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

public sealed class ClientAndPaymentFlowTests
{
    [Fact]
    public async Task ContractServiceHandlesNullableClientAndPropertyIdsGracefully()
    {
        var uow = new FakeUnitOfWork();
        var repo = new FakeContractRepository
        {
            AllContracts =
            [
                new Contract { Id = 1, ClientId = null, PropertyId = null, TotalAmount = 5000m, Status = "pending" }
            ]
        };
        var service = new ContractService(uow, repo, NullLogger<ContractService>.Instance);

        var list = await service.GetAllContractsAsync();

        var item = Assert.Single(list);
        Assert.Equal(Guid.Empty, item.ClientId);
        Assert.Equal(0, item.PropertyId);
    }

    [Fact]
    public async Task PaymentServiceHandlesNullableTenantIdGracefully()
    {
        var uow = new FakeUnitOfWork();
        var payRepo = new FakePaymentRepository
        {
            AllPayments =
            [
                new Payment { Id = 10, ContractId = null, TenantId = null, Amount = 1200m, PaymentMethod = "Efectivo", Status = "pending" }
            ]
        };
        var contractRepo = new FakeContractRepository();
        var service = new PaymentService(uow, payRepo, contractRepo, NullLogger<PaymentService>.Instance);

        var list = await service.GetAllPaymentsAsync();

        var item = Assert.Single(list);
        Assert.Equal(Guid.Empty, item.TenantId);
    }

    [Fact]
    public async Task PaymentServiceVerifiesPendingPaymentAndRejectsAlreadyCompleted()
    {
        var uow = new FakeUnitOfWork();
        var payment = new Payment
        {
            Id = 7,
            ContractId = 3,
            TenantId = Guid.NewGuid(),
            Amount = 500m,
            PaymentMethod = "Transferencia bancaria",
            Status = PaymentStatuses.Pending
        };
        var payRepo = new FakePaymentRepository { StoredPayment = payment, CompletedTotal = 200m };
        var contractRepo = new FakeContractRepository
        {
            StoredContract = new Contract { Id = 3, ClientId = payment.TenantId, PropertyId = 1, TotalAmount = 1000m, Status = ContractStatuses.Pending }
        };
        var service = new PaymentService(uow, payRepo, contractRepo, NullLogger<PaymentService>.Instance);

        var updated = await service.VerifyPaymentAsync(7, PaymentStatuses.Completed);

        Assert.True(updated);
        Assert.Equal(PaymentStatuses.Completed, payment.Status);
        Assert.Equal(1, uow.Committed);

        await Assert.ThrowsAsync<BusinessRuleException>(() => service.VerifyPaymentAsync(7, PaymentStatuses.Failed));
    }

    [Fact]
    public async Task PaymentServiceRejectsPendingClientPaymentAboveRemainingBalance()
    {
        var clientId = Guid.NewGuid();
        var uow = new FakeUnitOfWork();
        var payRepo = new FakePaymentRepository { CompletedTotal = 900m };
        var contractRepo = new FakeContractRepository
        {
            StoredContract = new Contract { Id = 4, ClientId = clientId, PropertyId = 2, TotalAmount = 1000m, Status = ContractStatuses.Pending }
        };
        var service = new PaymentService(uow, payRepo, contractRepo, NullLogger<PaymentService>.Instance);

        await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddPaymentAsync(new PaymentDto
        {
            ContractId = 4,
            TenantId = clientId,
            Amount = 250m,
            PaymentMethod = "Tarjeta",
            Status = PaymentStatuses.Pending
        }));
        Assert.Equal(1, uow.RolledBack);
    }

    [Fact]
    public async Task ClientDashboardComputesPendingBalanceFromApiData()
    {
        var clientId = Guid.NewGuid();
        var contractsJson = JsonSerializer.Serialize(new List<ContractDto>
        {
            new() { Id = 1, ClientId = clientId, PropertyId = 10, TotalAmount = 1000m, Status = ContractStatuses.Pending }
        });
        var paymentsJson = JsonSerializer.Serialize(new List<PaymentDto>
        {
            new() { Id = 1, ContractId = 1, TenantId = clientId, Amount = 400m, Status = PaymentStatuses.Completed, PaymentMethod = "Tarjeta" },
            new() { Id = 2, ContractId = 1, TenantId = clientId, Amount = 600m, Status = PaymentStatuses.Pending, PaymentMethod = "Transferencia" }
        });

        using var client = new HttpClient(new DelegateHandler(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            var body = path.EndsWith("/api/Contracts", StringComparison.OrdinalIgnoreCase)
                ? contractsJson
                : path.EndsWith("/api/Payments", StringComparison.OrdinalIgnoreCase)
                    ? paymentsJson
                    : "[]";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }))
        {
            BaseAddress = new Uri("https://localhost/")
        };

        var controller = new ClientController(new RealEaseApiClient(client), NullLogger<ClientController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, clientId.ToString()),
                        new Claim(ClaimTypes.Name, "Laura Díaz"),
                        new Claim(ClaimTypes.Email, "laura@example.com"),
                        new Claim(ClaimTypes.Role, UserRoles.Client)
                    ], "Cookies"))
                }
            }
        };

        var result = await controller.Dashboard(default);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<ClientDashboardViewModel>(view.Model);
        Assert.Equal("Laura Díaz", model.ClientName);
        Assert.Equal(600m, model.TotalPendingBalance);
        Assert.Equal(1, model.PendingPaymentsCount);
        Assert.Equal(400m, model.Balances[1].Paid);
    }

    [Fact]
    public async Task RegisterShowsConflictErrorOnDuplicateEmail()
    {
        using var client = new HttpClient(new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)))
        {
            BaseAddress = new Uri("https://localhost/")
        };
        var controller = new AccountController(new RealEaseApiClient(client), NullLogger<AccountController>.Instance);

        var result = await controller.Register(new RegisterViewModel
        {
            FirstName = "Ana",
            LastName = "Gómez",
            Email = "ana@example.com",
            Password = "Password123",
            ConfirmPassword = "Password123"
        }, default);

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.True(controller.ModelState.ContainsKey(nameof(RegisterViewModel.Email)));
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Committed { get; private set; }
        public int RolledBack { get; private set; }
        public Task<int> CompleteAsync() => Task.FromResult(1);
        public Task BeginTransactionAsync() => Task.CompletedTask;
        public Task CommitTransactionAsync() { Committed++; return Task.CompletedTask; }
        public Task RollbackTransactionAsync() { RolledBack++; return Task.CompletedTask; }
        public void Dispose() { }
    }

    private sealed class FakeContractRepository : IContractRepository
    {
        public List<Contract> AllContracts { get; set; } = [];
        public Contract? StoredContract { get; set; }
        public Task<IEnumerable<Contract>> GetAllAsync() => Task.FromResult<IEnumerable<Contract>>(AllContracts);
        public Task AddAsync(Contract entity) { entity.Id = 1; return Task.CompletedTask; }
        public void Update(Contract entity) { }
        public void Remove(Contract entity) { }
        public Task<IEnumerable<Contract>> FindAsync(Expression<Func<Contract, bool>> predicate) => Task.FromResult<IEnumerable<Contract>>([]);
        public Task<Contract?> GetByIdAsync(long id) => Task.FromResult(StoredContract);
        public Task<Contract?> GetSnapshotAsync(long id) => Task.FromResult(StoredContract);
        public Task<Contract?> GetForUpdateAsync(long id) => Task.FromResult(StoredContract);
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

    private sealed class FakePaymentRepository : IPaymentRepository
    {
        public List<Payment> AllPayments { get; set; } = [];
        public Payment? StoredPayment { get; set; }
        public decimal CompletedTotal { get; set; }
        public decimal ReservedTotal { get; set; }
        public Task<IEnumerable<Payment>> GetAllAsync() => Task.FromResult<IEnumerable<Payment>>(AllPayments);
        public Task AddAsync(Payment entity) { entity.Id = 1; return Task.CompletedTask; }
        public void Update(Payment entity) { }
        public void Remove(Payment entity) { }
        public Task<IEnumerable<Payment>> FindAsync(Expression<Func<Payment, bool>> predicate) => Task.FromResult<IEnumerable<Payment>>([]);
        public Task<Payment?> GetByIdAsync(long id) => Task.FromResult(StoredPayment);
        public Task<Payment?> GetForUpdateAsync(long id) => Task.FromResult(StoredPayment);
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
}
