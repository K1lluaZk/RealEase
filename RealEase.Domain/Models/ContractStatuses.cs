namespace RealEase.Domain.Models;

public static class ContractStatuses
{
    public const string Pending = "pending";
    public const string Signed = "signed";
    public const string Active = "active";
    public const string Cancelled = "cancelled";

    public static string? Normalize(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        Pending => Pending,
        Signed => Signed,
        Active => Active,
        Cancelled => Cancelled,
        _ => null
    };

    public static bool CanTransition(string? current, string? next)
    {
        var from = Normalize(current);
        var to = Normalize(next);
        if (from is null || to is null) return false;
        if (from == to) return true;
        return from switch
        {
            Pending => to is Signed or Active or Cancelled,
            Signed => to is Active or Cancelled,
            Active => to == Cancelled,
            _ => false
        };
    }

    public static bool Overlaps(DateTime start, DateTime end, DateTime otherStart, DateTime otherEnd) =>
        start < otherEnd && otherStart < end;
}
