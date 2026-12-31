namespace RealEase.Domain.Models;

public static class PropertyStatuses
{
    public const string Available = "Disponible";
    public const string Maintenance = "Mantenimiento";
    public const string Occupied = "Ocupado";
    public const string Sold = "Vendida";

    public static string? Normalize(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "active" or "available" or "disponible" => Available,
        "maintenance" or "mantenimiento" => Maintenance,
        "occupied" or "ocupado" => Occupied,
        "sold" or "vendida" or "vendido" => Sold,
        _ => null
    };

    // Las publicaciones antiguas sin estado se consideran disponibles.
    public static bool IsPublic(string? status) => status is null || Normalize(status) == Available;
}
