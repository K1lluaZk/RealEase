using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Core;
using RealEase.Infrastructure.Interfaces;
using RealEase.Persistence.Context;

namespace RealEase.Infrastructure.Repositories
{
    public class PaymentRepository : BaseRepository<Payment, long>, IPaymentRepository
    {
        public PaymentRepository(RealEaseDbContext context) : base(context)
        {
        }

        public override async Task<IEnumerable<Payment>> GetAllAsync()
        {
            return await _dbSet.ToListAsync();
        }

        public Task<List<Payment>> GetByTenantIdAsync(Guid tenantId) =>
            _dbSet.AsNoTracking().Where(payment => payment.TenantId == tenantId).ToListAsync();

        public async Task<decimal> GetCompletedTotalAsync(long contractId, long? excludeId = null) =>
            await _dbSet.AsNoTracking()
                .Where(payment => payment.ContractId == contractId &&
                    (excludeId == null || payment.Id != excludeId) &&
                    payment.Status != null && payment.Status.ToLower() == "completed")
                .SumAsync(payment => (decimal?)payment.Amount) ?? 0m;

        public async Task<decimal> GetReservedTotalAsync(long contractId, long? excludeId = null) =>
            await _dbSet.AsNoTracking()
                .Where(payment => payment.ContractId == contractId &&
                    (excludeId == null || payment.Id != excludeId) &&
                    payment.Status != null && (payment.Status.ToLower() == "completed" || payment.Status.ToLower() == "pending"))
                .SumAsync(payment => (decimal?)payment.Amount) ?? 0m;

        public Task<List<Payment>> GetByAgentIdAsync(Guid agentId) =>
            (from payment in _context.Payments.AsNoTracking()
             join contract in _context.Contracts.AsNoTracking() on payment.ContractId equals (long?)contract.Id
             where contract.AgentId == agentId
             select payment).ToListAsync();

        public Task<bool> BelongsToAgentAsync(long paymentId, Guid agentId) =>
            (from payment in _context.Payments.AsNoTracking()
             join contract in _context.Contracts.AsNoTracking() on payment.ContractId equals (long?)contract.Id
             where payment.Id == paymentId && contract.AgentId == agentId
             select payment.Id).AnyAsync();

        public override async Task<Payment?> GetByIdAsync(long id)
        {
            return await _dbSet.FirstOrDefaultAsync(p => p.Id == id);
        }

        public async Task<Payment?> GetForUpdateAsync(long id) =>
            (await _dbSet.FromSqlInterpolated($"SELECT * FROM payments WHERE id = {id} FOR UPDATE")
                .ToListAsync()).SingleOrDefault();

        public async Task<Payment> CreateAsync(Payment payment)
        {
            await _dbSet.AddAsync(payment);
            return payment;
        }

        public async Task<Payment> UpdateAsync(Payment payment)
        {
            var existing = await GetByIdAsync(payment.Id);
            _context.Entry(existing!).CurrentValues.SetValues(payment);
            return existing!;
        }

        public async Task<bool> DeleteAsync(long id)
        {
            var payment = await GetByIdAsync(id);
            if (payment == null) return false;
            _dbSet.Remove(payment);
            return true;
        }

        public async Task<List<Payment>> GetFilteredPaymentsAsync(DateTime? paymentDate, long? contractId, Guid? clientId)
        {
            var query = _context.Set<Payment>().AsQueryable();

            if (paymentDate.HasValue)
                query = query.Where(p => p.PaymentDate.Date == paymentDate.Value.Date);

            if (contractId.HasValue)
                query = query.Where(p => p.ContractId == contractId.Value);

            if (clientId.HasValue)
                query = query.Where(p => p.TenantId == clientId.Value);

            return await query.ToListAsync();
        }
    }
}
