using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using RealEase.Application.Dtos.Visit;
using RealEase.Application.Services;
using RealEase.Domain.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealEase.WebAPI.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class VisitsController : ControllerBase
    {
        private readonly VisitService _visitService;
        private readonly PropertyService _propertyService;
        private readonly UserService _userService;
        private readonly ContractService _contractService;

        public VisitsController(VisitService visitService, PropertyService propertyService, UserService userService, ContractService contractService)
        {
            _visitService = visitService;
            _propertyService = propertyService;
            _userService = userService;
            _contractService = contractService;
        }

        [HttpGet]
        public async Task<ActionResult<List<VisitDto>>> GetAll()
        {
            var visits = await GetVisitsVisibleToCurrentUserAsync();
            if (visits is null)
                return Forbid();

            return Ok(visits);
        }

        [HttpGet("{id:long}")]
        public async Task<ActionResult<VisitDto>> GetById(long id)
        {
            var visit = await _visitService.GetVisitByIdAsync(id);
            if (visit == null) return NotFound($"Visita con ID {id} no encontrada.");
            if (User.IsInRole(UserRoles.Client) && !IsCurrentClient(visit.UserId))
                return Forbid();
            if (User.IsInRole(UserRoles.Agent) && !await IsManagedPropertyAsync(visit.PropertyId))
                return Forbid();
            return Ok(visit);
        }

        [HttpPost]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Client)]
        public async Task<ActionResult<long>> Create([FromBody] VisitDto dto)
        {
            var property = await _propertyService.GetPublicListingByIdAsync(dto.PropertyId);
            if (property is null)
                return NotFound("Propiedad no encontrada o no disponible.");
            if (PropertyStatuses.Normalize(property.Status) == PropertyStatuses.Sold)
                return Conflict("Esta propiedad ya fue vendida y no admite visitas.");

            if (User.IsInRole(UserRoles.Client))
            {
                if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
                    return Forbid();

                dto.UserId = clientId;
                dto.Status = VisitStatuses.Pending;
            }
            else if (dto.Status is not null && VisitStatuses.Normalize(dto.Status) is null)
            {
                return BadRequest(InvalidStatusMessage);
            }

            if (VisitStatuses.Normalize(dto.Status) is VisitStatuses.Completed or VisitStatuses.Cancelled)
                return BadRequest("Una visita nueva debe estar pendiente o confirmada.");
            if (!await IsActiveClientAsync(dto.UserId))
                return BadRequest("La visita requiere una cuenta cliente activa.");

            if (dto.VisitDate == default || ToUtc(dto.VisitDate) <= DateTime.UtcNow)
                return BadRequest("La visita debe programarse para una fecha y hora futuras.");

            var isSale = string.Equals(property.ListingType, "sale", StringComparison.OrdinalIgnoreCase);
            if (isSale && await _contractService.HasActiveContractAsync(dto.PropertyId))
                return Conflict("Esta propiedad en venta ya tiene un contrato vigente y no admite nuevas visitas.");
            if (!isSale && await _contractService.IsDateBlockedByContractAsync(dto.PropertyId, ToUtc(dto.VisitDate)))
                return Conflict("La propiedad está alquilada en esa fecha. Elige otra fecha libre para tu visita.");

            if (await _visitService.HasScheduleConflictAsync(dto.PropertyId, dto.VisitDate))
                return Conflict("Ya hay una visita programada para esa propiedad en un horario cercano. Elige otra hora.");

            long visitId;
            try
            {
                visitId = await _visitService.AddVisitAsync(dto);
            }
            catch (VisitScheduleConflictException exception)
            {
                return Conflict(exception.Message);
            }
            if (visitId == 0) return BadRequest("No se pudo agendar la visita.");

            return CreatedAtAction(nameof(GetById), new { id = visitId }, visitId);
        }

        [HttpPut]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<IActionResult> Update([FromBody] VisitDto dto)
        {
            if (User.IsInRole(UserRoles.Agent))
            {
                var existingVisit = await _visitService.GetVisitByIdAsync(dto.Id);
                if (existingVisit is null)
                    return NotFound("Visita no encontrada para actualizar.");
                if (!await IsManagedPropertyAsync(existingVisit.PropertyId))
                    return Forbid();

                dto.UserId = existingVisit.UserId;
                dto.PropertyId = existingVisit.PropertyId;
            }

            if (VisitStatuses.Normalize(dto.Status) is null)
                return BadRequest(InvalidStatusMessage);

            if (dto.VisitDate == default)
                return BadRequest("La visita requiere una fecha.");

            var property = await _propertyService.GetPropertyByIdAsync(dto.PropertyId);
            if (property is null)
                return BadRequest("La propiedad asociada a la visita no existe.");
            if (!await IsActiveClientAsync(dto.UserId))
                return BadRequest("La visita requiere una cuenta cliente activa.");
            var targetStatus = VisitStatuses.Normalize(dto.Status);
            if (targetStatus is VisitStatuses.Pending or VisitStatuses.Confirmed)
            {
                if (PropertyStatuses.Normalize(property.Status) == PropertyStatuses.Sold)
                    return Conflict("Esta propiedad ya fue vendida y no admite visitas activas.");
                if (ToUtc(dto.VisitDate) <= DateTime.UtcNow)
                    return BadRequest("La visita debe programarse para una fecha y hora futuras.");
                if (!string.Equals(property.ListingType, "sale", StringComparison.OrdinalIgnoreCase) &&
                    await _contractService.IsDateBlockedByContractAsync(dto.PropertyId, ToUtc(dto.VisitDate)))
                    return Conflict("La propiedad está alquilada en esa fecha. Elige otra fecha libre para la visita.");
            }

            if (VisitStatuses.Normalize(dto.Status) != VisitStatuses.Cancelled &&
                await _visitService.HasScheduleConflictAsync(dto.PropertyId, dto.VisitDate, dto.Id))
                return Conflict("Ya hay una visita programada para esa propiedad en un horario cercano. Elige otra hora.");

            bool result;
            try
            {
                result = await _visitService.UpdateVisitAsync(dto, User.IsInRole(UserRoles.Agent));
            }
            catch (VisitScheduleConflictException exception)
            {
                return Conflict(exception.Message);
            }
            catch (BusinessRuleException exception)
            {
                return StatusCode(exception.IsConflict ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest, exception.Message);
            }
            if (!result) return NotFound("Visita no encontrada para actualizar.");
            return NoContent();
        }

        [HttpPost("{id:long}/cancel")]
        [Authorize(Roles = UserRoles.Client)]
        public async Task<IActionResult> CancelByClient(long id)
        {
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var clientId))
                return Forbid();

            var visit = await _visitService.GetVisitByIdAsync(id);
            if (visit is null)
                return NotFound("Visita no encontrada.");
            if (visit.UserId != clientId)
                return Forbid();

            bool cancelled;
            try { cancelled = await _visitService.CancelVisitByClientAsync(id, clientId); }
            catch (BusinessRuleException exception)
            {
                return StatusCode(exception.IsConflict ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest, exception.Message);
            }
            if (!cancelled)
                return NotFound("Visita no encontrada.");

            return NoContent();
        }

        [HttpDelete("{id:long}")]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<IActionResult> Delete(long id)
        {
            var result = await _visitService.DeleteVisitAsync(id);
            if (!result) return NotFound("Visita no encontrada.");
            return NoContent();
        }

        [HttpGet("filter")]
        public async Task<ActionResult<List<VisitDto>>> GetFiltered(
            [FromQuery] DateTime? visitDate,
            [FromQuery] long? propertyId,
            [FromQuery] Guid? clientId,
            [FromQuery] string? status)
        {
            var visibleVisits = await GetVisitsVisibleToCurrentUserAsync();
            if (visibleVisits is null)
                return Forbid();
            var visits = visibleVisits.AsEnumerable();
            if (visitDate.HasValue)
                visits = visits.Where(visit => visit.VisitDate.Date == visitDate.Value.Date);
            if (propertyId.HasValue)
                visits = visits.Where(visit => visit.PropertyId == propertyId.Value);
            if (clientId.HasValue)
                visits = visits.Where(visit => visit.UserId == clientId.Value);
            if (!string.IsNullOrWhiteSpace(status))
                visits = visits.Where(visit => string.Equals(visit.Status, status, StringComparison.OrdinalIgnoreCase));

            return Ok(visits.ToList());
        }

        private async Task<List<VisitDto>?> GetVisitsVisibleToCurrentUserAsync()
        {
            if (User.IsInRole(UserRoles.Admin))
                return await _visitService.GetAllVisitsAsync();
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return null;
            if (User.IsInRole(UserRoles.Client))
                return await _visitService.GetVisitsForClientAsync(userId);
            if (User.IsInRole(UserRoles.Agent))
                return await _visitService.GetVisitsForAgentAsync(userId);
            return null;
        }

        private static readonly string InvalidStatusMessage =
            $"Estado de visita no válido. Usa: {string.Join(", ", VisitStatuses.All)}.";

        private static DateTime ToUtc(DateTime value) => value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => value
        };

        private bool IsCurrentClient(Guid userId) =>
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentClientId) &&
            currentClientId == userId;

        private async Task<bool> IsActiveClientAsync(Guid id)
        {
            var user = await _userService.GetUserByIdAsync(id);
            return user is { IsActive: true } && UserRoles.Normalize(user.Role) == UserRoles.Client;
        }

        private async Task<bool> IsManagedPropertyAsync(long propertyId)
        {
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId))
                return false;

            var property = await _propertyService.GetPropertyByIdAsync(propertyId);
            return property?.OwnerId == agentId;
        }
    }
}
