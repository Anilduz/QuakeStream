namespace QuakeStream.Web.Services;

/// <summary>
/// The site's public address for work done outside a request (push messages, social posts):
/// <c>Site:BaseUrl</c> when set, otherwise learned from the latest public request.
/// </summary>
public sealed class SiteAddress(IConfiguration config)
{
    private string? _learned;

    public string? Current =>
        config["Site:BaseUrl"] is { Length: > 0 } configured ? configured.TrimEnd('/') : _learned;

    public void Learn(HttpRequest request)
    {
        if (_learned is null && request.Host.HasValue && request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
        {
            _learned = $"https://{request.Host}{request.PathBase}".TrimEnd('/');
        }
    }
}
