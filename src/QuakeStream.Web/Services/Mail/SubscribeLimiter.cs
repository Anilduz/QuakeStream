using System.Net;
using System.Security.Cryptography;

namespace QuakeStream.Web.Services.Mail;

/// <summary>
/// Limits e-mail sign-ups per visitor. The address is used only as an in-memory counter key (hashed,
/// never written anywhere) and is forgotten when its window ends.
/// </summary>
public sealed class SubscribeLimiter(IConfiguration config, TimeProvider time)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly Dictionary<string, (DateTimeOffset Start, int Count)> _counts = new(StringComparer.Ordinal);

    private int Limit => config.GetValue("EmailAlerts:SubscribeLimit", 5);

    public bool TryAcquire(IPAddress? ip)
    {
        var key = Convert.ToHexString(SHA256.HashData((ip ?? IPAddress.None).GetAddressBytes()), 0, 12);
        var now = time.GetUtcNow();
        lock (_counts)
        {
            if (_counts.Count > 10_000)
            {
                foreach (var old in _counts.Where(e => now - e.Value.Start >= Window).Select(e => e.Key).ToList())
                {
                    _counts.Remove(old);
                }
            }

            var entry = _counts.GetValueOrDefault(key);
            if (now - entry.Start >= Window)
            {
                entry = (now, 0);
            }

            if (entry.Count >= Limit)
            {
                return false;
            }

            _counts[key] = (entry.Start, entry.Count + 1);
            return true;
        }
    }
}
