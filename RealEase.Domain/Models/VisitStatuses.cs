namespace RealEase.Domain.Models;

/// <summary>
/// Estados permitidos para una visita a una propiedad.
/// </summary>
public static class VisitStatuses
{
    public const string Pending = "pending";
    public const string Confirmed = "confirmed";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All = [Pending, Confirmed, Completed, Cancelled];

    /// <summary>Devuelve el estado normalizado o null si no es un estado permitido.</summary>
    public static string? Normalize(string? status)
    {
        return status?.Trim().ToLowerInvariant() switch
        {
            "pending" or "pendiente" => Pending,
            "confirmed" or "confirmada" or "programada" => Confirmed,
            "completed" or "completada" or "finalizada" => Completed,
            "cancelled" or "canceled" or "cancelada" => Cancelled,
            _ => null
        };
    }
}
