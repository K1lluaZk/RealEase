namespace RealEase.Application.Services;

public sealed class BusinessRuleException(string message, bool isConflict = false) : Exception(message)
{
    public bool IsConflict { get; } = isConflict;
}
