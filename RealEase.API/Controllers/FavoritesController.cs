using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEase.Application.Services;

namespace RealEase.WebAPI.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public sealed class FavoritesController(FavoriteService favoriteService, PropertyService propertyService) : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<List<long>>> GetMine(CancellationToken cancellationToken)
        {
            if (!TryGetUserId(out var userId))
                return Forbid();

            return Ok(await favoriteService.GetFavoritePropertyIdsAsync(userId, cancellationToken));
        }

        [HttpPost("{propertyId:long}")]
        public async Task<IActionResult> Add(long propertyId, CancellationToken cancellationToken)
        {
            if (!TryGetUserId(out var userId))
                return Forbid();

            var property = await propertyService.GetPublicListingByIdAsync(propertyId);
            if (property is null)
                return NotFound("Propiedad no encontrada.");

            await favoriteService.AddFavoriteAsync(userId, propertyId, cancellationToken);
            return NoContent();
        }

        [HttpDelete("{propertyId:long}")]
        public async Task<IActionResult> Remove(long propertyId, CancellationToken cancellationToken)
        {
            if (!TryGetUserId(out var userId))
                return Forbid();

            await favoriteService.RemoveFavoriteAsync(userId, propertyId, cancellationToken);
            return NoContent();
        }

        private bool TryGetUserId(out Guid userId) =>
            Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}
