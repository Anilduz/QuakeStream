using System.Text.Json.Serialization;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>
/// Cloudflare Turnstile on the admin sign-in page. Keys are entered in /cms/guvenlik and kept in the
/// server's database, never in the repository. It is switched on only after a successful check with the
/// saved keys, so wrong keys cannot lock the admin out. "Admin:TurnstileOff": true in appsettings.Local.json
/// turns it off in an emergency.
/// </summary>
public sealed partial class Turnstile(QuakeDatabase database, IConfiguration config, IHttpClientFactory http, ILogger<Turnstile> logger)
{
    public const string Key = "turnstile";
    public const string HttpClientName = "turnstile";
    public const string ResponseField = "cf-turnstile-response";
    public const string ScriptUrl = "https://challenges.cloudflare.com/turnstile/v0/api.js";
    private const string VerifyUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify";

    public sealed record Settings(string? SiteKey, string? SecretKey, bool Enabled, DateTimeOffset? ChangedAt, string? ChangedBy)
    {
        public bool HasKeys => !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(SecretKey);
    }

    public enum Outcome { Passed, Failed, Unreachable }

    public Settings Current { get; private set; } = new(null, null, false, null, null);

    public bool EmergencyOff => config.GetValue<bool>("Admin:TurnstileOff");

    /// <summary>Whether the sign-in page shows the widget and checks its answer.</summary>
    public bool Active => Current is { Enabled: true, HasKeys: true } && !EmergencyOff;

    public async Task LoadAsync()
    {
        try
        {
            Current = await SettingsTable.LoadAsync<Settings>(database, Key) ?? Current;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLoadFailed(ex);
        }
    }

    public async Task SaveAsync(Settings settings)
    {
        await SettingsTable.SaveAsync(database, Key, settings);
        Current = settings;
    }

    private sealed record VerifyResponse([property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("error-codes")] string[]? ErrorCodes);

    /// <summary>Checks a widget answer with Cloudflare.</summary>
    public async Task<(Outcome Outcome, string? Detail)> VerifyAsync(string? secret, string? token, string? remoteIp, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return (Outcome.Failed, "missing-input-response");
        }

        try
        {
            using var client = http.CreateClient(HttpClientName);
            var form = new Dictionary<string, string> { ["secret"] = secret ?? "", ["response"] = token };
            if (!string.IsNullOrEmpty(remoteIp)) form["remoteip"] = remoteIp;
            using var response = await client.PostAsync(VerifyUrl, new FormUrlEncodedContent(form), ct);
            if (!response.IsSuccessStatusCode)
            {
                return (Outcome.Unreachable, $"HTTP {(int)response.StatusCode}");
            }

            var body = await response.Content.ReadFromJsonAsync<VerifyResponse>(ct);
            return body?.Success == true ? (Outcome.Passed, null) : (Outcome.Failed, string.Join(", ", body?.ErrorCodes ?? []));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            LogUnreachable(ex);
            return (Outcome.Unreachable, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Turnstile settings could not be loaded")]
    private partial void LogLoadFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cloudflare Turnstile could not be reached; sign-in allowed without the check")]
    private partial void LogUnreachable(Exception ex);
}
