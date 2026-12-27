using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using System.Diagnostics;
using Npgsql;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using RealEase.Application.Dtos.Supabase;
using RealEase.Application.Services;
using RealEase.Domain.Entities;
using RealEase.Domain.Models;
using RealEase.Domain.Models.Supabase;
using RealEase.Persistence.Context;
using Supabase.Gotrue.Exceptions;

namespace RealEase.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class AuthController(
    IAuthService authService,
    RealEaseDbContext dbContext,
    ILogger<AuthController> logger) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("auth-login")]
    public async Task<ActionResult<LoginResponse>> Login(
        [FromBody] LoginUserRequest request,
        CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        AuthResponse result;
        try
        {
            result = await authService.LoginAsync(request);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (GotrueException exception) when (
            exception.StatusCode is (int)System.Net.HttpStatusCode.BadRequest or (int)System.Net.HttpStatusCode.Unauthorized)
        {
            return Unauthorized();
        }
        catch (Exception exception) when (
            exception is HttpRequestException or OperationCanceledException ||
            exception is GotrueException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(exception, "El servicio de autenticación no respondió.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!Guid.TryParse(result.UserId, out var userId) || string.IsNullOrWhiteSpace(result.AccessToken))
            return Unauthorized();

        timer.Restart();
        RealEase.Domain.Entities.User? user;
        try
        {
            user = await dbContext.Users.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
            logger.LogInformation("Consulta de usuario de acceso completada en {ElapsedMs} ms.", timer.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is NpgsqlException ||
            exception is InvalidOperationException { InnerException: NpgsqlException or TimeoutException })
        {
            logger.LogWarning(exception, "No se pudo consultar el usuario de acceso.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        var role = UserRoles.Normalize(user?.Role);
        if (user is null || !user.IsActive || role is null)
            return Unauthorized();

        if (!TryReadTokenExpiry(result.AccessToken, out var expiresAt) || expiresAt <= DateTimeOffset.UtcNow)
            return Unauthorized();

        return Ok(new LoginResponse(
            result.AccessToken,
            user.Id,
            user.Email,
            $"{user.FirstName} {user.LastName}".Trim(),
            role,
            expiresAt));
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [EnableRateLimiting("auth-login")]
    public async Task<ActionResult<RegisterClientResponse>> Register(
        [FromBody] RegisterClientRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var firstName = request.FirstName.Trim();
        var lastName = request.LastName.Trim();
        var phone = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();

        try
        {
            var exists = await dbContext.Users.AsNoTracking()
                .AnyAsync(candidate => candidate.Email.ToLower() == email, cancellationToken);
            if (exists)
                return Conflict("Ya existe una cuenta registrada con ese correo electrónico.");
        }
        catch (Exception exception) when (exception is NpgsqlException ||
            exception is InvalidOperationException { InnerException: NpgsqlException or TimeoutException })
        {
            logger.LogWarning(exception, "No se pudo verificar si el correo ya existe.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        AuthResponse authResult;
        try
        {
            // El registro público siempre crea cuentas de cliente (guest en BD).
            authResult = await authService.RegisterAsync(new RegisterUserRequest
            {
                Email = email,
                Password = request.Password,
                FullName = $"{firstName} {lastName}".Trim(),
                Phone = phone,
                Role = UserRole.Guest
            });
        }
        catch (GotrueException exception) when (
            exception.StatusCode is (int)System.Net.HttpStatusCode.BadRequest or (int)System.Net.HttpStatusCode.UnprocessableEntity)
        {
            return BadRequest("No se pudo completar el registro. Verifica el correo y usa una contraseña más segura (mínimo 6 caracteres).");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or OperationCanceledException or GotrueException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(exception, "El servicio de registro no respondió.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!Guid.TryParse(authResult.UserId, out var userId))
            return StatusCode(StatusCodes.Status502BadGateway, "No se recibió un identificador de usuario válido.");

        try
        {
            var existingProfile = await dbContext.Users
                .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
            if (existingProfile is null)
            {
                dbContext.Users.Add(new User
                {
                    Id = userId,
                    FirstName = firstName,
                    LastName = lastName,
                    Email = email,
                    PhoneNumber = phone,
                    Role = UserRoles.ToStorageRole(UserRoles.Client),
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                });
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (exception is DbUpdateException or NpgsqlException)
        {
            logger.LogWarning(exception, "No se pudo sincronizar el perfil local tras registrar en Supabase Auth.");
        }

        LoginResponse? session = null;
        if (!string.IsNullOrWhiteSpace(authResult.AccessToken) &&
            TryReadTokenExpiry(authResult.AccessToken, out var expiresAt) &&
            expiresAt > DateTimeOffset.UtcNow)
        {
            session = new LoginResponse(
                authResult.AccessToken,
                userId,
                email,
                $"{firstName} {lastName}".Trim(),
                UserRoles.Client,
                expiresAt);
        }

        return Ok(new RegisterClientResponse(
            RequiresEmailConfirmation: session is null,
            Session: session,
            Message: session is null
                ? "Tu cuenta fue creada. Revisa tu correo para confirmarla y luego inicia sesión."
                : "Cuenta creada con éxito."));
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me(CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized();

        RealEase.Domain.Entities.User? user;
        try
        {
            user = await dbContext.Users.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
        }
        catch (Exception exception) when (exception is NpgsqlException ||
            exception is InvalidOperationException { InnerException: NpgsqlException or TimeoutException })
        {
            logger.LogWarning(exception, "No se pudo consultar el perfil de sesión actual.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var role = UserRoles.Normalize(user?.Role);
        if (user is null || !user.IsActive || role is null)
            return Unauthorized();

        return Ok(new CurrentUserResponse(
            user.Id,
            user.Email,
            $"{user.FirstName} {user.LastName}".Trim(),
            role,
            user.ServiceArea));
    }

    private static bool TryReadTokenExpiry(string accessToken, out DateTimeOffset expiresAt)
    {
        expiresAt = default;
        var parts = accessToken.Split('.');
        if (parts.Length != 3)
            return false;

        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        try
        {
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            if (!document.RootElement.TryGetProperty("exp", out var expiry) ||
                !expiry.TryGetInt64(out var unixSeconds))
                return false;

            expiresAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed record LoginResponse(
    string AccessToken,
    Guid UserId,
    string Email,
    string FullName,
    string Role,
    DateTimeOffset ExpiresAt);

public sealed record CurrentUserResponse(
    Guid UserId,
    string Email,
    string FullName,
    string Role,
    string? ServiceArea);

public sealed class RegisterClientRequest
{
    [Required, StringLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string LastName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = string.Empty;

    [Phone, StringLength(40)]
    public string? PhoneNumber { get; set; }

    [Required, StringLength(100, MinimumLength = 6)]
    public string Password { get; set; } = string.Empty;
}

public sealed record RegisterClientResponse(
    bool RequiresEmailConfirmation,
    LoginResponse? Session,
    string Message);
