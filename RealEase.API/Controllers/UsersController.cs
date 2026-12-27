using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using RealEase.API.Authentication;
using RealEase.Application.Dtos.User;
using RealEase.Application.Services;
using RealEase.Domain.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealEase.WebAPI.Controllers
{
    [ApiController]
    [Authorize(Roles = UserRoles.Admin)]
    [Route("api/[controller]")]
    public class UsersController : ControllerBase
    {
        private readonly UserService _userService;
        private readonly ITokenValidationCache _tokenCache;
        private readonly ISupabaseAdminAuthService _adminAuth;

        public UsersController(
            UserService userService,
            ITokenValidationCache tokenCache,
            ISupabaseAdminAuthService adminAuth)
        {
            _userService = userService;
            _tokenCache = tokenCache;
            _adminAuth = adminAuth;
        }

        [HttpGet]
        public async Task<ActionResult<List<UserDto>>> GetAll()
        {
            var users = await _userService.GetAllUsersAsync();
            return Ok(users);
        }

        // El parámetro de ruta automáticamente parsea el string a Guid
        [HttpGet("{id:guid}")]
        public async Task<ActionResult<UserDto>> GetById(Guid id)
        {
            var user = await _userService.GetUserByIdAsync(id);
            if (user == null) return NotFound($"Usuario con ID {id} no encontrado.");

            return Ok(user);
        }

        [HttpPost]
        public async Task<ActionResult<Guid>> Create([FromBody] UserDto dto)
        {
            var role = UserRoles.Normalize(dto.Role);
            if (role is null)
                return BadRequest("El rol debe ser cliente, agente o admin.");
            dto.Role = UserRoles.ToStorageRole(role);

            var userId = await _userService.AddUserAsync(dto);
            if (userId == Guid.Empty) return BadRequest("No se pudo crear el usuario.");

            return CreatedAtAction(nameof(GetById), new { id = userId }, userId);
        }

        [HttpPut]
        public async Task<IActionResult> Update([FromBody] UserDto dto)
        {
            var role = UserRoles.Normalize(dto.Role);
            if (role is null)
                return BadRequest("El rol debe ser cliente, agente o admin.");
            dto.Role = UserRoles.ToStorageRole(role);

            var result = await _userService.UpdateUserAsync(dto);
            if (!result) return NotFound($"No se pudo actualizar. Usuario no encontrado.");

            _tokenCache.InvalidateUser(dto.Id);
            return NoContent();
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var result = await _userService.DeleteUserAsync(id);
            if (!result) return NotFound($"No se pudo eliminar. Usuario no encontrado.");

            _tokenCache.InvalidateUser(id);
            return NoContent();
        }

        [HttpPut("{id:guid}/password")]
        public async Task<IActionResult> ChangePassword(
            Guid id,
            [FromBody] ChangeUserPasswordRequest request,
            CancellationToken cancellationToken)
        {
            var user = await _userService.GetUserByIdAsync(id);
            if (user is null)
                return NotFound("Usuario no encontrado.");

            var result = await _adminAuth.UpdateUserPasswordAsync(id, request.NewPassword, cancellationToken);
            if (result.Outcome == AdminAuthOutcome.Success)
            {
                _tokenCache.InvalidateUser(id);
                return NoContent();
            }

            return result.Outcome switch
            {
                AdminAuthOutcome.NotConfigured => StatusCode(StatusCodes.Status503ServiceUnavailable, result.Message),
                AdminAuthOutcome.NotFound => NotFound(result.Message),
                AdminAuthOutcome.BadRequest => BadRequest(result.Message),
                _ => StatusCode(StatusCodes.Status502BadGateway, result.Message)
            };
        }

        [HttpPost("{id:guid}/password-reset")]
        public async Task<IActionResult> SendPasswordReset(Guid id, CancellationToken cancellationToken)
        {
            var user = await _userService.GetUserByIdAsync(id);
            if (user is null)
                return NotFound("Usuario no encontrado.");

            var result = await _adminAuth.SendPasswordResetEmailAsync(user.Email, cancellationToken);
            return result.Outcome switch
            {
                AdminAuthOutcome.Success => Ok(new { message = result.Message }),
                AdminAuthOutcome.BadRequest => BadRequest(result.Message),
                _ => StatusCode(StatusCodes.Status502BadGateway, result.Message)
            };
        }

        [HttpGet("filter")]
        public async Task<ActionResult<List<UserDto>>> GetFiltered(
            [FromQuery] string? name,
            [FromQuery] string? role,
            [FromQuery] bool? isActive)
        {
            var users = await _userService.GetFilteredUsersAsync(name, role, isActive);
            return Ok(users);
        }
    }

    public sealed class ChangeUserPasswordRequest
    {
        [Required(ErrorMessage = "Ingresa la nueva contraseña.")]
        [StringLength(100, MinimumLength = 6, ErrorMessage = "La contraseña debe tener al menos 6 caracteres.")]
        public string NewPassword { get; set; } = string.Empty;
    }
}
