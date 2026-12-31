using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using RealEase.Application.Dtos.Property;
using RealEase.Application.Services;
using RealEase.API.Storage;
using RealEase.Domain.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealEase.API.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class PropertiesController : ControllerBase
    {
        private readonly PropertyService _propertyService;
        private readonly ISupabaseStorageService _storageService;

        public PropertiesController(PropertyService propertyService, ISupabaseStorageService storageService)
        {
            _propertyService = propertyService;
            _storageService = storageService;
        }

        [HttpPost("upload-image")]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [RequestSizeLimit(5 * 1024 * 1024 + 65536)]
        public async Task<IActionResult> UploadImage(IFormFile file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length <= 0)
                return BadRequest("Selecciona una imagen válida.");

            await using var stream = file.OpenReadStream();
            var result = await _storageService.UploadPropertyImageAsync(stream, file.ContentType, file.Length, cancellationToken);
            if (!result.Success)
                return BadRequest(result.Error ?? "No se pudo subir la imagen.");

            return Ok(new { url = result.PublicUrl });
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult<List<PropertyDto>>> GetAll()
        {
            var properties = await _propertyService.GetPublicListingsAsync();
            return Ok(properties);
        }

        [HttpGet("manage")]
        [Authorize(Roles = UserRoles.Admin)]
        public async Task<ActionResult<List<PropertyDto>>> GetAllForManagement() =>
            Ok(await _propertyService.GetAllPropertiesAsync());

        [HttpGet("mine")]
        [Authorize(Roles = UserRoles.Agent)]
        public async Task<ActionResult<List<PropertyDto>>> GetOwnedProperties()
        {
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId))
                return Forbid();
            return Ok(await _propertyService.GetPropertiesForOwnerAsync(agentId));
        }

        [HttpGet("{id:long}")]
        [AllowAnonymous]
        public async Task<ActionResult<PropertyDto>> GetById(long id)
        {
            var property = await _propertyService.GetPublicListingByIdAsync(id);
            if (property == null) return NotFound($"Propiedad con ID {id} no encontrada.");
            return Ok(property);
        }

        [HttpGet("manage/{id:long}")]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<ActionResult<PropertyDto>> GetForManagement(long id)
        {
            var property = await _propertyService.GetPropertyByIdAsync(id);
            if (property is null) return NotFound();
            if (!CanManage(property)) return Forbid();
            return Ok(property);
        }

        [HttpPost]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<ActionResult<long>> Create([FromBody] PropertyDto dto)
        {
            var validationError = Validate(dto);
            if (validationError is not null) return BadRequest(validationError);

            // Un agente solo puede publicar propiedades a su nombre.
            if (User.IsInRole(UserRoles.Agent))
            {
                if (!TryGetUserId(out var agentId)) return Forbid();
                dto.OwnerId = agentId;
            }

            var propertyId = await _propertyService.AddPropertyAsync(dto);
            if (propertyId == 0) return BadRequest("No se pudo registrar la propiedad.");
            return CreatedAtAction(nameof(GetById), new { id = propertyId }, propertyId);
        }

        [HttpPut]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<IActionResult> Update([FromBody] PropertyDto dto)
        {
            if (dto.Status is null) return BadRequest("La propiedad requiere un estado.");
            var validationError = Validate(dto);
            if (validationError is not null) return BadRequest(validationError);

            var existing = await _propertyService.GetPropertyByIdAsync(dto.Id);
            if (existing is null) return NotFound("Propiedad no encontrada para actualizar.");
            if (!CanManage(existing)) return Forbid();

            // Un agente no puede transferir la propiedad a otro dueño.
            if (User.IsInRole(UserRoles.Agent))
                dto.OwnerId = existing.OwnerId;

            var result = await _propertyService.UpdatePropertyAsync(dto);
            if (!result) return NotFound("Propiedad no encontrada para actualizar.");
            return NoContent();
        }

        [HttpDelete("{id:long}")]
        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        public async Task<IActionResult> Delete(long id)
        {
            var existing = await _propertyService.GetPropertyByIdAsync(id);
            if (existing is null) return NotFound("Propiedad no encontrada.");
            if (!CanManage(existing)) return Forbid();

            var result = await _propertyService.DeletePropertyAsync(id);
            if (!result) return BadRequest("No se pudo eliminar la propiedad. Revisa si tiene contratos o visitas asociados.");
            return NoContent();
        }

        [HttpGet("filter")]
        [AllowAnonymous]
        public async Task<ActionResult<List<PropertyDto>>> GetFiltered(
            [FromQuery] string? address,
            [FromQuery] string? type,
            [FromQuery] decimal? minPrice,
            [FromQuery] decimal? maxPrice,
            [FromQuery] string? status)
        {
            var properties = await _propertyService.GetFilteredPropertiesAsync(address, type, minPrice, maxPrice, status);
            return Ok(properties);
        }

        private bool TryGetUserId(out Guid userId) =>
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);

        /// <summary>El administrador gestiona todo; el agente, solo las propiedades de las que es dueño.</summary>
        private bool CanManage(PropertyDto property) =>
            User.IsInRole(UserRoles.Admin) ||
            (User.IsInRole(UserRoles.Agent) && TryGetUserId(out var agentId) && property.OwnerId == agentId);

        private static string? Validate(PropertyDto dto)
        {
            var status = PropertyStatuses.Normalize(dto.Status ?? PropertyStatuses.Available);
            if (status is null)
                return "El estado de la propiedad debe ser disponible, mantenimiento u ocupado.";
            dto.Status = status;

            if (string.IsNullOrWhiteSpace(dto.Title) || string.IsNullOrWhiteSpace(dto.Address))
                return "La propiedad requiere título y dirección.";

            if (string.Equals(dto.ListingType, "sale", StringComparison.OrdinalIgnoreCase))
            {
                if (dto.SalePrice is null or <= 0)
                    return "Una propiedad en venta requiere un precio de venta mayor que cero.";
            }
            else if (string.Equals(dto.ListingType, "rent", StringComparison.OrdinalIgnoreCase))
            {
                if (dto.PricePerNight <= 0)
                    return "Una propiedad en alquiler requiere un precio mayor que cero.";
            }
            else
            {
                return "El tipo de publicación debe ser 'rent' o 'sale'.";
            }

            if (dto.Bedrooms < 0 || dto.Bathrooms < 0 || dto.MaxGuests < 0)
                return "Habitaciones, baños y capacidad no pueden ser negativos.";

            return null;
        }
    }
}
