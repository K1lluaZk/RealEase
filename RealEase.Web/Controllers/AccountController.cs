using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEase.Application.Dtos.Supabase;
using RealEase.Web.Models;
using RealEase.Web.Services;

namespace RealEase.Web.Controllers;

public sealed class AccountController(
    RealEaseApiClient api,
    ILogger<AccountController> logger) : Controller
{
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToLocal(returnUrl);

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View(model);

        try
        {
            var result = await api.PostAsync<LoginUserRequest, LoginResponseModel>(
                "api/Auth/login",
                new LoginUserRequest { Email = model.Email, Password = model.Password },
                cancellationToken);

            await SignInUserAsync(result);
            return RedirectToLocal(model.ReturnUrl);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "El servicio de acceso agotó el tiempo de espera.");
            ModelState.AddModelError(string.Empty, "El servicio de acceso está tardando demasiado. Inténtalo de nuevo.");
            return View(model);
        }
        catch (HttpRequestException exception)
        {
            if (exception.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                ModelState.AddModelError(string.Empty, "Correo o contraseña incorrectos, o la cuenta no está activa.");
                return View(model);
            }

            if (exception.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                ModelState.AddModelError(string.Empty, "Demasiados intentos de inicio de sesión. Espera un minuto e inténtalo de nuevo.");
                return View(model);
            }

            logger.LogWarning(exception, "No se pudo completar el inicio de sesión.");
            ModelState.AddModelError(string.Empty, "No fue posible conectar con el servicio de acceso. Inténtalo más tarde.");
            return View(model);
        }
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Register(string? email = null, string? name = null, string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToLocal(returnUrl);

        var (firstName, lastName) = SplitFullName(name);
        return View(new RegisterViewModel
        {
            FirstName = firstName,
            LastName = lastName,
            Email = email?.Trim() ?? string.Empty,
            ReturnUrl = returnUrl
        });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View(model);

        try
        {
            var payload = new
            {
                model.FirstName,
                model.LastName,
                model.Email,
                model.PhoneNumber,
                model.Password
            };
            var result = await api.PostAsync<object, RegisterResponseModel>(
                "api/Auth/register",
                payload,
                cancellationToken);

            if (result.Session is not null)
            {
                await SignInUserAsync(result.Session);
                if (!string.IsNullOrWhiteSpace(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
                    return Redirect(model.ReturnUrl);
                return RedirectToAction("Dashboard", "Client");
            }

            TempData["RegisterSuccess"] = string.IsNullOrWhiteSpace(result.Message)
                ? "Tu cuenta fue creada. Revisa tu correo e inicia sesión."
                : result.Message;
            return RedirectToAction(nameof(Login), new { returnUrl = model.ReturnUrl });
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "El servicio de registro agotó el tiempo de espera.");
            ModelState.AddModelError(string.Empty, "El servicio está tardando demasiado. Inténtalo de nuevo.");
            return View(model);
        }
        catch (HttpRequestException exception)
        {
            if (exception.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                ModelState.AddModelError(nameof(model.Email), "Ya existe una cuenta con ese correo. Inicia sesión o usa otro correo.");
                return View(model);
            }

            if (exception.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                ModelState.AddModelError(string.Empty, exception.Message);
                return View(model);
            }

            if (exception.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                ModelState.AddModelError(string.Empty, "Demasiados intentos. Espera un minuto e inténtalo de nuevo.");
                return View(model);
            }

            logger.LogWarning(exception, "No se pudo completar el registro de cliente.");
            ModelState.AddModelError(string.Empty, "No fue posible crear tu cuenta ahora. Inténtalo más tarde.");
            return View(model);
        }
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied() => View();

    private async Task SignInUserAsync(LoginResponseModel result)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, result.UserId.ToString()),
            new Claim(ClaimTypes.Name, result.FullName),
            new Claim(ClaimTypes.Email, result.Email),
            new Claim(ClaimTypes.Role, result.Role),
            new Claim("access_token", result.AccessToken)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                IsPersistent = false,
                AllowRefresh = false,
                ExpiresUtc = result.ExpiresAt,
                Items = { ["role_checked_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture) }
            });
    }

    private static (string FirstName, string LastName) SplitFullName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            return (string.Empty, string.Empty);

        var parts = fullName.Split(' ', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            1 => (parts[0], string.Empty),
            _ => (parts[0], parts[1])
        };
    }

    private IActionResult RedirectToLocal(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? Redirect(returnUrl)
            : RedirectToAction("Index", "Home");
}
