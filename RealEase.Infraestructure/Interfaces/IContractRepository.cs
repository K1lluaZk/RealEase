using RealEase.Application.Contracts.Persistence;
using RealEase.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealEase.Infrastructure.Interfaces
{
    public interface IContractRepository : IBaseRepository<Contract>
    {
        Task<Contract?> GetByIdAsync(long id);
        Task<Contract?> GetSnapshotAsync(long id);
        Task<Contract?> GetForUpdateAsync(long id);
        Task LockPropertyAsync(long propertyId);
        Task<bool> HasOverlapAsync(long propertyId, DateTime start, DateTime end, long? excludeId);
        Task<bool> HasActiveContractAsync(long propertyId, long? excludeId);
        Task<bool> IsDateBlockedAsync(long propertyId, DateTime dateUtc);
        Task<List<(DateTime StartDate, DateTime EndDate)>> GetBookedRangesAsync(long propertyId);
        Task SetPropertyStatusAsync(long propertyId, string status);
        Task<bool> HasPaymentsAsync(long contractId);
        Task<Dictionary<long, Property>> GetPropertiesByIdsAsync(IEnumerable<long> propertyIds);
        Task<List<Contract>> GetByClientIdAsync(Guid clientId);
        Task<List<Contract>> GetByAgentIdAsync(Guid agentId);
        Task<Contract> CreateAsync(Contract contract);
        Task<Contract> UpdateAsync(Contract contract);
        Task<bool> DeleteAsync(long id);
        Task<List<Contract>> GetFilteredContractsAsync(DateTime? startdate, long? propertyid, string? status);
    }
}
