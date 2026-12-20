using System.Security.Cryptography;
using System.Text;

namespace QuakeStream.Web.Services.Social;

/// <summary>OAuth 1.0a request signing (HMAC-SHA1), as X requires for posting on behalf of an account.</summary>
public static class OAuth1
{
    public static string Header(HttpMethod method, Uri url, string consumerKey, string consumerSecret, string token, string tokenSecret,
        string? nonce = null, DateTimeOffset? now = null)
    {
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["oauth_consumer_key"] = consumerKey,
            ["oauth_nonce"] = nonce ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            ["oauth_signature_method"] = "HMAC-SHA1",
            ["oauth_timestamp"] = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["oauth_token"] = token,
            ["oauth_version"] = "1.0",
        };

        // A JSON body is not part of the signature; query parameters are.
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        var all = new SortedDictionary<string, string>(parameters, StringComparer.Ordinal);
        foreach (var key in query.AllKeys.OfType<string>())
        {
            all[key] = query[key] ?? "";
        }

        var baseUrl = url.GetLeftPart(UriPartial.Path);
        var paramString = string.Join("&", all.Select(p => $"{Encode(p.Key)}={Encode(p.Value)}"));
        var signatureBase = $"{method.Method.ToUpperInvariant()}&{Encode(baseUrl)}&{Encode(paramString)}";
        var key2 = $"{Encode(consumerSecret)}&{Encode(tokenSecret)}";
        parameters["oauth_signature"] = Convert.ToBase64String(HMACSHA1.HashData(Encoding.ASCII.GetBytes(key2), Encoding.ASCII.GetBytes(signatureBase)));

        return "OAuth " + string.Join(", ", parameters.Select(p => $"{Encode(p.Key)}=\"{Encode(p.Value)}\""));
    }

    /// <summary>RFC 3986 percent-encoding.</summary>
    public static string Encode(string value) => Uri.EscapeDataString(value);
}
