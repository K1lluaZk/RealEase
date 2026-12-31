using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEase.Web.Services;

namespace RealEase.Web.Controllers
{
    [Authorize]
    public sealed class FavoritesController(RealEaseApiClient api, ILogger<FavoritesController> logger) : Controller
    {
        [HttpGet]
        public async Task<IActionResult> Ids(CancellationToken cancellationToken)
        {
            try
            {
                return Ok(await api.GetFavoriteIdsAsync(cancellationToken));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                logger.LogWarning(ex, "No se pudieron obtener los favoritos del usuario.");
                return Ok(Array.Empty<long>());
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Toggle(long propertyId, bool isFavorite, CancellationToken cancellationToken)
        {
            if (propertyId <= 0)
                return BadRequest();

            try
            {
                if (isFavorite)
                    await api.RemoveFavoriteAsync(propertyId, cancellationToken);
                else
                    await api.AddFavoriteAsync(propertyId, cancellationToken);

                return Ok(new { isFavorite = !isFavorite });
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "No se pudo actualizar el favorito para la propiedad {PropertyId}.", propertyId);
                return StatusCode((int)(ex.StatusCode ?? System.Net.HttpStatusCode.BadGateway), ex.Message);
            }
        }
    }
}
