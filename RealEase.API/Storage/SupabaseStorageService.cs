using System.Net.Http.Headers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace RealEase.API.Storage
{
    public interface ISupabaseStorageService
    {
        Task<StorageUploadResult> UploadPropertyImageAsync(
            Stream fileStream,
            string contentType,
            long length,
            CancellationToken cancellationToken = default);
    }

    public sealed record StorageUploadResult(bool Success, string? PublicUrl, string? Error);

    public sealed class SupabaseStorageService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<SupabaseStorageService> logger) : ISupabaseStorageService
    {
        private const string BucketName = "property-images";
        private const long MaxFileSizeBytes = 5 * 1024 * 1024;

        private static readonly Dictionary<string, string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = ".jpg",
            ["image/png"] = ".png",
            ["image/webp"] = ".webp"
        };

        public async Task<StorageUploadResult> UploadPropertyImageAsync(
            Stream fileStream,
            string contentType,
            long length,
            CancellationToken cancellationToken = default)
        {
            if (length <= 0)
                return new StorageUploadResult(false, null, "El archivo está vacío.");

            if (length > MaxFileSizeBytes)
                return new StorageUploadResult(false, null, "La imagen supera el tamaño máximo de 5 MB.");

            if (!AllowedContentTypes.TryGetValue(contentType, out var extension))
                return new StorageUploadResult(false, null, "Solo se permiten imágenes JPG, PNG o WebP.");

            var supabaseUrl = configuration["Supabase:Url"]?.TrimEnd('/');
            var serviceRoleKey = configuration["Supabase:ServiceRoleKey"];
            if (string.IsNullOrWhiteSpace(supabaseUrl) || string.IsNullOrWhiteSpace(serviceRoleKey))
            {
                return new StorageUploadResult(false, null, "Falta configurar Supabase:ServiceRoleKey en la API para subir imágenes.");
            }

            var objectPath = $"properties/{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}{extension}";

            try
            {
                var client = httpClientFactory.CreateClient("SupabaseStorage");
                using var request = new HttpRequestMessage(HttpMethod.Post, $"storage/v1/object/{BucketName}/{objectPath}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceRoleKey);
                request.Headers.Add("apikey", serviceRoleKey);
                request.Headers.Add("x-upsert", "true");

                using var content = new StreamContent(fileStream);
                content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
                request.Content = content;

                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    logger.LogWarning("Supabase Storage rechazó la imagen ({StatusCode}): {Body}", (int)response.StatusCode, body);
                    return new StorageUploadResult(false, null, "No se pudo subir la imagen a Supabase Storage.");
                }

                var publicUrl = $"{supabaseUrl}/storage/v1/object/public/{BucketName}/{objectPath}";
                return new StorageUploadResult(true, publicUrl, null);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning(ex, "Error subiendo imagen a Supabase Storage.");
                return new StorageUploadResult(false, null, "Error de conexión con Supabase Storage.");
            }
        }
    }
}
