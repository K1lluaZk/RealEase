using Microsoft.EntityFrameworkCore;
using RealEase.Application.Dtos.AgentInquiry;
using RealEase.Domain.Entities;
using RealEase.Domain.Models;
using RealEase.Persistence.Context;

namespace RealEase.Application.Services;

public enum InquiryUpdateResult
{
    Updated,
    NotFound,
    Forbidden,
    InvalidStatus,
    InvalidTransition
}

public sealed class AgentInquiryService(RealEaseDbContext dbContext)
{
    // Valores con los que la base guarda los roles de agente y cliente (ver UserRoles.Normalize).
    private static readonly string[] AgentStorageRoles = ["host", "agent", "agente", "agente de ventas"];
    private static readonly string[] ClientStorageRoles = ["guest", "client", "cliente"];

    public async Task<AgentInquiryResponseDto?> CreateAsync(
        AgentInquiryDto dto,
        CancellationToken cancellationToken = default)
    {
        Property? property = null;
        if (dto.Intent == "rent")
        {
            if (!dto.PropertyId.HasValue)
                throw new ArgumentException("A rental inquiry must include a property.", nameof(dto));

            property = await dbContext.Properties.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == dto.PropertyId, cancellationToken);

            if (property is null || !string.Equals(property.ListingType, "rent", StringComparison.OrdinalIgnoreCase) ||
                (property.Status is not null && !new[] { "active", "available", "disponible" }
                    .Contains(property.Status, StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("The selected rental property is not available.", nameof(dto));
        }
        else if (dto.PropertyId.HasValue)
        {
            throw new ArgumentException("A seller inquiry cannot include a rental property.", nameof(dto));
        }

        // Solo se cargan agentes activos, no todos los usuarios.
        var agents = await dbContext.Users.AsNoTracking()
            .Where(user => user.IsActive && AgentStorageRoles.Contains(user.Role.ToLower()))
            .ToListAsync(cancellationToken);

        var agent = property?.OwnerId is Guid ownerId
            ? agents.FirstOrDefault(user => user.Id == ownerId)
            : null;
        // Una solicitud de alquiler pertenece al agente de esa propiedad.
        if (dto.Intent == "rent" && agent is null)
            return null;

        var location = property?.City;
        if (agent is null)
        {
            location = string.IsNullOrWhiteSpace(location) ? dto.Location.Trim() : location.Trim();
            agent = agents.FirstOrDefault(user =>
                user.ServiceArea?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Any(area => string.Equals(area, location, StringComparison.OrdinalIgnoreCase)) ?? false);
        }

        if (agent is null)
            return null;

        var inquiry = new AgentInquiry
        {
            Name = dto.Name.Trim(),
            Email = dto.Email.Trim(),
            PhoneNumber = dto.PhoneNumber.Trim(),
            Location = location ?? dto.Location.Trim(),
            Intent = dto.Intent,
            Message = string.IsNullOrWhiteSpace(dto.Message) ? null : dto.Message.Trim(),
            PropertyId = property?.Id,
            AgentId = agent.Id,
            Status = InquiryStatuses.Pending,
            CreatedAt = DateTime.UtcNow
        };

        dbContext.AgentInquiries.Add(inquiry);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new AgentInquiryResponseDto
        {
            AgentName = $"{agent.FirstName} {agent.LastName}".Trim(),
            AgentEmail = agent.Email,
            AgentPhoneNumber = agent.PhoneNumber
        };
    }

    /// <summary>
    /// Lista solicitudes. Con <paramref name="agentId"/> null se devuelven todas (uso de administrador).
    /// </summary>
    public async Task<List<AgentInquiryDetailsDto>> GetAsync(
        Guid? agentId,
        string? status,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.AgentInquiries.AsNoTracking();

        if (agentId.HasValue)
            query = query.Where(inquiry => inquiry.AgentId == agentId.Value);

        var normalizedStatus = InquiryStatuses.Normalize(status);
        if (normalizedStatus is not null)
            query = query.Where(inquiry => inquiry.Status.ToLower() == normalizedStatus);

        var items = await query
            .OrderByDescending(inquiry => inquiry.CreatedAt)
            .Select(inquiry => new AgentInquiryDetailsDto
            {
                Id = inquiry.Id,
                Name = inquiry.Name,
                Email = inquiry.Email,
                PhoneNumber = inquiry.PhoneNumber,
                Location = inquiry.Location,
                Intent = inquiry.Intent,
                Message = inquiry.Message,
                PropertyId = inquiry.PropertyId,
                AgentId = inquiry.AgentId,
                Status = inquiry.Status,
                CreatedAt = inquiry.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var emails = items
            .Select(item => item.Email.Trim().ToLowerInvariant())
            .Where(email => !string.IsNullOrWhiteSpace(email))
            .Distinct()
            .ToList();

        if (emails.Count > 0)
        {
            var clientsByEmail = await dbContext.Users.AsNoTracking()
                .Where(user => user.IsActive &&
                    ClientStorageRoles.Contains(user.Role.ToLower()) &&
                    emails.Contains(user.Email.ToLower()))
                .Select(user => new { Email = user.Email.ToLower(), user.Id })
                .ToListAsync(cancellationToken);

            var lookup = clientsByEmail
                .GroupBy(entry => entry.Email, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (lookup.TryGetValue(item.Email.Trim(), out var clientId))
                    item.RegisteredClientId = clientId;
            }
        }

        return items;
    }

    /// <summary>
    /// Cambia el estado de una solicitud. Un agente solo puede cambiar las solicitudes asignadas a él;
    /// con <paramref name="agentId"/> null (administrador) se permite cualquiera.
    /// </summary>
    public async Task<InquiryUpdateResult> UpdateStatusAsync(
        long id,
        string status,
        Guid? agentId,
        CancellationToken cancellationToken = default)
    {
        var normalizedStatus = InquiryStatuses.Normalize(status);
        if (normalizedStatus is null)
            return InquiryUpdateResult.InvalidStatus;

        var inquiry = await dbContext.AgentInquiries
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (inquiry is null)
            return InquiryUpdateResult.NotFound;

        if (agentId.HasValue && inquiry.AgentId != agentId.Value)
            return InquiryUpdateResult.Forbidden;

        if (!InquiryStatuses.CanTransition(inquiry.Status, normalizedStatus))
            return InquiryUpdateResult.InvalidTransition;

        inquiry.Status = normalizedStatus;
        await dbContext.SaveChangesAsync(cancellationToken);
        return InquiryUpdateResult.Updated;
    }
}
