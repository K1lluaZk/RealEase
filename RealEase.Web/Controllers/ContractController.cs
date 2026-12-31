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
            var userNames = new Dictionary<Guid, string>();
            try
            {
                var contracts = await _api.GetContractsAsync(cancellationToken);
                await PopulateUserNamesAsync(userNames, cancellationToken);
                ViewData["UserNames"] = userNames;
                return View(contracts);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar contratos desde la API.");
                ViewData["ApiError"] = "No se pudieron cargar los datos. Comprueba que RealEase.API esté activa y que su conexión a la base de datos funcione.";
                ViewData["UserNames"] = userNames;
                return View(new List<ContractDto>());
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
                    if (Guid.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var agentId) && !string.IsNullOrWhiteSpace(User.Identity?.Name))
                        userNames[agentId] = User.Identity.Name;
                }
                else if (Guid.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var clientId) && !string.IsNullOrWhiteSpace(User.Identity?.Name))
                {
                    userNames[clientId] = User.Identity.Name;
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar los nombres de usuario para los contratos.");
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
                TempData["Error"] = string.IsNullOrWhiteSpace(exception.Message)
                    ? "No se pudo eliminar el contrato. Comprueba si tiene pagos asociados."
                    : exception.Message;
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
            if (dto is null)
                return NotFound();

            var balance = await _api.GetContractBalanceAsync(id, cancellationToken)
                ?? ContractBalanceDto.Calculate(dto.Id, dto.TotalAmount, 0m);

            var contractPayments = new List<RealEase.Application.Dtos.Payment.PaymentDto>();
            try
            {
                var allPayments = await _api.GetPaymentsAsync(cancellationToken);
                contractPayments = allPayments
                    .Where(payment => payment.ContractId == id)
                    .OrderByDescending(payment => payment.PaymentDate)
                    .ToList();
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning(exception, "No se pudieron cargar los pagos asociados al contrato {ContractId}.", id);
            }

            return View(new ContractDetailsViewModel
            {
                Contract = dto,
                Balance = balance,
                Payments = contractPayments
            });
        }

        [Authorize(Roles = UserRoles.Client)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Pay(
            long contractId,
            decimal amount,
            string paymentMethod,
            CancellationToken cancellationToken)
        {
            if (contractId <= 0 || amount <= 0 || string.IsNullOrWhiteSpace(paymentMethod))
            {
                TempData["Error"] = "Indica un monto válido y selecciona un método de pago.";
                return RedirectToAction(nameof(Details), new { id = contractId });
            }

            try
            {
                await _api.SubmitClientPaymentAsync(contractId, amount, paymentMethod.Trim(), cancellationToken);
                TempData["Success"] = "Tu pago fue registrado y quedó pendiente de verificación por el agente.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo registrar el pago del cliente para el contrato {ContractId}.", contractId);
                TempData["Error"] = exception.Message;
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "El registro de pago del contrato {ContractId} excedió el tiempo de espera.", contractId);
                TempData["Error"] = "El servicio tardó demasiado. Inténtalo nuevamente.";
            }

            return RedirectToAction(nameof(Details), new { id = contractId });
        }

        [Authorize(Roles = UserRoles.Client)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> InstantRent(
            long propertyId,
            DateTime startDate,
            DateTime endDate,
            bool acceptedTerms,
            string? paymentMethod,
            CancellationToken cancellationToken)
        {
            if (propertyId <= 0)
                return RedirectToAction("Rent", "Home");

            if (!acceptedTerms)
            {
                TempData["Error"] = "Debes aceptar las reglas de la propiedad y los términos de alquiler para reservar.";
                return RedirectToAction("Details", "Properties", new { id = propertyId });
            }

            if (endDate.Date <= startDate.Date)
            {
                TempData["Error"] = "La fecha de salida debe ser posterior a la fecha de entrada.";
                return RedirectToAction("Details", "Properties", new { id = propertyId });
            }

            try
            {
                var result = await _api.InstantRentAsync(propertyId, startDate, endDate, acceptedTerms, paymentMethod, cancellationToken);
                TempData["Success"] = result.PaymentId.HasValue
                    ? "¡Reserva confirmada y pago registrado! Quedó pendiente de verificación por el agente."
                    : "¡Reserva creada! Ahora puedes completar tu pago desde el detalle.";
                return RedirectToAction(nameof(Details), new { id = result.ContractId });
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo completar la reserva rápida para la propiedad {PropertyId}.", propertyId);
                TempData["Error"] = string.IsNullOrWhiteSpace(exception.Message)
                    ? "No se pudo completar la reserva en este momento."
                    : exception.Message;
                return RedirectToAction("Details", "Properties", new { id = propertyId });
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "La reserva rápida para la propiedad {PropertyId} excedió el tiempo de espera.", propertyId);
                TempData["Error"] = "El servicio tardó demasiado. Inténtalo nuevamente.";
                return RedirectToAction("Details", "Properties", new { id = propertyId });
            }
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
                await _api.CancelContractAsync(id, cancellationToken);
                TempData["Success"] = "Reserva/contrato cancelado correctamente. Las fechas quedaron libres.";
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo cancelar el contrato {ContractId}.", id);
                TempData["Error"] = string.IsNullOrWhiteSpace(exception.Message)
                    ? "No se pudo cancelar la reserva."
                    : exception.Message;
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "La cancelación del contrato {ContractId} excedió el tiempo de espera.", id);
                TempData["Error"] = "El servicio tardó demasiado. Inténtalo nuevamente.";
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
        [HttpGet]
        public async Task<IActionResult> Create(Guid? clientId = null, long? propertyId = null, CancellationToken cancellationToken = default)
        {
            var viewModel = new ContractCreateViewModel
            {
                SelectedClientId = clientId,
                SelectedPropertyId = propertyId
            };
            try
            {
                var options = await _api.GetContractFormOptionsAsync(cancellationToken);
                viewModel = new ContractCreateViewModel
                {
                    Clients = options.Clients,
                    Properties = options.Properties,
                    SelectedClientId = clientId,
                    SelectedPropertyId = propertyId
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
            if (dto is null)
                return NotFound();

            var userNames = new Dictionary<Guid, string>();
            await PopulateUserNamesAsync(userNames, cancellationToken);
            ViewData["ClientName"] = dto.ClientId != Guid.Empty && userNames.TryGetValue(dto.ClientId, out var cName)
                ? cName
                : (dto.ClientId == Guid.Empty ? "Sin cliente" : $"Cliente #{dto.ClientId.ToString()[..8]}");
            ViewData["AgentName"] = dto.AgentId.HasValue && userNames.TryGetValue(dto.AgentId.Value, out var aName)
                ? aName
                : (dto.AgentId.HasValue ? $"Agente #{dto.AgentId.Value.ToString()[..8]}" : "Sin agente asignado");

            ViewData["ContractType"] = ContractTypes.Normalize(dto.ContractType);
            ViewData["PropertyTitle"] = dto.PropertyTitle;
            ViewData["PropertyUnitPrice"] = dto.PropertyUnitPrice;
            return View(ToEntity(dto));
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
