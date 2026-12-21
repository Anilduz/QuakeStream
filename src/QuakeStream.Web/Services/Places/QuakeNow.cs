using System.Globalization;
using System.Text.Json;
using QuakeStream.Core;
using QuakeStream.Core.Querying;
using QuakeStream.Web.Localization;

namespace QuakeStream.Web.Services.Places;

/// <summary>
/// "Az önce deprem mi oldu?" answers from live data, for Türkiye or one province:
/// one sentence on top, the last 24 hours below, and FAQ structured data built from the same facts.
/// </summary>
public static class QuakeNow
{
    /// <summary>Türkiye records dozens of tiny events a day; the national answer counts from this magnitude.</summary>
    public const double NationalMinMagnitude = 2.5;

    public static readonly TimeSpan RecentWindow = TimeSpan.FromHours(1);

    /// <summary>The five provinces with their own short address (<c>/istanbul-da-deprem-mi-oldu</c>).</summary>
    public static readonly IReadOnlyList<string> AliasProvinces = ["istanbul", "izmir", "ankara", "malatya", "kahramanmaras"];

    public sealed record Answer(
        bool Recent,
        string Sentence,
        Earthquake? Latest,
        IReadOnlyList<Earthquake> Last24h,
        double MinMagnitude);

    public sealed record Faq(string Question, string Text);

    public static string PagePath(string lang) => lang == L10n.En ? "/en/was-there-an-earthquake-just-now" : "/az-once-deprem-mi-oldu";

    /// <summary>Province question page; for the five big cities the Turkish address is the short alias.</summary>
    public static string PagePath(Provinces.Province p, string lang) =>
        lang == L10n.En ? $"/en/province/{p.Slug}/earthquake-now"
        : AliasProvinces.Contains(p.Slug) ? AliasPath(p)
        : $"/il/{p.Slug}/deprem-mi-oldu";

    public static string AliasPath(Provinces.Province p) => $"/{p.Slug}-{TurkishSuffix.LocativeEnding(p.Name)}-deprem-mi-oldu";

    /// <summary>The scope's events (Türkiye or one province), newest first.</summary>
    public static IEnumerable<Earthquake> InScope(IEnumerable<Earthquake> quakes, Provinces.Province? province) =>
        quakes.Where(Districts.IsTurkey)
            .Where(q => province is null || QuakeText.Fold(QuakeText.ProvinceOf(q)) == province.Slug)
            .OrderByDescending(q => q.OccurredAt);

    public static Answer Build(IEnumerable<Earthquake> quakes, DateTimeOffset now, string lang, Provinces.Province? province = null)
    {
        var minMag = province is null ? NationalMinMagnitude : 0;
        var scoped = InScope(quakes, province).Where(q => q.OccurredAt <= now.AddMinutes(1)).ToList();
        var last24 = scoped.Where(q => q.OccurredAt >= now.AddDays(-1)).ToList();
        var latest = scoped.FirstOrDefault(q => q.Magnitude >= minMag);
        var recent = latest is not null && now - latest.OccurredAt <= RecentWindow;
        return new Answer(recent, Sentence(latest, recent, now, lang, province, minMag), latest, last24, minMag);
    }

    private static string Sentence(Earthquake? latest, bool recent, DateTimeOffset now, string lang, Provinces.Province? province, double minMag)
    {
        var where = Where(lang, province);
        var none = minMag > 0
            ? L10n.T(lang, "now.none.min", string.Create(CultureInfo.InvariantCulture, $"M{minMag:0.0}"))
            : L10n.T(lang, "now.none.any");
        if (latest is null)
        {
            return L10n.T(lang, "now.never", where, none);
        }

        return recent
            ? L10n.T(lang, "now.yes", Ago(latest.OccurredAt, now, lang), Clock(latest, lang), Place(latest, lang), Mag(latest))
            : L10n.T(lang, "now.no", where, none, Ago(latest.OccurredAt, now, lang), Clock(latest, lang), Place(latest, lang), Mag(latest));
    }

    /// <summary>"Türkiye'de" / "Malatya'da" on Turkish pages, the bare name on English ones.</summary>
    private static string Where(string lang, Provinces.Province? province) =>
        province is null ? L10n.T(lang, "now.turkey.in") : lang == L10n.En ? province.Name : TurkishSuffix.Locative(province.Name);

    /// <summary>FAQPage questions and answers: two from live data and one fixed explanation of the official sources.</summary>
    public static IReadOnlyList<Faq> Faqs(Answer answer, string lang, Provinces.Province? province)
    {
        var where = Where(lang, province);
        var strongest = answer.Last24h.OrderByDescending(q => q.Magnitude).ThenByDescending(q => q.OccurredAt).FirstOrDefault();
        var count = strongest is null
            ? L10n.T(lang, "now.faq.count.none", where)
            : L10n.T(lang, "now.faq.count.a", where, answer.Last24h.Count, answer.Last24h.Count(q => q.Magnitude >= 3),
                Place(strongest, lang), Mag(strongest), Clock(strongest, lang));
        return
        [
            new Faq(Question(lang, province), answer.Sentence),
            new Faq(L10n.T(lang, "now.faq.count", where), count),
            new Faq(L10n.T(lang, "now.faq.where"), L10n.T(lang, "now.faq.where.a")),
        ];
    }

    public static string Question(string lang, Provinces.Province? province) =>
        province is null ? L10n.T(lang, "now.q") : L10n.T(lang, "now.q.prov", Where(lang, province));

    public static string FaqJsonLd(IReadOnlyList<Faq> faqs) => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["@context"] = "https://schema.org",
        ["@type"] = "FAQPage",
        ["mainEntity"] = faqs.Select(f => new Dictionary<string, object>
        {
            ["@type"] = "Question",
            ["name"] = f.Question,
            ["acceptedAnswer"] = new Dictionary<string, object> { ["@type"] = "Answer", ["text"] = f.Text },
        }).ToArray(),
    }).Replace("</", "<\\/", StringComparison.Ordinal);

    public static string Mag(Earthquake q) => string.Create(CultureInfo.InvariantCulture, $"M{q.Magnitude:0.0}");

    /// <summary>"14:32 TSİ" on Turkish pages, "11:32 UTC" on English ones; the date is added when it is not today.</summary>
    public static string Clock(Earthquake q, string lang)
    {
        var t = L10n.LocalTime(q.OccurredAt, lang);
        return $"{t.ToString("d MMMM HH:mm", L10n.Culture(lang))} {L10n.TimeZoneLabel(lang)}";
    }

    public static string Ago(DateTimeOffset t, DateTimeOffset now, string lang)
    {
        var span = now - t;
        if (span < TimeSpan.FromMinutes(1))
        {
            return L10n.T(lang, "now.ago.now");
        }

        var (n, unit) = span < TimeSpan.FromHours(1) ? ((int)span.TotalMinutes, "m")
            : span < TimeSpan.FromDays(1) ? ((int)span.TotalHours, "h")
            : ((int)span.TotalDays, "d");
        return n == 1 ? L10n.T(lang, $"now.ago.{unit}1") : L10n.T(lang, $"now.ago.{unit}", n);
    }

    public static string Place(Earthquake q, string lang) => lang == L10n.En ? PlaceEn(q) : PlaceTr(q);

    /// <summary>"Malatya Yeşilyurt'ta", "Malatya'da", or "Ege Denizi merkezli" when no province is known.</summary>
    public static string PlaceTr(Earthquake q)
    {
        var province = Provinces.Find(QuakeText.ProvinceOf(q));
        if (province is null)
        {
            return $"{q.Location} merkezli";
        }

        var district = Districts.NamedIn(q);
        return district is null || district.Name == province.Name
            ? TurkishSuffix.Locative(province.Name)
            : $"{province.Name} {TurkishSuffix.Locative(district.Name)}";
    }

    public static string PlaceEn(Earthquake q)
    {
        var province = Provinces.Find(QuakeText.ProvinceOf(q));
        if (province is null)
        {
            return L10n.Place(q, L10n.En);
        }

        var district = Districts.NamedIn(q);
        return district is null || district.Name == province.Name ? province.Name : $"{district.Name}, {province.Name}";
    }
}
