using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RealEase.Application.Dtos.AgentInquiry;
using RealEase.Application.Services;
using RealEase.Domain.Models;

namespace RealEase.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class AgentInquiriesController(AgentInquiryService inquiryService) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost]
    [EnableRateLimiting("public-inquiries")]
    public async Task<ActionResult<AgentInquiryResponseDto>> Create(
        [FromBody] AgentInquiryDto dto,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await inquiryService.CreateAsync(dto, cancellationToken);
            return response is null
                ? NotFound("No hay un agente activo asignado a esa ubicación.")
                : Ok(response);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    /// <summary>
    /// Solicitudes visibles para el usuario actual: un agente ve las suyas; un administrador, todas.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
    public async Task<ActionResult<List<AgentInquiryDetailsDto>>> GetAll(
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        if (!TryGetScope(out var agentId))
            return Forbid();

        return Ok(await inquiryService.GetAsync(agentId, status, cancellationToken));
    }

    [HttpPut("{id:long}/status")]
    [Authorize(Roles = UserRoles.Admin + "," + UserRoles.Agent)]
    public async Task<IActionResult> UpdateStatus(
        long id,
        [FromBody] UpdateInquiryStatusDto dto,
        CancellationToken cancellationToken)
    {
        if (!TryGetScope(out var agentId))
            return Forbid();

        var result = await inquiryService.UpdateStatusAsync(id, dto.Status, agentId, cancellationToken);
        return result switch
        {
            InquiryUpdateResult.Updated => NoContent(),
            InquiryUpdateResult.NotFound => NotFound("Solicitud no encontrada."),
            InquiryUpdateResult.Forbidden => Forbid(),
            InquiryUpdateResult.InvalidTransition => Conflict("El cambio de estado de la solicitud no está permitido."),
            _ => BadRequest($"Estado no válido. Usa: {string.Join(", ", InquiryStatuses.All)}.")
        };
    }

    /// <summary>
    /// Administrador: sin filtro (null). Agente: su propio id. Devuelve false si no se puede identificar al agente.
    /// </summary>
    private bool TryGetScope(out Guid? agentId)
    {
        agentId = null;
        if (User.IsInRole(UserRoles.Admin))
            return true;

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return false;

        agentId = id;
        return true;
    }
}
