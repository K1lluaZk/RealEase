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

        public ContractsController(ContractService contractService, PropertyService propertyService, UserService userService)
        {
            _contractService = contractService;
            _propertyService = propertyService;
            _userService = userService;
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
                properties.Where(property => string.Equals(property.ListingType, "rent", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(property => property.Title).ToList()));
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
            if (dto.EndDate <= dto.StartDate || dto.TotalAmount <= 0)
                return BadRequest("El contrato requiere fechas válidas y un importe mayor que cero.");

            var property = await _propertyService.GetPublicListingByIdAsync(dto.PropertyId);
            if (property is null || !string.Equals(property.ListingType, "rent", StringComparison.OrdinalIgnoreCase))
                return BadRequest("El contrato debe estar asociado a una propiedad de alquiler existente.");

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
            else if (dto.AgentId.HasValue)
            {
                var agent = await _userService.GetUserByIdAsync(dto.AgentId.Value);
                if (agent is null || !agent.IsActive || UserRoles.Normalize(agent.Role) != UserRoles.Agent)
                    return BadRequest("El agente asignado debe ser una cuenta agente activa.");
            }

            var contractId = await _contractService.AddContractAsync(dto);
            if (contractId == 0) return BadRequest("No se pudo registrar el contrato.");

            return CreatedAtAction(nameof(GetById), new { id = contractId }, contractId);
        }

        [HttpPut]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<IActionResult> Update([FromBody] ContractDto dto)
        {
            if (dto.EndDate <= dto.StartDate || dto.TotalAmount <= 0)
                return BadRequest("El contrato requiere fechas válidas y un importe mayor que cero.");

            if (User.IsInRole(UserRoles.Agent))
            {
                var existingContract = await _contractService.GetContractByIdAsync(dto.Id);
                if (existingContract is null)
                    return NotFound("Contrato no encontrado para actualizar.");

                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId) ||
                    existingContract.AgentId != agentId)
                    return Forbid();

                if (!string.Equals(dto.Status, existingContract.Status, StringComparison.OrdinalIgnoreCase))
                    return BadRequest("La aprobación del contrato requiere verificar el pago y aún no está habilitada.");

                dto.ClientId = existingContract.ClientId;
                dto.PropertyId = existingContract.PropertyId;
                dto.AgentId = agentId;
            }
            else
            {
                var property = await _propertyService.GetPublicListingByIdAsync(dto.PropertyId);
                if (property is null || !string.Equals(property.ListingType, "rent", StringComparison.OrdinalIgnoreCase))
                    return BadRequest("El contrato debe estar asociado a una propiedad de alquiler existente.");

                var client = await _userService.GetUserByIdAsync(dto.ClientId);
                if (client is null || !client.IsActive || UserRoles.Normalize(client.Role) != UserRoles.Client)
                    return BadRequest("El cliente del contrato debe ser una cuenta cliente activa.");

                if (dto.AgentId.HasValue)
                {
                    var agent = await _userService.GetUserByIdAsync(dto.AgentId.Value);
                    if (agent is null || !agent.IsActive || UserRoles.Normalize(agent.Role) != UserRoles.Agent)
                        return BadRequest("El agente asignado debe ser una cuenta agente activa.");
                }
            }

            var result = await _contractService.UpdateContractAsync(dto);
            if (!result) return NotFound("Contrato no encontrado para actualizar.");
            return NoContent();
        }

        [HttpDelete("{id:long}")]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<IActionResult> Delete(long id)
        {
            var result = await _contractService.DeleteContractAsync(id);
            if (!result) return NotFound("Contrato no encontrado.");
            return NoContent();
        }
    }
}
