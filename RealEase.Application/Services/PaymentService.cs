using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RealEase.Application.Dtos.Payment;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Interfaces;
using RealEase.Domain.Models;
using RealEase.Application.Dtos.Contract;

namespace RealEase.Application.Services
{
    public class PaymentService
    {
        private readonly ILogger<PaymentService> _logger;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IPaymentRepository _paymentRepository;
        private readonly IContractRepository _contractRepository;

        public PaymentService(IUnitOfWork unitOfWork, IPaymentRepository paymentRepository, IContractRepository contractRepository, ILogger<PaymentService> logger)
        {
            _logger = logger;
            _unitOfWork = unitOfWork;
            _paymentRepository = paymentRepository;
            _contractRepository = contractRepository;
        }

        public async Task<List<PaymentDto>> GetAllPaymentsAsync(string? filter = null)
        {
            var payments = await _paymentRepository.GetAllAsync();
            return payments.Select(ToDto).ToList();
        }

        public async Task<List<PaymentDto>> GetPaymentsForClientAsync(Guid tenantId) =>
            (await _paymentRepository.GetByTenantIdAsync(tenantId)).Select(ToDto).ToList();

        public async Task<List<PaymentDto>> GetPaymentsForAgentAsync(Guid agentId) =>
            (await _paymentRepository.GetByAgentIdAsync(agentId)).Select(ToDto).ToList();

        public Task<bool> IsPaymentAssignedToAgentAsync(long paymentId, Guid agentId) =>
            _paymentRepository.BelongsToAgentAsync(paymentId, agentId);

        public async Task<ContractBalanceDto?> GetContractBalanceAsync(long contractId)
        {
            var contract = await _contractRepository.GetSnapshotAsync(contractId);
            if (contract is null) return null;
            var paid = await _paymentRepository.GetCompletedTotalAsync(contractId);
            var reserved = await _paymentRepository.GetReservedTotalAsync(contractId);
            var pending = Math.Max(0m, reserved - paid);
            return ContractBalanceDto.Calculate(contractId, contract.TotalAmount, paid, pending);
        }

        public async Task<PaymentDto?> GetPaymentByIdAsync(long id)
        {
            var payment = await _paymentRepository.GetByIdAsync(id);
            if (payment == null) return null;

            return ToDto(payment);
        }

        public async Task<long> AddPaymentAsync(PaymentDto dto)
        {
            var status = PaymentStatuses.Normalize(dto.Status);
            if (status is not (PaymentStatuses.Pending or PaymentStatuses.Completed))
                throw new BusinessRuleException("Un pago nuevo debe estar pendiente o completado.");
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                await ValidateLinkedContractAsync(dto);

                var payment = new Payment
                {
                    ContractId = dto.ContractId,
                    TenantId = dto.TenantId,
                    PaymentDate = dto.PaymentDate == default
                        ? DateTime.UtcNow
                        : DateTime.SpecifyKind(dto.PaymentDate, DateTimeKind.Utc),
                    Amount = dto.Amount,
                    PaymentMethod = dto.PaymentMethod,
                    Status = status
                };

                await _paymentRepository.AddAsync(payment);

                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();

                return payment.Id;
            }
            catch (BusinessRuleException)
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en PaymentService.AddPaymentAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return 0;
            }
        }

        public async Task<bool> UpdatePaymentAsync(PaymentDto dto)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var payment = await _paymentRepository.GetForUpdateAsync(dto.Id);
                if (payment == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (!PaymentStatuses.CanTransition(payment.Status, dto.Status))
                    throw new BusinessRuleException("El cambio de estado del pago no está permitido.");

                await ValidateLinkedContractAsync(dto, dto.Id);

                if (PaymentStatuses.Normalize(payment.Status) != PaymentStatuses.Pending &&
                    (payment.ContractId != dto.ContractId || payment.TenantId != dto.TenantId ||
                     payment.Amount != dto.Amount || payment.PaymentMethod != dto.PaymentMethod ||
                     (dto.PaymentDate != default && payment.PaymentDate.Date != dto.PaymentDate.Date)))
                    throw new BusinessRuleException("Los datos de un pago procesado no se pueden modificar.", true);

                payment.ContractId = dto.ContractId;
                payment.TenantId = dto.TenantId;
                if (dto.PaymentDate != default && PaymentStatuses.Normalize(payment.Status) == PaymentStatuses.Pending)
                    payment.PaymentDate = DateTime.SpecifyKind(dto.PaymentDate, DateTimeKind.Utc);
                payment.Amount = dto.Amount;
                payment.PaymentMethod = dto.PaymentMethod;
                payment.Status = PaymentStatuses.Normalize(dto.Status);

                _paymentRepository.Update(payment);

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
                _logger.LogError(exception, "Error en PaymentService.UpdatePaymentAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<bool> VerifyPaymentAsync(long paymentId, string targetStatus)
        {
            var normalized = PaymentStatuses.Normalize(targetStatus);
            if (normalized is not (PaymentStatuses.Completed or PaymentStatuses.Failed))
                throw new BusinessRuleException("Solo se puede confirmar (completed) o rechazar (failed) un pago.");

            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var payment = await _paymentRepository.GetForUpdateAsync(paymentId);
                if (payment is null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (PaymentStatuses.Normalize(payment.Status) != PaymentStatuses.Pending)
                    throw new BusinessRuleException("Solo se pueden verificar pagos en estado pendiente.", true);

                if (normalized == PaymentStatuses.Completed && payment.ContractId.HasValue)
                {
                    var contract = await _contractRepository.GetForUpdateAsync(payment.ContractId.Value);
                    if (contract is null)
                        throw new BusinessRuleException("El contrato asociado ya no existe.");
                    if (ContractStatuses.Normalize(contract.Status) == ContractStatuses.Cancelled)
                        throw new BusinessRuleException("No se puede confirmar un pago de un contrato cancelado.", true);

                    var paid = await _paymentRepository.GetCompletedTotalAsync(contract.Id, payment.Id);
                    if (payment.Amount > contract.TotalAmount - paid)
                        throw new BusinessRuleException("El pago supera el saldo pendiente del contrato.", true);
                }

                payment.Status = normalized;
                _paymentRepository.Update(payment);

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
                _logger.LogError(exception, "Error en PaymentService.VerifyPaymentAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<bool> DeletePaymentAsync(long id)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var payment = await _paymentRepository.GetForUpdateAsync(id);
                if (payment == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                if (PaymentStatuses.Normalize(payment.Status) != PaymentStatuses.Pending)
                    throw new BusinessRuleException("Solo se pueden eliminar pagos pendientes.", true);

                _paymentRepository.Remove(payment);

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
                _logger.LogError(exception, "Error en PaymentService.DeletePaymentAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<List<PaymentDto>> GetFilteredPaymentsAsync(DateTime? paymentdate, long? contractid, Guid? clientid)
        {
            var payments = await _paymentRepository.GetFilteredPaymentsAsync(paymentdate, contractid, clientid);
            return payments.Select(ToDto).ToList();
        }

        private static PaymentDto ToDto(Payment payment) => new()
        {
            Id = payment.Id,
            ContractId = payment.ContractId,
            TenantId = payment.TenantId ?? Guid.Empty,
            PaymentDate = payment.PaymentDate,
            Amount = payment.Amount,
            PaymentMethod = payment.PaymentMethod,
            Status = payment.Status ?? string.Empty
        };

        private async Task ValidateLinkedContractAsync(PaymentDto dto, long? excludeId = null)
        {
            if (!dto.ContractId.HasValue) return;
            var contract = await _contractRepository.GetForUpdateAsync(dto.ContractId.Value);
            if (contract is null || contract.ClientId != dto.TenantId)
                throw new BusinessRuleException("El contrato no existe o pertenece a otro cliente.");
            if (ContractStatuses.Normalize(contract.Status) == ContractStatuses.Cancelled &&
                PaymentStatuses.Normalize(dto.Status) != PaymentStatuses.Refunded)
                throw new BusinessRuleException("No se pueden registrar pagos para un contrato cancelado.", true);

            if (PaymentStatuses.Normalize(dto.Status) is PaymentStatuses.Completed or PaymentStatuses.Pending)
            {
                var reserved = await _paymentRepository.GetReservedTotalAsync(contract.Id, excludeId);
                var available = contract.TotalAmount - reserved;
                if (available <= 0)
                    throw new BusinessRuleException("Este contrato ya tiene pagos confirmados o en verificación que cubren el total.", true);
                if (dto.Amount > available)
                    throw new BusinessRuleException($"El pago supera el saldo disponible para abonar ({available:C2}).", true);
            }
        }
    }
}
