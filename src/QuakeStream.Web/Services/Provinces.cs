using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Services;

/// <summary>Türkiye's 81 provinces, with the ASCII slug used in page addresses (<c>/il/kahramanmaras</c>).</summary>
public static class Provinces
{
    public sealed record Province(string Name, string Slug);

    public static readonly IReadOnlyList<Province> All =
    [
        .. new[]
        {
            "Adana", "Adıyaman", "Afyonkarahisar", "Ağrı", "Aksaray", "Amasya", "Ankara", "Antalya", "Ardahan", "Artvin",
            "Aydın", "Balıkesir", "Bartın", "Batman", "Bayburt", "Bilecik", "Bingöl", "Bitlis", "Bolu", "Burdur",
            "Bursa", "Çanakkale", "Çankırı", "Çorum", "Denizli", "Diyarbakır", "Düzce", "Edirne", "Elazığ", "Erzincan",
            "Erzurum", "Eskişehir", "Gaziantep", "Giresun", "Gümüşhane", "Hakkari", "Hatay", "Iğdır", "Isparta", "İstanbul",
            "İzmir", "Kahramanmaraş", "Karabük", "Karaman", "Kars", "Kastamonu", "Kayseri", "Kilis", "Kırıkkale", "Kırklareli",
            "Kırşehir", "Kocaeli", "Konya", "Kütahya", "Malatya", "Manisa", "Mardin", "Mersin", "Muğla", "Muş",
            "Nevşehir", "Niğde", "Ordu", "Osmaniye", "Rize", "Sakarya", "Samsun", "Şanlıurfa", "Siirt", "Sinop",
            "Şırnak", "Sivas", "Tekirdağ", "Tokat", "Trabzon", "Tunceli", "Uşak", "Van", "Yalova", "Yozgat", "Zonguldak",
        }.Order(StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), false)).Select(name => new Province(name, QuakeText.Fold(name)))
    ];

    private static readonly Dictionary<string, Province> BySlug = All.ToDictionary(p => p.Slug, StringComparer.Ordinal);

    /// <summary>Finds a province by slug or by any spelling of its name ("KAHRAMANMARAS", "Kahramanmaraş").</summary>
    public static Province? Find(string? value) => BySlug.GetValueOrDefault(QuakeText.Fold(value));

    public static string PagePath(Province p, string lang) => lang == "en" ? $"/en/province/{p.Slug}" : $"/il/{p.Slug}";

    public static string IndexPath(string lang) => lang == "en" ? "/en/provinces" : "/iller";
}
