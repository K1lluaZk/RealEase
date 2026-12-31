using RealEase.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using RealEase.Domain.Models;
using RealEase.Web.Services;
using RealEase.Application.Dtos.Property;

namespace RealEase.Web.Controllers
{
    // Administradores gestionan todas las propiedades; agentes, solo las suyas (la API lo valida).
    [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
    public class PropertiesController : Controller
    {
        private readonly RealEaseApiClient _api;
        private readonly ILogger<PropertiesController> _logger;

        public PropertiesController(RealEaseApiClient api, ILogger<PropertiesController> logger)
        {
            _api = api;
            _logger = logger;
        }

        public async Task<IActionResult> Index(CancellationToken cancellationToken)
        {
            try
            {
                return View(User.IsInRole(UserRoles.Admin)
                    ? await _api.GetPropertiesAsync(cancellationToken)
                    : await _api.GetAgentPropertiesAsync(cancellationToken));
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar propiedades desde la API.");
                ViewData["ApiError"] = "No se pudieron cargar los datos. Comprueba que RealEase.API esté activa y que su conexión a la base de datos funcione.";
                return View(new List<PropertyDto>());
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(5 * 1024 * 1024 + 65536)]
        public async Task<IActionResult> UploadImage(IFormFile file, CancellationToken cancellationToken)
        {
            if (file is null || file.Length <= 0)
                return BadRequest("Selecciona una imagen válida.");

            try
            {
                await using var stream = file.OpenReadStream();
                using var content = new MultipartFormDataContent();
                using var fileContent = new StreamContent(stream);
                fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(file.ContentType);
                content.Add(fileContent, "file", file.FileName);

                var result = await _api.UploadPropertyImageAsync(content, cancellationToken);
                return Ok(result);
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo subir la imagen de la propiedad.");
                return this.ApiError(exception);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteFromApi(long id, CancellationToken cancellationToken)
        {
            try
            {
                await _api.DeleteAsync($"api/Properties/{id}", cancellationToken);
                TempData["Success"] = "Propiedad eliminada.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo eliminar la propiedad {PropertyId} mediante la API.", id);
                TempData["Error"] = exception.StatusCode == System.Net.HttpStatusCode.Forbidden
                    ? "Solo puedes eliminar tus propias propiedades."
                    : "No se pudo eliminar la propiedad. Revisa si tiene contratos o visitas asociados.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateFromApi([FromBody] PropertyDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PostAsync<PropertyDto, long>("api/Properties", dto, cancellationToken);
                return Ok();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo crear la propiedad mediante la API.");
                return this.ApiError(exception);
            }
        }

        [HttpPut]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateFromApi([FromBody] PropertyDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PutAsync("api/Properties", dto, cancellationToken);
                return NoContent();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo actualizar la propiedad {PropertyId} mediante la API.", dto.Id);
                return this.ApiError(exception);
            }
        }

        [AllowAnonymous]
        public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetPropertyAsync(id, cancellationToken);
            if (dto == null)
                return NotFound();

            try
            {
                ViewData["BookedDates"] = await _api.GetBookedDatesAsync(id, cancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar las fechas ocupadas para la propiedad {PropertyId}.", id);
                ViewData["BookedDates"] = new List<RealEase.Application.Dtos.Contract.BookedDateRangeDto>();
            }

            return View(ToEntity(dto));
        }

        [HttpGet]
        public async Task<IActionResult> Create(CancellationToken cancellationToken)
        {
            await PopulateAgentsIfAdminAsync(cancellationToken);
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> Edit(long id, CancellationToken cancellationToken)
        {
            try
            {
                var dto = await _api.GetManagedPropertyAsync(id, cancellationToken);
                if (dto == null)
                    return NotFound();

                await PopulateAgentsIfAdminAsync(cancellationToken);
                return View(ToEntity(dto));
            }
            catch (HttpRequestException exception) when (exception.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                return Forbid();
            }
        }

        private async Task PopulateAgentsIfAdminAsync(CancellationToken cancellationToken)
        {
            if (!User.IsInRole(UserRoles.Admin))
                return;

            try
            {
                var users = await _api.GetUsersAsync(cancellationToken);
                var agents = users
                    .Where(u => u.IsActive && UserRoles.Normalize(u.Role) == UserRoles.Agent)
                    .OrderBy(u => u.FirstName)
                    .ThenBy(u => u.LastName)
                    .ToList();
                ViewData["Agents"] = agents;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar los agentes disponibles para asignar la propiedad.");
                ViewData["Agents"] = new List<RealEase.Application.Dtos.User.UserDto>();
            }
        }

        [HttpGet]
        public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
        {
            try
            {
                var dto = await _api.GetManagedPropertyAsync(id, cancellationToken);
                return dto == null ? NotFound() : View(ToEntity(dto));
            }
            catch (HttpRequestException exception) when (exception.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                return Forbid();
            }
        }


        private static RealEase.Domain.Entities.Property ToEntity(PropertyDto dto) => new()
        {
            Id = dto.Id, Title = dto.Title, Description = dto.Description,
            Address = dto.Address, City = dto.City, ListingType = dto.ListingType,
            PricePerNight = dto.PricePerNight, SalePrice = dto.SalePrice,
            PropertyType = dto.PropertyType, Status = dto.Status, OwnerId = dto.OwnerId,
            Images = dto.Images, Bedrooms = dto.Bedrooms, Bathrooms = dto.Bathrooms,
            MaxGuests = dto.MaxGuests, CreatedAt = dto.CreatedAt, UpdatedAt = dto.UpdatedAt
        };
    }
}
