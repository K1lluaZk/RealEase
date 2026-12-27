namespace RealEase.Web.Models;

public sealed class CurrentUserModel
{
    public Guid UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? ServiceArea { get; set; }
}
