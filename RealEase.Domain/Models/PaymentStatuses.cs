namespace RealEase.Domain.Models;

public static class PaymentStatuses
{
    public const string Pending = "pending";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Refunded = "refunded";

    public static string? Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        Pending => Pending,
        Completed => Completed,
        Failed => Failed,
        Refunded => Refunded,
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
            Pending => to is Completed or Failed,
            Completed => to == Refunded,
            _ => false
        };
    }
}
