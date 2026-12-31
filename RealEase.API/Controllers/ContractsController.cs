using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Services;
using RealEase.Domain.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealEase.WebAPI.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class ContractsController : ControllerBase
    {
        private readonly ContractService _contractService;
        private readonly PropertyService _propertyService;
        private readonly UserService _userService;
        private readonly PaymentService _paymentService;
        private readonly IEmailService? _emailService;

        public ContractsController(
            ContractService contractService,
            PropertyService propertyService,
            UserService userService,
            PaymentService paymentService,
            IEmailService? emailService = null)
        {
            _contractService = contractService;
            _propertyService = propertyService;
            _userService = userService;
            _paymentService = paymentService;
            _emailService = emailService;
        }

        [HttpGet("booked-dates/{propertyId:long}")]
        [AllowAnonymous]
        public async Task<ActionResult<List<BookedDateRangeDto>>> GetBookedDates(long propertyId)
        {
            if (propertyId <= 0)
                return BadRequest("Propiedad no válida.");

            return Ok(await _contractService.GetBookedRangesAsync(propertyId));
        }

        [HttpPost("instant-rent")]
        [Authorize(Roles = UserRoles.Client)]
        public async Task<ActionResult<InstantRentResponse>> InstantRent([FromBody] InstantRentRequest request)
        {
            if (!request.AcceptedTerms)
                return BadRequest("Debes aceptar las reglas de la propiedad y los términos de alquiler para continuar.");

            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
                return Forbid();

            var client = await _userService.GetUserByIdAsync(clientId);
            if (client is null || !client.IsActive || UserRoles.Normalize(client.Role) != UserRoles.Client)
                return BadRequest("Tu cuenta cliente no está activa.");

            var property = await _propertyService.GetPublicListingByIdAsync(request.PropertyId);
            if (property is null || PropertyStatuses.Normalize(property.Status) == PropertyStatuses.Sold)
                return NotFound("Esta propiedad no está disponible para alquiler.");
            if (!string.Equals(property.ListingType, ContractTypes.Rent, StringComparison.OrdinalIgnoreCase))
                return BadRequest("La reserva rápida solo aplica para propiedades en alquiler.");
            if (request.StartDate.Date < DateTime.UtcNow.Date)
                return BadRequest("La fecha de entrada no puede estar en el pasado.");

            if (!ContractPricing.TryCalculate(
                property.ListingType,
                property.PricePerNight,
                property.SalePrice,
                request.StartDate,
                request.EndDate,
                out var totalAmount,
                out var pricingError))
                return BadRequest(pricingError);

            var contractDto = new ContractDto
            {
                ClientId = clientId,
                AgentId = property.OwnerId,
                PropertyId = property.Id,
                StartDate = request.StartDate.Date,
                EndDate = request.EndDate.Date,
                TotalAmount = totalAmount,
                Status = ContractStatuses.Pending,
                ContractType = ContractTypes.Rent
            };

            long contractId;
            try { contractId = await _contractService.AddContractAsync(contractDto, property.ListingType); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (contractId == 0)
                return BadRequest("No se pudo registrar la reserva.");

            long? paymentId = null;
            if (!string.IsNullOrWhiteSpace(request.PaymentMethod))
            {
                var paymentDto = new RealEase.Application.Dtos.Payment.PaymentDto
                {
                    ContractId = contractId,
                    TenantId = clientId,
                    PaymentDate = DateTime.UtcNow,
                    Amount = totalAmount,
                    PaymentMethod = request.PaymentMethod.Trim(),
                    Status = PaymentStatuses.Pending
                };
                try
                {
                    var createdPaymentId = await _paymentService.AddPaymentAsync(paymentDto);
                    if (createdPaymentId > 0)
                        paymentId = createdPaymentId;
                }
                catch (BusinessRuleException)
                {
                    // El contrato ya quedó creado; el cliente puede reintentar el pago desde Mis Contratos.
                }
            }

            if (_emailService is not null && !string.IsNullOrWhiteSpace(client.Email))
            {
                await _emailService.SendAsync(
                    client.Email,
                    $"Reserva #{contractId} registrada en RealEase",
                    $"<h2>¡Tu reserva fue registrada!</h2><p>Propiedad: <strong>{System.Net.WebUtility.HtmlEncode(property.Title)}</strong></p><p>Fechas: {request.StartDate:dd/MM/yyyy} – {request.EndDate:dd/MM/yyyy}</p><p>Total: <strong>{totalAmount:C2}</strong></p><p>Estado actual: pendiente de verificación de pago por el agente.</p>");
            }

            return CreatedAtAction(nameof(GetById), new { id = contractId }, new InstantRentResponse(contractId, paymentId, totalAmount));
        }

        [HttpGet("form-options")]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<ActionResult<ContractFormOptionsDto>> GetFormOptions()
        {
            List<RealEase.Application.Dtos.Property.PropertyDto> properties;
            if (User.IsInRole(UserRoles.Admin))
            {
                properties = await _propertyService.GetAllPropertiesAsync();
            }
            else
            {
                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId))
                    return Forbid();
                properties = await _propertyService.GetPropertiesForOwnerAsync(agentId);
            }

            return Ok(new ContractFormOptionsDto(
                await _userService.GetActiveContractClientsAsync(),
                properties.Where(property => PropertyStatuses.IsPublic(property.Status))
                    .OrderBy(property => property.ListingType)
                    .ThenBy(property => property.Title)
                    .ToList()));
        }

        [HttpGet]
        public async Task<ActionResult<List<ContractDto>>> GetAll()
        {
            if (User.IsInRole(UserRoles.Admin))
                return Ok(await _contractService.GetAllContractsAsync());
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Forbid();
            var contracts = User.IsInRole(UserRoles.Client)
                ? await _contractService.GetContractsForClientAsync(userId)
                : User.IsInRole(UserRoles.Agent)
                    ? await _contractService.GetContractsForAgentAsync(userId)
                    : null;
            if (contracts is null)
                return Forbid();

            return Ok(contracts);
        }

        [HttpGet("clients")]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<ActionResult<List<ContractClientDto>>> GetAvailableClients() =>
            Ok(await _userService.GetActiveContractClientsAsync());

        [HttpGet("{id:long}")]
        public async Task<ActionResult<ContractDto>> GetById(long id)
        {
            var contract = await _contractService.GetContractByIdAsync(id);
            if (contract == null) return NotFound($"Contrato con ID {id} no encontrado.");
            if (User.IsInRole(UserRoles.Client) &&
                (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId) ||
                 contract.ClientId != clientId))
                return Forbid();
            if (User.IsInRole(UserRoles.Agent) &&
                (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId) ||
                 contract.AgentId != agentId))
                return Forbid();

            return Ok(contract);
        }

        [HttpPost]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<ActionResult<long>> Create([FromBody] ContractDto dto)
        {
            var property = await _propertyService.GetPublicListingByIdAsync(dto.PropertyId);
            if (property is null)
                return BadRequest("El contrato debe estar asociado a una propiedad pública disponible.");

            if (!ContractPricing.TryCalculate(
                property.ListingType,
                property.PricePerNight,
                property.SalePrice,
                dto.StartDate,
                dto.EndDate,
                out var expectedTotal,
                out var pricingError))
                return BadRequest(pricingError);

            // El monto acordado siempre corresponde al precio real de la propiedad (alquiler por noches o precio de compraventa).
            dto.TotalAmount = expectedTotal;
            dto.ContractType = ContractTypes.Normalize(property.ListingType);

            var client = await _userService.GetUserByIdAsync(dto.ClientId);
            if (client is null || !client.IsActive || UserRoles.Normalize(client.Role) != UserRoles.Client)
                return BadRequest("El cliente del contrato debe ser una cuenta cliente activa.");

            if (User.IsInRole(UserRoles.Agent))
            {
                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId))
                    return Forbid();

                if (property.OwnerId != agentId)
                    return Forbid();

                dto.AgentId = agentId;
                dto.Status = "pending";
            }
            else if ((dto.AgentId ??= property.OwnerId) is Guid assignedAgentId)
            {
                if (property.OwnerId != assignedAgentId)
                    return BadRequest("El agente asignado debe ser el propietario de la propiedad.");
                var agent = await _userService.GetUserByIdAsync(assignedAgentId);
                if (agent is null || !agent.IsActive || UserRoles.Normalize(agent.Role) != UserRoles.Agent)
                    return BadRequest("El agente asignado debe ser una cuenta agente activa.");
            }

            long contractId;
            try { contractId = await _contractService.AddContractAsync(dto, property.ListingType); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (contractId == 0) return BadRequest("No se pudo registrar el contrato.");

            return CreatedAtAction(nameof(GetById), new { id = contractId }, contractId);
        }

        [HttpGet("{id:long}/balance")]
        public async Task<ActionResult<ContractBalanceDto>> GetBalance(long id)
        {
            var contract = await _contractService.GetContractByIdAsync(id);
            if (contract is null) return NotFound();
            if (!User.IsInRole(UserRoles.Admin))
            {
                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                    !((User.IsInRole(UserRoles.Client) && contract.ClientId == userId) ||
                      (User.IsInRole(UserRoles.Agent) && contract.AgentId == userId)))
                    return Forbid();
            }
            var balance = await _paymentService.GetContractBalanceAsync(id);
            return balance is null ? NotFound() : Ok(balance);
        }

        [HttpPut]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<IActionResult> Update([FromBody] ContractDto dto)
        {
            RealEase.Application.Dtos.Property.PropertyDto? property;
            var existingContract = await _contractService.GetContractByIdAsync(dto.Id);
            if (existingContract is null)
                return NotFound("Contrato no encontrado para actualizar.");

            if (User.IsInRole(UserRoles.Agent))
            {
                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId) ||
                    existingContract.AgentId != agentId)
                    return Forbid();

                property = await _propertyService.GetPropertyByIdAsync(existingContract.PropertyId);
                if (property?.OwnerId != agentId)
                    return Forbid();

                var currentStatus = ContractStatuses.Normalize(existingContract.Status);
                var targetStatus = ContractStatuses.Normalize(dto.Status);
                if (targetStatus is null)
                    return BadRequest("Estado de contrato no válido.");

                if (targetStatus != currentStatus && targetStatus is ContractStatuses.Signed or ContractStatuses.Active)
                {
                    var balance = await _paymentService.GetContractBalanceAsync(dto.Id);
                    if (balance is null || balance.Paid <= 0)
                        return BadRequest("Para aprobar o activar el contrato primero debe verificarse al menos un pago del cliente.");
                }

                dto.ClientId = existingContract.ClientId;
                dto.PropertyId = existingContract.PropertyId;
                dto.AgentId = agentId;
                dto.Status = targetStatus;
            }
            else
            {
                property = await _propertyService.GetPropertyByIdAsync(dto.PropertyId);
                if (property is null)
                    return BadRequest("El contrato debe estar asociado a una propiedad existente.");

                if (!PropertyStatuses.IsPublic(property.Status) && existingContract.PropertyId != dto.PropertyId)
                    return BadRequest("La propiedad no está disponible para un nuevo contrato.");

                var client = await _userService.GetUserByIdAsync(dto.ClientId);
                if (client is null || !client.IsActive || UserRoles.Normalize(client.Role) != UserRoles.Client)
                    return BadRequest("El cliente del contrato debe ser una cuenta cliente activa.");

                if (dto.AgentId.HasValue)
                {
                    if (property.OwnerId != dto.AgentId)
                        return BadRequest("El agente asignado debe ser el propietario de la propiedad.");
                    var agent = await _userService.GetUserByIdAsync(dto.AgentId.Value);
                    if (agent is null || !agent.IsActive || UserRoles.Normalize(agent.Role) != UserRoles.Agent)
                        return BadRequest("El agente asignado debe ser una cuenta agente activa.");
                }
            }

            if (ContractStatuses.Normalize(existingContract.Status) == ContractStatuses.Pending)
            {
                if (!ContractPricing.TryCalculate(
                    property.ListingType,
                    property.PricePerNight,
                    property.SalePrice,
                    dto.StartDate,
                    dto.EndDate,
                    out var expectedTotal,
                    out var pricingError))
                    return BadRequest(pricingError);

                dto.TotalAmount = expectedTotal;
            }
            else if (dto.TotalAmount <= 0)
            {
                return BadRequest("El contrato requiere un importe mayor que cero.");
            }

            dto.ContractType = ContractTypes.Normalize(property.ListingType);

            bool result;
            try { result = await _contractService.UpdateContractAsync(dto, User.IsInRole(UserRoles.Agent), property.ListingType); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (!result) return NotFound("Contrato no encontrado para actualizar.");
            return NoContent();
        }

        [HttpPost("{id:long}/cancel")]
        [Authorize(Roles = UserRoles.Client)]
        public async Task<IActionResult> CancelByClient(long id)
        {
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
                return Forbid();

            var contract = await _contractService.GetContractByIdAsync(id);
            if (contract is null)
                return NotFound("Contrato no encontrado.");
            if (contract.ClientId != clientId)
                return Forbid();

            var balance = await _paymentService.GetContractBalanceAsync(id);
            if (balance is not null && balance.Paid > 0)
                return Conflict("No puedes cancelar una reserva con pagos confirmados. Contacta a tu agente.");

            bool cancelled;
            try { cancelled = await _contractService.CancelContractByClientAsync(id, clientId); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (!cancelled)
                return NotFound("Contrato no encontrado.");

            return NoContent();
        }

        [HttpDelete("{id:long}")]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<IActionResult> Delete(long id)
        {
            bool result;
            try { result = await _contractService.DeleteContractAsync(id); }
            catch (BusinessRuleException exception) { return RuleError(exception); }
            if (!result) return NotFound("Contrato no encontrado.");
            return NoContent();
        }

        private ObjectResult RuleError(BusinessRuleException exception) =>
            StatusCode(exception.IsConflict ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest, exception.Message);
    }

    public sealed class InstantRentRequest
    {
        public long PropertyId { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public bool AcceptedTerms { get; set; }
        public string? PaymentMethod { get; set; }
    }

    public sealed record InstantRentResponse(long ContractId, long? PaymentId, decimal TotalAmount);
}
