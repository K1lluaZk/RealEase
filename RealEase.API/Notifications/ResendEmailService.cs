using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RealEase.Application.Services;

namespace RealEase.API.Notifications
{
    public sealed class ResendEmailService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<ResendEmailService> logger) : IEmailService
    {
        public async Task<bool> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(toEmail))
                return false;

            var apiKey = configuration["Email:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                logger.LogInformation("Resend no configurado (falta Email:ApiKey). Se omitió correo '{Subject}' para {Email}.", subject, toEmail);
                return false;
            }

            var fromEmail = configuration["Email:From"];
            if (string.IsNullOrWhiteSpace(fromEmail))
                fromEmail = "RealEase <onboarding@resend.dev>";

            try
            {
                var client = httpClientFactory.CreateClient("Resend");
                using var request = new HttpRequestMessage(HttpMethod.Post, "emails");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Content = JsonContent.Create(new
                {
                    from = fromEmail,
                    to = new[] { toEmail },
                    subject,
                    html = htmlBody
                });

                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    logger.LogWarning("Resend rechazó el correo ({StatusCode}): {Body}", (int)response.StatusCode, body);
                    return false;
                }

                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning(ex, "Error enviando correo '{Subject}' vía Resend.", subject);
                return false;
            }
        }
    }
}
