using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEase.Application.Dtos.AgentInquiry;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Property;
using RealEase.Application.Dtos.Visit;
using RealEase.Domain.Models;
using RealEase.Web.Models;
using RealEase.Web.Services;
using RealEase.Web.ViewsModels;

namespace RealEase.Web.Controllers
{
    [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
    public class AgentController : Controller
    {
        private readonly RealEaseApiClient _api;
        private readonly ILogger<AgentController> _logger;

        public AgentController(
            RealEaseApiClient api,
            ILogger<AgentController> logger)
        {
            _api = api;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> Dashboard(CancellationToken cancellationToken)
        {
            var isAdmin = User.IsInRole(UserRoles.Admin);
            if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId) && !isAdmin)
                return Forbid();

            CurrentUserModel? agentProfile = null;
            try
            {
                agentProfile = await _api.GetCurrentUserAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudo obtener el perfil del agente desde la API.");
            }

            // La API devuelve solo las solicitudes del agente (o todas si es administrador).
            List<AgentInquiryDetailsDto> inquiries = new();
            try
            {
                inquiries = await _api.GetInquiriesAsync(cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudieron obtener solicitudes para el dashboard de agente.");
            }

            // Fetch API resources safely
            List<VisitDto> allVisits = new();
            List<ContractDto> allContracts = new();
            List<PropertyDto> allProperties = new();

            try
            {
                allVisits = await _api.GetVisitsAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudieron obtener visitas para el dashboard de agente.");
            }

            try
            {
                allContracts = await _api.GetContractsAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudieron obtener contratos para el dashboard de agente.");
            }

            try
            {
                allProperties = isAdmin
                    ? await _api.GetPropertiesAsync(cancellationToken)
                    : await _api.GetAgentPropertiesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudieron obtener propiedades para el dashboard de agente.");
            }

            // Filter contracts for this agent if not admin
            var agentContracts = isAdmin
                ? allContracts
                : allContracts.Where(c => c.AgentId == agentId).ToList();

            var pendingInquiries = inquiries.Count(i => string.Equals(i.Status, "pending", StringComparison.OrdinalIgnoreCase));
            var upcomingVisits = allVisits
                .Where(v => v.VisitDate >= DateTime.UtcNow && !string.Equals(v.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
                .OrderBy(v => v.VisitDate)
                .Take(5)
                .ToList();

            var activeContracts = agentContracts
                .Where(c => string.Equals(c.Status, "active", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Status, "signed", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var totalVolume = agentContracts.Sum(c => c.TotalAmount);

            var viewModel = new AgentDashboardViewModel
            {
                AgentName = !string.IsNullOrWhiteSpace(agentProfile?.FullName) ? agentProfile.FullName : (User.Identity?.Name ?? "Agente Inmobiliario"),
                AgentEmail = !string.IsNullOrWhiteSpace(agentProfile?.Email) ? agentProfile.Email : (User.FindFirstValue(ClaimTypes.Email) ?? string.Empty),
                ServiceArea = !string.IsNullOrWhiteSpace(agentProfile?.ServiceArea) ? agentProfile.ServiceArea : "República Dominicana",
                PendingInquiriesCount = pendingInquiries,
                UpcomingVisitsCount = upcomingVisits.Count,
                ActiveContractsCount = activeContracts.Count,
                TotalVolume = totalVolume,
                RecentInquiries = inquiries.Take(6).ToList(),
                UpcomingVisits = upcomingVisits,
                RecentContracts = agentContracts.OrderByDescending(c => c.StartDate).Take(5).ToList(),
                ManagedProperties = allProperties.Take(6).ToList()
            };

            return View(viewModel);
        }

        [HttpGet]
        public async Task<IActionResult> Inquiries(string? status, CancellationToken cancellationToken)
        {
            var inquiries = new List<AgentInquiryDetailsDto>();
            try
            {
                inquiries = await _api.GetInquiriesAsync(status, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudieron obtener las solicitudes del agente.");
                TempData["Error"] = "No se pudieron cargar las solicitudes. Inténtalo de nuevo más tarde.";
            }

            ViewData["CurrentStatus"] = InquiryStatuses.Normalize(status) ?? "all";
            return View(inquiries);
        }

        [HttpGet]
        public async Task<IActionResult> Visits(CancellationToken cancellationToken)
        {
            var isAdmin = User.IsInRole(UserRoles.Admin);

            List<VisitDto> allVisits = new();
            Dictionary<long, PropertyDto> propertyMap = new();
            try
            {
                allVisits = await _api.GetVisitsAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudieron obtener visitas para la agenda del agente.");
            }

            try
            {
                var properties = isAdmin
                    ? await _api.GetPropertiesAsync(cancellationToken)
                    : await _api.GetAgentPropertiesAsync(cancellationToken);
                propertyMap = properties.ToDictionary(p => p.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudieron obtener propiedades para enriquecer la agenda de visitas.");
            }

            var now = DateTime.UtcNow;
            var upcoming = allVisits
                .Where(v => v.VisitDate >= now &&
                            !string.Equals(v.Status, VisitStatuses.Cancelled, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(v.Status, VisitStatuses.Completed, StringComparison.OrdinalIgnoreCase))
                .OrderBy(v => v.VisitDate)
                .ToList();

            var past = allVisits
                .Where(v => v.VisitDate < now ||
                            string.Equals(v.Status, VisitStatuses.Cancelled, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(v.Status, VisitStatuses.Completed, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v => v.VisitDate)
                .ToList();

            var userNames = new Dictionary<Guid, string>();
            try
            {
                foreach (var client in await _api.GetContractClientsAsync(cancellationToken))
                    userNames[client.Id] = !string.IsNullOrWhiteSpace(client.FullName) ? client.FullName : client.Email;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudieron obtener nombres de clientes para la agenda de visitas.");
            }

            ViewData["UpcomingVisits"] = upcoming;
            ViewData["PastVisits"] = past;
            ViewData["TotalCount"] = allVisits.Count;
            ViewData["UpcomingCount"] = upcoming.Count;
            ViewData["PropertyMap"] = propertyMap;
            ViewData["UserNames"] = userNames;

            return View(allVisits);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateVisitStatus(
            long id,
            string status,
            CancellationToken cancellationToken)
        {
            var normalizedStatus = VisitStatuses.Normalize(status);
            if (normalizedStatus is null)
            {
                TempData["Error"] = "Estado de visita no válido.";
                return RedirectToAction(nameof(Visits));
            }

            try
            {
                var existing = await _api.GetVisitAsync(id, cancellationToken);
                if (existing is null)
                {
                    TempData["Error"] = "No se encontró la visita.";
                    return RedirectToAction(nameof(Visits));
                }

                existing.Status = normalizedStatus;
                await _api.PutAsync("api/Visits", existing, cancellationToken);
                TempData["Success"] = normalizedStatus switch
                {
                    VisitStatuses.Confirmed => "Visita confirmada correctamente.",
                    VisitStatuses.Completed => "Visita marcada como completada. Ya puedes crear el contrato.",
                    VisitStatuses.Cancelled => "Visita cancelada.",
                    _ => "Estado de visita actualizado."
                };
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "No se pudo actualizar la visita {VisitId}.", id);
                TempData["Error"] = string.IsNullOrWhiteSpace(ex.Message)
                    ? "No se pudo actualizar el estado de la visita."
                    : ex.Message;
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "La actualización de la visita {VisitId} excedió el tiempo de espera.", id);
                TempData["Error"] = "El servicio tardó demasiado. Inténtalo de nuevo.";
            }

            return RedirectToAction(nameof(Visits));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateInquiryStatus(
            long id,
            string status,
            string? returnUrl,
            CancellationToken cancellationToken)
        {
            // Solo se redirige a rutas de esta misma aplicación.
            var destination = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? returnUrl
                : Url.Action(nameof(Dashboard))!;

            var normalizedStatus = InquiryStatuses.Normalize(status);
            if (normalizedStatus is null)
            {
                TempData["Error"] = "Estado de solicitud no válido.";
                return LocalRedirect(destination);
            }

            try
            {
                // La API comprueba que la solicitud pertenezca al agente que la modifica.
                await _api.UpdateInquiryStatusAsync(id, normalizedStatus, cancellationToken);
                TempData["Success"] = "El estado de la solicitud fue actualizado.";
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                TempData["Error"] = "No se encontró la solicitud.";
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                TempData["Error"] = "No tienes permiso para modificar esa solicitud.";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "No se pudo actualizar la solicitud {InquiryId}.", id);
                TempData["Error"] = "No fue posible actualizar la solicitud. Inténtalo más tarde.";
            }

            return LocalRedirect(destination);
        }
    }
}
