using System.ComponentModel.DataAnnotations;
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
        private readonly UserService _userService;
        private readonly IEmailService? _emailService;

        public PaymentsController(
            PaymentService paymentService,
            ContractService contractService,
            UserService userService,
            IEmailService? emailService = null)
        {
            _paymentService = paymentService;
            _contractService = contractService;
            _userService = userService;
            _emailService = emailService;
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

            long paymentId;
            try { paymentId = await _paymentService.AddPaymentAsync(dto); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (paymentId == 0) return BadRequest("No se pudo registrar el pago.");

            return CreatedAtAction(nameof(GetById), new { id = paymentId }, paymentId);
        }

        [HttpPost("mine")]
        [Authorize(Roles = UserRoles.Client)]
        public async Task<ActionResult<long>> CreateForClient([FromBody] ClientPaymentRequest request)
        {
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
                return Forbid();

            var contract = await _contractService.GetContractByIdAsync(request.ContractId);
            if (contract is null)
                return NotFound("Contrato no encontrado.");
            if (contract.ClientId != clientId)
                return Forbid();

            var dto = new PaymentDto
            {
                ContractId = request.ContractId,
                TenantId = clientId,
                Amount = request.Amount,
                PaymentMethod = request.PaymentMethod.Trim(),
                PaymentDate = DateTime.UtcNow,
                Status = PaymentStatuses.Pending
            };

            long paymentId;
            try { paymentId = await _paymentService.AddPaymentAsync(dto); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (paymentId == 0) return BadRequest("No se pudo registrar tu pago.");

            return CreatedAtAction(nameof(GetById), new { id = paymentId }, paymentId);
        }

        [HttpPut("{id:long}/verify")]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<IActionResult> Verify(long id, [FromBody] VerifyPaymentRequest request)
        {
            var normalizedStatus = PaymentStatuses.Normalize(request.Status);
            if (normalizedStatus is not (PaymentStatuses.Completed or PaymentStatuses.Failed))
                return BadRequest("Solo se puede confirmar (completed) o rechazar (failed) el pago.");

            if (User.IsInRole(UserRoles.Agent))
            {
                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId) ||
                    !await _paymentService.IsPaymentAssignedToAgentAsync(id, agentId))
                    return Forbid();
            }

            bool result;
            try { result = await _paymentService.VerifyPaymentAsync(id, normalizedStatus); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (!result) return NotFound("Pago no encontrado.");

            if (_emailService is not null)
            {
                var payment = await _paymentService.GetPaymentByIdAsync(id);
                if (payment is not null && payment.TenantId != Guid.Empty)
                {
                    var tenant = await _userService.GetUserByIdAsync(payment.TenantId);
                    if (!string.IsNullOrWhiteSpace(tenant?.Email))
                    {
                        var approved = normalizedStatus == PaymentStatuses.Completed;
                        await _emailService.SendAsync(
                            tenant.Email,
                            approved ? $"Pago #{id} confirmado en RealEase" : $"Pago #{id} rechazado en RealEase",
                            EmailTemplates.PaymentVerification(
                                id,
                                payment.ContractId,
                                payment.Amount,
                                payment.PaymentMethod,
                                approved));
                    }
                }
            }

            return NoContent();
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

            bool result;
            try { result = await _paymentService.UpdatePaymentAsync(dto); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (!result) return NotFound("Pago no encontrado para actualizar.");
            return NoContent();
        }

        [HttpDelete("{id:long}")]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<IActionResult> Delete(long id)
        {
            bool result;
            try { result = await _paymentService.DeletePaymentAsync(id); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (!result) return NotFound("Pago no encontrado.");
            return NoContent();
        }

        /// <summary>Si el pago indica un contrato, este debe existir y pertenecer al mismo cliente.</summary>
        private async Task<string?> ValidateContractAsync(PaymentDto dto)
        {
            var tenant = await _userService.GetUserByIdAsync(dto.TenantId);
            if (tenant is null || !tenant.IsActive || UserRoles.Normalize(tenant.Role) != UserRoles.Client)
                return "El pago debe pertenecer a una cuenta cliente activa.";

            if (!dto.ContractId.HasValue)
                return null;

            var contract = await _contractService.GetContractByIdAsync(dto.ContractId.Value);
            if (contract is null)
                return "El contrato indicado no existe.";

            return contract.ClientId == dto.TenantId
                ? null
                : "El contrato indicado pertenece a otro cliente.";
        }

        private ObjectResult RuleError(BusinessRuleException exception) =>
            StatusCode(exception.IsConflict ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest, exception.Message);
    }

    public sealed class ClientPaymentRequest
    {
        [Range(1, long.MaxValue)]
        public long ContractId { get; set; }

        [Range(typeof(decimal), "0.01", "9999999999.99")]
        public decimal Amount { get; set; }

        [Required, StringLength(60)]
        public string PaymentMethod { get; set; } = string.Empty;
    }

    public sealed class VerifyPaymentRequest
    {
        [Required, StringLength(20)]
        public string Status { get; set; } = string.Empty;
    }
}
