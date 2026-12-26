using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace RealEase.API.Authentication;

public sealed record ValidatedBearerUser(
    Guid UserId,
    string FullName,
    string Email,
    string Role);

public interface ITokenValidationCache
{
    bool TryGet(string accessToken, out ValidatedBearerUser? user);
    void Set(string accessToken, ValidatedBearerUser user, TimeSpan ttl);
    void InvalidateUser(Guid userId);
}

public sealed class TokenValidationCache(IMemoryCache cache) : ITokenValidationCache
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _userTokens = new();

    public bool TryGet(string accessToken, out ValidatedBearerUser? user)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            user = null;
            return false;
        }

        return cache.TryGetValue(HashToken(accessToken), out user);
    }

    public void Set(string accessToken, ValidatedBearerUser user, TimeSpan ttl)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || ttl <= TimeSpan.Zero)
            return;

        var cts = _userTokens.GetOrAdd(user.UserId, _ => new CancellationTokenSource());
        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl
        };
        options.AddExpirationToken(new CancellationChangeToken(cts.Token));

        cache.Set(HashToken(accessToken), user, options);
    }

    public void InvalidateUser(Guid userId)
    {
        if (_userTokens.TryRemove(userId, out var cts))
        {
            try
            {
                cts.Cancel();
            }
            finally
            {
                cts.Dispose();
            }
        }
    }

    private static string HashToken(string accessToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(accessToken));
        return $"bearer:{Convert.ToHexString(hash)}";
    }
}
