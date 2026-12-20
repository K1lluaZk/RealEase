using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using RealEase.Application.Dtos.Payment;
using RealEase.Application.Services;
using RealEase.Domain.Models;
using System.Security.Claims;

namespace RealEase.WebAPI.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class PaymentsController : ControllerBase
    {
        private readonly PaymentService _paymentService;
        private readonly ContractService _contractService;

        public PaymentsController(PaymentService paymentService, ContractService contractService)
        {
            _paymentService = paymentService;
            _contractService = contractService;
        }

        [HttpGet]
        public async Task<ActionResult<List<PaymentDto>>> GetAll()
        {
            List<PaymentDto> payments;
            if (User.IsInRole(UserRoles.Admin))
                payments = await _paymentService.GetAllPaymentsAsync();
            else if (Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) && User.IsInRole(UserRoles.Client))
                payments = await _paymentService.GetPaymentsForClientAsync(userId);
            else if (Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId) && User.IsInRole(UserRoles.Agent))
                payments = await _paymentService.GetPaymentsForAgentAsync(userId);
            else
                return Forbid();

            return Ok(payments);
        }

        [HttpGet("{id:long}")]
        public async Task<ActionResult<PaymentDto>> GetById(long id)
        {
            var payment = await _paymentService.GetPaymentByIdAsync(id);
            if (payment == null) return NotFound($"Pago con ID {id} no encontrado.");
            if (User.IsInRole(UserRoles.Client) &&
                (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId) ||
                 payment.TenantId != clientId))
                return Forbid();
            if (User.IsInRole(UserRoles.Agent))
            {
                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId) ||
                    !await _paymentService.IsPaymentAssignedToAgentAsync(payment.Id, agentId))
                    return Forbid();
            }

            return Ok(payment);
        }

        [HttpPost]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<ActionResult<long>> Create([FromBody] PaymentDto dto)
        {
            if (dto.TenantId == Guid.Empty || dto.Amount <= 0 || string.IsNullOrWhiteSpace(dto.PaymentMethod))
                return BadRequest("El pago requiere un cliente, un importe positivo y un método de pago.");

            var contractError = await ValidateContractAsync(dto);
            if (contractError is not null)
                return BadRequest(contractError);

            var paymentId = await _paymentService.AddPaymentAsync(dto);
            if (paymentId == 0) return BadRequest("No se pudo registrar el pago.");

            return CreatedAtAction(nameof(GetById), new { id = paymentId }, paymentId);
        }

        [HttpPut]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<IActionResult> Update([FromBody] PaymentDto dto)
        {
            if (dto.TenantId == Guid.Empty || dto.Amount <= 0 || string.IsNullOrWhiteSpace(dto.PaymentMethod))
                return BadRequest("El pago requiere un cliente, un importe positivo y un método de pago.");

            var contractError = await ValidateContractAsync(dto);
            if (contractError is not null)
                return BadRequest(contractError);

            var result = await _paymentService.UpdatePaymentAsync(dto);
            if (!result) return NotFound("Pago no encontrado para actualizar.");
            return NoContent();
        }

        [HttpDelete("{id:long}")]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<IActionResult> Delete(long id)
        {
            var result = await _paymentService.DeletePaymentAsync(id);
            if (!result) return NotFound("Pago no encontrado.");
            return NoContent();
        }

        /// <summary>Si el pago indica un contrato, este debe existir y pertenecer al mismo cliente.</summary>
        private async Task<string?> ValidateContractAsync(PaymentDto dto)
        {
            if (!dto.ContractId.HasValue)
                return null;

            var contract = await _contractService.GetContractByIdAsync(dto.ContractId.Value);
            if (contract is null)
                return "El contrato indicado no existe.";

            return contract.ClientId == dto.TenantId
                ? null
                : "El contrato indicado pertenece a otro cliente.";
        }
    }
}
