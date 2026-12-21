using Microsoft.AspNetCore.OutputCaching;

namespace QuakeStream.Web.Services.Places;

/// <summary>
/// Output cache for public pages that answer from live data ("az önce deprem mi oldu?"): one rendering
/// is shared by every visitor for <see cref="Seconds"/> seconds, in normal and in light traffic mode.
/// Put on a page with <c>@attribute [ShortPageCache]</c>; page attributes are added to the endpoint after
/// the conventions, so this replaces the site-wide light-mode policy for that page only.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ShortPageCacheAttribute : Attribute, IOutputCachePolicy
{
    public int Seconds { get; init; } = 60;

    ValueTask IOutputCachePolicy.CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var http = context.HttpContext;
        var cache = HttpMethods.IsGet(http.Request.Method) && http.User.Identity?.IsAuthenticated != true;
        context.EnableOutputCaching = cache;
        context.AllowCacheLookup = cache;
        context.AllowCacheStorage = cache;
        context.AllowLocking = true;
        context.ResponseExpirationTimeSpan = TimeSpan.FromSeconds(Seconds);
        // The address alone decides the content; tracking parameters must not split the cache.
        context.CacheVaryByRules.QueryKeys = new Microsoft.Extensions.Primitives.StringValues([]);
        if (cache)
        {
            http.Response.OnStarting(static state =>
            {
                var (response, seconds) = ((HttpResponse, int))state;
                SetHeaders(response, seconds);
                return Task.CompletedTask;
            }, (http.Response, Seconds));
        }

        return ValueTask.CompletedTask;
    }

    ValueTask IOutputCachePolicy.ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

    ValueTask IOutputCachePolicy.ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        // Runs once the response has started, after SetHeaders removed the antiforgery cookie.
        var response = context.HttpContext.Response;
        // Never share a response that sets a cookie or is not a plain success.
        if (!context.AllowCacheStorage || response.StatusCode != StatusCodes.Status200OK || response.Headers.SetCookie.Count > 0)
        {
            context.AllowCacheStorage = false;
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The page has no forms, so the antiforgery cookie Blazor adds (and its no-store header) is dropped:
    /// otherwise one visitor's cookie would be served to the next, or nothing could be cached at all.
    /// </summary>
    private static void SetHeaders(HttpResponse response, int seconds)
    {
        if (response.StatusCode != StatusCodes.Status200OK)
        {
            return;
        }

        response.Headers.SetCookie = response.Headers.SetCookie
            .Where(c => c is not null && !c.StartsWith(".AspNetCore.Antiforgery", StringComparison.Ordinal)).ToArray();
        response.Headers.CacheControl = $"public, max-age={seconds / 2}, s-maxage={seconds}";
        response.Headers.Remove("Pragma");
    }
}

/// <summary>Lets a page's <see cref="ShortPageCacheAttribute"/> win over the cache policy set for all pages.</summary>
public static class ShortPageCacheConventions
{
    public static TBuilder WithPageCacheAttributes<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        // The output cache uses the last policy in the endpoint metadata; page attributes come before the conventions.
        builder.Add(endpoint =>
        {
            if (endpoint.Metadata.OfType<ShortPageCacheAttribute>().LastOrDefault() is { } page)
            {
                endpoint.Metadata.Add(page);
            }
        });
        return builder;
    }
}
