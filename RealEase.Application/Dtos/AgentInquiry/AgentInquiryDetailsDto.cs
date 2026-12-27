using System.ComponentModel.DataAnnotations;

namespace RealEase.Application.Dtos.AgentInquiry;

/// <summary>
/// Solicitud de contacto tal como la ve un agente o un administrador.
/// </summary>
public sealed class AgentInquiryDetailsDto
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Intent { get; set; } = string.Empty;
    public string? Message { get; set; }
    public long? PropertyId { get; set; }
    public Guid? AgentId { get; set; }
    public Guid? RegisteredClientId { get; set; }
    public string Status { get; set; } = "pending";
    public DateTime CreatedAt { get; set; }
}

public sealed class UpdateInquiryStatusDto
{
    [Required, StringLength(20)]
    public string Status { get; set; } = string.Empty;
}
