using RealEase.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using RealEase.Web.Services;
using RealEase.Application.Dtos.Payment;
using RealEase.Domain.Models;

namespace RealEase.Web.Controllers
{
    [Authorize]
    public class PaymentsController : Controller
    {
        private readonly RealEaseApiClient _api;
        private readonly ILogger<PaymentsController> _logger;

        public PaymentsController(RealEaseApiClient api, ILogger<PaymentsController> logger)
        {
            _api = api;
            _logger = logger;
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent + "," + UserRoles.Client)]
        public async Task<IActionResult> Index(CancellationToken cancellationToken)
        {
            var userNames = new Dictionary<Guid, string>();
            try
            {
                var payments = await _api.GetPaymentsAsync(cancellationToken);
                await PopulateUserNamesAsync(userNames, cancellationToken);
                ViewData["UserNames"] = userNames;
                return View(payments);
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudieron cargar pagos desde la API.");
                ViewData["ApiError"] = exception.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized => "La sesión de acceso a pagos expiró. Cierra sesión y vuelve a entrar.",
                    System.Net.HttpStatusCode.Forbidden => "Tu cuenta no tiene permiso para consultar estos pagos.",
                    { } statusCode when (int)statusCode >= 500 => $"La API de RealEase respondió con un error ({(int)statusCode}). Revisa la conexión de la API con la base de datos.",
                    _ => "No se pudo conectar con la API de RealEase. Comprueba que esté activa y que Api:BaseUrl apunte a ella."
                };
                ViewData["UserNames"] = userNames;
                return View(new List<PaymentDto>());
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "La API tardó demasiado al cargar pagos.");
                ViewData["ApiError"] = "La consulta de pagos superó el tiempo de espera. Inténtalo de nuevo en unos segundos.";
                ViewData["UserNames"] = userNames;
                return View(new List<PaymentDto>());
            }
            catch (System.Text.Json.JsonException exception)
            {
                _logger.LogWarning(exception, "La API devolvió una respuesta de pagos inválida.");
                ViewData["ApiError"] = "La API devolvió datos de pagos en un formato inesperado.";
                ViewData["UserNames"] = userNames;
                return View(new List<PaymentDto>());
            }
        }

        private async Task PopulateUserNamesAsync(Dictionary<Guid, string> userNames, CancellationToken cancellationToken)
        {
            try
            {
                if (User.IsInRole(UserRoles.Admin))
                {
                    foreach (var user in await _api.GetUsersAsync(cancellationToken))
                    {
                        var fullName = $"{user.FirstName} {user.LastName}".Trim();
                        userNames[user.Id] = !string.IsNullOrWhiteSpace(fullName) ? fullName : (user.Email ?? user.Id.ToString()[..8]);
                    }
                }
                else if (User.IsInRole(UserRoles.Agent))
                {
                    foreach (var client in await _api.GetContractClientsAsync(cancellationToken))
                        userNames[client.Id] = !string.IsNullOrWhiteSpace(client.FullName) ? client.FullName : client.Email;
                }
                else if (Guid.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var clientId) && !string.IsNullOrWhiteSpace(User.Identity?.Name))
                {
                    userNames[clientId] = User.Identity.Name;
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar los nombres de usuario para los pagos.");
            }
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Verify(
            long id,
            string status,
            string? returnUrl,
            CancellationToken cancellationToken)
        {
            var destination = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? returnUrl
                : Url.Action(nameof(Index))!;

            var normalized = PaymentStatuses.Normalize(status);
            if (normalized is not (PaymentStatuses.Completed or PaymentStatuses.Failed))
            {
                TempData["Error"] = "Acción de verificación de pago no válida.";
                return LocalRedirect(destination);
            }

            try
            {
                await _api.VerifyPaymentAsync(id, normalized, cancellationToken);
                TempData["Success"] = normalized == PaymentStatuses.Completed
                    ? "Pago confirmado correctamente. Ya puedes aprobar o activar el contrato."
                    : "Pago marcado como rechazado.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo verificar el pago {PaymentId}.", id);
                TempData["Error"] = exception.Message;
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "La verificación del pago {PaymentId} excedió el tiempo de espera.", id);
                TempData["Error"] = "El servicio tardó demasiado. Inténtalo de nuevo.";
            }

            return LocalRedirect(destination);
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteFromApi(long id, CancellationToken cancellationToken)
        {
            try
            {
                await _api.DeleteAsync($"api/Payments/{id}", cancellationToken);
                TempData["Success"] = "Pago eliminado.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo eliminar el pago {PaymentId} mediante la API.", id);
                TempData["Error"] = string.IsNullOrWhiteSpace(exception.Message)
                    ? "No se pudo eliminar el pago."
                    : exception.Message;
            }

            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateFromApi([FromBody] PaymentDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PostAsync<PaymentDto, long>("api/Payments", dto, cancellationToken);
                return Ok();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo registrar el pago mediante la API.");
                return this.ApiError(exception);
            }
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpPut]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateFromApi([FromBody] PaymentDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PutAsync("api/Payments", dto, cancellationToken);
                return NoContent();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo actualizar el pago {PaymentId} mediante la API.", dto.Id);
                return this.ApiError(exception);
            }
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent + "," + UserRoles.Client)]
        public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetPaymentAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Create(CancellationToken cancellationToken)
        {
            await PopulatePaymentFormOptionsAsync(cancellationToken);
            return View();
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Edit(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetPaymentAsync(id, cancellationToken);
            if (dto == null)
                return NotFound();

            await PopulatePaymentFormOptionsAsync(cancellationToken);
            return View(ToEntity(dto));
        }

        private async Task PopulatePaymentFormOptionsAsync(CancellationToken cancellationToken)
        {
            try
            {
                var users = await _api.GetUsersAsync(cancellationToken);
                ViewData["Clients"] = users
                    .Where(u => u.IsActive && UserRoles.Normalize(u.Role) == UserRoles.Client)
                    .OrderBy(u => u.FirstName)
                    .ThenBy(u => u.LastName)
                    .ToList();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudieron cargar clientes para el formulario de pago.");
                ViewData["Clients"] = new List<RealEase.Application.Dtos.User.UserDto>();
            }

            try
            {
                var contracts = await _api.GetContractsAsync(cancellationToken);
                ViewData["Contracts"] = contracts.OrderByDescending(c => c.Id).ToList();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(ex, "No se pudieron cargar contratos para el formulario de pago.");
                ViewData["Contracts"] = new List<RealEase.Application.Dtos.Contract.ContractDto>();
            }
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetPaymentAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
        }

        private static RealEase.Domain.Entities.Payment ToEntity(PaymentDto dto) => new()
        {
            Id = dto.Id, ContractId = dto.ContractId, TenantId = dto.TenantId,
            PaymentDate = dto.PaymentDate, Amount = dto.Amount,
            PaymentMethod = dto.PaymentMethod, Status = dto.Status
        };
    }
}
