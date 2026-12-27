using System.Security.Claims;
using System.Text.Json;
using Npgsql;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RealEase.Domain.Models;
using RealEase.Persistence.Context;

namespace RealEase.API.Authentication;

public sealed class SupabaseBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder,
    IHttpClientFactory httpClientFactory,
    RealEaseDbContext dbContext,
    ITokenValidationCache tokenCache)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromSeconds(30);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var accessToken = authorization["Bearer ".Length..].Trim();
        if (string.IsNullOrWhiteSpace(accessToken))
            return AuthenticateResult.Fail("Bearer token is missing.");

        if (tokenCache.TryGet(accessToken, out var cachedUser) && cachedUser is not null)
            return AuthenticateResult.Success(BuildTicket(cachedUser, accessToken));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "auth/v1/user");
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

            using var response = await httpClientFactory.CreateClient("SupabaseAuth")
                .SendAsync(request, Context.RequestAborted);
            if (!response.IsSuccessStatusCode)
                return AuthenticateResult.Fail("Supabase rejected the access token.");

            await using var responseStream = await response.Content.ReadAsStreamAsync(Context.RequestAborted);
            using var userDocument = await JsonDocument.ParseAsync(responseStream, cancellationToken: Context.RequestAborted);
            if (!userDocument.RootElement.TryGetProperty("id", out var idElement) ||
                !Guid.TryParse(idElement.GetString(), out var userId))
                return AuthenticateResult.Fail("Supabase returned an invalid user identity.");

            var user = await dbContext.Users.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == userId, Context.RequestAborted);
            var role = UserRoles.Normalize(user?.Role);
            if (user is null || !user.IsActive || role is null)
                return AuthenticateResult.Fail("The account is inactive or has no supported role.");

            var validatedUser = new ValidatedBearerUser(
                user.Id,
                $"{user.FirstName} {user.LastName}".Trim(),
                user.Email,
                role);

            var cacheTtl = ComputeCacheTtl(accessToken);
            if (cacheTtl > TimeSpan.Zero)
                tokenCache.Set(accessToken, validatedUser, cacheTtl);

            return AuthenticateResult.Success(BuildTicket(validatedUser, accessToken));
        }
        catch (OperationCanceledException) when (Context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException or NpgsqlException ||
            exception is InvalidOperationException { InnerException: NpgsqlException or TimeoutException })
        {
            Logger.LogWarning(exception, "Supabase bearer token validation failed.");
            return AuthenticateResult.Fail("Unable to validate the access token.");
        }
    }

    private AuthenticationTicket BuildTicket(ValidatedBearerUser user, string accessToken)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role),
            new("access_token", accessToken)
        };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        return new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
    }

    private static TimeSpan ComputeCacheTtl(string accessToken)
    {
        var parts = accessToken.Split('.');
        if (parts.Length != 3)
            return DefaultCacheDuration;

        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        try
        {
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            if (!document.RootElement.TryGetProperty("exp", out var expiry) || !expiry.TryGetInt64(out var unixSeconds))
                return DefaultCacheDuration;

            var remaining = DateTimeOffset.FromUnixTimeSeconds(unixSeconds) - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return TimeSpan.Zero;

            return remaining < DefaultCacheDuration ? remaining : DefaultCacheDuration;
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return DefaultCacheDuration;
        }
    }
}
