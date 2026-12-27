using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace RealEase.API.Authentication;

public enum AdminAuthOutcome
{
    Success,
    NotConfigured,
    BadRequest,
    NotFound,
    Failed
}

public sealed record AdminAuthResult(AdminAuthOutcome Outcome, string Message);

public interface ISupabaseAdminAuthService
{
    Task<AdminAuthResult> UpdateUserPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken = default);
    Task<AdminAuthResult> SendPasswordResetEmailAsync(string email, CancellationToken cancellationToken = default);
}

public sealed class SupabaseAdminAuthService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<SupabaseAdminAuthService> logger) : ISupabaseAdminAuthService
{
    public async Task<AdminAuthResult> UpdateUserPasswordAsync(
        Guid userId,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var serviceRoleKey = configuration["Supabase:ServiceRoleKey"];
        if (string.IsNullOrWhiteSpace(serviceRoleKey))
        {
            return new AdminAuthResult(
                AdminAuthOutcome.NotConfigured,
                "Para cambiar contraseñas directamente configura Supabase:ServiceRoleKey en User Secrets o variables de entorno (Supabase__ServiceRoleKey). Mientras tanto puedes usar 'Enviar correo de recuperación'.");
        }

        try
        {
            var client = httpClientFactory.CreateClient("SupabaseAuth");
            using var request = new HttpRequestMessage(HttpMethod.Put, $"auth/v1/admin/users/{userId}");
            request.Headers.Remove("apikey");
            request.Headers.Add("apikey", serviceRoleKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
            request.Content = JsonContent.Create(new { password = newPassword });

            using var response = await client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
                return new AdminAuthResult(AdminAuthOutcome.Success, "Contraseña actualizada correctamente.");

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var detail = ExtractErrorMessage(body);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new AdminAuthResult(AdminAuthOutcome.NotFound, "La cuenta no existe en Supabase Auth.");

            if (response.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.UnprocessableEntity)
                return new AdminAuthResult(AdminAuthOutcome.BadRequest, detail ?? "La contraseña no cumple con los requisitos de seguridad.");

            logger.LogWarning("Supabase Admin API respondió {StatusCode} al cambiar contraseña del usuario {UserId}.", response.StatusCode, userId);
            return new AdminAuthResult(AdminAuthOutcome.Failed, detail ?? "Supabase rechazó el cambio de contraseña. Verifica que Supabase:ServiceRoleKey sea válida.");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Error al comunicarse con Supabase Admin API para actualizar contraseña.");
            return new AdminAuthResult(AdminAuthOutcome.Failed, "No fue posible conectar con Supabase Auth.");
        }
    }

    public async Task<AdminAuthResult> SendPasswordResetEmailAsync(
        string email,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return new AdminAuthResult(AdminAuthOutcome.BadRequest, "El usuario no tiene correo electrónico configurado.");

        try
        {
            var client = httpClientFactory.CreateClient("SupabaseAuth");
            using var response = await client.PostAsJsonAsync("auth/v1/recover", new { email = email.Trim() }, cancellationToken);
            if (response.IsSuccessStatusCode)
                return new AdminAuthResult(AdminAuthOutcome.Success, $"Se envió un enlace de recuperación de contraseña a {email}.");

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var detail = ExtractErrorMessage(body);
            logger.LogWarning("Supabase Auth recover respondió {StatusCode} para {Email}.", response.StatusCode, email);
            return new AdminAuthResult(AdminAuthOutcome.Failed, detail ?? "No se pudo enviar el correo de recuperación.");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Error al enviar correo de recuperación vía Supabase Auth.");
            return new AdminAuthResult(AdminAuthOutcome.Failed, "No fue posible conectar con Supabase Auth.");
        }
    }

    private static string? ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("msg", out var msg))
                return msg.GetString();
            if (doc.RootElement.TryGetProperty("message", out var message))
                return message.GetString();
            if (doc.RootElement.TryGetProperty("error_description", out var desc))
                return desc.GetString();
        }
        catch (JsonException)
        {
        }

        return null;
    }
}
