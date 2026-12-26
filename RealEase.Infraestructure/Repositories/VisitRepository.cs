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
    public class VisitRepository : BaseRepository<Visit, long>, IVisitRepository
    {
        public VisitRepository(RealEaseDbContext context) : base(context) { }

        public override async Task<IEnumerable<Visit>> GetAllAsync()
        {
            return await _dbSet.ToListAsync();
        }

        public Task<List<Visit>> GetByUserIdAsync(Guid userId) =>
            _dbSet.AsNoTracking().Where(visit => visit.UserId == userId).ToListAsync();

        // La transacción debe estar abierta. Los identificadores negativos se reservan para visitas.
        public Task LockScheduleAsync(long propertyId) =>
            _context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({-propertyId})");

        public Task<List<Visit>> GetByPropertyOwnerIdAsync(Guid ownerId) =>
            (from visit in _context.Visits.AsNoTracking()
             join property in _context.Properties.AsNoTracking() on visit.PropertyId equals (long?)property.Id
             where property.OwnerId == ownerId
             select visit).ToListAsync();

        /// <summary>
        /// Indica si ya hay una visita activa para la misma propiedad a menos de <paramref name="window"/> de la fecha dada.
        /// </summary>
        public Task<bool> HasConflictAsync(long propertyId, DateTime visitDate, TimeSpan window, long? excludeVisitId = null)
        {
            var from = visitDate - window;
            var to = visitDate + window;
            return _dbSet.AsNoTracking().AnyAsync(visit =>
                visit.PropertyId == propertyId &&
                (excludeVisitId == null || visit.Id != excludeVisitId) &&
                (visit.Status == null || visit.Status.ToLower() != "cancelled") &&
                visit.VisitDate > from && visit.VisitDate < to);
        }

        public override async Task<Visit?> GetByIdAsync(long id)
        {
            return await _dbSet.FirstOrDefaultAsync(v => v.Id == id);
        }

        public Task<Visit?> GetSnapshotAsync(long id) =>
            _dbSet.AsNoTracking().FirstOrDefaultAsync(visit => visit.Id == id);

        public async Task<Visit?> GetForUpdateAsync(long id) =>
            (await _dbSet.FromSqlInterpolated($"SELECT * FROM visits WHERE id = {id} FOR UPDATE")
                .ToListAsync()).SingleOrDefault();

        public async Task<Visit> CreateAsync(Visit visit)
        {
            await _dbSet.AddAsync(visit);
            return visit;
        }

        public async Task<Visit> UpdateAsync(Visit visit)
        {
            var existingVisit = await GetByIdAsync(visit.Id);
            _context.Entry(existingVisit!).CurrentValues.SetValues(visit);
            return existingVisit!;
        }

        public async Task<bool> DeleteAsync(long id)
        {
            var visit = await GetByIdAsync(id);
            if (visit == null) return false;
            _dbSet.Remove(visit);
            return true;
        }

        public async Task<List<Visit>> GetFilteredVisitsAsync(DateTime? visitdate, long? propertyid, Guid? clientid, string? status)
        {
            var query = _dbSet.AsQueryable();

            if (visitdate.HasValue)
            {
                var startUtc = DateTime.SpecifyKind(visitdate.Value.Date, DateTimeKind.Utc);
                var endUtc = startUtc.AddDays(1);
                query = query.Where(v => v.VisitDate >= startUtc && v.VisitDate < endUtc);
            }

            if (propertyid.HasValue)
                query = query.Where(u => u.PropertyId == propertyid.Value);

            if (clientid.HasValue)
                query = query.Where(u => u.UserId == clientid.Value);

            if (!string.IsNullOrEmpty(status))
                query = query.Where(u => u.Status == status);

            return await query.ToListAsync();
        }
    }
}
