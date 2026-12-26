using RealEase.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using RealEase.Domain.Models;
using RealEase.Application.Dtos.User;
using RealEase.Web.Services;
using System;
using System.Text;

namespace RealEase.Web.Controllers
{
    [Authorize(Roles = UserRoles.Admin)]
    public class UsersController : Controller
    {
        private readonly RealEaseApiClient _api;
        private readonly ILogger<UsersController> _logger;

        public UsersController(RealEaseApiClient api, ILogger<UsersController> logger)
        {
            _api = api;
            _logger = logger;
        }

        public IActionResult Index()
        {
            return View();
        }

        public async Task<IActionResult> Details(Guid id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetUserAsync(id, cancellationToken);
            if (dto == null)
                return NotFound();

            ViewData["EmailConfirmed"] = dto.EmailConfirmed;
            ViewData["LastSignInAt"] = dto.LastSignInAt;
            return View(ToEntity(dto));
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetUserAsync(id, cancellationToken);
            if (dto == null)
                return NotFound();

            var user = ToEntity(dto);
            user.Role = UserRoles.Normalize(user.Role) ?? user.Role;
            ViewData["EmailConfirmed"] = dto.EmailConfirmed;
            ViewData["LastSignInAt"] = dto.LastSignInAt;
            return View(user);
        }

        [HttpGet]
        public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
        {
            var dto = await _api.GetUserAsync(id, cancellationToken);
            if (dto == null)
                return NotFound();

            return View(ToEntity(dto));
        }

        [HttpGet]
        public async Task<IActionResult> ListFromApi(CancellationToken cancellationToken)
        {
            try
            {
                return Json(await _api.GetAsync<List<UserDto>>("api/Users", cancellationToken));
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo cargar la lista de usuarios mediante la API.");
                return this.ApiError(exception);
            }
        }

        [HttpGet]
        public async Task<IActionResult> FilterFromApi(
            string? name,
            string? role,
            bool? isActive,
            CancellationToken cancellationToken)
        {
            var query = new StringBuilder("api/Users/filter");
            var values = new List<string>();
            if (!string.IsNullOrWhiteSpace(name))
                values.Add($"name={Uri.EscapeDataString(name)}");
            if (!string.IsNullOrWhiteSpace(role))
                values.Add($"role={Uri.EscapeDataString(role)}");
            if (isActive.HasValue)
                values.Add($"isActive={isActive.Value.ToString().ToLowerInvariant()}");
            if (values.Count > 0)
                query.Append('?').AppendJoin('&', values);

            try
            {
                return Json(await _api.GetAsync<List<UserDto>>(query.ToString(), cancellationToken));
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo filtrar la lista de usuarios mediante la API.");
                return this.ApiError(exception);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateFromApi([FromBody] UserDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PostAsync<UserDto, Guid>("api/Users", dto, cancellationToken);
                return Ok();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo crear el perfil de usuario mediante la API.");
                return this.ApiError(exception);
            }
        }

        [HttpPut]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateFromApi([FromBody] UserDto dto, CancellationToken cancellationToken)
        {
            try
            {
                await _api.PutAsync("api/Users", dto, cancellationToken);
                return NoContent();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo actualizar el perfil {UserId} mediante la API.", dto.Id);
                return this.ApiError(exception);
            }
        }

        [HttpPut]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePasswordFromApi(
            [FromBody] ChangePasswordWebRequest dto,
            CancellationToken cancellationToken)
        {
            if (dto.UserId == Guid.Empty)
                return BadRequest("Identificador de usuario inválido.");

            if (string.IsNullOrWhiteSpace(dto.NewPassword) || dto.NewPassword.Length < 6)
                return BadRequest("La nueva contraseña debe tener al menos 6 caracteres.");

            try
            {
                await _api.ChangeUserPasswordAsync(dto.UserId, dto.NewPassword, cancellationToken);
                return NoContent();
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo cambiar la contraseña del usuario {UserId} mediante la API.", dto.UserId);
                return this.ApiError(exception);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendPasswordResetFromApi(Guid id, CancellationToken cancellationToken)
        {
            if (id == Guid.Empty)
                return BadRequest("Identificador de usuario inválido.");

            try
            {
                await _api.SendPasswordResetAsync(id, cancellationToken);
                return Ok(new { message = "Se envió un correo de recuperación de contraseña al usuario." });
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo enviar el correo de recuperación para el usuario {UserId}.", id);
                return this.ApiError(exception);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteFromApi(Guid id, CancellationToken cancellationToken)
        {
            try
            {
                await _api.DeleteAsync($"api/Users/{id}", cancellationToken);
                if (IsAjaxRequest())
                    return Ok();

                TempData["Success"] = "Usuario eliminado.";
                return RedirectToAction(nameof(Index));
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "No se pudo eliminar el perfil {UserId} mediante la API.", id);
                if (IsAjaxRequest())
                    return this.ApiError(exception);

                TempData["Error"] = "No se pudo eliminar el usuario. Revisa si tiene contratos, visitas o pagos asociados.";
                return RedirectToAction(nameof(Index));
            }
        }

        private bool IsAjaxRequest() =>
            string.Equals(Request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

        private static RealEase.Domain.Entities.User ToEntity(UserDto dto) => new()
        {
            Id = dto.Id,
            FirstName = dto.FirstName,
            LastName = dto.LastName,
            Email = dto.Email,
            PhoneNumber = dto.PhoneNumber,
            ServiceArea = dto.ServiceArea,
            Role = dto.Role,
            IsActive = dto.IsActive,
            CreatedAt = dto.CreatedAt
        };
    }

    public sealed class ChangePasswordWebRequest
    {
        public Guid UserId { get; set; }
        public string NewPassword { get; set; } = string.Empty;
    }
}
