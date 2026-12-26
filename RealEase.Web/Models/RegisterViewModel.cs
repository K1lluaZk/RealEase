using System.ComponentModel.DataAnnotations;

namespace RealEase.Web.Models;

public sealed class RegisterViewModel
{
    [Required(ErrorMessage = "Ingresa tus nombres.")]
    [StringLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa tus apellidos.")]
    [StringLength(100)]
    public string LastName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresa tu correo electrónico.")]
    [EmailAddress(ErrorMessage = "Ingresa un correo electrónico válido.")]
    [StringLength(254)]
    public string Email { get; set; } = string.Empty;

    [Phone(ErrorMessage = "Ingresa un número de teléfono válido.")]
    [StringLength(40)]
    public string? PhoneNumber { get; set; }

    [Required(ErrorMessage = "Crea una contraseña.")]
    [StringLength(100, MinimumLength = 6, ErrorMessage = "La contraseña debe tener al menos 6 caracteres.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Confirma tu contraseña.")]
    [Compare(nameof(Password), ErrorMessage = "Las contraseñas no coinciden.")]
    [DataType(DataType.Password)]
    public string ConfirmPassword { get; set; } = string.Empty;

    public string? ReturnUrl { get; set; }
}

public sealed class RegisterResponseModel
{
    public bool RequiresEmailConfirmation { get; set; }
    public LoginResponseModel? Session { get; set; }
    public string Message { get; set; } = string.Empty;
}
