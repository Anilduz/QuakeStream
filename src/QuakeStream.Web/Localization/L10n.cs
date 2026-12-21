using System.Globalization;
using QuakeStream.Core;
using QuakeStream.Core.Querying;

namespace QuakeStream.Web.Localization;

/// <summary>
/// Turkish (default, at "/") and English (at "/en") texts and addresses. Two languages don't
/// justify resx files; one table keeps both translations of a string side by side.
/// </summary>
public static class L10n
{
    public const string Tr = "tr";
    public const string En = "en";

    public static readonly CultureInfo TrCulture = CultureInfo.GetCultureInfo("tr-TR");
    public static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en-GB");

    public static CultureInfo Culture(string lang) => lang == En ? EnCulture : TrCulture;

    /// <summary>Language of a site-relative path: "/en" and "/en/..." are English, everything else Turkish.</summary>
    public static string FromPath(string? path) =>
        path is not null && (path.Equals("/en", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/en/", StringComparison.OrdinalIgnoreCase)) ? En : Tr;

    public static string HomePath(string lang) => lang == En ? "/en" : "/";

    public static string PrivacyPath(string lang) => lang == En ? "/en/privacy" : "/aydinlatma-metni";

    public static string QuakePath(Earthquake q, string lang) => QuakePath(q.Id, lang);

    public static string QuakePath(string id, string lang) =>
        lang == En ? "/en/earthquake" + QuakeText.PathFor(id)["/deprem".Length..] : QuakeText.PathFor(id);

    /// <summary>Turkish pages show Türkiye time (UTC+3); English pages show UTC, as world feeds do.</summary>
    public static DateTimeOffset LocalTime(DateTimeOffset t, string lang) => lang == En ? t.ToUniversalTime() : QuakeText.ToTurkeyTime(t);

    public static string TimeZoneLabel(string lang) => lang == En ? "UTC" : "TSİ";

    public static string Place(Earthquake q, string lang)
    {
        if (q.Country is null || q.Country == "TR" || q.Location.Contains(Countries.Name(q.Country, "en"), StringComparison.OrdinalIgnoreCase)
            || q.Location.Contains(Countries.Name(q.Country, "tr"), StringComparison.OrdinalIgnoreCase))
        {
            return q.Location;
        }

        return $"{q.Location} · {Countries.Name(q.Country, lang)}";
    }

    public static string Describe(Earthquake q, string lang)
    {
        var c = Culture(lang);
        var t = LocalTime(q.OccurredAt, lang);
        return lang == En
            ? string.Format(CultureInfo.InvariantCulture, "Magnitude {0:0.0} ({1}) earthquake at {2:dd MMM yyyy HH:mm:ss} UTC, {3}, depth {4:0.#} km. Source: {5}.", q.Magnitude, q.MagnitudeType, t, Place(q, lang), q.DepthKm, q.Provider)
            : QuakeText.Describe(q) + (q.Country is { } cc && cc != "TR" ? $" Ülke: {Countries.Name(cc, "tr")}." : "");
    }

    /// <summary>Brand name: Sarsel on Turkish pages, QuakeStream on English ones.</summary>
    public static string AppName(string lang) => T(lang, "app.name");

    public static string T(string lang, string key) =>
        Texts.TryGetValue(key, out var t) ? (lang == En ? t.En : t.Tr) : key;

    public static string T(string lang, string key, params object[] args) => string.Format(Culture(lang), T(lang, key), args);

    private static readonly Dictionary<string, (string Tr, string En)> Texts = new(StringComparer.Ordinal)
    {
        ["app.tagline"] = ("Canlı deprem haritası", "Live earthquake map"),
        ["app.name"] = ("Sarsel", "QuakeStream"),
        ["app.title"] = ("Sarsel · Son depremler ve canlı deprem haritası: Türkiye ve dünya", "QuakeStream · Live earthquake map: Türkiye and the world"),
        ["app.description"] = ("Türkiye ve dünyadaki depremleri canlı harita üzerinde takip edin. AFAD, Kandilli ve USGS verileri, ülke ve il filtreleri, grafikler ve yakınınızdaki depremler.",
            "Follow earthquakes in Türkiye and around the world on a live map. AFAD, Kandilli and USGS data, country and province filters, charts and earthquakes near you."),
        ["state.live"] = ("● canlı", "● live"),
        ["state.lite"] = ("● hafif görünüm", "● light view"),
        ["lite.note"] = ("Yoğun trafik nedeniyle hafif görünümdesiniz. Liste ve harita her dakika kendiliğinden yenilenir.",
                         "Heavy traffic: you are on the light view. The list and map refresh by themselves every minute."),
        ["lite.near"] = ("Yakınımdaki depremler ve bildirimler hafif görünümde kapalı.", "Nearby earthquakes and alerts are off in the light view."),
        ["filters.apply"] = ("Uygula", "Apply"),
        ["state.reconnecting"] = ("yeniden bağlanıyor…", "reconnecting…"),
        ["state.connecting"] = ("bağlanıyor…", "connecting…"),
        ["stats.last24"] = ("son 24 saat", "last 24 hours"),
        ["stats.strongest"] = ("en büyük (24s)", "strongest (24h)"),
        ["stats.filtered"] = ("filtrede", "in filter"),
        ["sheet.list"] = ("Liste · {0} deprem", "List · {0} earthquakes"),
        ["sheet.map"] = ("Haritayı göster", "Show map"),
        ["alert.new"] = ("Yeni deprem:", "New earthquake:"),
        ["filters"] = ("Filtreler", "Filters"),
        ["range"] = ("Zaman aralığı", "Time range"),
        ["range.24h"] = ("24 saat", "24 hours"),
        ["range.7d"] = ("7 gün", "7 days"),
        ["range.30d"] = ("30 gün", "30 days"),
        ["minmag"] = ("Min. büyüklük:", "Min. magnitude:"),
        ["country"] = ("Ülke", "Country"),
        ["country.all"] = ("Tüm dünya", "Whole world"),
        ["country.sea"] = ("Deniz / okyanus", "Sea / ocean"),
        ["depth"] = ("Derinlik", "Depth"),
        ["depth.all"] = ("Tümü", "All"),
        ["depth.shallow"] = ("0–10 km (sığ)", "0–10 km (shallow)"),
        ["province"] = ("İl / bölge", "Province / region"),
        ["all"] = ("Tümü", "All"),
        ["heatmap"] = ("Yoğunluk haritası", "Density heatmap"),
        ["charts"] = ("Grafikler", "Charts"),
        ["chart.count"] = ("Deprem sayısı ({0})", "Earthquakes ({0})"),
        ["chart.magnitude"] = ("Büyüklük dağılımı", "Magnitude distribution"),
        ["chart.empty"] = ("Bu filtrede veri yok.", "No data for this filter."),
        ["chart.range"] = ("Aralık", "Range"),
        ["chart.countcol"] = ("Deprem sayısı", "Earthquakes"),
        ["chart.bar"] = ("{0}: {1} deprem", "{0}: {1} earthquakes"),
        ["near"] = ("Yakınımdaki depremler", "Earthquakes near me"),
        ["near.note"] = ("Konumunuza göre mesafeyi gösterir. Konum tarayıcınızda yaklaşık 1 km'ye yuvarlanır, yalnızca bu sayfa açıkken kullanılır ve kaydedilmez. Ayrıntılar:",
            "Shows distances from your location. Your location is rounded to about 1 km in your browser, used only while this page is open and never stored. Details:"),
        ["near.consent"] = ("Konumumun yalnızca yakınımdaki depremleri göstermek için işlenmesine açık rıza veriyorum.",
            "I explicitly consent to my location being processed only to show earthquakes near me."),
        ["near.use"] = ("Konumumu kullan", "Use my location"),
        ["near.locating"] = ("Konum alınıyor…", "Getting location…"),
        ["near.radius"] = ("Yarıçap", "Radius"),
        ["near.forget"] = ("Konumu unut", "Forget location"),
        ["near.none"] = ("Bu filtrede {0} km içinde deprem yok.", "No earthquakes within {0} km for this filter."),
        ["near.away"] = ("{0:0} km uzakta", "{0:0} km away"),
        ["near.error"] = ("Konum alınamadı.", "Could not get your location."),
        ["notify.consent"] = ("Bu sayfa açıkken yakınımdaki büyük depremler için tarayıcı bildirimi almak istiyorum.",
            "I want browser notifications for strong earthquakes near me while this page is open."),
        ["notify.threshold"] = ("Bildirim eşiği", "Notify from"),
        ["notify.on"] = ("Bildirimleri aç", "Turn on notifications"),
        ["notify.off"] = ("Bildirimleri kapat", "Turn off notifications"),
        ["notify.enabled"] = ("Açık. Bu sayfa açık kaldıkça {0} km içindeki M{1}+ depremler bildirilir.", "On. While this page is open, M{1}+ earthquakes within {0} km are notified."),
        ["notify.unsupported"] = ("Tarayıcınız bildirimleri desteklemiyor.", "Your browser does not support notifications."),
        ["notify.denied"] = ("Bildirim izni verilmedi. Tarayıcı ayarlarından değiştirebilirsiniz.", "Notification permission was not granted. You can change it in your browser settings."),
        ["notify.disabled"] = ("Bildirimler kapatıldı.", "Notifications turned off."),
        ["list"] = ("Depremler", "Earthquakes"),
        ["list.details"] = ("Ayrıntı ve paylaş", "Details and share"),
        ["list.more"] = ("İlk 100 deprem listeleniyor; haritada {0} deprem var.", "Showing the first 100; {0} earthquakes are on the map."),
        ["footer.data"] = ("Veri: AFAD ve Kandilli (Türkiye), USGS (dünya). Bilgilendirme amaçlıdır, resmi açıklamalar için AFAD'ı takip edin.",
            "Data: AFAD and Kandilli (Türkiye), USGS (world). For information only; follow official agencies for guidance."),
        ["privacy"] = ("Aydınlatma Metni", "Privacy notice"),
        ["map"] = ("Deprem haritası", "Earthquake map"),
        ["panel"] = ("Deprem listesi ve filtreler", "Earthquake list and filters"),
        ["back"] = ("← Canlı harita", "← Live map"),
        ["detail.magnitude"] = ("Büyüklük", "Magnitude"),
        ["detail.depth"] = ("Derinlik", "Depth"),
        ["detail.coords"] = ("Koordinat", "Coordinates"),
        ["detail.province"] = ("İl", "Province"),
        ["push.title"] = ("Deprem bildirimleri: site kapalıyken de haber alın", "Earthquake alerts: get notified even when the site is closed"),
        ["push.h1"] = ("Deprem bildirimleri", "Earthquake alerts"),
        ["push.description"] = ("Seçtiğiniz bölgede ve büyüklükte bir deprem olduğunda, site kapalıyken bile tarayıcı bildirimi alın. Ücretsiz, üyelik gerektirmez.",
            "Get a browser notification when an earthquake of the size and region you choose happens, even when the site is closed. Free, no sign-up."),
        ["push.lead"] = ("Seçtiğiniz bölgede ve büyüklükte bir deprem kaydedildiğinde tarayıcınız bildirim gösterir. Site açık olmasa da çalışır. Üyelik, e-posta ya da konum istemiyoruz.",
            "Your browser shows a notification when an earthquake of the size and region you choose is recorded. It works even when the site is closed. No sign-up, e-mail or location needed."),
        ["push.region"] = ("Bölge", "Region"),
        ["push.region.tr"] = ("Türkiye ve yakın çevresi", "Türkiye and nearby"),
        ["push.region.province"] = ("Yalnızca bir il", "One province only"),
        ["push.region.world"] = ("Tüm dünya (büyük depremler)", "Worldwide (large earthquakes)"),
        ["push.province"] = ("İl", "Province"),
        ["push.min"] = ("En az büyüklük", "Minimum magnitude"),
        ["push.consent"] = ("Deprem bildirimi gönderilebilmesi için tarayıcımın oluşturduğu abonelik bilgisinin ve seçtiğim ayarların işlenmesine ve bu bilginin tarayıcımın bildirim hizmeti aracılığıyla yurt dışına aktarılmasına, {0} açıklandığı şekilde açık rıza veriyorum.",
            "I give my explicit consent to the processing of the subscription created by my browser and my chosen settings in order to receive earthquake alerts, and to their transfer abroad through my browser's push service, as described in the {0}."),
        ["push.consent.link"] = ("aydınlatma metninde", "privacy notice"),
        ["push.on"] = ("Bildirimleri aç", "Turn on alerts"),
        ["push.save"] = ("Ayarları kaydet", "Save settings"),
        ["push.test"] = ("Deneme bildirimi gönder", "Send a test alert"),
        ["push.off"] = ("Bildirimleri kapat", "Turn off alerts"),
        ["push.how"] = ("Nasıl çalışır?", "How does it work?"),
        ["push.how1"] = ("AFAD, Kandilli ve USGS verileri dakikada bir kontrol edilir; yeni bir deprem ayarlarınıza uyuyorsa bildirim hemen gönderilir.",
            "AFAD, Kandilli and USGS data is checked every minute; when a new earthquake matches your settings, the alert goes out right away."),
        ["push.how2"] = ("Aynı deprem birden fazla kurum tarafından bildirildiğinde tek bildirim alırsınız.", "When several agencies report the same earthquake, you get one alert."),
        ["push.how3"] = ("Bildirimler bilgilendirme amaçlıdır, erken uyarı değildir. Resmi açıklamalar için AFAD'ı takip edin.",
            "Alerts are for information only and are not an early warning. Follow AFAD for official statements."),
        ["push.ios"] = ("iPhone ve iPad'de bildirim alabilmek için önce Safari'de Paylaş menüsünden \"Ana Ekrana Ekle\" ile siteyi ekleyin, sonra ana ekrandaki simgeden açıp bu sayfaya dönün.",
            "On iPhone and iPad, first add the site with Share, then \"Add to Home Screen\" in Safari, open it from the home screen icon and come back to this page."),
        ["push.link"] = ("Site kapalıyken de bildirim al", "Get alerts even when the site is closed"),
        ["push.short"] = ("Bildirimler", "Alerts"),
        ["push.msg.unsupported"] = ("Bu tarayıcı site kapalıyken bildirim göstermeyi desteklemiyor.", "This browser can't show notifications while the site is closed."),
        ["push.msg.denied"] = ("Bildirim izni verilmedi. Tarayıcınızın site ayarlarından izin verip tekrar deneyin.", "Notification permission was not granted. Allow it in your browser's site settings and try again."),
        ["push.msg.consent"] = ("Devam etmek için onay kutusunu işaretleyin.", "Tick the consent box to continue."),
        ["push.msg.on"] = ("Bildirimler açık. Ayarlarınıza uyan depremlerde haber vereceğiz.", "Alerts are on. We will notify you of earthquakes that match your settings."),
        ["push.msg.saved"] = ("Ayarlar kaydedildi.", "Settings saved."),
        ["push.msg.off"] = ("Bildirimler kapatıldı ve abonelik bilginiz silindi.", "Alerts are off and your subscription was deleted."),
        ["push.msg.test"] = ("Deneme bildirimi gönderildi.", "Test alert sent."),
        ["push.msg.wait"] = ("Bir dakika sonra tekrar deneyin.", "Try again in a minute."),
        ["push.msg.error"] = ("Bir sorun oluştu, lütfen biraz sonra tekrar deneyin.", "Something went wrong, please try again shortly."),
        ["push.msg.unavailable"] = ("Bildirim hizmeti şu an kapalı.", "The alert service is currently off."),
        ["date"] = ("Tarih", "Date"),
        ["date.clear"] = ("Tarihi temizle", "Clear date"),
        ["filters.reset"] = ("Filtreleri sıfırla", "Reset filters"),
        ["prov.title"] = ("{0} depremleri: son depremler ve istatistikler", "Earthquakes in {0}, Türkiye: latest events and statistics"),
        ["prov.h1"] = ("{0} depremleri", "Earthquakes in {0}"),
        ["prov.description"] = ("{0} ve çevresinde son 90 günde kaydedilen {1} deprem. En büyüğü {2}. Günlük grafik, son depremler ve harita. Veri: AFAD ve Kandilli.",
            "{1} earthquakes recorded in and around {0}, Türkiye in the last 90 days. Strongest: {2}. Daily chart, latest events and map. Data: AFAD and Kandilli."),
        ["prov.description.none"] = ("{0} ve çevresinde son 90 günde kayıtlı deprem yok. Güncel depremleri canlı haritada takip edin.",
            "No earthquakes recorded in and around {0}, Türkiye in the last 90 days. Follow the live map for new events."),
        ["prov.sub"] = ("AFAD ve Kandilli kayıtlarına göre, il sınırları içinde ve kıyısında", "From AFAD and Kandilli records, within the province and off its coast"),
        ["prov.count30"] = ("Son 30 gün", "Last 30 days"),
        ["prov.count4"] = ("M4 ve üzeri (30 gün)", "M4 or more (30 days)"),
        ["prov.strongest"] = ("En büyüğü (90 gün)", "Strongest (90 days)"),
        ["prov.last"] = ("Son deprem", "Latest"),
        ["prov.chart"] = ("Günlük deprem sayısı, son 30 gün", "Earthquakes per day, last 30 days"),
        ["prov.latest"] = ("Son depremler", "Latest earthquakes"),
        ["prov.latestsub"] = ("Son 90 gün, en yeniler üstte", "Last 90 days, newest first"),
        ["prov.none"] = ("Son 90 günde bu ilde kayıtlı deprem yok.", "No earthquakes recorded in this province in the last 90 days."),
        ["prov.map"] = ("Haritada göster", "Show on the map"),
        ["prov.all"] = ("Tüm iller", "All provinces"),
        ["prov.more"] = ("{0} deprem daha var; tamamı için haritayı ve API'yi kullanın.", "{0} more; use the map or the API for all of them."),
        ["provs.title"] = ("İllere göre depremler: Türkiye'nin 81 ili", "Earthquakes by province: all 81 provinces of Türkiye"),
        ["provs.h1"] = ("İllere göre depremler", "Earthquakes by province"),
        ["provs.description"] = ("Türkiye'nin 81 ilinde son 30 günde kaydedilen deprem sayıları ve en büyük depremler. Her il için ayrıntılı sayfa. Veri: AFAD ve Kandilli.",
            "Earthquake counts and the strongest events of the last 30 days in all 81 provinces of Türkiye, with a page for each. Data: AFAD and Kandilli."),
        ["provs.sub"] = ("Son 30 gün. Bir ile tıklayınca o ilin sayfası açılır.", "Last 30 days. Pick a province to open its page."),
        ["provs.name"] = ("İl", "Province"),
        ["provs.count"] = ("Deprem", "Earthquakes"),
        ["provs.max"] = ("En büyük", "Strongest"),
        ["provs.link"] = ("İllere göre depremler", "Earthquakes by province"),
        ["detail.country"] = ("Ülke", "Country"),
        ["detail.source"] = ("Kaynak", "Source"),
        ["detail.utc"] = ("Zaman (UTC)", "Time (UTC)"),
        ["detail.mapalt"] = ("Depremin konumu haritada", "Location of the earthquake on a map"),
        ["detail.title"] = ("M{0} deprem: {1} · {2}", "M{0} earthquake: {1} · {2}"),
        ["detail.nearby"] = ("Yakın bölgedeki diğer depremler", "Other earthquakes nearby"),
        ["detail.nearbysub"] = ("50 km içinde, son 30 gün", "Within 50 km, last 30 days"),
        ["detail.disclaimer"] = ("Bilgilendirme amaçlıdır; erken uyarı sistemi değildir. Resmi açıklamalar için AFAD'ı takip edin.",
            "For information only; this is not an early-warning system. Follow official agencies for guidance."),
        ["share"] = ("Paylaş", "Share"),
        ["share.copy"] = ("Bağlantıyı kopyala", "Copy link"),
        ["share.copied"] = ("Bağlantı kopyalandı.", "Link copied."),
        ["notfound.title"] = ("Sayfa bulunamadı", "Page not found"),
        ["notfound.text"] = ("Aradığınız sayfa yok ya da taşınmış olabilir.", "The page you are looking for does not exist or has moved."),
        ["lang.switch"] = ("English", "Türkçe"),
        ["home"] = ("Ana sayfa", "Home"),

        // embed
        ["embed.link"] = ("Sitenize ekleyin", "Embed"),
        ["embed.list.title"] = ("Son depremler", "Latest earthquakes"),
        ["embed.map.title"] = ("Deprem haritası", "Earthquake map"),
        ["embed.empty"] = ("Bu filtreye uyan deprem yok (son 30 gün).", "No earthquakes match this filter (last 30 days)."),
        ["embed.depth"] = ("Derinlik", "Depth"),
        ["embed.details"] = ("Ayrıntılar", "Details"),
        ["embed.source"] = ("Kaynak", "Source"),
        ["embed.title"] = ("Sitenize ekleyin: son depremler listesi ve deprem haritası", "Embed a live earthquake list or map on your site"),
        ["embed.description"] = ("Son depremler listesini veya deprem haritasını iframe ile kendi sitenize ekleyin. Ücretsiz, çerezsiz, her dakika güncellenir. Açık JSON, GeoJSON ve RSS API'si.",
            "Add a live list of the latest earthquakes or a small earthquake map to your site with an iframe. Free, cookie-free, refreshed every minute. Open JSON, GeoJSON and RSS API."),
        ["embed.h1"] = ("Sitenize ekleyin", "Embed on your site"),
        ["embed.lead"] = ("Son depremler listesini ya da küçük bir deprem haritasını kendi sitenizde gösterin. Seçenekleri belirleyin, önizlemeye bakın, kodu kopyalayıp sayfanıza yapıştırın.",
            "Show the latest earthquakes or a small earthquake map on your own site. Pick the options, check the preview, then copy the code into your page."),
        ["embed.builder"] = ("Kod oluşturucu", "Widget builder"),
        ["embed.kind"] = ("Tür", "Type"),
        ["embed.region"] = ("Bölge", "Region"),
        ["embed.region.tr"] = ("Türkiye", "Türkiye"),
        ["embed.region.world"] = ("Dünya", "World"),
        ["embed.province"] = ("İl (isteğe bağlı)", "Province (optional)"),
        ["embed.province.all"] = ("Tüm iller", "All provinces"),
        ["embed.min"] = ("En küçük büyüklük", "Minimum magnitude"),
        ["embed.count"] = ("Deprem sayısı (5–50)", "Number of earthquakes (5–50)"),
        ["embed.theme"] = ("Tema", "Theme"),
        ["embed.theme.auto"] = ("Otomatik", "Automatic"),
        ["embed.theme.light"] = ("Açık", "Light"),
        ["embed.theme.dark"] = ("Koyu", "Dark"),
        ["embed.lang"] = ("Dil", "Language"),
        ["embed.height"] = ("Yükseklik (px)", "Height (px)"),
        ["embed.preview"] = ("Önizleme", "Preview"),
        ["embed.code"] = ("Sayfanıza yapıştırılacak kod", "Code to paste into your page"),
        ["embed.copy"] = ("Kodu kopyala", "Copy code"),
        ["embed.copied"] = ("Kod kopyalandı.", "Code copied."),
        ["embed.cache"] = ("Pencere her dakika kendiliğinden yenilenir. Çerez bırakmaz, analiz aracı yüklemez.", "The widget refreshes itself every minute. It sets no cookies and loads no analytics."),
        ["embed.terms"] = ("Kullanım koşulları", "Terms of use"),
        ["embed.terms.attribution"] = ("Pencerenin altındaki Sarsel bağlantısı ve kaynak satırı (AFAD, Kandilli, USGS) görünür kalmalıdır. API verisini kendi tasarımınızda gösteriyorsanız veri kaynağını ve Sarsel'i belirtin.",
            "Keep the QuakeStream link and the source line (AFAD, Kandilli, USGS) at the bottom of the widget visible. If you show API data in your own design, credit the data source and QuakeStream."),
        ["embed.terms.free"] = ("Pencereler ve API ücretsizdir, kayıt gerektirmez. Hizmet olduğu gibi sunulur: kesintisiz çalışacağı, verinin eksiksiz, doğru ya da güncel olacağı garanti edilmez.",
            "The widgets and the API are free and need no sign-up. They are provided as is, with no warranty that they will be available or that the data is complete, correct or current."),
        ["embed.terms.privacy"] = ("Pencere çerez bırakmaz ve ziyaretçileri izlemez; API ise IP adreslerini yalnızca aşırı kullanımı sınırlamak için kısa süre bellekte sayar. Harita penceresi, harita görsellerini OpenStreetMap ya da CARTO sunucularından yükler. Sitenizin aydınlatma metninde bu üçüncü taraf içeriği belirtmeniz önerilir.",
            "The widget sets no cookies and does not track visitors; the API only counts IP addresses briefly in memory to limit overuse. The map widget loads map tiles from OpenStreetMap or CARTO servers. Consider mentioning this third-party content in your site's privacy notice."),
        ["embed.terms.warning"] = ("Bilgilendirme amaçlıdır; erken uyarı sistemi değildir. Deprem sırasında ve sonrasında AFAD'ın ve yetkililerin açıklamalarını izleyin.",
            "For information only; this is not an early-warning system. During and after an earthquake follow official agencies."),
        ["embed.api"] = ("Açık API", "Open API"),
        ["embed.api.lead"] = ("Aynı veriyi JSON, GeoJSON ve RSS olarak da alabilirsiniz. Anahtar gerekmez; yalnızca GET istekleri kabul edilir. Zamanlar UTC'dir.",
            "The same data is available as JSON, GeoJSON and RSS. No key is needed; only GET requests are accepted. Times are in UTC."),
        ["embed.api.endpoint"] = ("Adres", "Endpoint"),
        ["embed.api.what"] = ("Ne döner", "Returns"),
        ["embed.api.quakes"] = ("Filtreye uyan depremler, en yenisi önce.", "Earthquakes matching the filter, newest first."),
        ["embed.api.one"] = ("Tek bir deprem (id örneği: afad:654321). Bulunamazsa 404.", "A single event (id example: afad:654321). 404 if unknown."),
        ["embed.api.stats"] = ("Toplam kayıt, son 24 saatteki deprem sayısı, en büyüğü ve şiddete göre dağılım.", "Total count, the number and strongest of the last 24 hours, and counts by severity."),
        ["embed.api.geojson"] = ("/api/quakes ile aynı filtreler, GeoJSON FeatureCollection olarak.", "Same filters as /api/quakes, as a GeoJSON FeatureCollection."),
        ["embed.api.rss"] = ("Son 50 deprem için RSS 2.0 akışı.", "RSS 2.0 feed of the latest 50 events."),
        ["embed.api.openapi"] = ("Makine tarafından okunabilir OpenAPI tanımı.", "Machine-readable OpenAPI description."),
        ["embed.api.params"] = ("/api/quakes ve /api/quakes.geojson parametreleri", "Parameters of /api/quakes and /api/quakes.geojson"),
        ["embed.p.limit"] = ("Kayıt sayısı, 1–2000 (varsayılan 200).", "Number of events, 1–2000 (default 200)."),
        ["embed.p.mag"] = ("Büyüklük aralığı, örneğin minMagnitude=3.", "Magnitude range, e.g. minMagnitude=3."),
        ["embed.p.hours"] = ("Son N saat (en çok bir yıl). from verilirse kullanılmaz.", "Last N hours (up to a year). Ignored when from is given."),
        ["embed.p.fromto"] = ("Zaman aralığı, ISO 8601 (örneğin 2026-02-06T00:00:00Z).", "Time range, ISO 8601 (e.g. 2026-02-06T00:00:00Z)."),
        ["embed.p.country"] = ("Ülke, ISO 3166-1 alfa-2 kodu (TR, GR…).", "Country, ISO 3166-1 alpha-2 code (TR, GR…)."),
        ["embed.p.province"] = ("Türkiye'de il; Türkçe karakterle ya da karaktersiz (balikesir).", "Province in Türkiye, with or without Turkish letters (balikesir)."),
        ["embed.p.depth"] = ("Derinlik aralığı, km.", "Depth range in km."),
        ["embed.p.rss"] = ("/feed.xml parametreleri: minMagnitude (varsayılan 3.0), country, lang (tr ya da en).", "/feed.xml parameters: minMagnitude (default 3.0), country, lang (tr or en)."),
        ["embed.api.example"] = ("Örnek istek ve yanıt", "Example request and response"),
        ["embed.api.sample"] = ("Yanıttaki değerler örnektir. severity: 0 küçük, 1 hafif, 2 güçlü, 3 büyük (M3, M4.5 ve M6 eşikleri).", "The values above are made up. severity: 0 minor, 1 light, 2 strong, 3 major (thresholds M3, M4.5 and M6)."),
        ["embed.api.limits"] = ("Sınırlar ve önbellek", "Limits and caching"),
        ["embed.api.rate"] = ("IP adresi başına {1} saniyede en çok {0} istek. Aşılırsa 429 Too Many Requests döner; Retry-After başlığı kaç saniye sonra yeniden deneyebileceğinizi söyler.",
            "At most {0} requests per {1} seconds per IP address. Above that the API answers 429 Too Many Requests with a Retry-After header saying when to try again."),
        ["embed.api.cors"] = ("CORS açıktır: tarayıcıdan, her siteden GET isteği yapılabilir.", "CORS is open: browsers may send GET requests from any site."),
        ["embed.api.cachenote"] = ("Yanıtlar sunucuda 20 saniye önbelleklenir; dakikada bir sorgulamak yeterlidir.", "Responses are cached on the server for 20 seconds; polling once a minute is plenty."),
        ["embed.disclaimer"] = ("Veri: AFAD ve Kandilli (Türkiye), USGS (dünya). Bilgilendirme amaçlıdır, hiçbir garanti verilmez ve erken uyarı sistemi değildir.",
            "Data: AFAD and Kandilli (Türkiye), USGS (world). For information only, with no warranty; not an early-warning system."),
    };
}
