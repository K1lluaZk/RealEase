using RealEase.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using RealEase.Domain.Models;
using RealEase.Web.Services;
using RealEase.Application.Dtos.Visit;

namespace RealEase.Web.Controllers
{
    [Authorize]
    public class VisitsController : Controller
    {
        private readonly RealEaseApiClient _api;
        private readonly ILogger<VisitsController> _logger;

        public VisitsController(RealEaseApiClient api, ILogger<VisitsController> logger)
        {
            _api = api;
            _logger = logger;
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent + "," + UserRoles.Client)]
        public async Task<IActionResult> Index(CancellationToken cancellationToken)
        {
            var propertyTitles = new Dictionary<long, string>();
            try
            {
                var visits = await _api.GetVisitsAsync(cancellationToken);
                try
                {
                    var properties = User.IsInRole(UserRoles.Admin)
                        ? await _api.GetPropertiesAsync(cancellationToken)
                        : User.IsInRole(UserRoles.Agent)
                            ? await _api.GetAgentPropertiesAsync(cancellationToken)
                            : await _api.GetPublicPropertiesAsync(cancellationToken);
                    foreach (var p in properties)
                        propertyTitles[p.Id] = p.Title;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    _logger.LogWarning(ex, "No se pudieron cargar los títulos de propiedades para las visitas.");
                }
                ViewData["PropertyTitles"] = propertyTitles;
                return View(visits);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar visitas desde la API.");
                ViewData["ApiError"] = "No se pudieron cargar los datos. Comprueba que RealEase.API esté activa y que su conexión a la base de datos funcione.";
                ViewData["PropertyTitles"] = propertyTitles;
                return View(new List<VisitDto>());
            }
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteFromApi(long id, CancellationToken cancellationToken)
        {
            try
            {
                await _api.DeleteAsync($"api/Visits/{id}", cancellationToken);
                TempData["Success"] = "Visita eliminada.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo eliminar la visita {VisitId} mediante la API.", id);
                TempData["Error"] = "No se pudo eliminar la visita.";
            }

            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = UserRoles.Client)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(long id, CancellationToken cancellationToken)
        {
            if (id <= 0)
                return RedirectToAction(nameof(Index));

            try
            {
                await _api.CancelVisitAsync(id, cancellationToken);
                TempData["Success"] = "Visita cancelada correctamente.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo cancelar la visita {VisitId}.", id);
                TempData["Error"] = string.IsNullOrWhiteSpace(exception.Message)
                    ? "No se pudo cancelar la visita."
                    : exception.Message;
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "La cancelación de la visita {VisitId} excedió el tiempo de espera.", id);
                TempData["Error"] = "El servicio tardó demasiado. Inténtalo nuevamente.";
            }

            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = UserRoles.Client)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateFromApi([FromBody] VisitDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PostAsync<VisitDto, long>("api/Visits", dto, cancellationToken);
                return Ok();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo crear la visita mediante la API.");
                return this.ApiError(exception);
            }
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpPut]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateFromApi([FromBody] VisitDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PutAsync("api/Visits", dto, cancellationToken);
                return NoContent();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo actualizar la visita {VisitId} mediante la API.", dto.Id);
                return this.ApiError(exception);
            }
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent + "," + UserRoles.Client)]
        public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetVisitAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
        }

        [Authorize(Roles = UserRoles.Client)]
        [HttpGet]
        public async Task<IActionResult> Create(long propertyId, CancellationToken cancellationToken)
        {
            if (propertyId <= 0)
                return BadRequest();

            var property = await _api.GetPropertyAsync(propertyId, cancellationToken);
            if (property is null)
                return NotFound();
            if (PropertyStatuses.Normalize(property.Status) == PropertyStatuses.Sold)
            {
                TempData["Error"] = "Esta propiedad ya fue vendida y no admite visitas.";
                return RedirectToAction("Details", "Properties", new { id = propertyId });
            }

            ViewData["PropertyTitle"] = property.Title;
            ViewData["ListingType"] = property.ListingType;
            try
            {
                ViewData["BookedDates"] = await _api.GetBookedDatesAsync(propertyId, cancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar las fechas ocupadas para la propiedad {PropertyId}.", propertyId);
                ViewData["BookedDates"] = new List<RealEase.Application.Dtos.Contract.BookedDateRangeDto>();
            }
            return View(new RealEase.Domain.Entities.Visit
            {
                PropertyId = propertyId,
                UserId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!)
            });
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpGet]
        public async Task<IActionResult> Edit(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetVisitAsync(id, cancellationToken);
            if (dto == null)
                return NotFound();

            try
            {
                var property = await _api.GetPropertyAsync(dto.PropertyId, cancellationToken);
                ViewData["PropertyTitle"] = property?.Title ?? $"Propiedad #{dto.PropertyId}";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudo cargar el título de la propiedad {PropertyId} para editar la visita.", dto.PropertyId);
                ViewData["PropertyTitle"] = $"Propiedad #{dto.PropertyId}";
            }

            try
            {
                var clients = await _api.GetContractClientsAsync(cancellationToken);
                var match = clients.FirstOrDefault(c => c.Id == dto.UserId);
                ViewData["ClientName"] = match is not null
                    ? (!string.IsNullOrWhiteSpace(match.FullName) ? match.FullName : match.Email)
                    : $"Cliente #{dto.UserId.ToString()[..8]}";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudo cargar el nombre del cliente para editar la visita.");
                ViewData["ClientName"] = $"Cliente #{dto.UserId.ToString()[..8]}";
            }

            return View(ToEntity(dto));
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetVisitAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
        }

        private static RealEase.Domain.Entities.Visit ToEntity(VisitDto dto) => new()
        {
            Id = dto.Id, PropertyId = dto.PropertyId, UserId = dto.UserId,
            VisitDate = dto.VisitDate, Status = dto.Status, Notes = dto.Notes,
            CreatedAt = dto.CreatedAt, UpdatedAt = dto.UpdatedAt
        };

    }
}
