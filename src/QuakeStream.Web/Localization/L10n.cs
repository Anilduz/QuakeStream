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

        // alerts
        ["alerts.region.provinces"] = ("Seçtiğim iller", "Selected provinces"),
        ["alerts.region.tr"] = ("Türkiye ve yakın çevresi", "Türkiye and nearby"),
        ["alerts.region.world"] = ("tüm dünya", "worldwide"),
        ["alerts.provinces"] = ("İller (en fazla {0})", "Provinces (up to {0})"),
        ["push.msg.provinces"] = ("En az bir il seçin.", "Pick at least one province."),
        ["alerts.email.h2"] = ("E-posta ile uyarı", "Alerts by e-mail"),
        ["alerts.email.lead"] = ("Tarayıcı bildirimi kullanamıyorsanız, seçtiğiniz bölgede ve büyüklükte bir deprem olduğunda e-posta alın. Adresinize bir onay bağlantısı göndeririz; onaylamadığınız sürece uyarı gönderilmez.",
            "If you can't use browser notifications, get an e-mail when an earthquake matching your region and magnitude is recorded. We send a confirmation link first; no alerts are sent until you confirm."),
        ["alerts.email.address"] = ("E-posta adresi", "E-mail address"),
        ["alerts.email.consent"] = ("E-posta adresimin ve seçtiğim ayarların yalnızca deprem uyarısı göndermek amacıyla işlenmesine ve e-postaların iletilmesi için sitenin e-posta gönderim hizmeti sağlayıcısına aktarılmasına, {0} açıklandığı şekilde açık rıza veriyorum.",
            "I give my explicit consent to the processing of my e-mail address and chosen settings only to send earthquake alerts, and to their transfer to the site's e-mail delivery provider to send the mails, as described in the {0}."),
        ["alerts.email.submit"] = ("Onay e-postası gönder", "Send confirmation e-mail"),
        ["alerts.email.note"] = ("Her e-postada tek tıkla abonelikten çıkma bağlantısı bulunur; çıktığınızda adresiniz silinir. Uyarılar ticari ileti değildir, reklam içermez. Bir adrese saatte en fazla birkaç uyarı gönderilir.",
            "Every e-mail has a one-click unsubscribe link; unsubscribing deletes your address. Alerts are not commercial messages and carry no advertising. An address gets at most a few alerts per hour."),
        ["alerts.email.msg.sent"] = ("İsteğiniz alındı. Adres geçerliyse birkaç dakika içinde bir onay e-postası gelecek; uyarılar bağlantıya tıkladıktan sonra başlar.",
            "Request received. If the address is valid, a confirmation e-mail will arrive within a few minutes; alerts start once you click the link."),
        ["alerts.email.msg.consent"] = ("Devam etmek için açık rıza kutusunu işaretleyin.", "Tick the consent box to continue."),
        ["alerts.email.msg.invalid"] = ("Geçerli bir e-posta adresi girin.", "Enter a valid e-mail address."),
        ["alerts.email.msg.provinces"] = ("En az bir il seçin.", "Pick at least one province."),
        ["alerts.email.msg.many"] = ("En fazla {0} il seçebilirsiniz.", "You can pick up to {0} provinces."),
        ["alerts.email.msg.wait"] = ("Çok fazla deneme yapıldı. Lütfen biraz sonra tekrar deneyin.", "Too many attempts. Please try again later."),
        ["alerts.email.msg.error"] = ("Bir sorun oluştu, lütfen biraz sonra tekrar deneyin.", "Something went wrong, please try again shortly."),
        ["alerts.email.msg.unavailable"] = ("E-posta uyarıları şu an kapalı.", "E-mail alerts are currently off."),
        ["alerts.mail.confirm.subject"] = ("{0}: deprem e-posta uyarılarını onaylayın", "{0}: confirm your earthquake e-mail alerts"),
        ["alerts.mail.confirm.intro"] = ("{0} deprem e-posta uyarıları için bu adres girildi. Uyarı almak istiyorsanız aşağıdaki bağlantıyı açıp onaylayın.",
            "This address was entered for {0} earthquake e-mail alerts. To receive alerts, open the link below and confirm."),
        ["alerts.mail.confirm.action"] = ("Aboneliği onayla", "Confirm subscription"),
        ["alerts.mail.confirm.expiry"] = ("Bağlantı {0} saat geçerlidir.", "The link is valid for {0} hours."),
        ["alerts.mail.confirm.ignore"] = ("Bu isteği siz yapmadıysanız e-postayı yok sayabilirsiniz; onaylanmayan kayıt {0} saat içinde silinir ve size başka e-posta gönderilmez.",
            "If you didn't ask for this, ignore this e-mail; the unconfirmed sign-up is deleted within {0} hours and you will get no more mail."),
        ["alerts.mail.delete"] = ("Kaydı hemen sil", "Delete it now"),
        ["alerts.mail.details"] = ("Ayrıntılar ve harita", "Details and map"),
        ["alerts.mail.why"] = ("Bu e-postayı {0} üzerinde {1} için M{2} ve üzeri depremlerde e-posta uyarısına abone olduğunuz için alıyorsunuz.",
            "You get this e-mail because you subscribed to {0} alerts for M{2}+ earthquakes, region: {1}."),
        ["alerts.mail.disclaimer"] = ("Bilgilendirme amaçlıdır; erken uyarı değildir. Resmi açıklamalar için AFAD'ı takip edin.",
            "For information only; this is not an early warning. Follow official agencies for guidance."),
        ["alerts.mail.unsubscribe"] = ("Abonelikten çık (adresiniz silinir)", "Unsubscribe (deletes your address)"),
        ["alerts.page.confirm.title"] = ("E-posta uyarılarını onaylayın", "Confirm e-mail alerts"),
        ["alerts.page.confirm.text"] = ("Deprem e-posta uyarılarını başlatmak için düğmeye basın.", "Press the button to start earthquake e-mail alerts."),
        ["alerts.page.confirm.button"] = ("Onayla", "Confirm"),
        ["alerts.page.confirmed.title"] = ("E-posta uyarıları açık", "E-mail alerts are on"),
        ["alerts.page.confirmed.text"] = ("Teşekkürler. Ayarlarınıza uyan depremlerde e-posta göndereceğiz. Her e-postada abonelikten çıkma bağlantısı bulunur.",
            "Thank you. We will e-mail you about earthquakes that match your settings. Every e-mail has an unsubscribe link."),
        ["alerts.page.invalid.title"] = ("Bağlantı geçersiz", "Link not valid"),
        ["alerts.page.invalid.text"] = ("Bu onay bağlantısı kullanılmış ya da süresi dolmuş. Bildirimler sayfasından yeniden abone olabilirsiniz.",
            "This confirmation link was already used or has expired. You can sign up again on the alerts page."),
        ["alerts.page.unsub.title"] = ("Abonelikten çık", "Unsubscribe"),
        ["alerts.page.unsub.text"] = ("Düğmeye bastığınızda e-posta uyarıları durur ve adresiniz kayıtlarımızdan silinir.",
            "Press the button to stop e-mail alerts; your address is deleted from our records."),
        ["alerts.page.unsub.button"] = ("Abonelikten çık", "Unsubscribe"),
        ["alerts.page.unsubscribed.title"] = ("Abonelikten çıktınız", "You are unsubscribed"),
        ["alerts.page.unsubscribed.text"] = ("Bu adres e-posta uyarı listemizde değil; kayıt silindi ve size uyarı gönderilmeyecek.",
            "This address is not on our alert list; the record was deleted and you will get no more alerts."),
        // felt
        ["felt.h2"] = ("Hissettiniz mi?", "Did you feel it?"),
        ["felt.lead"] = ("Bu depremi hissettiyseniz bildirin. Bildirimler yaklaşık 10 km'lik karelerde toplanır ve hissedilme haritasında gösterilir.",
            "If you felt this earthquake, tell us. Reports are grouped into squares of about 10 km and shown on the felt map."),
        ["felt.summary"] = ("{0} kişi hissettiğini bildirdi, en uzak {1} km.", "{0} people reported feeling it, farthest {1} km away."),
        ["felt.summary.short"] = ("{0} kişi hissettiğini bildirdi.", "{0} people reported feeling it."),
        ["felt.none"] = ("Henüz hissettim bildirimi yok.", "No felt reports yet."),
        ["felt.mapnote"] = ("Haritada yalnızca en az {0} bildirim olan kareler gösterilir; renk o karedeki bildirimlerin ortanca şiddetidir.",
            "The map only shows squares with at least {0} reports; the colour is the median intensity reported there."),
        ["felt.mapalt"] = ("Hissedilme haritası", "Felt intensity map"),
        ["felt.legend"] = ("Ortanca şiddet", "Median intensity"),
        ["felt.cell"] = ("{0} bildirim · şiddet ≈ {1}", "{0} reports · intensity ≈ {1}"),
        ["felt.intensity"] = ("Ne kadar hissettiniz?", "How strongly did you feel it?"),
        ["felt.level.hafif"] = ("Hafif hissettim", "Lightly, I just noticed it"),
        ["felt.level.orta"] = ("Orta, eşyalar sallandı", "Moderately, things shook"),
        ["felt.level.guclu"] = ("Güçlü, korktum", "Strongly, it frightened me"),
        ["felt.level.hasar"] = ("Hasar gördüm", "I saw damage"),
        ["felt.where"] = ("Neredeydiniz?", "Where were you?"),
        ["felt.province"] = ("İl", "Province"),
        ["felt.province.pick"] = ("İl seçin", "Choose a province"),
        ["felt.or"] = ("ya da", "or"),
        ["felt.locate"] = ("Konumumu kullan", "Use my location"),
        ["felt.locate.help"] = ("Konumunuz tarayıcınızda yaklaşık 10 km'lik kareye yuvarlanır; tam konumunuz gönderilmez.",
            "Your position is rounded in your browser to a square of about 10 km; your exact position is not sent."),
        ["felt.locate.ok"] = ("Yaklaşık konumunuz alındı; il seçimi yerine bu kullanılacak.", "Approximate location set; it will be used instead of the province."),
        ["felt.locate.fail"] = ("Konum alınamadı. İl seçerek devam edebilirsiniz.", "Could not get your location. You can choose a province instead."),
        ["felt.locate.clear"] = ("Konumu kaldır", "Remove location"),
        ["felt.consent"] = ("Hissettim bildirimimin (seçtiğim şiddet ve yaklaşık 10 km'lik konum karesi) hissedilme haritası oluşturmak amacıyla işlenmesine ve 90 gün saklanmasına, {0} açıklandığı şekilde açık rıza veriyorum.",
            "I give my explicit consent to my felt report (the intensity I chose and a location square of about 10 km) being processed to build the felt map and kept for 90 days, as described in the {0}."),
        ["felt.consent.link"] = ("aydınlatma metninde", "privacy notice"),
        ["felt.submit"] = ("Hissettim", "I felt it"),
        ["felt.closed"] = ("Bu deprem 7 günden eski olduğu için yeni bildirim alınmıyor.", "This earthquake is more than 7 days old, so new reports are not accepted."),
        ["felt.done"] = ("Bu deprem için bildiriminizi aldık. Teşekkürler.", "We have your report for this earthquake. Thank you."),
        ["felt.msg.ok"] = ("Teşekkürler, bildiriminiz alındı.", "Thank you, your report was received."),
        ["felt.msg.consent"] = ("Göndermek için onay kutusunu işaretleyin.", "Tick the consent box to send your report."),
        ["felt.msg.intensity"] = ("Ne kadar hissettiğinizi seçin.", "Choose how strongly you felt it."),
        ["felt.msg.location"] = ("Bir il seçin ya da konumunuzu kullanın.", "Choose a province or use your location."),
        ["felt.msg.far"] = ("Seçtiğiniz yer depremin merkezine çok uzak.", "The place you chose is too far from the epicentre."),
        ["felt.msg.closed"] = ("Bu deprem için bildirim süresi doldu (7 gün).", "Reports for this earthquake are closed (7 days)."),
        ["felt.msg.already"] = ("Bu deprem için bu tarayıcıdan zaten bildirim gönderdiniz.", "You have already sent a report for this earthquake from this browser."),
        ["felt.msg.rate"] = ("Kısa sürede çok fazla bildirim gönderildi. Lütfen daha sonra tekrar deneyin.", "Too many reports in a short time. Please try again later."),
        ["felt.msg.invalid"] = ("Formun süresi doldu. Sayfayı yenileyip tekrar deneyin.", "The form expired. Reload the page and try again."),
        ["felt.msg.unavailable"] = ("Bildirim şu an kaydedilemiyor. Daha sonra tekrar deneyin.", "Your report can't be saved right now. Please try again later."),
    };
}
