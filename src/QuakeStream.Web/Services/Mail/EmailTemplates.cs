using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Text;
using QuakeStream.Core;
using QuakeStream.Web.Localization;
using QuakeStream.Web.Services.Push;

namespace QuakeStream.Web.Services.Mail;

/// <summary>Texts of the mails sent to subscribers. Plain text plus a minimal HTML version.</summary>
public static class EmailTemplates
{
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    public const string ConfirmPath = "/bildirim/eposta/onay";
    public const string UnsubscribePath = "/bildirim/eposta/iptal";

    public static string ConfirmUrl(string baseUrl, string token, string lang) =>
        $"{baseUrl}{ConfirmPath}?t={Uri.EscapeDataString(token)}{LangQuery(lang)}";

    public static string UnsubscribeUrl(string baseUrl, long id, string token, string lang) =>
        $"{baseUrl}{UnsubscribePath}?id={id.ToString(CultureInfo.InvariantCulture)}&t={Uri.EscapeDataString(token)}{LangQuery(lang)}";

    public static string LangQuery(string lang) => lang == L10n.En ? "&lang=en" : "";

    public static OutgoingMail Confirmation(EmailConfirmation c, string baseUrl, string unsubscribeToken)
    {
        var lang = c.Lang;
        var confirm = ConfirmUrl(baseUrl, c.Token, lang);
        var unsubscribe = UnsubscribeUrl(baseUrl, c.Id, unsubscribeToken, lang);
        var hours = ((int)EmailAlertStore.ConfirmWindow.TotalHours).ToString(CultureInfo.InvariantCulture);
        return Build(c.Email, L10n.T(lang, "alerts.mail.confirm.subject", L10n.AppName(lang)),
        [
            L10n.T(lang, "alerts.mail.confirm.intro", L10n.AppName(lang)),
            Link(L10n.T(lang, "alerts.mail.confirm.action"), confirm),
            L10n.T(lang, "alerts.mail.confirm.expiry", hours),
            L10n.T(lang, "alerts.mail.confirm.ignore", hours),
            Link(L10n.T(lang, "alerts.mail.delete"), unsubscribe),
        ], unsubscribe);
    }

    public static OutgoingMail Alert(Earthquake q, EmailSubscriber s, string baseUrl, string unsubscribeToken)
    {
        var lang = s.Prefs.Lang;
        var message = PushDispatcher.Message(q, lang);
        var unsubscribe = UnsubscribeUrl(baseUrl, s.Id, unsubscribeToken, lang);
        return Build(s.Email, message.Title,
        [
            message.Body,
            Link(L10n.T(lang, "alerts.mail.details"), baseUrl + message.Url),
            L10n.T(lang, "alerts.mail.why", L10n.AppName(lang), Region(s.Prefs), s.Prefs.MinMagnitude.ToString("0.0", CultureInfo.InvariantCulture)),
            L10n.T(lang, "alerts.mail.disclaimer"),
            Link(L10n.T(lang, "alerts.mail.unsubscribe"), unsubscribe),
        ], unsubscribe);
    }

    /// <summary>Admin mail (Turkish, like the panel).</summary>
    public static OutgoingMail Admin(string to, string subject, string body) => Build(to, subject, [body], null);

    public static string Region(EmailAlertPrefs p) => p.Region switch
    {
        AlertFilter.World => L10n.T(p.Lang, "alerts.region.world"),
        AlertFilter.Province when p.Provinces.Count > 0 => string.Join(", ", p.Provinces),
        _ => L10n.T(p.Lang, "alerts.region.tr"),
    };

    private sealed record Line(string Text, string? Url = null)
    {
        public static implicit operator Line(string text) => new(text);
    }

    private static Line Link(string text, string url) => new(text, url);

    private static OutgoingMail Build(string to, string subject, Line[] lines, string? unsubscribe)
    {
        var text = new StringBuilder();
        var html = new StringBuilder("<!DOCTYPE html><html><body style=\"font-family:system-ui,-apple-system,Segoe UI,sans-serif;font-size:15px;line-height:1.5;color:#1c1c1c\">");
        foreach (var line in lines)
        {
            if (line.Url is { } url)
            {
                text.Append(line.Text).Append(": ").Append(url).Append("\n\n");
                html.Append("<p><a href=\"").Append(Html.Encode(url)).Append("\">").Append(Html.Encode(line.Text)).Append("</a></p>");
            }
            else
            {
                text.Append(line.Text).Append("\n\n");
                html.Append("<p>").Append(Html.Encode(line.Text)).Append("</p>");
            }
        }

        html.Append("</body></html>");
        return new OutgoingMail(to, subject, text.ToString().TrimEnd(), html.ToString(), unsubscribe);
    }
}
