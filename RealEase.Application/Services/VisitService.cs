using RealEase.Domain.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RealEase.Application.Dtos.Visit;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Interfaces;

namespace RealEase.Application.Services
{
    public class VisitService
    {
        private readonly ILogger<VisitService> _logger;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IVisitRepository _visitRepository;

        public VisitService(IUnitOfWork unitOfWork, IVisitRepository visitRepository, ILogger<VisitService> logger)
        {
            _logger = logger;
            _unitOfWork = unitOfWork;
            _visitRepository = visitRepository;
        }

        public async Task<List<VisitDto>> GetAllVisitsAsync()
        {
            var visits = await _visitRepository.GetAllAsync();
            return visits.Select(ToDto).ToList();
        }

        public async Task<List<VisitDto>> GetVisitsForClientAsync(Guid userId) =>
            (await _visitRepository.GetByUserIdAsync(userId)).Select(ToDto).ToList();

        public async Task<List<VisitDto>> GetVisitsForAgentAsync(Guid agentId) =>
            (await _visitRepository.GetByPropertyOwnerIdAsync(agentId)).Select(ToDto).ToList();

        public async Task<VisitDto?> GetVisitByIdAsync(long id)
        {
            var visit = await _visitRepository.GetSnapshotAsync(id);
            if (visit == null) return null;

            return ToDto(visit);
        }

        /// <summary>Margen mínimo entre dos visitas a la misma propiedad.</summary>
        public static readonly TimeSpan MinimumGapBetweenVisits = TimeSpan.FromHours(1);

        public Task<bool> HasScheduleConflictAsync(long propertyId, DateTime visitDate, long? excludeVisitId = null) =>
            _visitRepository.HasConflictAsync(propertyId, NormalizeUtc(visitDate), MinimumGapBetweenVisits, excludeVisitId);

        public async Task<long> AddVisitAsync(VisitDto dto)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();
                await _visitRepository.LockScheduleAsync(dto.PropertyId);
                if (VisitStatuses.Normalize(dto.Status) != VisitStatuses.Cancelled &&
                    await HasScheduleConflictAsync(dto.PropertyId, dto.VisitDate))
                    throw new VisitScheduleConflictException();

                var visit = new Visit
                {
                    PropertyId = dto.PropertyId,
                    UserId = dto.UserId, // Vinculación correcta con el Guid del usuario
                    VisitDate = dto.VisitDate != default ? NormalizeUtc(dto.VisitDate) : DateTime.UtcNow,
                    Status = VisitStatuses.Normalize(dto.Status) ?? VisitStatuses.Pending,
                    Notes = dto.Notes,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                await _visitRepository.AddAsync(visit);

                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();

                return visit.Id;
            }
            catch (VisitScheduleConflictException)
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en VisitService.AddVisitAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return 0;
            }
        }

        public async Task<bool> UpdateVisitAsync(VisitDto dto, bool isAgent = false)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();
                await _visitRepository.LockScheduleAsync(dto.PropertyId);
                if (VisitStatuses.Normalize(dto.Status) != VisitStatuses.Cancelled &&
                    await HasScheduleConflictAsync(dto.PropertyId, dto.VisitDate, dto.Id))
                    throw new VisitScheduleConflictException();

                var visit = await _visitRepository.GetForUpdateAsync(dto.Id);
                if (visit == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (isAgent && (visit.PropertyId != dto.PropertyId || visit.UserId != dto.UserId))
                    throw new BusinessRuleException("La visita cambió durante la edición. Recarga la página.", true);

                if (!VisitStatuses.CanTransition(visit.Status, dto.Status))
                    throw new BusinessRuleException("El cambio de estado de la visita no está permitido.");

                var currentStatus = VisitStatuses.Normalize(visit.Status);
                if (currentStatus is VisitStatuses.Completed or VisitStatuses.Cancelled &&
                    (visit.PropertyId != dto.PropertyId || visit.UserId != dto.UserId || visit.VisitDate != NormalizeUtc(dto.VisitDate)))
                    throw new BusinessRuleException("Una visita cerrada no se puede reprogramar.", true);

                visit.PropertyId = dto.PropertyId;
                visit.UserId = dto.UserId;
                visit.VisitDate = NormalizeUtc(dto.VisitDate);
                visit.Status = VisitStatuses.Normalize(dto.Status) ?? visit.Status;
                visit.Notes = dto.Notes;
                visit.UpdatedAt = DateTime.UtcNow;

                // Corregido: Se utiliza el método síncrono del repositorio base
                _visitRepository.Update(visit);

                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();

                return true;
            }
            catch (BusinessRuleException)
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
            catch (VisitScheduleConflictException)
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en VisitService.UpdateVisitAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<bool> CancelVisitByClientAsync(long id, Guid clientId)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var visit = await _visitRepository.GetForUpdateAsync(id);
                if (visit is null || visit.UserId != clientId)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                var currentStatus = VisitStatuses.Normalize(visit.Status);
                if (currentStatus is not (VisitStatuses.Pending or VisitStatuses.Confirmed))
                    throw new BusinessRuleException("Solo puedes cancelar visitas pendientes o confirmadas.", true);

                visit.Status = VisitStatuses.Cancelled;
                visit.UpdatedAt = DateTime.UtcNow;
                _visitRepository.Update(visit);

                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();
                return true;
            }
            catch (BusinessRuleException)
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en VisitService.CancelVisitByClientAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<bool> DeleteVisitAsync(long id)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var visit = await _visitRepository.GetByIdAsync(id);
                if (visit == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                // Corregido: Remueve pasando la entidad trackeada directamente
                _visitRepository.Remove(visit);

                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();

                return true;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en VisitService.DeleteVisitAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<List<VisitDto>> GetFilteredVisitsAsync(DateTime? visitdate, long? propertyid, Guid? clientid, string? status)
        {
            // Nota: Cambiamos la firma del parámetro clientid a Guid? para coincidir con la BD
            var utcVisitDate = visitdate.HasValue ? NormalizeUtc(visitdate.Value) : (DateTime?)null;
            var visits = await _visitRepository.GetFilteredVisitsAsync(utcVisitDate, propertyid, clientid, status);
            return visits.Select(ToDto).ToList();
        }

        private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

        private static VisitDto ToDto(Visit visit) => new()
        {
            Id = visit.Id,
            PropertyId = visit.PropertyId ?? 0,
            UserId = visit.UserId ?? Guid.Empty,
            VisitDate = visit.VisitDate,
            Status = visit.Status,
            Notes = visit.Notes,
            CreatedAt = visit.CreatedAt,
            UpdatedAt = visit.UpdatedAt
        };
    }
}
