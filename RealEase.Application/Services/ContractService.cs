using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RealEase.Application.Dtos.Contract;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Interfaces;
using RealEase.Domain.Models;

namespace RealEase.Application.Services
{
    public class ContractService
    {
        private readonly ILogger<ContractService> _logger;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IContractRepository _contractRepository;

        public ContractService(IUnitOfWork unitOfWork, IContractRepository contractRepository, ILogger<ContractService> logger)
        {
            _logger = logger;
            _unitOfWork = unitOfWork;
            _contractRepository = contractRepository;
        }

        public async Task<List<ContractDto>> GetAllContractsAsync()
        {
            var contracts = (await _contractRepository.GetAllAsync()).ToList();
            return await MapWithPropertiesAsync(contracts);
        }

        public async Task<List<ContractDto>> GetContractsForClientAsync(Guid clientId) =>
            await MapWithPropertiesAsync(await _contractRepository.GetByClientIdAsync(clientId));

        public async Task<List<ContractDto>> GetContractsForAgentAsync(Guid agentId) =>
            await MapWithPropertiesAsync(await _contractRepository.GetByAgentIdAsync(agentId));

        public async Task<ContractDto?> GetContractByIdAsync(long id)
        {
            var contract = await _contractRepository.GetSnapshotAsync(id);
            if (contract == null) return null;

            return (await MapWithPropertiesAsync([contract]))[0];
        }

        public async Task<List<BookedDateRangeDto>> GetBookedRangesAsync(long propertyId) =>
            (await _contractRepository.GetBookedRangesAsync(propertyId))
                .Select(range => new BookedDateRangeDto(range.StartDate, range.EndDate))
                .ToList();

        public Task<bool> IsDateBlockedByContractAsync(long propertyId, DateTime dateUtc) =>
            _contractRepository.IsDateBlockedAsync(propertyId, NormalizeUtc(dateUtc));

        public Task<bool> HasActiveContractAsync(long propertyId) =>
            _contractRepository.HasActiveContractAsync(propertyId, null);

        public async Task<long> AddContractAsync(ContractDto dto, string? listingType = null)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                await _contractRepository.LockPropertyAsync(dto.PropertyId);
                await EnsurePropertyNotSoldAsync(dto.PropertyId);
                var contractType = await ResolveContractTypeAsync(dto.PropertyId, listingType, dto.ContractType);
                if (contractType == ContractTypes.Sale)
                {
                    if (await _contractRepository.HasActiveContractAsync(dto.PropertyId, null))
                        throw new BusinessRuleException("Esta propiedad en venta ya tiene un contrato de compraventa vigente.", true);
                }
                else if (await _contractRepository.HasOverlapAsync(dto.PropertyId, NormalizeUtc(dto.StartDate), NormalizeUtc(dto.EndDate), null))
                {
                    throw new BusinessRuleException("La propiedad ya tiene un contrato de alquiler que coincide con ese período.", true);
                }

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

        public async Task<bool> UpdateContractAsync(ContractDto dto, bool isAgent = false, string? listingType = null)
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

                foreach (var propertyId in new[] { snapshot.PropertyId ?? 0, dto.PropertyId }.Where(id => id > 0).Distinct().Order())
                    await _contractRepository.LockPropertyAsync(propertyId);

                var contract = await _contractRepository.GetForUpdateAsync(dto.Id);
                if (contract == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (contract.PropertyId != snapshot.PropertyId)
                    throw new BusinessRuleException("El contrato cambió durante la edición. Recarga la página.", true);

                if (isAgent && (contract.AgentId != dto.AgentId ||
                    ContractStatuses.Normalize(contract.Status) is not (ContractStatuses.Pending or ContractStatuses.Signed)))
                    throw new BusinessRuleException("El agente solo puede gestionar contratos pendientes o firmados.", true);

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

                var targetStatus = ContractStatuses.Normalize(dto.Status) ?? contract.Status;
                string resolvedContractType = ContractTypes.Rent;
                if (targetStatus != ContractStatuses.Cancelled)
                {
                    await EnsurePropertyNotSoldAsync(dto.PropertyId, allowSamePropertyId: contract.PropertyId);
                    resolvedContractType = await ResolveContractTypeAsync(dto.PropertyId, listingType, dto.ContractType);
                    if (resolvedContractType == ContractTypes.Sale)
                    {
                        if (await _contractRepository.HasActiveContractAsync(dto.PropertyId, dto.Id))
                            throw new BusinessRuleException("Esta propiedad en venta ya tiene un contrato de compraventa vigente.", true);
                    }
                    else if (await _contractRepository.HasOverlapAsync(dto.PropertyId, NormalizeUtc(dto.StartDate), NormalizeUtc(dto.EndDate), dto.Id))
                    {
                        throw new BusinessRuleException("La propiedad ya tiene un contrato de alquiler que coincide con ese período.", true);
                    }
                }

                contract.ClientId = dto.ClientId;
                contract.AgentId = dto.AgentId;
                contract.PropertyId = dto.PropertyId;
                if (ContractStatuses.Normalize(contract.Status) == ContractStatuses.Pending)
                {
                    contract.StartDate = NormalizeUtc(dto.StartDate);
                    contract.EndDate = NormalizeUtc(dto.EndDate);
                }
                contract.TotalAmount = dto.TotalAmount;
                contract.Status = targetStatus;

                await _contractRepository.UpdateAsync(contract);
                if (resolvedContractType == ContractTypes.Sale && targetStatus is ContractStatuses.Signed or ContractStatuses.Active)
                    await _contractRepository.SetPropertyStatusAsync(dto.PropertyId, PropertyStatuses.Sold);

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

        public async Task<bool> CancelContractByClientAsync(long id, Guid clientId)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var contract = await _contractRepository.GetForUpdateAsync(id);
                if (contract is null || contract.ClientId != clientId)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (ContractStatuses.Normalize(contract.Status) != ContractStatuses.Pending)
                    throw new BusinessRuleException("Solo puedes cancelar contratos o reservas en estado pendiente.", true);

                contract.Status = ContractStatuses.Cancelled;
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
                _logger.LogError(exception, "Error en ContractService.CancelContractByClientAsync.");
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
            return await MapWithPropertiesAsync(contracts);
        }

        private async Task EnsurePropertyNotSoldAsync(long propertyId, long? allowSamePropertyId = null)
        {
            if (propertyId <= 0 || allowSamePropertyId == propertyId)
                return;

            var properties = await _contractRepository.GetPropertiesByIdsAsync([propertyId]);
            if (properties.TryGetValue(propertyId, out var property) &&
                PropertyStatuses.Normalize(property.Status) == PropertyStatuses.Sold)
            {
                throw new BusinessRuleException("Esta propiedad ya fue vendida y no admite nuevos contratos ni alquileres.", true);
            }
        }

        private async Task<string> ResolveContractTypeAsync(long propertyId, string? explicitListingType, string? dtoContractType)
        {
            if (!string.IsNullOrWhiteSpace(explicitListingType))
                return ContractTypes.Normalize(explicitListingType);

            if (propertyId > 0)
            {
                var properties = await _contractRepository.GetPropertiesByIdsAsync([propertyId]);
                if (properties.TryGetValue(propertyId, out var property) && !string.IsNullOrWhiteSpace(property.ListingType))
                    return ContractTypes.Normalize(property.ListingType);
            }

            return ContractTypes.Normalize(dtoContractType);
        }

        private async Task<List<ContractDto>> MapWithPropertiesAsync(IReadOnlyCollection<Contract> contracts)
        {
            if (contracts.Count == 0)
                return [];

            var propertyIds = contracts
                .Where(contract => contract.PropertyId.HasValue && contract.PropertyId.Value > 0)
                .Select(contract => contract.PropertyId!.Value);
            var properties = await _contractRepository.GetPropertiesByIdsAsync(propertyIds);

            return contracts.Select(contract =>
            {
                Property? property = null;
                if (contract.PropertyId.HasValue)
                    properties.TryGetValue(contract.PropertyId.Value, out property);
                return ToDto(contract, property);
            }).ToList();
        }

        private static ContractDto ToDto(Contract contract, Property? property = null)
        {
            var contractType = ContractTypes.Normalize(property?.ListingType);
            return new ContractDto
            {
                Id = contract.Id,
                ClientId = contract.ClientId ?? Guid.Empty,
                AgentId = contract.AgentId,
                PropertyId = contract.PropertyId ?? 0,
                StartDate = contract.StartDate,
                EndDate = contract.EndDate,
                TotalAmount = contract.TotalAmount,
                Status = contract.Status ?? string.Empty,
                ContractType = contractType,
                PropertyTitle = property?.Title,
                PropertyCity = property?.City,
                PropertyUnitPrice = property is null
                    ? null
                    : contractType == ContractTypes.Sale ? property.SalePrice : property.PricePerNight
            };
        }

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
