namespace QuakeStream.Web.Services.History;

/// <summary>
/// Major earthquakes in Türkiye since 1900 for the archive at /tarihi-depremler. Each number was checked against
/// the sources listed with the event (December 2026). Times are UTC: Türkiye's clock offset has changed several
/// times since 1912, so a "local time" column would be easy to get wrong. Where agencies or authors disagree
/// (magnitude, casualties) a range is given; values that could not be checked are left out.
/// </summary>
public static class HistoricQuakes
{
    /// <param name="Slug">Address part, the same in both languages.</param>
    /// <param name="LocalDate">Calendar date in Türkiye, which can differ from the UTC date.</param>
    /// <param name="Utc">UTC date and time of the origin (minute precision).</param>
    /// <param name="Magnitude">A representative value for sorting and colour; <paramref name="MagnitudeText"/> is what pages show.</param>
    /// <param name="Faults">Fault system slugs (<see cref="FaultSystems"/>), most relevant first; empty when none of them applies.</param>
    public sealed record HistoricQuake(
        string Slug,
        DateOnly LocalDate,
        DateTime Utc,
        Bi Name,
        double Magnitude,
        string MagnitudeText,
        double Latitude,
        double Longitude,
        double? DepthKm,
        string[] Provinces,
        string[] Faults,
        Bi Deaths,
        Bi? Injured,
        Bi Body,
        Source[] Sources)
    {
        public int Year => LocalDate.Year;
    }

    private static Source Wiki(string title, string path) => new($"Wikipedia: {title}", "https://en.wikipedia.org/wiki/" + path);

    private static readonly Source List = Wiki("List of earthquakes in Turkey", "List_of_earthquakes_in_Turkey");
    private static readonly Source CnnTurk = new("CNN Türk (27.09.2019): Son 100 yılda Türkiye'de meydana gelen büyük depremler", "https://cnnturk.com/turkiye/son-yuz-yilda-turkiyede-meydana-gelen-buyuk-depremler-binlerce-kisi-oldu-sehirler-yerle-bir-oldu");
    private static readonly Source NtvAfad = new("NTV / DHA: Türkiye'nin son 119 yıllık istatistikleriyle deprem gerçeği (AFAD Deprem Dairesi verileri)", "https://www.ntv.com.tr/turkiye/turkiyenin-son-119-yillik-istatistikleriyle-deprem-gercegi,Wyuynjh7gUGCApb96usppQ");
    private static readonly Source Afad2023 = new("AFAD: Kahramanmaraş Depremleri Ön Değerlendirme Raporu", "https://deprem.afad.gov.tr/assets/pdf/Kahramanmaras%20%20Depremleri_%20On%20Degerlendirme%20Raporu.pdf");
    private static readonly Source Wiki2023 = Wiki("2023 Turkey–Syria earthquakes", "2023_Turkey%E2%80%93Syria_earthquakes");
    private static readonly Source Toll2023 = new("Ensonhaber: Bakan Yerlikaya, 53 bin 537 can kaybı ve 107 bin 213 yaralı açıklaması", "https://www.ensonhaber.com/gundem/bakan-yerlikaya-deprem-calismalariyla-ilgili-aciklama");
    private static readonly Source Provinces2023 = new("Cumhuriyet: 6 Şubat depremlerinden hangi iller etkilendi?", "https://www.cumhuriyet.com.tr/turkiye/6-subat-depremlerinden-hangi-iller-etkilendi-6-subat-depremlerinde-kac-2171597");

    private const string Naf = "kuzey-anadolu-fay-zonu";
    private const string Marmara = "ana-marmara-fayi";
    private const string Eaf = "dogu-anadolu-fay-zonu";
    private const string West = "bati-anadolu-graben-sistemi";
    private const string NorthEast = "kuzeydogu-anadolu-fay-zonu";
    private const string Bitlis = "bitlis-zagros-bindirme-kusagi";

    private static readonly string[] Provinces2023List =
        ["Kahramanmaraş", "Hatay", "Gaziantep", "Adıyaman", "Malatya", "Kilis", "Şanlıurfa", "Adana", "Osmaniye", "Diyarbakır", "Elazığ"];

    public static readonly IReadOnlyList<HistoricQuake> All = new HistoricQuake[]
    {
        new("1912-murefte-sarkoy", new(1912, 8, 9), new(1912, 8, 9, 1, 29, 0, DateTimeKind.Utc),
            new("1912 Mürefte–Şarköy depremi", "1912 Mürefte–Şarköy earthquake"),
            7.3, "Ms 7.3–7.4", 40.70, 27.20, null,
            ["Tekirdağ"], [Marmara, Naf],
            new("Kaynaklara göre 216 ile yaklaşık 3.000 arasında; kesin sayı bilinmiyor", "Between 216 and about 3,000 depending on the source; the exact number is not known"),
            null,
            new("9 Ağustos 1912'de Tekirdağ'ın Mürefte ve Şarköy kıyılarında meydana gelen deprem, Kuzey Anadolu Fayı'nın Marmara'nın batısındaki Ganos (Gaziköy) kesiminde oluştu. Karada yaklaşık 45 km'lik bir bölümde yapılan hendek çalışmaları birkaç metreye varan sağ yanal atımlar ortaya koydu; kırılmanın Saros Körfezi ve Marmara Denizi içinde de sürdüğü düşünülüyor. Depremin ardından Marmara Denizi'nde tsunami oluştuğu kaydedilmiştir. Kayıtlar eksik olduğundan can kaybı için verilen sayılar birbirinden çok farklıdır. Bu deprem, Ana Marmara Fayı'nın batı ucundaki en son büyük kırılma olarak kabul edilir.",
                "The earthquake of 9 August 1912 on the coast at Mürefte and Şarköy in Tekirdağ occurred on the Ganos (Gaziköy) segment of the North Anatolian Fault west of the Sea of Marmara. Trenching along about 45 km on land found right-lateral offsets of several metres, and the rupture is thought to have continued into the Gulf of Saros and the Sea of Marmara. A tsunami in the Sea of Marmara was recorded after the earthquake. Records are incomplete, so reported death tolls differ widely. It is regarded as the most recent large rupture at the western end of the Main Marmara Fault."),
            [Wiki("1912 Mürefte earthquake", "1912_M%C3%BCrefte_earthquake"), List, new("Ergintav, S. ve diğ. (2014), Geophysical Research Letters 41", "https://web.itu.edu.tr/~cakirz/papers/ergintav_etal_grl_14.pdf")]),

        new("1939-erzincan", new(1939, 12, 27), new(1939, 12, 26, 23, 57, 0, DateTimeKind.Utc),
            new("1939 Erzincan depremi", "1939 Erzincan earthquake"),
            7.8, "Mw 7.8", 39.77, 39.58, null,
            ["Erzincan"], [Naf],
            new("Yaklaşık 32.700–33.000", "About 32,700–33,000"),
            new("Yaklaşık 100.000", "About 100,000"),
            new("27 Aralık 1939 gecesi Erzincan'da meydana gelen Mw 7,8 büyüklüğündeki deprem, 20. yüzyılda Türkiye'de en çok can kaybına yol açan depremlerden biridir. Kırılma Kuzey Anadolu Fayı boyunca batıya doğru ilerledi ve yaklaşık 360 km'ye varan yüzey kırığı oluştu. Can kaybı kaynaklara göre yaklaşık 32.700 ile 33.000 arasındadır; ölümlerin bir kısmı depremden sonraki dondurucu soğuk, kar fırtınası ve sellerle ilişkilendirilir. Yaklaşık 100.000 kişinin yaralandığı bildirilmiştir. Bu deprem, Kuzey Anadolu Fayı üzerinde 1999'a kadar süren ve büyük ölçüde batıya ilerleyen deprem dizisinin başlangıcı sayılır.",
                "The Mw 7.8 earthquake that struck Erzincan on the night of 27 December 1939 is one of the deadliest in Türkiye in the 20th century. The rupture travelled west along the North Anatolian Fault and produced up to about 360 km of surface rupture. Sources put the death toll at about 32,700 to 33,000; some deaths are attributed to the freezing weather, blizzards and floods that followed. About 100,000 people were reported injured. The event is regarded as the start of the largely westward sequence of large earthquakes on the North Anatolian Fault that lasted until 1999."),
            [Wiki("1939 Erzincan earthquake", "1939_Erzincan_earthquake"), CnnTurk, NtvAfad]),

        new("1942-niksar-erbaa", new(1942, 12, 20), new(1942, 12, 20, 14, 3, 0, DateTimeKind.Utc),
            new("1942 Niksar–Erbaa depremi", "1942 Niksar–Erbaa earthquake"),
            7.0, "Ms 7.0", 40.87, 36.47, null,
            ["Tokat"], [Naf],
            new("Yaklaşık 3.000", "About 3,000"),
            null,
            new("20 Aralık 1942'de Tokat'ın Niksar ve Erbaa ilçeleri çevresinde Ms 7,0 büyüklüğünde bir deprem oldu. Deprem, 1939 Erzincan depreminin kırdığı bölümün batısında, Kuzey Anadolu Fayı'nın Tokat çevresindeki kesiminde meydana geldi ve 1939'da başlayan dizinin ikinci büyük depremi olarak anılır. Kaynaklarda can kaybı yaklaşık 3.000 olarak verilir. Bu dönemin depremlerinde yaralı sayısı ve hasar için güvenilir, ayrıntılı rakamlar sınırlıdır. Depremin en yüksek şiddeti Mercalli ölçeğine göre IX olarak tahmin edilir. Bu dönemin depremleri için büyüklükler, o yılların aletsel kayıtlarına dayanan tahminlerdir.",
                "On 20 December 1942 an Ms 7.0 earthquake struck around the Niksar and Erbaa districts of Tokat. It occurred on the section of the North Anatolian Fault near Tokat, west of the part broken in the 1939 Erzincan earthquake, and is counted as the second large earthquake of the sequence that began in 1939. Sources give the death toll as about 3,000. Reliable detailed figures for injuries and damage from this period are limited. Its maximum intensity is estimated at IX on the Mercalli scale. Magnitudes for earthquakes of this period are estimates based on the instruments of the time."),
            [Wiki("1942 Niksar–Erbaa earthquake", "1942_Niksar%E2%80%93Erbaa_earthquake"), CnnTurk, NtvAfad]),

        new("1943-tosya-ladik", new(1943, 11, 27), new(1943, 11, 26, 22, 20, 0, DateTimeKind.Utc),
            new("1943 Tosya–Ladik depremi", "1943 Tosya–Ladik earthquake"),
            7.5, "Mw 7.5–7.7", 40.87, 33.65, null,
            ["Kastamonu", "Çankırı", "Çorum", "Amasya", "Samsun", "Tokat"], [Naf],
            new("Kaynaklara göre yaklaşık 2.300–4.000 (1943'te açıklanan resmî sayı 1.071)", "About 2,300–4,000 depending on the source (the official figure given in 1943 was 1,071)"),
            new("Yaklaşık 5.000", "About 5,000"),
            new("26–27 Kasım 1943 gecesi Kastamonu'nun Tosya ilçesi yakınında meydana gelen deprem, Kuzey Anadolu Fayı'nda Çankırı'nın İlgaz ilçesinden Samsun'un Ladik ilçesine kadar yaklaşık 280 km'lik bir kırılma oluşturdu. Hasar en çok Tosya ve çevresinde görüldü; Kastamonu, Çankırı, Çorum, Amasya, Samsun ve Tokat'ta da yapılar zarar gördü. Can kaybı için kaynaklar farklı sayılar verir: dönemin resmî açıklamasında 1.071, sonraki derlemelerde yaklaşık 2.300 ile 4.000 arasında değerler yer alır. En yüksek şiddet MSK-64 ölçeğine göre XI olarak verilir.",
                "The earthquake on the night of 26–27 November 1943 near Tosya in Kastamonu produced a rupture of about 280 km on the North Anatolian Fault, from İlgaz in Çankırı to Ladik in Samsun. Damage was heaviest in and around Tosya, and buildings were also damaged in Kastamonu, Çankırı, Çorum, Amasya, Samsun and Tokat. Sources disagree on the death toll: the official statement of the time gave 1,071, while later compilations give values between about 2,300 and 4,000. The maximum intensity is given as XI on the MSK-64 scale."),
            [Wiki("1943 Tosya–Ladik earthquake", "1943_Tosya%E2%80%93Ladik_earthquake"), CnnTurk, NtvAfad]),

        new("1944-bolu-gerede", new(1944, 2, 1), new(1944, 2, 1, 3, 22, 0, DateTimeKind.Utc),
            new("1944 Bolu–Gerede depremi", "1944 Bolu–Gerede earthquake"),
            7.5, "Mw 7.5–7.7", 40.81, 32.23, null,
            ["Bolu", "Çankırı", "Zonguldak", "Karabük", "Ankara"], [Naf],
            new("Yaklaşık 3.959–4.270", "About 3,959–4,270"),
            new("Yaklaşık 2.700", "About 2,700"),
            new("1 Şubat 1944 sabahı meydana gelen deprem, Kuzey Anadolu Fayı'nın Abant Gölü yakınlarından doğuya uzanan yaklaşık 190 km'lik bölümünü kırdı. En ağır hasar Gerede'de görüldü; Bolu, Çankırı (özellikle Çerkeş), o zaman Zonguldak'a bağlı olan Safranbolu (bugün Karabük) ve Ankara'da da çok sayıda ev yıkıldı. Can kaybı kaynaklara göre yaklaşık 3.959 ile 4.270 arasındadır. Deprem, 1939'da başlayan batıya ilerleyen dizinin dördüncü büyük olayıdır. Toplam yaklaşık 20.000 ev yıkıldı; hasar yaklaşık 200 km uzunluğunda ve 25 km genişliğinde bir kuşakta yoğunlaştı.",
                "The earthquake on the morning of 1 February 1944 ruptured about 190 km of the North Anatolian Fault, from near Lake Abant eastwards. Damage was heaviest in Gerede; many houses also collapsed in Bolu, Çankırı (especially Çerkeş), Safranbolu (then in Zonguldak, now in Karabük) and Ankara. Sources put the death toll between about 3,959 and 4,270. It was the fourth large event of the westward sequence that began in 1939. In total about 20,000 houses were destroyed, and damage was concentrated in a belt about 200 km long and 25 km wide."),
            [Wiki("1944 Bolu–Gerede earthquake", "1944_Bolu%E2%80%93Gerede_earthquake"), CnnTurk, List]),

        new("1953-yenice-gonen", new(1953, 3, 18), new(1953, 3, 18, 19, 6, 0, DateTimeKind.Utc),
            new("1953 Yenice–Gönen depremi", "1953 Yenice–Gönen earthquake"),
            7.2, "Ms 7.2–7.5", 40.02, 27.53, null,
            ["Çanakkale", "Balıkesir"], [Naf],
            new("Kaynaklara göre 265 ile 1.070 arasında", "Between 265 and 1,070 depending on the source"),
            null,
            new("18 Mart 1953 akşamı Çanakkale'nin Yenice ilçesi ile Balıkesir'in Gönen ilçesi arasında meydana gelen deprem, Kuzey Anadolu Fay Zonu'nun Marmara'nın güneyindeki kolu üzerindeki Yenice–Gönen fayında oluştu. Yaklaşık 70 km'lik yüzey kırığı ve yer yer 4 metreyi aşan yatay atım gözlendi. Hasar Yenice, Gönen, Çan ve Manyas çevresinde yoğunlaştı; sarsıntı İstanbul, Bursa ve İzmir'de de hissedildi. Can kaybı için verilen sayılar 265 ile 1.070 arasında değişir.",
                "The earthquake on the evening of 18 March 1953 between Yenice in Çanakkale and Gönen in Balıkesir occurred on the Yenice–Gönen fault, part of the southern branch of the North Anatolian Fault Zone south of the Sea of Marmara. About 70 km of surface rupture was observed, with horizontal offsets of more than 4 metres in places. Damage was concentrated around Yenice, Gönen, Çan and Manyas, and the shaking was felt in Istanbul, Bursa and İzmir. Reported death tolls range from 265 to 1,070."),
            [Wiki("1953 Yenice–Gönen earthquake", "1953_Yenice%E2%80%93G%C3%B6nen_earthquake"), CnnTurk, List]),

        new("1957-abant", new(1957, 5, 26), new(1957, 5, 26, 6, 33, 0, DateTimeKind.Utc),
            new("1957 Abant depremi", "1957 Abant earthquake"),
            7.1, "Ms 7.1", 40.70, 30.90, null,
            ["Bolu"], [Naf],
            new("52", "52"),
            new("101", "101"),
            new("26 Mayıs 1957 sabahı Bolu'daki Abant Gölü yakınında Ms 7,1 büyüklüğünde bir deprem oldu. Deprem, 1944 Bolu–Gerede depreminin kırdığı bölüme yakın, Kuzey Anadolu Fayı üzerinde meydana geldi. Kaynaklarda 52 kişinin hayatını kaybettiği, 101 kişinin yaralandığı ve yaklaşık 5.000 evin hasar gördüğü bildirilir. On yıl sonra 1967 Mudurnu depremi bu bölümün batısını kırdı. En yüksek şiddet Mercalli ölçeğine göre IX olarak verilir. Bu dönemin depremleri için büyüklükler, o yılların aletsel kayıtlarına dayanan tahminlerdir.",
                "On the morning of 26 May 1957 an Ms 7.1 earthquake struck near Lake Abant in Bolu. It occurred on the North Anatolian Fault, close to the section broken in the 1944 Bolu–Gerede earthquake. Sources report 52 deaths, 101 injuries and about 5,000 damaged homes. Ten years later the 1967 Mudurnu earthquake broke the section to the west. The maximum intensity is given as IX on the Mercalli scale. Magnitudes for earthquakes of this period are estimates based on the instruments of the time."),
            [Wiki("1957 Abant earthquake", "1957_Abant_earthquake"), List]),

        new("1966-varto", new(1966, 8, 19), new(1966, 8, 19, 12, 22, 0, DateTimeKind.Utc),
            new("1966 Varto depremi", "1966 Varto earthquake"),
            6.8, "Mw 6.8 (Ms 6.9)", 39.24, 41.57, null,
            ["Muş", "Erzurum"], [Naf],
            new("Yaklaşık 2.400 (bazı kaynaklarda 3.000'e kadar)", "About 2,400 (up to 3,000 in some sources)"),
            new("Yaklaşık 1.400–1.500", "About 1,400–1,500"),
            new("19 Ağustos 1966'da Muş'un Varto ilçesinde meydana gelen Mw 6,8 büyüklüğündeki deprem, Kuzey Anadolu Fayı'nın Karlıova üçlü eklemine yakın doğu ucunda oldu. Varto'daki yapıların neredeyse tamamı yıkıldı; Erzurum'un Hınıs ilçesi de ağır etkilendi. Kaynaklar en az 2.394 kişinin hayatını kaybettiğini bildirir; bazı derlemelerde 3.000'e kadar sayılar vardır. Aynı yılın 7 Mart günü bölgede meydana gelen daha küçük bir deprem de can kaybına yol açmıştı. En yüksek şiddet Mercalli ölçeğine göre IX olarak verilir; kataloglarda odak derinliği yaklaşık 25 km'dir.",
                "The Mw 6.8 earthquake of 19 August 1966 in the Varto district of Muş occurred at the eastern end of the North Anatolian Fault, near the Karlıova triple junction. Almost every building in Varto was destroyed, and Hınıs in Erzurum was also badly hit. Sources report at least 2,394 deaths; some compilations give up to 3,000. A smaller earthquake in the same area on 7 March of that year had also caused deaths. The maximum intensity is given as IX on the Mercalli scale, and catalogues put the focal depth at about 25 km."),
            [Wiki("1966 Varto earthquake", "1966_Varto_earthquake"), CnnTurk, NtvAfad]),

        new("1967-mudurnu", new(1967, 7, 22), new(1967, 7, 22, 16, 57, 0, DateTimeKind.Utc),
            new("1967 Mudurnu depremi", "1967 Mudurnu earthquake"),
            7.1, "Ms 7.1", 40.67, 30.69, null,
            ["Sakarya", "Bolu"], [Naf],
            new("Yaklaşık 86–89", "About 86–89"),
            new("Yaklaşık 330", "About 330"),
            new("22 Temmuz 1967 akşamı Bolu'nun Mudurnu vadisinde meydana gelen deprem, Kuzey Anadolu Fayı'nda Abant Gölü'nden Sapanca'ya uzanan yaklaşık 80 km'lik bir yüzey kırığı oluşturdu. Yaklaşık 5.200 ev yıkıldı ya da onarılamayacak şekilde hasar gördü; bunların 900 kadarı Adapazarı'ndaydı. Kaynaklar 86 ile 89 arasında can kaybı bildirir. Büyüklük ölçeğe göre farklı verilir: yüzey dalgası büyüklüğü Ms 7,1'dir, bazı kaynaklarda moment büyüklüğü daha yüksektir. Cisim dalgası ölçeğinde (mb) ise yalnızca 6,0 olarak ölçülmüştür; bu fark, büyük depremlerde ölçeklerin farklı sonuçlar verdiğini gösterir.",
                "The earthquake on the evening of 22 July 1967 in the Mudurnu valley of Bolu produced about 80 km of surface rupture on the North Anatolian Fault, from Lake Abant to Sapanca. About 5,200 houses were destroyed or damaged beyond repair, around 900 of them in Adapazarı. Sources report between 86 and 89 deaths. The magnitude depends on the scale: the surface-wave magnitude is Ms 7.1, and some sources give a higher moment magnitude. On the body-wave scale (mb) it measured only 6.0, which shows how the scales give different results for large earthquakes."),
            [Wiki("1967 Mudurnu earthquake", "1967_Mudurnu_earthquake"), List]),

        new("1970-gediz", new(1970, 3, 28), new(1970, 3, 28, 21, 2, 0, DateTimeKind.Utc),
            new("1970 Gediz depremi", "1970 Gediz earthquake"),
            7.2, "M 7.2", 39.20, 29.50, null,
            ["Kütahya"], [West],
            new("Yaklaşık 1.086 (bazı yerli kaynaklarda daha az)", "About 1,086 (lower in some Turkish sources)"),
            new("Yaklaşık 1.260", "About 1,260"),
            new("28 Mart 1970 gecesi Kütahya'nın Gediz ilçesinde meydana gelen deprem, Batı Anadolu'nun genişleme rejimi içinde normal faylanmayla ilişkilendirilir. En ağır hasar Gediz'de görüldü; Emet, Simav ve çevre köyler de etkilendi. Yaklaşık 9.500 bina yıkıldı ya da ağır hasar gördü. Kaynaklar yaklaşık 1.086 kişinin hayatını kaybettiğini ve 1.260 kişinin yaralandığını bildirir. Depremden sonra Gediz ilçe merkezi bugünkü yerine taşındı. Yıkım yaklaşık 13.250 km²'lik bir alana yayıldı ve sarsıntı Türkiye'nin geniş bir bölümünde hissedildi.",
                "The earthquake on the night of 28 March 1970 in the Gediz district of Kütahya is linked to normal faulting within the extensional regime of western Anatolia. Damage was heaviest in Gediz, and Emet, Simav and nearby villages were also affected. About 9,500 buildings were destroyed or badly damaged. Sources report about 1,086 deaths and 1,260 injuries. After the earthquake the town of Gediz was moved to its present site. Destruction extended over about 13,250 km², and the shaking was felt over a large part of Türkiye."),
            [Wiki("1970 Gediz earthquake", "1970_Gediz_earthquake"), CnnTurk, List]),

        new("1975-lice", new(1975, 9, 6), new(1975, 9, 6, 9, 20, 0, DateTimeKind.Utc),
            new("1975 Lice depremi", "1975 Lice earthquake"),
            6.6, "Ms 6.6–6.7", 38.47, 40.72, null,
            ["Diyarbakır"], [Bitlis],
            new("Yaklaşık 2.311–2.385", "About 2,311–2,385"),
            null,
            new("6 Eylül 1975'te Diyarbakır'ın Lice ilçesinde meydana gelen deprem, Bitlis bindirme zonundaki harekete bağlanır; odak mekanizması kuzeybatıya eğimli bir fayda ağırlıklı ters, belirgin sol yanal bileşenli hareket gösterir. Ana hasar alanı Lice, Hani ve Kulp çevresinde yaklaşık 4.000 km²'lik bir bölgeydi; Lice'deki yapıların büyük bölümü yıkıldı. Kaynaklarda can kaybı 2.311 ile 2.385 arasında verilir; ilk haberlerdeki sayılar daha düşüktü. Yüzeyde çatlaklar gözlendi, ancak bunlar fayın yüzeye ulaşan kırığı olarak yorumlanmadı.",
                "The earthquake of 6 September 1975 in the Lice district of Diyarbakır is attributed to movement on the Bitlis thrust zone; its focal mechanism shows mainly reverse motion with a clear left-lateral component on a fault dipping north-west. The main damage area covered about 4,000 km² around Lice, Hani and Kulp, and most buildings in Lice were destroyed. Sources give a death toll between 2,311 and 2,385; early reports had lower figures. Cracks were seen at the surface, but they were not interpreted as the fault rupture reaching the surface."),
            [Wiki("1975 Lice earthquake", "1975_Lice_earthquake"), CnnTurk, List]),

        new("1976-caldiran-muradiye", new(1976, 11, 24), new(1976, 11, 24, 12, 22, 0, DateTimeKind.Utc),
            new("1976 Çaldıran–Muradiye depremi", "1976 Çaldıran–Muradiye earthquake"),
            7.3, "Ms 7.3–7.5", 39.12, 44.03, null,
            ["Van"], [],
            new("Kaynaklara göre yaklaşık 3.840–5.000", "About 3,840–5,000 depending on the source"),
            null,
            new("24 Kasım 1976'da Van'ın Çaldıran ve Muradiye ilçeleri çevresinde meydana gelen deprem, daha önce tanınmayan sağ yanal Çaldıran Fayı'nda oluştu. Yaklaşık 50–55 km uzunluğunda bir yüzey kırığı ve 3,5 metreye varan sağ yanal atım gözlendi. Çaldıran, Muradiye ve çevredeki köylerde ağır yıkım oldu. Can kaybı AFAD verilerine dayanan derlemelerde yaklaşık 3.840, uluslararası kataloglarda 4.000–5.000 olarak verilir. Deprem İran sınırına yakın bir bölgede oldu ve İran'ı da etkiledi. Yerinde yapılan bir çalışmaya göre Çaldıran'da 3.304 kişilik nüfusun 615'i hayatını kaybetti.",
                "The earthquake of 24 November 1976 around the Çaldıran and Muradiye districts of Van occurred on the previously unrecognised right-lateral Çaldıran Fault. About 50–55 km of surface rupture was observed, with up to 3.5 metres of right-lateral offset. Çaldıran, Muradiye and the surrounding villages suffered heavy destruction. Compilations based on AFAD data give about 3,840 deaths; international catalogues give 4,000–5,000. The earthquake struck close to the Iranian border and also affected Iran. According to a field study, 615 of the 3,304 inhabitants of Çaldıran were killed."),
            [Wiki("1976 Çaldıran–Muradiye earthquake", "1976_%C3%87ald%C4%B1ran%E2%80%93Muradiye_earthquake"), NtvAfad, CnnTurk]),

        new("1983-erzurum-kars", new(1983, 10, 30), new(1983, 10, 30, 4, 12, 0, DateTimeKind.Utc),
            new("1983 Erzurum–Kars depremi", "1983 Erzurum–Kars earthquake"),
            6.6, "Mw 6.6 (Ms 6.8–6.9)", 40.35, 42.19, null,
            ["Erzurum", "Kars"], [NorthEast],
            new("Kaynaklara göre yaklaşık 1.155–1.342", "About 1,155–1,342 depending on the source"),
            null,
            new("30 Ekim 1983 sabahı Erzurum'un Horasan ve Narman ilçeleri arasında meydana gelen deprem, Kuzeydoğu Anadolu Fay Zonu'nun Horasan–Narman kesiminde oluştu. Kuzey-kuzeydoğu doğrultulu, yaklaşık 15 km'lik bir yüzey kırığında sol yanal ve normal bileşenli hareket gözlendi. Horasan, Pasinler ve Narman ile Kars'ın Sarıkamış ilçesine bağlı köylerde ağır hasar oluştu; yaklaşık 3.200 ev yıkıldı. Can kaybı kaynaklara göre 1.155 ile 1.342 arasında verilir. Yaklaşık 10.000 ev hasar gördü ve tahminen 26.000 hayvan telef oldu. Yüzey kırığı, depremin büyüklüğüne göre beklenenden kısaydı.",
                "The earthquake on the morning of 30 October 1983 between Horasan and Narman in Erzurum occurred on the Horasan–Narman section of the Northeast Anatolian Fault Zone. A surface rupture of about 15 km trending north-north-east showed left-lateral and normal motion. Damage was heavy in Horasan, Pasinler and Narman and in villages of Sarıkamış in Kars; about 3,200 houses collapsed. Sources give a death toll between 1,155 and 1,342. About 10,000 homes were damaged and an estimated 26,000 livestock were lost. The surface rupture was shorter than expected for the magnitude."),
            [Wiki("1983 Erzurum earthquake", "1983_Erzurum_earthquake"), new("Güneş, A., Durmuş, H. & Utkucu, M. (2016), Yerbilimleri 37(2)", "https://dergipark.org.tr/en/download/article-file/230039"), CnnTurk]),

        new("1992-erzincan", new(1992, 3, 13), new(1992, 3, 13, 17, 18, 0, DateTimeKind.Utc),
            new("1992 Erzincan depremi", "1992 Erzincan earthquake"),
            6.6, "Mw 6.6–6.7 (Ms 6.8)", 39.71, 39.60, null,
            ["Erzincan"], [Naf],
            new("Kaynaklara göre yaklaşık 498–653", "About 498–653 depending on the source"),
            null,
            new("13 Mart 1992 akşamı Erzincan'da meydana gelen deprem, Kuzey Anadolu Fayı'nın 1939'da da kırılan Erzincan havzası kesiminde oldu. Kırılmanın uzunluğu 30–50 km olarak tahmin edilir ve büyük ölçüde yüzeye ulaşmamıştır. Erzincan kent merkezinde çok sayıda bina yıkıldı ya da ağır hasar gördü. Can kaybı Türkiye'deki kaynaklarda genellikle 653, bazı uluslararası kataloglarda 498 olarak verilir. İki gün sonra Pülümür yakınında daha küçük bir artçı deprem oldu. Erzincan'da yaklaşık 2.200 bina ağır hasar gördü.",
                "The earthquake on the evening of 13 March 1992 in Erzincan occurred on the Erzincan basin section of the North Anatolian Fault, which had also broken in 1939. The rupture is estimated at 30–50 km long and largely did not reach the surface. Many buildings in central Erzincan collapsed or were badly damaged. Turkish sources usually give 653 deaths; some international catalogues give 498. Two days later a smaller aftershock struck near Pülümür. About 2,200 buildings in Erzincan were heavily damaged."),
            [Wiki("1992 Erzincan earthquake", "1992_Erzincan_earthquake"), CnnTurk, new("Ensonhaber: 1992 Erzincan Depremi'nin kayıpları anılıyor", "https://www.ensonhaber.com/gundem/1992-erzincan-depreminin-kayiplari-aniliyor")]),

        new("1995-dinar", new(1995, 10, 1), new(1995, 10, 1, 15, 57, 0, DateTimeKind.Utc),
            new("1995 Dinar depremi", "1995 Dinar earthquake"),
            6.1, "Mw 6.2 (Ms 6.1)", 38.06, 30.13, null,
            ["Afyonkarahisar"], [West],
            new("Yaklaşık 90–92", "About 90–92"),
            new("200'den fazla", "More than 200"),
            new("1 Ekim 1995'te Afyonkarahisar'ın Dinar ilçesinde meydana gelen deprem, kuzeybatı–güneydoğu doğrultulu Dinar Fayı'nda oluştu. Ana şok iki alt olaydan oluştu ve yaklaşık 10 km'lik, üç parçalı bir yüzey kırığı haritalandı. Dinar ilçe merkezinde binlerce yapı hasar gördü. Can kaybı kaynaklara göre 90 ile 92 arasında, yaralı sayısı 200'ün üzerindedir. Deprem, Batı Anadolu genişleme bölgesinin doğu kenarındaki normal faylanmanın bir örneği olarak incelenmiştir. Merkez üssü Dinar–Çivril fayına yakındı.",
                "The earthquake of 1 October 1995 in the Dinar district of Afyonkarahisar occurred on the north-west–south-east-trending Dinar Fault. The mainshock consisted of two sub-events, and a surface rupture of about 10 km in three parts was mapped. Thousands of buildings in Dinar were damaged. Sources give between 90 and 92 deaths and more than 200 injured. The event has been studied as an example of normal faulting on the eastern edge of the western Anatolian extensional region. The epicentre lay close to the Dinar–Çivril fault."),
            [Wiki("1995 Dinar earthquake", "1995_Dinar_earthquake"), List]),

        new("1998-adana-ceyhan", new(1998, 6, 27), new(1998, 6, 27, 13, 55, 0, DateTimeKind.Utc),
            new("1998 Adana–Ceyhan depremi", "1998 Adana–Ceyhan earthquake"),
            6.2, "Mw 6.2–6.3", 36.94, 35.26, null,
            ["Adana"], [Eaf],
            new("Yaklaşık 145–146", "About 145–146"),
            new("Yaklaşık 1.500", "About 1,500"),
            new("27 Haziran 1998 öğleden sonra Adana ile Ceyhan arasında meydana gelen deprem, doğrultu atımlı faylanmayla oluştu ve Doğu Anadolu Fay Zonu'nun güneybatı uzantısındaki faylarla ilişkilendirilir. En çok hasar Ceyhan ilçesinde ve Ceyhan Nehri boyunca Adana ile Ceyhan arasındaki köylerde görüldü. Kaynaklar en az 145 kişinin hayatını kaybettiğini ve yaklaşık 1.500 kişinin yaralandığını bildirir. Yaklaşık 8.800 kişi evini terk etmek zorunda kaldı. Bazı çalışmalar büyüklüğü Mw 6,2 olarak verir.",
                "The earthquake on the afternoon of 27 June 1998 between Adana and Ceyhan was caused by strike-slip faulting and is linked to faults on the south-western continuation of the East Anatolian Fault Zone. Damage was greatest in Ceyhan and in villages along the Ceyhan River between Adana and Ceyhan. Sources report at least 145 deaths and about 1,500 injured. About 8,800 people were displaced. Some studies give the magnitude as Mw 6.2."),
            [Wiki("1998 Adana–Ceyhan earthquake", "1998_Adana%E2%80%93Ceyhan_earthquake"), Wiki("East Anatolian Fault", "East_Anatolian_Fault"), CnnTurk]),

        new("1999-golcuk", new(1999, 8, 17), new(1999, 8, 17, 0, 1, 0, DateTimeKind.Utc),
            new("17 Ağustos 1999 Gölcük (Marmara) depremi", "17 August 1999 Gölcük (İzmit) earthquake"),
            7.4, "Mw 7.4–7.6", 40.75, 29.86, 15,
            ["Kocaeli", "Sakarya", "Yalova", "İstanbul", "Bolu", "Bursa", "Eskişehir", "Tekirdağ", "Zonguldak"], [Naf, Marmara],
            new("Resmî sayılara göre 17.127 (1999) – 18.373 (TBMM, 2010)", "Official figures 17,127 (1999) – 18,373 (Turkish parliament, 2010)"),
            new("Yaklaşık 44.000–49.000", "About 44,000–49,000"),
            new("17 Ağustos 1999'da gece saat 03.02'de (TSİ) Kocaeli'nin Gölcük ilçesi yakınında meydana gelen deprem, Kuzey Anadolu Fayı'nın İzmit Körfezi'nden Düzce yakınlarına uzanan bölümünü kırdı; yüzey kırığı segmentlerinin toplam uzunluğu 125 km'yi aşar. Kocaeli, Sakarya, Yalova ve İstanbul başta olmak üzere geniş bir alanda binlerce bina yıkıldı. Resmî can kaybı 1999'da 17.127, 2010'daki bir TBMM raporunda 18.373 olarak verildi. Deprem, Türkiye'de yapı denetimi ve afet yönetimiyle ilgili düzenlemelerin yeniden ele alınmasına yol açtı.",
                "The earthquake at 03:02 local time on 17 August 1999 near Gölcük in Kocaeli broke the section of the North Anatolian Fault from the Gulf of İzmit to near Düzce; its surface rupture segments total more than 125 km. Thousands of buildings collapsed over a wide area, above all in Kocaeli, Sakarya, Yalova and Istanbul. The official death toll was 17,127 in 1999 and 18,373 in a 2010 report of the Turkish parliament. The earthquake led to changes in building inspection and disaster management in Türkiye."),
            [Wiki("1999 İzmit earthquake", "1999_%C4%B0zmit_earthquake"), NtvAfad, CnnTurk]),

        new("1999-duzce", new(1999, 11, 12), new(1999, 11, 12, 16, 57, 0, DateTimeKind.Utc),
            new("12 Kasım 1999 Düzce depremi", "12 November 1999 Düzce earthquake"),
            7.1, "Mw 7.1–7.2", 40.82, 31.20, 14,
            ["Düzce", "Bolu", "Zonguldak"], [Naf],
            new("Kaynaklara göre yaklaşık 710–894 (en sık verilen sayı 845)", "About 710–894 depending on the source (845 is the figure most often given)"),
            new("Yaklaşık 2.700–4.950", "About 2,700–4,950"),
            new("12 Kasım 1999 akşamı, Gölcük depreminden yaklaşık üç ay sonra, Düzce'de Mw 7,1–7,2 büyüklüğünde ikinci bir deprem oldu. Kırılma, Kuzey Anadolu Fayı'nın kuzey kolundaki Düzce Fayı üzerinde, 17 Ağustos kırığının doğu ucunun hemen doğusunda gelişti; yaklaşık 55 km'lik bir yüzey kırığı haritalandı. En ağır hasar Düzce ve Kaynaşlı'da, ayrıca Bolu'da görüldü. Can kaybı kaynaklara göre 710 ile 894 arasında verilir; en sık kullanılan sayı 845'tir.",
                "On the evening of 12 November 1999, about three months after the Gölcük earthquake, a second earthquake of Mw 7.1–7.2 struck Düzce. The rupture developed on the Düzce Fault, on the northern branch of the North Anatolian Fault just east of the end of the 17 August rupture; about 55 km of surface rupture was mapped. Damage was heaviest in Düzce and Kaynaşlı, and in Bolu. Sources give between 710 and 894 deaths; 845 is the figure most often used."),
            [Wiki("1999 Düzce earthquake", "1999_D%C3%BCzce_earthquake"), NtvAfad, CnnTurk]),

        new("2003-bingol", new(2003, 5, 1), new(2003, 5, 1, 0, 27, 0, DateTimeKind.Utc),
            new("2003 Bingöl depremi", "2003 Bingöl earthquake"),
            6.4, "Mw 6.4", 38.95, 40.40, null,
            ["Bingöl"], [],
            new("Yaklaşık 176–177", "About 176–177"),
            null,
            new("1 Mayıs 2003 gecesi Bingöl kent merkezinin yaklaşık 15 km kuzeyinde Mw 6,4 büyüklüğünde bir deprem oldu. Deprem Doğu Anadolu Fay Zonu'nun kendisinde değil, ona dik uzanan sağ yanal doğrultu atımlı bir fayda meydana geldi. Bingöl'de binlerce bina hasar gördü. Can kaybı 176–177 olarak bildirilir; bunların 84'ü Çeltiksuyu'ndaki yatılı bölge okulunun yatakhane binasının çökmesiyle hayatını kaybetti. Sarsıntı yaklaşık 17 saniye sürdü; Hanoçayırı ile Sudüğünü arasında 40–65 cm düşey atımlı yüzey çatlakları oluştu.",
                "On the night of 1 May 2003 an Mw 6.4 earthquake struck about 15 km north of the city of Bingöl. It occurred not on the East Anatolian Fault Zone itself but on a right-lateral strike-slip fault running at right angles to it. Thousands of buildings in Bingöl were damaged. The death toll is reported as 176–177; 84 of them died when the dormitory of the boarding school in Çeltiksuyu collapsed. The shaking lasted about 17 seconds, and surface cracks with vertical drops of 40–65 cm appeared between Hanoçayırı and Sudüğünü."),
            [Wiki("2003 Bingöl earthquake", "2003_Bing%C3%B6l_earthquake"), CnnTurk]),

        new("2011-van-tabanli", new(2011, 10, 23), new(2011, 10, 23, 10, 41, 0, DateTimeKind.Utc),
            new("2011 Van–Tabanlı depremi", "2011 Van–Tabanlı earthquake"),
            7.1, "Mw 7.1–7.2", 38.69, 43.49, null,
            ["Van"], [Bitlis],
            new("604 (AFAD)", "604 (AFAD)"),
            new("4.152", "4,152"),
            new("23 Ekim 2011'de öğleden sonra (13.41 TSİ) Van'ın kuzeyindeki Tabanlı köyü yakınında Mw 7,1–7,2 büyüklüğünde bir deprem oldu. Faylanma ters (bindirme) bileşenliydi ve bölgenin sıkışma tektoniğiyle uyumluydu; belirgin bir yüzey kırığı gözlenmedi. Odak derinliği için kurumlar 5 ile 19 km arasında farklı değerler verdi. En ağır hasar Erciş'te ve Van kent merkezinde oldu. AFAD bu deprem için 604 can kaybı ve 4.152 yaralı bildirdi. 9 Kasım 2011'de Van'ın Edremit ilçesi yakınındaki daha küçük bir deprem ayrıca 40 kişinin hayatını kaybetmesine yol açtı.",
                "On the afternoon of 23 October 2011 (13:41 local time) an Mw 7.1–7.2 earthquake struck near the village of Tabanlı, north of Van. The faulting had a reverse (thrust) component, consistent with the compressional tectonics of the region, and no clear surface rupture was seen. Agencies gave focal depths between 5 and 19 km. Damage was heaviest in Erciş and central Van. AFAD reported 604 deaths and 4,152 injured for this earthquake. A smaller earthquake near Edremit in Van on 9 November 2011 caused another 40 deaths."),
            [Wiki("2011 Van earthquakes", "2011_Van_earthquake"), new("İTÜ: October 23rd 2011, M7.2 Tabanli – Van Earthquake", "https://web.itu.edu.tr/~eedmi/Van2011Eq/index_en.html"), new("Hürriyet: İki depremde 644 ölü", "https://www.hurriyet.com.tr/gundem/iki-depremde-644-olu-19232729")]),

        new("2020-elazig-sivrice", new(2020, 1, 24), new(2020, 1, 24, 17, 55, 0, DateTimeKind.Utc),
            new("2020 Elazığ–Sivrice depremi", "2020 Elazığ–Sivrice earthquake"),
            6.7, "Mw 6.8 (AFAD), 6.7 (USGS)", 38.39, 39.08, null,
            ["Elazığ", "Malatya"], [Eaf],
            new("41 (37 Elazığ, 4 Malatya)", "41 (37 in Elazığ, 4 in Malatya)"),
            new("1.607", "1,607"),
            new("24 Ocak 2020 akşamı (20.55 TSİ) Elazığ'ın Sivrice ilçesinde, Hazar Gölü yakınında bir deprem oldu. AFAD büyüklüğü Mw 6,8, USGS Mw 6,7 olarak verdi. Deprem, Doğu Anadolu Fay Zonu üzerinde sol yanal doğrultu atımlı faylanmayla oluştu. Ağır hasar Elazığ ve Malatya'da, merkez üssüne yaklaşık 40 km mesafe içinde yoğunlaştı. AFAD'a göre 41 kişi hayatını kaybetti (37'si Elazığ'da, 4'ü Malatya'da); Sağlık Bakanlığı 1.607 kişinin yaralandığını açıkladı. Sarsıntı yaklaşık 40 saniye sürdü.",
                "On the evening of 24 January 2020 (20:55 local time) an earthquake struck Sivrice in Elazığ, near Lake Hazar. AFAD gave its magnitude as Mw 6.8 and USGS as Mw 6.7. It was caused by left-lateral strike-slip faulting on the East Anatolian Fault Zone. Heavy damage was concentrated in Elazığ and Malatya, within about 40 km of the epicentre. According to AFAD 41 people died (37 in Elazığ, 4 in Malatya); the Ministry of Health reported 1,607 injured. The shaking lasted about 40 seconds."),
            [Wiki("2020 Elazığ earthquake", "2020_Elaz%C4%B1%C4%9F_earthquake"), new("Daily Sabah: 41 dead, 1,607 injured as quake of magnitude 6.8 rocks Turkey's Elazığ", "https://www.dailysabah.com/turkey/2020/01/24/41-dead-1607-injured-as-massive-quake-of-magnitude-68-rocks-turkeys-elazig")]),

        new("2020-izmir-sisam", new(2020, 10, 30), new(2020, 10, 30, 11, 51, 0, DateTimeKind.Utc),
            new("2020 İzmir (Sisam) depremi", "2020 İzmir (Samos) earthquake"),
            6.6, "Mw 6.6 (AFAD), 7.0 (USGS)", 37.92, 26.79, 16,
            ["İzmir"], [West],
            new("Türkiye'de 117 (İzmir); Sisam'da 2", "117 in Türkiye (İzmir); 2 on Samos"),
            new("Türkiye'de 1.034", "1,034 in Türkiye"),
            new("30 Ekim 2020 öğleden sonra (14.51 TSİ) Sisam (Samos) Adası'nın kuzeyinde, İzmir'in Seferihisar ilçesi açıklarında bir deprem oldu. AFAD büyüklüğü Mw 6,6, USGS Mw 7,0 olarak verdi. Deprem, Sisam'ın kuzeyindeki deniz altı fayında normal faylanmayla oluştu. İzmir'de, özellikle Bayraklı ve Bornova'da çok katlı binalar yıkıldı; Seferihisar ve Sığacık kıyılarında küçük bir tsunami görüldü. Türkiye'de 117 kişi hayatını kaybetti ve 1.034 kişi yaralandı; Sisam'da da 2 kişi öldü.",
                "On the afternoon of 30 October 2020 (14:51 local time) an earthquake struck north of the island of Samos, off Seferihisar in İzmir. AFAD gave its magnitude as Mw 6.6 and USGS as Mw 7.0. It was caused by normal faulting on an offshore fault north of Samos. In İzmir apartment blocks collapsed, especially in Bayraklı and Bornova, and a small tsunami reached the coast at Seferihisar and Sığacık. In Türkiye 117 people died and 1,034 were injured; 2 people also died on Samos."),
            [Wiki("2020 Aegean Sea earthquake", "2020_Aegean_Sea_earthquake"), new("TRT Haber: 117 kişinin yaşamını yitirdiği İzmir depreminin üzerinden 5 yıl geçti", "https://www.trthaber.com/haber/turkiye/117-kisinin-yasamini-yitirdigi-izmir-depreminin-uzerinden-5-yil-gecti-924237.html")]),

        new("2023-kahramanmaras-pazarcik", new(2023, 2, 6), new(2023, 2, 6, 1, 17, 0, DateTimeKind.Utc),
            new("6 Şubat 2023 Kahramanmaraş (Pazarcık) depremi", "6 February 2023 Kahramanmaraş (Pazarcık) earthquake"),
            7.7, "Mw 7.7 (AFAD), 7.8 (USGS)", 37.288, 37.043, 8.6,
            Provinces2023List, [Eaf, "olu-deniz-fay-zonu"],
            new("İki deprem ve artçıları için Türkiye'de toplam 53.537 (İçişleri Bakanlığı)", "53,537 in Türkiye in total for both earthquakes and their aftershocks (Ministry of Interior)"),
            new("İki deprem için toplam 107.213", "107,213 in total for both earthquakes"),
            new("6 Şubat 2023'te saat 04.17'de (TSİ) Kahramanmaraş'ın Pazarcık ilçesinde AFAD'a göre Mw 7,7 büyüklüğünde bir deprem oldu. Kırılma Narlı Fayı'nda başladı, ardından Doğu Anadolu Fay Zonu'nun ana kolu boyunca hem kuzeydoğuya hem güneybatıya ilerledi ve 300 km'yi aşan bir bölümü kırdı. Yaklaşık dokuz saat sonra Elbistan'da ikinci büyük deprem oldu. İki deprem 11 ilde yıkıma yol açtı. İçişleri Bakanlığı Türkiye'de toplam 53.537 can kaybı ve 107.213 yaralı açıkladı; bu sayılar iki depremi ve artçılarını birlikte kapsar.",
                "At 04:17 local time on 6 February 2023 an earthquake of Mw 7.7 according to AFAD struck Pazarcık in Kahramanmaraş. The rupture began on the Narlı Fault and then ran both north-east and south-west along the main strand of the East Anatolian Fault Zone, breaking a section more than 300 km long. About nine hours later a second large earthquake struck Elbistan. Together the two caused destruction in 11 provinces. The Ministry of Interior reported 53,537 deaths and 107,213 injured in Türkiye; these figures cover both earthquakes and their aftershocks."),
            [Afad2023, Wiki2023, Toll2023, Provinces2023]),

        new("2023-kahramanmaras-elbistan", new(2023, 2, 6), new(2023, 2, 6, 10, 24, 0, DateTimeKind.Utc),
            new("6 Şubat 2023 Kahramanmaraş (Elbistan) depremi", "6 February 2023 Kahramanmaraş (Elbistan) earthquake"),
            7.5, "Mw 7.6 (AFAD), 7.5 (USGS)", 38.089, 37.239, 7,
            Provinces2023List, [Eaf],
            new("Pazarcık depremiyle birlikte açıklandı (toplam 53.537)", "Reported together with the Pazarcık earthquake (53,537 in total)"),
            null,
            new("6 Şubat 2023'te saat 13.24'te (TSİ), Pazarcık depreminden yaklaşık dokuz saat sonra, Kahramanmaraş'ın Elbistan ilçesinde AFAD'a göre Mw 7,6 büyüklüğünde ikinci bir deprem oldu. Bu deprem, Doğu Anadolu Fay Zonu'nun kuzey kolundaki Çardak–Sürgü fay zonunu kırdı. Pazarcık depreminin yıkımına uğramış bölgede, özellikle Elbistan çevresinde ek hasara yol açtı. Can kaybı iki deprem için ayrı ayrı değil, birlikte açıklanmıştır. AFAD koordinatlarına göre merkez üssü, Pazarcık depreminin merkez üssünün yaklaşık 90 km kuzeyindedir; AFAD derinliği 7 km olarak verdi.",
                "At 13:24 local time on 6 February 2023, about nine hours after the Pazarcık earthquake, a second earthquake of Mw 7.6 according to AFAD struck Elbistan in Kahramanmaraş. It broke the Çardak–Sürgü fault zone on the northern strand of the East Anatolian Fault Zone. It caused further damage in a region already devastated by the Pazarcık earthquake, especially around Elbistan. Casualties were reported for both earthquakes together, not separately. According to AFAD's coordinates its epicentre was about 90 km north of the Pazarcık epicentre; AFAD gave its depth as 7 km."),
            [Afad2023, Wiki2023, Toll2023]),
    }.OrderBy(q => q.Utc).ToList();

    private static readonly Dictionary<string, HistoricQuake> BySlug = All.ToDictionary(q => q.Slug, StringComparer.Ordinal);

    public static HistoricQuake? Find(string? slug) => slug is null ? null : BySlug.GetValueOrDefault(slug.Trim().ToLowerInvariant());

    public static IReadOnlyList<HistoricQuake> ForProvince(string provinceName) =>
        All.Where(q => q.Provinces.Contains(provinceName, StringComparer.Ordinal)).ToList();

    public static IReadOnlyList<HistoricQuake> ForFault(string faultSlug) =>
        All.Where(q => q.Faults.Contains(faultSlug, StringComparer.Ordinal)).ToList();

    public static string IndexPath(string lang) => lang == "en" ? "/en/historic-earthquakes" : "/tarihi-depremler";

    public static string PagePath(HistoricQuake q, string lang) => lang == "en" ? $"/en/historic-earthquakes/{q.Slug}" : $"/tarihi-depremler/{q.Slug}";
}
