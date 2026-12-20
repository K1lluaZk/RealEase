using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RealEase.Infrastructure.Core;
using RealEase.Application.Dtos.Contract;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Repositories;
using RealEase.Domain.Models;

namespace RealEase.Application.Services
{
    public class ContractService
    {
        private readonly ILogger<ContractService> _logger;
        private readonly UnitOfWork _unitOfWork;
        private readonly ContractRepository _contractRepository;

        public ContractService(UnitOfWork unitOfWork, ContractRepository contractRepository, ILogger<ContractService> logger)
        {
            _logger = logger;
            _unitOfWork = unitOfWork;
            _contractRepository = contractRepository;
        }

        public async Task<List<ContractDto>> GetAllContractsAsync()
        {
            var contracts = await _contractRepository.GetAllAsync();

            var contractDtos = new List<ContractDto>();
            foreach (var contract in contracts)
            {
                contractDtos.Add(new ContractDto
                {
                    Id = contract.Id,
                    ClientId = contract.ClientId,
                    AgentId = contract.AgentId,
                    PropertyId = contract.PropertyId,
                    StartDate = contract.StartDate,
                    EndDate = contract.EndDate,
                    TotalAmount = contract.TotalAmount,
                    Status = contract.Status ?? string.Empty
                });
            }

            return contractDtos;
        }

        public async Task<List<ContractDto>> GetContractsForClientAsync(Guid clientId) =>
            (await _contractRepository.GetByClientIdAsync(clientId)).Select(ToDto).ToList();

        public async Task<List<ContractDto>> GetContractsForAgentAsync(Guid agentId) =>
            (await _contractRepository.GetByAgentIdAsync(agentId)).Select(ToDto).ToList();

        public async Task<ContractDto?> GetContractByIdAsync(long id)
        {
            var contract = await _contractRepository.GetSnapshotAsync(id);
            if (contract == null) return null;

            return ToDto(contract);
        }

        public async Task<long> AddContractAsync(ContractDto dto)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                await _contractRepository.LockPropertyAsync(dto.PropertyId);
                if (await _contractRepository.HasOverlapAsync(dto.PropertyId, NormalizeUtc(dto.StartDate), NormalizeUtc(dto.EndDate), null))
                    throw new BusinessRuleException("La propiedad ya tiene un contrato que coincide con ese período.", true);

                dto.Status = ContractStatuses.Pending;

                var contract = CreateEntity(dto, DateTime.UtcNow);

                await _contractRepository.AddAsync(contract);
                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();
                return contract.Id;
            }
            catch (BusinessRuleException)
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en ContractService.AddContractAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return 0;
            }
        }

        public async Task<bool> UpdateContractAsync(ContractDto dto, bool isAgent = false)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var snapshot = await _contractRepository.GetSnapshotAsync(dto.Id);
                if (snapshot is null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                foreach (var propertyId in new[] { snapshot.PropertyId, dto.PropertyId }.Distinct().Order())
                    await _contractRepository.LockPropertyAsync(propertyId);

                var contract = await _contractRepository.GetForUpdateAsync(dto.Id);
                if (contract == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (contract.PropertyId != snapshot.PropertyId)
                    throw new BusinessRuleException("El contrato cambió durante la edición. Recarga la página.", true);

                if (isAgent && (ContractStatuses.Normalize(contract.Status) != ContractStatuses.Pending || contract.AgentId != dto.AgentId))
                    throw new BusinessRuleException("El agente solo puede editar contratos pendientes.", true);

                if (!ContractStatuses.CanTransition(contract.Status, dto.Status))
                    throw new BusinessRuleException("El cambio de estado del contrato no está permitido.");

                if (ContractStatuses.Normalize(contract.Status) != ContractStatuses.Pending &&
                    (contract.ClientId != dto.ClientId || contract.PropertyId != dto.PropertyId ||
                     contract.AgentId != dto.AgentId || contract.StartDate.Date != dto.StartDate.Date ||
                     contract.EndDate.Date != dto.EndDate.Date || contract.TotalAmount != dto.TotalAmount))
                    throw new BusinessRuleException("Las condiciones de un contrato firmado, activo o cancelado no se pueden modificar.", true);

                if ((contract.ClientId != dto.ClientId || contract.PropertyId != dto.PropertyId ||
                     contract.StartDate.Date != dto.StartDate.Date || contract.EndDate.Date != dto.EndDate.Date ||
                     contract.TotalAmount != dto.TotalAmount) && await _contractRepository.HasPaymentsAsync(dto.Id))
                    throw new BusinessRuleException("No se pueden cambiar las condiciones de un contrato con pagos.", true);

                if (ContractStatuses.Normalize(dto.Status) != ContractStatuses.Cancelled &&
                    await _contractRepository.HasOverlapAsync(dto.PropertyId, NormalizeUtc(dto.StartDate), NormalizeUtc(dto.EndDate), dto.Id))
                    throw new BusinessRuleException("La propiedad ya tiene un contrato que coincide con ese período.", true);

                contract.ClientId = dto.ClientId;
                contract.AgentId = dto.AgentId;
                contract.PropertyId = dto.PropertyId;
                if (ContractStatuses.Normalize(contract.Status) == ContractStatuses.Pending)
                {
                    contract.StartDate = NormalizeUtc(dto.StartDate);
                    contract.EndDate = NormalizeUtc(dto.EndDate);
                }
                contract.TotalAmount = dto.TotalAmount;
                contract.Status = ContractStatuses.Normalize(dto.Status);

                await _contractRepository.UpdateAsync(contract);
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
                _logger.LogError(exception, "Error en ContractService.UpdateContractAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<bool> DeleteContractAsync(long id)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var contract = await _contractRepository.GetForUpdateAsync(id);
                if (contract == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (ContractStatuses.Normalize(contract.Status) != ContractStatuses.Pending || await _contractRepository.HasPaymentsAsync(id))
                    throw new BusinessRuleException("Solo se pueden eliminar contratos pendientes sin pagos asociados.", true);

                await _contractRepository.DeleteAsync(id);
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
                _logger.LogError(exception, "Error en ContractService.DeleteContractAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<List<ContractDto>> GetFilteredContractsAsync(DateTime? startdate, long? propertyid, string? status)
        {
            var contracts = await _contractRepository.GetFilteredContractsAsync(startdate, propertyid, status);

            return contracts.Select(u => new ContractDto
            {
                Id = u.Id,
                ClientId = u.ClientId,
                AgentId = u.AgentId,
                PropertyId = u.PropertyId,
                StartDate = u.StartDate,
                EndDate = u.EndDate,
                TotalAmount = u.TotalAmount,
                Status = u.Status ?? string.Empty
            }).ToList();
        }

        private static ContractDto ToDto(Contract contract) => new()
        {
            Id = contract.Id,
            ClientId = contract.ClientId,
            AgentId = contract.AgentId,
            PropertyId = contract.PropertyId,
            StartDate = contract.StartDate,
            EndDate = contract.EndDate,
            TotalAmount = contract.TotalAmount,
            Status = contract.Status ?? string.Empty
        };

        internal static Contract CreateEntity(ContractDto dto, DateTime createdAtUtc) => new()
        {
            ClientId = dto.ClientId,
            AgentId = dto.AgentId,
            PropertyId = dto.PropertyId,
            StartDate = NormalizeUtc(dto.StartDate),
            EndDate = NormalizeUtc(dto.EndDate),
            TotalAmount = dto.TotalAmount,
            Status = dto.Status,
            CreatedAt = NormalizeUtc(createdAtUtc)
        };

        private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => value
        };
    }
}
