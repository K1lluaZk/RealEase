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
            try
            {
                return View(await _api.GetPaymentsAsync(cancellationToken));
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
                return View(new List<PaymentDto>());
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "La API tardó demasiado al cargar pagos.");
                ViewData["ApiError"] = "La consulta de pagos superó el tiempo de espera. Inténtalo de nuevo en unos segundos.";
                return View(new List<PaymentDto>());
            }
            catch (System.Text.Json.JsonException exception)
            {
                _logger.LogWarning(exception, "La API devolvió una respuesta de pagos inválida.");
                ViewData["ApiError"] = "La API devolvió datos de pagos en un formato inesperado.";
                return View(new List<PaymentDto>());
            }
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
                TempData["Error"] = "No se pudo eliminar el pago.";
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
        public IActionResult Create()
        {
            return View();
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Edit(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetPaymentAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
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
