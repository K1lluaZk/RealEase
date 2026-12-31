using RealEase.Application.Contracts.Persistence;
using RealEase.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealEase.Infrastructure.Interfaces
{
    public interface IPaymentRepository : IBaseRepository<Payment>
    {
        Task<Payment?> GetByIdAsync(long id);
        Task<Payment?> GetForUpdateAsync(long id);
        Task<List<Payment>> GetByTenantIdAsync(Guid tenantId);
        Task<decimal> GetCompletedTotalAsync(long contractId, long? excludeId = null);
        Task<decimal> GetReservedTotalAsync(long contractId, long? excludeId = null);
        Task<List<Payment>> GetByAgentIdAsync(Guid agentId);
        Task<bool> BelongsToAgentAsync(long paymentId, Guid agentId);
        Task<Payment> CreateAsync(Payment payment);
        Task<Payment> UpdateAsync(Payment payment);
        Task<bool> DeleteAsync(long id);
        Task<List<Payment>> GetFilteredPaymentsAsync(DateTime? paymentDate, long? contractId, Guid? clientId);
    }
}
