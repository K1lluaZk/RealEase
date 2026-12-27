using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Security.Claims;
using RealEase.Domain.Models;
using RealEase.Web.Models;
using RealEase.Web.Security;
using RealEase.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddServerSideBlazor();
builder.Services.AddHttpContextAccessor();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.Cookie.Name = ".RealEase.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.SlidingExpiration = false;
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.Redirect(options.AccessDeniedPath);
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            var userIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var sessionRole = context.Principal?.FindFirstValue(ClaimTypes.Role);
            var accessToken = context.Principal?.FindFirstValue("access_token");
            if (!Guid.TryParse(userIdValue, out var userId) || string.IsNullOrWhiteSpace(accessToken))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }

            // El login ya verificó el rol en la API. Revalidarlo periódicamente vía API limita
            // consultas repetidas al navegar y elimina cualquier acoplamiento directo de Web a PostgreSQL.
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (context.Properties.Items.TryGetValue("role_checked_at", out var checkedAt) &&
                long.TryParse(checkedAt, out var timestamp) && timestamp <= now && now - timestamp < 30)
                return;

            var apiClient = context.HttpContext.RequestServices.GetRequiredService<RealEaseApiClient>();
            CurrentUserModel? currentUser;
            try
            {
                currentUser = await apiClient.GetCurrentUserWithTokenAsync(accessToken, context.HttpContext.RequestAborted);
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("SessionValidation")
                    .LogWarning(exception, "No se pudo validar la sesión con RealEase.API.");
                context.RejectPrincipal();
                return;
            }

            var currentRole = UserRoles.Normalize(currentUser?.Role);
            if (currentUser is null || currentUser.UserId != userId || currentRole is null || currentRole != sessionRole)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }
            context.Properties.Items["role_checked_at"] = now.ToString(System.Globalization.CultureInfo.InvariantCulture);
            context.ShouldRenew = true;
        };
    });
builder.Services.AddAuthorization();

var configuredApiBaseUrl = builder.Configuration["Api:BaseUrl"];
var apiBaseUrl = string.IsNullOrWhiteSpace(configuredApiBaseUrl)
    ? builder.Environment.IsDevelopment()
        ? "http://localhost:5035/"
        : throw new InvalidOperationException(
            "Falta Api:BaseUrl. Configura la variable de entorno Api__BaseUrl con la URL HTTPS de RealEase.API.")
    : configuredApiBaseUrl.TrimEnd('/') + "/";
if (!Uri.TryCreate(apiBaseUrl, UriKind.Absolute, out var apiUri))
{
    throw new InvalidOperationException("Api:BaseUrl debe ser una URL absoluta de la API.");
}

builder.Services.AddTransient<UserAccessTokenHandler>();
builder.Services.AddHttpClient<RealEaseApiClient>(client =>
{
    client.BaseAddress = apiUri;
    client.Timeout = TimeSpan.FromSeconds(15);
}).AddHttpMessageHandler<UserAccessTokenHandler>();
builder.Services.AddHttpClient("ContractForm", client =>
{
    client.BaseAddress = apiUri;
    client.Timeout = TimeSpan.FromSeconds(35);
}).AddHttpMessageHandler<UserAccessTokenHandler>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");
app.MapBlazorHub();

app.Run();
