namespace RealEase.Domain.Models;

public sealed record UserAuthStatus(bool EmailConfirmed, DateTime? LastSignInAt);
