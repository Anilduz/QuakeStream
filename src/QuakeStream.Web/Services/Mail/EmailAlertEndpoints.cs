using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using QuakeStream.Core.Hosting;
using QuakeStream.Web.Localization;
using QuakeStream.Web.Services.Push;

namespace QuakeStream.Web.Services.Mail;

/// <summary>Sign-up (JSON, from the notifications page), confirmation and unsubscribe pages for e-mail alerts.</summary>
public static class EmailAlertEndpoints
{
    /// <summary>Turkish letters as-is, like the rest of the site.</summary>
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    public sealed record SubscribeRequest(string? Email, double MinMagnitude, string? Region, string[]? Provinces, string? Lang, bool Consent);

    public static IEndpointRouteBuilder MapEmailAlertEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/alerts/email/subscribe", async (SubscribeRequest body, HttpContext http, IConfiguration config,
            EmailAlertStore store, EmailAlertDispatcher dispatcher, SubscribeLimiter limiter, TimeProvider time, CancellationToken ct) =>
        {
            if (!dispatcher.Enabled)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            if (!limiter.TryAcquire(http.Connection.RemoteIpAddress))
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            // Explicit consent is a separate, unticked box; without it nothing is stored.
            if (!body.Consent)
            {
                return Results.BadRequest(new { error = "consent" });
            }

            var email = body.Email?.Trim();
            var region = body.Region;
            var provinces = region == AlertFilter.Province ? AlertFilter.ParseProvinces(body.Provinces) : [];
            var thresholds = region == AlertFilter.World ? PushEndpoints.WorldThresholds : PushEndpoints.TurkeyThresholds;
            if (!MailAddresses.IsValid(email)
                || region is not (AlertFilter.Turkey or AlertFilter.World or AlertFilter.Province)
                || provinces is null || (region == AlertFilter.Province && provinces.Count == 0)
                || !thresholds.Contains(body.MinMagnitude))
            {
                return Results.BadRequest(new { error = "invalid" });
            }

            var lang = body.Lang == L10n.En ? L10n.En : L10n.Tr;
            var confirmation = await store.SubscribeAsync(email!, new EmailAlertPrefs(body.MinMagnitude, region, provinces, lang), time.GetUtcNow(), ct);
            if (confirmation is not null)
            {
                dispatcher.EnqueueConfirmation(confirmation, QuakeEndpoints.BaseUrl(http, config));
            }

            // Same answer whether the address is new, known or was mailed a moment ago.
            return Results.Accepted();
        }).ExcludeFromDescription();

        // GET only shows a button: mail scanners open links, and must not confirm or unsubscribe on their own.
        app.MapGet(EmailTemplates.ConfirmPath, (string? t, string? lang) =>
            Page(Lang(lang), "alerts.page.confirm.title", "alerts.page.confirm.text",
                t is null ? null : ("alerts.page.confirm.button", EmailTemplates.ConfirmUrl("", t, Lang(lang)))))
            .ExcludeFromDescription();

        app.MapPost(EmailTemplates.ConfirmPath, async (string? t, string? lang, EmailAlertStore store, TimeProvider time, CancellationToken ct) =>
        {
            var s = store.IsAvailable ? await store.ConfirmAsync(t, time.GetUtcNow(), ct) : null;
            return s is null
                ? Page(Lang(lang), "alerts.page.invalid.title", "alerts.page.invalid.text", null, StatusCodes.Status404NotFound)
                : Page(s.Prefs.Lang, "alerts.page.confirmed.title", "alerts.page.confirmed.text", null);
        }).DisableAntiforgery().ExcludeFromDescription();

        app.MapGet(EmailTemplates.UnsubscribePath, (long? id, string? t, string? lang) =>
            Page(Lang(lang), "alerts.page.unsub.title", "alerts.page.unsub.text",
                id is null || t is null ? null : ("alerts.page.unsub.button", EmailTemplates.UnsubscribeUrl("", id.Value, t, Lang(lang)))))
            .ExcludeFromDescription();

        // Also the RFC 8058 one-click target (List-Unsubscribe-Post), which mail clients call without a page.
        app.MapPost(EmailTemplates.UnsubscribePath, async (long? id, string? t, string? lang, EmailAlertStore store, CancellationToken ct) =>
        {
            var rowLang = id is { } i && store.IsAvailable ? await store.UnsubscribeAsync(i, t, ct) : null;
            // A repeated click (row already gone) gets the same answer: the address is not on the list.
            return Page(rowLang ?? Lang(lang), "alerts.page.unsubscribed.title", "alerts.page.unsubscribed.text", null);
        }).DisableAntiforgery().ExcludeFromDescription();

        return app;
    }

    private static string Lang(string? lang) => lang == L10n.En ? L10n.En : L10n.Tr;

    /// <summary>A small stand-alone page; these addresses are opened from mail, not inside the site's app.</summary>
    private static IResult Page(string lang, string titleKey, string textKey, (string ButtonKey, string Action)? form, int status = StatusCodes.Status200OK)
    {
        static string E(string s) => Html.Encode(s);
        var title = L10n.T(lang, titleKey);
        var button = form is { } f
            ? $"<form method=\"post\" action=\"{E(f.Action)}\"><button type=\"submit\" class=\"btn\">{E(L10n.T(lang, f.ButtonKey))}</button></form>"
            : "";
        var home = L10n.HomePath(lang);
        var html = $"""
            <!DOCTYPE html>
            <html lang="{lang}">
            <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <meta name="robots" content="noindex" />
            <title>{E(title)} · {E(L10n.AppName(lang))}</title>
            <link rel="stylesheet" href="/app.css" />
            </head>
            <body>
            <main class="page">
            <h1>{E(title)}</h1>
            <p>{E(L10n.T(lang, textKey))}</p>
            {button}
            <p><a href="{home}">{E(L10n.AppName(lang))}</a> · <a href="{(lang == L10n.En ? "/en/notifications" : "/bildirimler")}">{E(L10n.T(lang, "push.h1"))}</a></p>
            </main>
            </body>
            </html>
            """;
        return Results.Content(html, "text/html; charset=utf-8", statusCode: status);
    }
}
