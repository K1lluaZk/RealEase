using RealEase.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using RealEase.Web.Services;
using RealEase.Application.Dtos.Contract;
using RealEase.Domain.Models;
using RealEase.Web.ViewsModels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Net;

namespace RealEase.Web.Controllers
{
    [Authorize]
    public class ContractsController : Controller
    {
        private readonly RealEaseApiClient _api;
        private readonly ILogger<ContractsController> _logger;

        public ContractsController(RealEaseApiClient api, ILogger<ContractsController> logger)
        {
            _api = api;
            _logger = logger;
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent + "," + UserRoles.Client)]
        public async Task<IActionResult> Index(CancellationToken cancellationToken)
        {
            try
            {
                return View(await _api.GetContractsAsync(cancellationToken));
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar contratos desde la API.");
                ViewData["ApiError"] = "No se pudieron cargar los datos. Comprueba que RealEase.API esté activa y que su conexión a la base de datos funcione.";
                return View(new List<ContractDto>());
            }
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteFromApi(long id, CancellationToken cancellationToken)
        {
            try
            {
                await _api.DeleteAsync($"api/Contracts/{id}", cancellationToken);
                TempData["Success"] = "Contrato eliminado.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo eliminar el contrato {ContractId} mediante la API.", id);
                TempData["Error"] = "No se pudo eliminar el contrato. Comprueba si tiene pagos asociados.";
            }

            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateFromApi([FromBody] ContractDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PostAsync<ContractDto, long>("api/Contracts", dto, cancellationToken);
                return Ok();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo crear el contrato mediante la API.");
                return this.ApiError(exception);
            }
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpPut]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateFromApi([FromBody] ContractDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PutAsync("api/Contracts", dto, cancellationToken);
                return NoContent();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo actualizar el contrato {ContractId} mediante la API.", dto.Id);
                return this.ApiError(exception);
            }
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent + "," + UserRoles.Client)]
        public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetContractAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpGet]
        public async Task<IActionResult> Create(CancellationToken cancellationToken)
        {
            var viewModel = new ContractCreateViewModel();
            try
            {
                var options = await _api.GetContractFormOptionsAsync(cancellationToken);
                viewModel = new ContractCreateViewModel
                {
                    Clients = options.Clients,
                    Properties = options.Properties
                };
            }
            catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Unauthorized)
            {
                _logger.LogInformation("La API rechazó la sesión al cargar el formulario de contrato.");
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToAction("Login", "Account", new { returnUrl = Url.Action(nameof(Create), "Contracts") });
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar clientes y propiedades para crear el contrato.");
                ViewData["ApiError"] = "No se pudieron cargar los clientes y propiedades. Comprueba que la API esté activa.";
            }

            return View(viewModel);
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpGet]
        public async Task<IActionResult> Edit(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetContractAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpGet]
        public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetContractAsync(id, cancellationToken);
            return dto == null ? NotFound() : View(ToEntity(dto));
        }

        private static RealEase.Domain.Entities.Contract ToEntity(ContractDto dto) => new()
        {
            Id = dto.Id, ClientId = dto.ClientId, AgentId = dto.AgentId,
            PropertyId = dto.PropertyId, StartDate = dto.StartDate,
            EndDate = dto.EndDate, TotalAmount = dto.TotalAmount, Status = dto.Status
        };
    }
}
