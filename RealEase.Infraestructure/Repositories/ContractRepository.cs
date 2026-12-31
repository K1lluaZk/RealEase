using Microsoft.EntityFrameworkCore;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Core;
using RealEase.Infrastructure.Exceptions;
using RealEase.Infrastructure.Interfaces;
using RealEase.Persistence.Context;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RealEase.Infrastructure.Repositories
{
    public class ContractRepository : BaseRepository<Contract, long>, IContractRepository
    {
        public ContractRepository(RealEaseDbContext context) : base(context) { }

        public override async Task<IEnumerable<Contract>> GetAllAsync()
        {
            return await _dbSet.ToListAsync();
        }

        public override async Task<Contract?> GetByIdAsync(long id)
        {
            return await _dbSet.FirstOrDefaultAsync(c => c.Id == id);
        }

        public Task<Contract?> GetSnapshotAsync(long id) =>
            _dbSet.AsNoTracking().FirstOrDefaultAsync(contract => contract.Id == id);

        public async Task<Contract?> GetForUpdateAsync(long id) =>
            (await _dbSet.FromSqlInterpolated($"SELECT * FROM contracts WHERE id = {id} FOR UPDATE")
                .ToListAsync()).SingleOrDefault();

        // Contratos usan claves positivas. Las visitas reservan claves negativas.
        public Task LockPropertyAsync(long propertyId) =>
            _context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({propertyId})");

        public Task<bool> HasOverlapAsync(long propertyId, DateTime start, DateTime end, long? excludeId) =>
            _dbSet.AsNoTracking().AnyAsync(contract => contract.PropertyId == propertyId &&
                (excludeId == null || contract.Id != excludeId) &&
                (contract.Status == null || contract.Status.ToLower() != "cancelled") &&
                contract.StartDate < end && start < contract.EndDate);

        public Task<bool> HasActiveContractAsync(long propertyId, long? excludeId) =>
            _dbSet.AsNoTracking().AnyAsync(contract => contract.PropertyId == propertyId &&
                (excludeId == null || contract.Id != excludeId) &&
                (contract.Status == null || contract.Status.ToLower() != "cancelled"));

        public Task<bool> IsDateBlockedAsync(long propertyId, DateTime dateUtc)
        {
            var dayStart = DateTime.SpecifyKind(dateUtc.Date, DateTimeKind.Utc);
            var dayEnd = dayStart.AddDays(1);
            return _dbSet.AsNoTracking().AnyAsync(contract => contract.PropertyId == propertyId &&
                (contract.Status == null || contract.Status.ToLower() != "cancelled") &&
                contract.StartDate < dayEnd && dayStart < contract.EndDate);
        }

        public async Task<List<(DateTime StartDate, DateTime EndDate)>> GetBookedRangesAsync(long propertyId)
        {
            var now = DateTime.UtcNow.Date;
            var ranges = await _dbSet.AsNoTracking()
                .Where(contract => contract.PropertyId == propertyId &&
                    (contract.Status == null || contract.Status.ToLower() != "cancelled") &&
                    contract.EndDate >= now)
                .OrderBy(contract => contract.StartDate)
                .Select(contract => new { contract.StartDate, contract.EndDate })
                .ToListAsync();
            return ranges.Select(r => (r.StartDate, r.EndDate)).ToList();
        }

        public async Task SetPropertyStatusAsync(long propertyId, string status)
        {
            var property = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId);
            if (property is not null)
                property.Status = status;
        }

        public Task<bool> HasPaymentsAsync(long contractId) =>
            _context.Payments.AsNoTracking().AnyAsync(payment => payment.ContractId == contractId);

        public async Task<Dictionary<long, Property>> GetPropertiesByIdsAsync(IEnumerable<long> propertyIds)
        {
            var ids = propertyIds.Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<long, Property>();

            var properties = await _context.Properties.AsNoTracking()
                .Where(property => ids.Contains(property.Id))
                .ToListAsync();
            return properties.ToDictionary(property => property.Id);
        }

        public Task<List<Contract>> GetByClientIdAsync(Guid clientId) =>
            _dbSet.AsNoTracking().Where(contract => contract.ClientId == clientId).ToListAsync();

        public Task<List<Contract>> GetByAgentIdAsync(Guid agentId) =>
            _dbSet.AsNoTracking().Where(contract => contract.AgentId == agentId).ToListAsync();

        public async Task<Contract> CreateAsync(Contract contract)
        {
            await _dbSet.AddAsync(contract);
            return contract;
        }

        public async Task<Contract> UpdateAsync(Contract contract)
        {
            var existingContract = await GetByIdAsync(contract.Id);
            _context.Entry(existingContract!).CurrentValues.SetValues(contract);
            return existingContract!;
        }

        public async Task<bool> DeleteAsync(long id)
        {
            var contract = await GetByIdAsync(id);
            if (contract == null) return false;

            _dbSet.Remove(contract);
            return true;
        }

        public async Task<List<Contract>> GetFilteredContractsAsync(DateTime? startdate, long? propertyid, string? status)
        {
            var query = _context.Contracts.AsQueryable();

            if (startdate.HasValue)
                query = query.Where(u => u.StartDate.Date == startdate.Value.Date);

            if (propertyid.HasValue)
                query = query.Where(u => u.PropertyId == propertyid.Value);

            if (!string.IsNullOrEmpty(status))
                query = query.Where(u => u.Status == status);

            return await query.ToListAsync();
        }
    }
}
