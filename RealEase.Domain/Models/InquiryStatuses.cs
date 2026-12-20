namespace RealEase.Domain.Models;

/// <summary>
/// Estados permitidos para una solicitud de contacto con un agente.
/// </summary>
public static class InquiryStatuses
{
    public const string Pending = "pending";
    public const string Contacted = "contacted";
    public const string Scheduled = "scheduled";
    public const string Closed = "closed";

    public static readonly IReadOnlyList<string> All = [Pending, Contacted, Scheduled, Closed];

    /// <summary>Devuelve el estado normalizado o null si no es un estado permitido.</summary>
    public static string? Normalize(string? status)
    {
        var value = status?.Trim().ToLowerInvariant();
        return value is not null && All.Contains(value) ? value : null;
    }

    public static bool CanTransition(string? current, string? next)
    {
        var from = Normalize(current);
        var to = Normalize(next);
        if (from is null || to is null) return false;
        if (from == to) return true;
        return from switch
        {
            Pending => to is Contacted or Closed,
            Contacted => to is Scheduled or Closed,
            Scheduled => to is Contacted or Closed,
            _ => false
        };
    }
}
