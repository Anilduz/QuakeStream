namespace QuakeStream.Web.Services.History;

/// <summary>A text in Turkish and English.</summary>
public sealed record Bi(string Tr, string En)
{
    public string For(string lang) => lang == "en" ? En : Tr;
}

/// <summary>A reference shown in the "Kaynaklar / Sources" list.</summary>
public sealed record Source(string Title, string? Url = null);

/// <summary>
/// The main fault systems of Türkiye for the evergreen pages at /fay-hatlari. The texts are original summaries;
/// every number in them was checked against the sources listed with the system (checked December 2026).
/// Where sources give different values the text gives a range or leaves the number out.
/// </summary>
public static class FaultSystems
{
    /// <param name="Area">Hand-drawn polygon (lon, lat) used to pick this system's traces from the GEM data.</param>
    public sealed record FaultSystem(
        string Slug,
        Bi Name,
        Bi Motion,
        Bi? Length,
        Bi? SlipRate,
        Bi Summary,
        Bi[] Body,
        string[] Provinces,
        (double Lon, double Lat)[] Area,
        Source[] Sources);

    private static readonly Source Gem = new("Styron, R. & Pagani, M. (2020). The GEM Global Active Faults Database. Earthquake Spectra 36(1_suppl), 160–180", "https://doi.org/10.1177/8755293020944182");

    public static readonly IReadOnlyList<FaultSystem> All =
    [
        new(
            "kuzey-anadolu-fay-zonu",
            new("Kuzey Anadolu Fay Zonu", "North Anatolian Fault Zone"),
            new("Sağ yanal doğrultu atımlı", "Right-lateral strike-slip"),
            new("Yaklaşık 1.200–1.500 km", "About 1,200–1,500 km"),
            new("GPS ölçümlerine göre yaklaşık 16–25 mm/yıl, batıya doğru artar", "About 16–25 mm/yr from GPS, increasing westwards"),
            new("Doğuda Karlıova'dan batıda Marmara ve Kuzey Ege'ye uzanan, Anadolu ile Avrasya levhaları arasındaki ana sınır.",
                "The main boundary between Anatolia and Eurasia, running from Karlıova in the east to the Sea of Marmara and the northern Aegean."),
            [
                new("Kuzey Anadolu Fay Zonu, Anadolu'nun kuzeyinde doğu–batı doğrultusunda uzanan, sağ yanal doğrultu atımlı bir levha sınırıdır. Doğu ucu Bingöl'deki Karlıova üçlü eklemindedir; fay buradan Erzincan, Sivas, Tokat, Amasya, Çorum, Kastamonu, Çankırı, Bolu ve Düzce üzerinden Sakarya ve Kocaeli'ye, oradan da kollara ayrılarak Marmara Denizi'ne ve Kuzey Ege'ye ulaşır. Toplam uzunluğu kaynaklara göre yaklaşık 1.200–1.500 km'dir.",
                    "The North Anatolian Fault Zone is a right-lateral strike-slip plate boundary running east–west across northern Anatolia. Its eastern end is the Karlıova triple junction in Bingöl. From there it passes through Erzincan, Sivas, Tokat, Amasya, Çorum, Kastamonu, Çankırı, Bolu and Düzce to Sakarya and Kocaeli, then splits into branches that reach the Sea of Marmara and the northern Aegean. Sources give its length as about 1,200–1,500 km."),
                new("GPS ölçümleri fay boyunca kaymanın batıya doğru arttığını gösterir: doğu kesimde yılda yaklaşık 16 mm'den batıda 24–25 mm'ye kadar çıkan değerler yayımlanmıştır. Jeolojik yöntemlerle bulunan uzun dönem hızları kesime göre değişir.",
                    "GPS measurements show the slip rate increasing westwards, from about 16 mm per year in the eastern part to about 24–25 mm per year further west. Long-term geological rates differ from segment to segment."),
                new("Jeolojik yöntemlerle farklı kesimler için yılda yaklaşık 10 ile 20,5 mm arasında değerler bulunmuştur.",
                    "Geological methods have given values between about 10 and 20.5 mm per year for different segments."),
                new("Fay, 1939 Erzincan depremiyle başlayan ve 1999 Gölcük ve Düzce depremlerine kadar süren, büyük ölçüde batıya ilerleyen bir deprem dizisiyle bilinir. 1942 Niksar–Erbaa, 1943 Tosya–Ladik, 1944 Bolu–Gerede, 1957 Abant ve 1967 Mudurnu depremleri bu dizinin parçalarıdır. Haritadaki izler GEM veri tabanından seçilmiştir ve yaklaşıktır.",
                    "The fault is known for a sequence of large earthquakes that began with the 1939 Erzincan earthquake and moved largely westwards until the 1999 Gölcük and Düzce earthquakes. The 1942 Niksar–Erbaa, 1943 Tosya–Ladik, 1944 Bolu–Gerede, 1957 Abant and 1967 Mudurnu earthquakes belong to this sequence. The traces on the map are selected from the GEM database and are approximate."),
            ],
            ["Kocaeli", "Sakarya", "Düzce", "Bolu", "Çankırı", "Kastamonu", "Çorum", "Samsun", "Amasya", "Tokat", "Sivas", "Erzincan", "Bingöl", "Balıkesir", "Çanakkale"],
            [(29.2, 40.95), (31, 41.05), (33, 41.3), (35, 41.25), (37, 40.85), (39.5, 40.2), (41.5, 39.6), (41.5, 39.0), (39.5, 39.45), (37, 40.2), (35, 40.6), (33, 40.6), (31, 40.35), (29.2, 40.3), (27.2, 39.75), (26.3, 39.95), (26.3, 40.3), (29.2, 40.6)],
            [
                new("Wikipedia: North Anatolian Fault", "https://en.wikipedia.org/wiki/North_Anatolian_Fault"),
                new("Tatar, O. ve diğ. (2012). Crustal deformation and kinematics of the Eastern Part of the North Anatolian Fault Zone (Turkey) from GPS measurements. Tectonophysics 518–521, 55–62", "https://doi.org/10.1016/j.tecto.2011.11.010"),
                Gem,
            ]),
        new(
            "ana-marmara-fayi",
            new("Marmara Denizi: Ana Marmara Fayı", "Sea of Marmara: Main Marmara Fault"),
            new("Sağ yanal doğrultu atımlı", "Right-lateral strike-slip"),
            null,
            new("Adalar kesiminde biriken kayma açığı yaklaşık 10–15 mm/yıl (GPS)", "Slip deficit on the Princes' Islands segment about 10–15 mm/yr (GPS)"),
            new("Kuzey Anadolu Fayı'nın Marmara Denizi altından geçen kuzey kolu; İstanbul'a en yakın büyük fay.",
                "The northern branch of the North Anatolian Fault beneath the Sea of Marmara, the major fault closest to Istanbul."),
            [
                new("Kuzey Anadolu Fayı, İzmit Körfezi'nden batıya doğru birkaç kola ayrılır. Kuzey kol, Marmara Denizi'nin altından geçerek Tekirdağ açıklarından Ganos (Gaziköy) üzerinden Saros Körfezi'ne ulaşır; bu kola Ana Marmara Fayı denir. Fay büyük ölçüde deniz altında olduğundan izinin konumu deniz tabanı araştırmalarına dayanır ve haritada yaklaşık olarak gösterilir.",
                    "West of the Gulf of İzmit the North Anatolian Fault splits into several branches. The northern branch runs beneath the Sea of Marmara, past Tekirdağ and over Ganos (Gaziköy) to the Gulf of Saros; it is called the Main Marmara Fault. Because most of it lies under the sea, its position comes from seafloor surveys and is shown approximately on the map."),
                new("GPS çalışmaları, Adalar açıklarındaki kesimde yılda yaklaşık 10–15 mm'lik kaymanın birikmekte olduğunu, Orta Marmara kesiminde ise hareketin önemli bir kısmının sessiz krip (yavaş kayma) ile karşılanıyor olabileceğini öne sürer. Bu nedenle Adalar kesimi, bölgede gelecekteki büyük bir deprem için en çok tartışılan bölümdür.",
                    "GPS studies suggest that about 10–15 mm per year of slip is accumulating on the segment off the Princes' Islands, while on the central Marmara segment much of the motion may be taken up by aseismic creep. The Princes' Islands segment is therefore the part most discussed as the source of a future large earthquake in the region."),
                new("Bu kolda bilinen son büyük depremler, Adalar kesiminde 1766 depremi ve batı ucundaki Ganos kesiminde 1912 Mürefte–Şarköy depremidir. Doğusunda ise 1999 Gölcük depremi İzmit Körfezi çevresinde kırıldı.",
                    "The most recent large earthquakes on this branch are the 1766 earthquake on the Princes' Islands segment and the 1912 Mürefte–Şarköy earthquake on the Ganos segment at its western end. To the east, the 1999 Gölcük earthquake ruptured around the Gulf of İzmit."),
            ],
            ["İstanbul", "Tekirdağ", "Kocaeli", "Yalova", "Çanakkale"],
            [(25.0, 40.75), (26.2, 40.85), (27.5, 41.0), (29.0, 41.05), (29.95, 40.9), (29.95, 40.6), (29.0, 40.68), (27.5, 40.6), (26.2, 40.35), (25.0, 40.2)],
            [
                new("Ergintav, S. ve diğ. (2014). Istanbul's earthquake hot spots: Geodetic constraints on strain accumulation along faults in the Marmara seismic gap. Geophysical Research Letters 41, 5783–5788", "https://web.itu.edu.tr/~cakirz/papers/ergintav_etal_grl_14.pdf"),
                new("Wikipedia: 1912 Mürefte earthquake", "https://en.wikipedia.org/wiki/1912_M%C3%BCrefte_earthquake"),
                new("Wikipedia: North Anatolian Fault", "https://en.wikipedia.org/wiki/North_Anatolian_Fault"),
                Gem,
            ]),
        new(
            "dogu-anadolu-fay-zonu",
            new("Doğu Anadolu Fay Zonu", "East Anatolian Fault Zone"),
            new("Sol yanal doğrultu atımlı", "Left-lateral strike-slip"),
            new("Ana kol Karlıova–Antakya arası yaklaşık 580 km", "Main strand about 580 km from Karlıova to Antakya"),
            new("Pazarcık kesiminde jeolojik verilere göre yaklaşık 9 mm/yıl", "About 9 mm/yr on the Pazarcık segment from geological data"),
            new("Karlıova'dan Hatay'a uzanan, Anadolu ile Arap levhası arasındaki sol yanal sınır; 2023 Kahramanmaraş depremlerinin kaynağı.",
                "The left-lateral boundary between Anatolia and the Arabian plate from Karlıova to Hatay; source of the 2023 Kahramanmaraş earthquakes."),
            [
                new("Doğu Anadolu Fay Zonu, kuzeydoğuda Karlıova'da Kuzey Anadolu Fayı ile birleşir ve güneybatıya doğru Bingöl, Elazığ, Malatya, Adıyaman ve Kahramanmaraş üzerinden Hatay'a uzanır. Ana kolun uzunluğu yaklaşık 580 km olarak verilir. Kahramanmaraş çevresinden ayrılan kuzey kol (Sürgü–Çardak ve Misis yönündeki faylar) ile birlikte zon daha geniş bir alanı kaplar.",
                    "The East Anatolian Fault Zone meets the North Anatolian Fault at Karlıova in the north-east and runs south-west through Bingöl, Elazığ, Malatya, Adıyaman and Kahramanmaraş to Hatay. The main strand is about 580 km long. With the northern strand that branches off near Kahramanmaraş (the Sürgü–Çardak faults and those towards Misis), the zone covers a wider area."),
                new("Fay sol yanal doğrultu atımlıdır: Arap levhasının kuzeye ilerlemesi Anadolu'nun batıya hareketinin bir kısmını bu zon boyunca karşılar. Kayma hızı Kuzey Anadolu Fayı'ndan düşüktür; Pazarcık kesimi için paleosismolojik çalışmalar yılda yaklaşık 9 mm önerir.",
                    "The fault is left-lateral: part of the westward motion of Anatolia, driven by the northward push of the Arabian plate, is taken up along it. Its slip rate is lower than that of the North Anatolian Fault; paleoseismological work suggests about 9 mm per year for the Pazarcık segment."),
                new("Ana kol kuzeydoğudan güneybatıya Karlıova, Göynük–Ilıca, Palu, Pütürge, Erkenek, Pazarcık ve Amanos (Karasu) gibi segmentlere ayrılır. 2023 Pazarcık depremi ana kolun güneyindeki Narlı Fayı'nda başladı.",
                    "From north-east to south-west the main strand is divided into segments such as Karlıova, Göynük–Ilıca, Palu, Pütürge, Erkenek, Pazarcık and Amanos (Karasu). The 2023 Pazarcık earthquake started on the Narlı Fault, south of the main strand."),
                new("Zon üzerinde 1872 Amik, 1893 Malatya, 1971 Bingöl, 2020 Elazığ–Sivrice depremleri kaydedilmiştir. 6 Şubat 2023'te Pazarcık depremi ana kolun birkaç kesimini, aynı gün öğleden sonraki Elbistan depremi ise kuzey kolu kırdı.",
                    "Earthquakes recorded on the zone include 1872 Amik, 1893 Malatya, 1971 Bingöl and 2020 Elazığ–Sivrice. On 6 February 2023 the Pazarcık earthquake broke several segments of the main strand, and the Elbistan earthquake that afternoon broke the northern strand."),
            ],
            ["Bingöl", "Elazığ", "Malatya", "Adıyaman", "Kahramanmaraş", "Gaziantep", "Osmaniye", "Hatay", "Adana"],
            [(41.3, 39.55), (39.5, 39.0), (38.6, 38.55), (36.5, 38.4), (35.8, 37.9), (36.2, 37.6), (35.3, 37.2), (35.0, 36.7), (35.6, 36.45), (36.4, 36.55), (36.6, 37.1), (37.5, 37.65), (39.0, 38.2), (40.6, 38.8), (41.3, 39.15)],
            [
                new("Wikipedia: East Anatolian Fault", "https://en.wikipedia.org/wiki/East_Anatolian_Fault"),
                new("Duman, T. Y. & Emre, Ö. (2013). The East Anatolian Fault: geometry, segmentation and jog characteristics. Geological Society, London, Special Publications 372"),
                new("AFAD: Kahramanmaraş Depremleri Ön Değerlendirme Raporu", "https://deprem.afad.gov.tr/assets/pdf/Kahramanmaras%20%20Depremleri_%20On%20Degerlendirme%20Raporu.pdf"),
                Gem,
            ]),
        new(
            "bati-anadolu-graben-sistemi",
            new("Batı Anadolu (Ege) graben sistemi: Gediz ve Büyük Menderes", "Western Anatolian (Aegean) graben system: Gediz and Büyük Menderes"),
            new("Normal faylar (kuzey–güney yönlü genişleme)", "Normal faults (north–south extension)"),
            new("Gediz (Alaşehir) grabeni yaklaşık 150 km", "Gediz (Alaşehir) graben about 150 km"),
            null,
            new("Ege bölgesinde kabuğun kuzey–güney yönünde gerilmesiyle oluşan, doğu–batı uzanımlı çöküntü ovaları ve onları sınırlayan normal faylar.",
                "East–west valleys formed by north–south stretching of the crust in the Aegean region, and the normal faults that bound them."),
            [
                new("Batı Anadolu'da kabuk kuzey–güney yönünde gerilir. Bu gerilme, Gediz (Alaşehir), Küçük Menderes ve Büyük Menderes gibi doğu–batı doğrultulu çöküntü ovalarını (grabenleri) ve onları sınırlayan normal fayları oluşturmuştur. Gediz grabeni yaklaşık 150 km uzunluğundadır. Bu sistem tek bir fay değil, İzmir, Manisa, Aydın, Denizli, Uşak, Kütahya ve Afyonkarahisar'a yayılan çok sayıda kısa ve orta uzunlukta faydan oluşan bir ağdır.",
                    "In western Anatolia the crust is being stretched north–south. This has created east–west valleys (grabens) such as the Gediz (Alaşehir), Küçük Menderes and Büyük Menderes grabens, bounded by normal faults. The Gediz graben is about 150 km long. The system is not a single fault but a network of many short and medium-length faults spread over İzmir, Manisa, Aydın, Denizli, Uşak, Kütahya and Afyonkarahisar."),
                new("Normal faylarda bir blok diğerine göre aşağı kayar. Bu tür faylar genellikle Kuzey Anadolu Fayı'ndaki kadar uzun kırılmalar üretmez, ancak yerleşim alanlarının yakınında olduklarından orta büyüklükteki depremler de hasar verebilir.",
                    "On a normal fault one block slides down relative to the other. Such faults usually do not produce ruptures as long as those on the North Anatolian Fault, but because they lie close to towns, moderate earthquakes can also cause damage."),
                new("Gediz grabeni batıda yaklaşık 40 km genişliğindedir ve doğuya doğru daralır. Grabeni sınırlayan büyük normal faylardan biri 1969 Alaşehir depreminde kaydı.",
                    "The Gediz graben is about 40 km wide in the west and narrows eastwards. One of the large normal faults bounding it slipped in the 1969 Alaşehir earthquake."),
                new("Bölgede 1969 Alaşehir, 1970 Gediz ve 1995 Dinar depremleri karada; 2020 İzmir (Sisam) depremi ise aynı genişleme rejimi içinde Sisam Adası'nın kuzeyindeki deniz altı fayında meydana geldi. Haritadaki izler yaklaşıktır.",
                    "Earthquakes in the region include 1969 Alaşehir, 1970 Gediz and 1995 Dinar on land, and the 2020 İzmir (Samos) earthquake on an offshore fault north of Samos within the same extensional regime. The traces on the map are approximate."),
            ],
            ["İzmir", "Manisa", "Aydın", "Denizli", "Uşak", "Kütahya", "Afyonkarahisar"],
            [(26.3, 37.4), (30.3, 37.4), (30.3, 39.4), (26.3, 39.4)],
            [
                new("Purvis, M. & Robertson, A. (2004). A pulsed extension model for the Neogene–Recent E–W-trending Alaşehir Graben and the NE–SW-trending Selendi and Gördes Basins, western Turkey. Tectonophysics 391, 171–201", "https://doi.org/10.1016/j.tecto.2004.07.011"),
                new("Wikipedia: 1970 Gediz earthquake", "https://en.wikipedia.org/wiki/1970_Gediz_earthquake"),
                new("Wikipedia: 2020 Aegean Sea earthquake", "https://en.wikipedia.org/wiki/2020_Aegean_Sea_earthquake"),
                Gem,
            ]),
        new(
            "olu-deniz-fay-zonu",
            new("Ölü Deniz Fay Zonu (Türkiye bölümü)", "Dead Sea Fault Zone (Turkish section)"),
            new("Sol yanal doğrultu atımlı", "Left-lateral strike-slip"),
            new("Tüm sistem Kızıldeniz'den Maraş üçlü eklemine yaklaşık 1.000 km", "Whole system about 1,000 km from the Red Sea to the Maraş triple junction"),
            new("Karasu (Amanos) fayında Kuvaterner ortalaması yaklaşık 1,0–1,6 mm/yıl", "About 1.0–1.6 mm/yr Quaternary average on the Karasu (Amanos) fault"),
            new("Arap ve Afrika levhaları arasındaki sol yanal sınırın kuzey ucu; Türkiye'de Hatay ve Amik Ovası çevresinde sona erer.",
                "The northern end of the left-lateral boundary between the Arabian and African plates, ending in Türkiye around Hatay and the Amik plain."),
            [
                new("Ölü Deniz Fay Zonu (Ölü Deniz Transform Fayı), Kızıldeniz'in kuzey ucundan Lübnan ve Suriye üzerinden Türkiye'ye uzanan, yaklaşık 1.000 km uzunluğunda sol yanal bir levha sınırıdır. Arap levhası Afrika levhasına göre daha hızlı kuzeye hareket ettiği için fay sol yanal çalışır.",
                    "The Dead Sea Fault Zone (Dead Sea Transform) is a left-lateral plate boundary about 1,000 km long, running from the northern end of the Red Sea through Lebanon and Syria into Türkiye. It is left-lateral because the Arabian plate moves north faster than the African plate."),
                new("Türkiye'deki bölümü Hatay ilindedir. Amik Ovası çevresinde Hacıpaşa ve Karasu fayları üzerinden Doğu Anadolu Fay Zonu ile birleşir; bu birleşme bölgesine Maraş üçlü eklemi denir. Karasu fayı için Kuvaterner boyunca ortalama kayma hızı yılda yaklaşık 1,0–1,6 mm olarak tahmin edilir.",
                    "Its Turkish section lies in Hatay province. Around the Amik plain it joins the East Anatolian Fault Zone through the Hacıpaşa and Karasu faults, at what is called the Maraş triple junction. The average Quaternary slip rate of the Karasu fault is estimated at about 1.0–1.6 mm per year."),
                new("Sistemin Suriye'deki kuzey kesiminde, Gab (Ghab) fayı MS 115 ve 1170 yıllarındaki büyük depremlerle ilişkilendirilir. Türkiye bölümünde yükün büyük kısmının Hacıpaşa fayı üzerinden taşındığı düşünülür.",
                    "Further south in Syria, the Ghab fault is linked to large earthquakes in AD 115 and 1170. In the Turkish section most of the motion is thought to be carried by the Hacıpaşa fault."),
                new("Antakya çevresi tarih boyunca büyük depremlerden etkilenmiştir; kayıtlar 1872 Amik depremini Hacıpaşa ve Karasu faylarıyla ilişkilendirir. 6 Şubat 2023 Pazarcık depremi sırasında Karasu fayının da kırıldığı bildirilmiştir. Haritadaki izler yaklaşıktır.",
                    "The Antakya area has been hit by large earthquakes throughout history; records link the 1872 Amik earthquake to the Hacıpaşa and Karasu faults. The Karasu fault is reported to have ruptured during the Pazarcık earthquake of 6 February 2023. The traces on the map are approximate."),
            ],
            ["Hatay"],
            [(35.75, 36.75), (36.6, 36.75), (36.75, 36.0), (36.4, 35.8), (35.75, 35.8)],
            [
                new("Wikipedia: Dead Sea Transform", "https://en.wikipedia.org/wiki/Dead_Sea_Transform"),
                new("Wikipedia: East Anatolian Fault", "https://en.wikipedia.org/wiki/East_Anatolian_Fault"),
                Gem,
            ]),
        new(
            "kuzeydogu-anadolu-fay-zonu",
            new("Kuzeydoğu Anadolu Fay Zonu", "Northeast Anatolian Fault Zone"),
            new("Çoğunlukla sol yanal doğrultu atımlı, ters bileşenli", "Mostly left-lateral strike-slip with a reverse component"),
            new("Yaklaşık 350 km", "About 350 km"),
            new("GPS'e göre yaklaşık 3 mm/yıl (sol yanal)", "About 3 mm/yr from GPS (left-lateral)"),
            new("Erzurum ile Kars arasında, kuzeydoğu–güneybatı doğrultulu kısa segmentlerden oluşan fay zonu.",
                "A zone of short north-east–south-west segments between Erzurum and Kars."),
            [
                new("Kuzeydoğu Anadolu Fay Zonu, Doğu Anadolu'da Bitlis bindirme zonu ile Küçük Kafkas bindirme kuşağı arasındaki blok içinde yer alır. Kuzeydoğu–güneybatı doğrultulu, çoğunlukla sol yanal ve küçük bir ters bileşeni olan çok sayıda kısa segmentten oluşur. Uzunluğu yaklaşık 350 km olarak verilir; Kuzey Anadolu Fayı'na göre daha az aktiftir.",
                    "The Northeast Anatolian Fault Zone lies within the block between the Bitlis thrust zone and the Lesser Caucasus thrust belt in eastern Anatolia. It is made up of many short segments trending north-east–south-west, mostly left-lateral with a small reverse component. Its length is given as about 350 km, and it is less active than the North Anatolian Fault."),
                new("GPS verilerine dayalı modellerde zon için yılda yaklaşık 3 mm sol yanal hareket önerilmiştir. Pasinler, Horasan, Narman, Karayazı, Tekman ve Sarıkamış bu zonun çevresindeki yerleşimlerdir.",
                    "Models based on GPS data suggest about 3 mm per year of left-lateral motion on the zone. Pasinler, Horasan, Narman, Karayazı, Tekman and Sarıkamış are towns in its area."),
                new("Aletsel dönemde zonun Horasan–Narman kesiminde iki yıkıcı deprem kaydedilmiştir: 13 Eylül 1924 Pasinler depremi ve 30 Ekim 1983 Erzurum–Kars (Horasan–Narman) depremi. Haritadaki izler GEM veri tabanından seçilmiştir ve yaklaşıktır.",
                    "Two destructive earthquakes have been recorded on its Horasan–Narman section in the instrumental period: the Pasinler earthquake of 13 September 1924 and the Erzurum–Kars (Horasan–Narman) earthquake of 30 October 1983. The traces on the map come from the GEM database and are approximate."),
                new("Horasan–Narman fayı üzerindeki bu iki deprem için yapılan çalışmalar, her ikisinin yüzey dalgası büyüklüğünü Ms 6,8 olarak verir. 1924 depremi fayın batı ucunda, 1983 depremi ise daha kuzeydoğuda meydana geldi.",
                    "Studies of these two earthquakes on the Horasan–Narman fault give both a surface-wave magnitude of Ms 6.8. The 1924 earthquake occurred at the western end of the fault and the 1983 earthquake further north-east."),
            ],
            ["Erzurum", "Kars"],
            [(41.0, 39.85), (41.8, 39.6), (43.6, 40.9), (43.6, 41.6), (42.6, 41.6), (41.0, 40.3)],
            [
                new("Güneş, A., Durmuş, H. & Utkucu, M. (2016). 30 Ekim 1983 Horasan-Narman Depremi (Ms=6.8) Yırtılma Özelliklerinin Telesismik Sonlu-Fay Modellemesi Yoluyla İncelenmesi. Yerbilimleri 37(2), 65–80", "https://dergipark.org.tr/en/download/article-file/230039"),
                new("Wikipedia: 1983 Erzurum earthquake", "https://en.wikipedia.org/wiki/1983_Erzurum_earthquake"),
                Gem,
            ]),
        new(
            "tuz-golu-fay-zonu",
            new("Tuz Gölü Fay Zonu", "Tuz Gölü Fault Zone"),
            new("Normal (eğim atımlı), sağ yanal bileşenli", "Normal (dip-slip) with a right-lateral component"),
            new("Yaklaşık 200 km", "About 200 km"),
            new("Segmente göre yaklaşık 1–2,5 mm/yıl (GNSS)", "About 1–2.5 mm/yr depending on the segment (GNSS)"),
            new("Tuz Gölü'nün doğusundan Niğde yakınlarına uzanan, Orta Anadolu'daki en uzun faylardan biri.",
                "One of the longest faults in central Anatolia, from east of Lake Tuz to near Niğde."),
            [
                new("Tuz Gölü Fay Zonu, Tuz Gölü çevresinden güneydoğuya, Aksaray üzerinden Niğde'deki Kemerhisar yakınlarına kadar uzanır. Yaklaşık 200 km uzunluğunda ve yer yer 25 km'ye varan genişlikte bir zondur. Büyükkışla, Koçhisar, Acıpınar, Helvadere, Altunhisar ve Bor gibi segmentlere ayrılır.",
                    "The Tuz Gölü Fault Zone runs from the area of Lake Tuz south-east through Aksaray to near Kemerhisar in Niğde. It is about 200 km long and up to 25 km wide in places, and is divided into segments such as Büyükkışla, Koçhisar, Acıpınar, Helvadere, Altunhisar and Bor."),
                new("Fay güneybatıya eğimli bir normal faydır ve küçük bir doğrultu atım bileşeni vardır; bilim insanları bu bileşenlerin oranı konusunda farklı görüşlere sahiptir. GNSS ölçümleri segmente göre yılda yaklaşık 1–2,5 mm düşey ve buna yakın yatay hareket önerir.",
                    "It is a normal fault dipping south-west with a smaller strike-slip component; researchers differ on how the two components compare. GNSS measurements suggest roughly 1–2.5 mm per year of dip-slip and a similar amount of horizontal motion, depending on the segment."),
                new("Örneğin kuzeydeki Büyükkışla, Koçhisar ve Acıpınar segmentlerinde yılda yaklaşık 1,1 mm eğim atım ve 1,6 mm doğrultu atım, güneydeki Altunhisar–Bor kesiminde ise yaklaşık 2,5 mm ve 2,2 mm ölçülmüştür. Helvadere segmentinde lav akıntılarının ötelenmesinden yapılan bir hesap, yılda yaklaşık 0,9–1,2 mm düşey hareket verir.",
                    "For example, about 1.1 mm per year of dip-slip and 1.6 mm of strike-slip have been measured on the northern Büyükkışla, Koçhisar and Acıpınar segments, and about 2.5 mm and 2.2 mm on the southern Altunhisar–Bor section. A reconstruction of offset lava flows on the Helvadere segment gives about 0.9–1.2 mm per year of vertical motion."),
                new("Aletsel dönemde zon üzerinde büyük bir deprem kaydedilmemiştir; Hasan Dağı yakınındaki segmentte son büyük kırılmanın binlerce yıl önce olduğu düşünülmektedir. Haritadaki izler yaklaşıktır.",
                    "No large earthquake has been recorded on the zone in the instrumental period; on the segment near Mount Hasan the last large rupture is thought to have happened thousands of years ago. The traces on the map are approximate."),
            ],
            ["Ankara", "Aksaray", "Niğde"],
            [(33.0, 39.45), (33.6, 39.5), (35.0, 37.75), (34.5, 37.6), (33.0, 39.0)],
            [
                new("Wikipedia: Tuz Gölü Fault Zone", "https://en.wikipedia.org/wiki/Tuz_G%C3%B6l%C3%BC_Fault_Zone"),
                new("Gezgin, C. ve diğ. (2022). Turkish Journal of Earth Sciences (Tuz Gölü Fay Zonu GNSS çalışması)"),
                Gem,
            ]),
        new(
            "orta-anadolu-fay-zonu",
            new("Orta Anadolu Fay Zonu (Ecemiş Fayı)", "Central Anatolian Fault Zone (Ecemiş Fault)"),
            new("Sol yanal doğrultu atımlı", "Left-lateral strike-slip"),
            new("Yaklaşık 730 km", "About 730 km"),
            null,
            new("Ecemiş koridorundan kuzeydoğuya Kayseri ve Sivas yönünde uzanan, kıta içi sol yanal fay zonu.",
                "An intracontinental left-lateral fault zone running from the Ecemiş corridor north-east towards Kayseri and Sivas."),
            [
                new("Orta Anadolu Fay Zonu, kuzeydoğu doğrultulu, yaklaşık 730 km uzunluğunda ve yer yer 80 km'ye varan genişlikte, sol yanal doğrultu atımlı bir kıta içi fay zonudur. Geometrik süreksizliklere göre 24 segmente ayrılmıştır.",
                    "The Central Anatolian Fault Zone is a north-east-trending intracontinental left-lateral strike-slip fault zone about 730 km long and up to 80 km wide in places. It has been divided into 24 segments based on geometric discontinuities."),
                new("Zonun en bilinen bölümü, Niğde'nin Çamardı çevresinden geçen ve Aladağlar'ın batısını sınırlayan Ecemiş Fayı'dır. Ecemiş koridoru çok daha eski bir yapıdır; Pliyo-Kuvaterner'de yeniden etkinleşerek kuzeydoğuya ve güneybatıya doğru uzadığı düşünülür.",
                    "The best-known part of the zone is the Ecemiş Fault, which passes near Çamardı in Niğde and bounds the west side of the Aladağlar range. The Ecemiş corridor is a much older structure that is thought to have been reactivated in the Plio-Quaternary and to have grown north-east and south-west."),
                new("Zonu tanımlayan çalışmaya göre Ecemiş koridoru, Pliyo-Kuvaterner'de İç Toros kenedini keserek kuzeydoğu ve güneybatı yönünde ilerlemiştir.",
                    "According to the study that defined the zone, the Ecemiş corridor propagated north-east and south-west across the Inner Tauride Suture in the Plio-Quaternary."),
                new("Kayma hızı için yayımlanmış değerler birbirinden farklıdır; bu nedenle burada bir sayı verilmemiştir. Aletsel dönemde zonda büyük bir yüzey kırığı oluşturan deprem kaydedilmemiştir. Haritadaki izler GEM veri tabanından seçilmiştir, yaklaşıktır ve zonun yalnızca bir bölümünü gösterir.",
                    "Published slip rates differ, so no number is given here. No earthquake with a large surface rupture has been recorded on the zone in the instrumental period. The traces on the map come from the GEM database, are approximate and show only part of the zone."),
            ],
            ["Niğde", "Kayseri"],
            [(33.5, 36.5), (34.9, 36.7), (35.6, 37.8), (36.5, 38.6), (38.0, 39.4), (37.7, 39.85), (36.0, 39.1), (35.0, 38.3), (34.6, 37.6), (33.4, 36.8)],
            [
                new("Koçyiğit, A. & Beyhan, A. (1998). A new intracontinental transcurrent structure: the Central Anatolian Fault Zone, Turkey. Tectonophysics 284, 317–336", "https://doi.org/10.1016/S0040-1951(97)00176-5"),
                Gem,
            ]),
        new(
            "bitlis-zagros-bindirme-kusagi",
            new("Bitlis–Zagros Bindirme Kuşağı", "Bitlis–Zagros Thrust Belt"),
            new("Bindirme ve ters faylar, batıda doğrultu atım bileşeni", "Thrust and reverse faults, with strike-slip in the west"),
            new("Bitlis–Zagros sistemi toplam yaklaşık 2.400 km", "Bitlis–Zagros system about 2,400 km in total"),
            null,
            new("Arap levhası ile Avrasya'nın çarpıştığı, Güneydoğu Anadolu'dan İran'a uzanan bindirme kuşağı.",
                "The thrust belt where the Arabian plate collides with Eurasia, from south-east Anatolia into Iran."),
            [
                new("Bitlis–Zagros kuşağı, Arap levhası ile Avrasya'nın çarpıştığı, dünyanın en büyük kıta–kıta çarpışma zonlarından biridir. Türkiye'deki Bitlis bölümü doğu–batı, İran'daki Zagros bölümü kuzeybatı–güneydoğu doğrultuludur. Sistem toplamda yaklaşık 2.400 km uzunluğundadır. Çarpışmanın erken Miyosen'de, yaklaşık 20 milyon yıl önce başladığı öne sürülmüştür.",
                    "The Bitlis–Zagros belt, where the Arabian plate collides with Eurasia, is one of the largest continent–continent collision zones in the world. The Bitlis section in Türkiye trends east–west and the Zagros section in Iran north-west–south-east. The system is about 2,400 km long in total. The collision has been dated to the early Miocene, about 20 million years ago."),
                new("Bugünkü hareket batıda ağırlıklı olarak doğrultu atımlı, doğuda ise sıkışma (kısalma) şeklindedir. Kuşak tek bir fay değil, bindirmeler ve kıvrımlardan oluşan geniş bir bölgedir; bu nedenle aşağıdaki il listesi yaklaşıktır.",
                    "Present-day motion is mainly strike-slip in the west and shortening in the east. The belt is not a single fault but a wide zone of thrusts and folds, so the list of provinces below is approximate."),
                new("Arap ve Avrasya levhaları arasındaki son okyanusal kabuğun da yaklaşık 20 milyon yıl önce tüketildiği düşünülür. 1975 Lice depreminin odak mekanizması, kuzeybatıya eğimli bir fayda ağırlıklı ters, belirgin sol yanal bileşenli hareket gösterir.",
                    "The last oceanic crust between the Arabian and Eurasian plates is also thought to have been consumed by about 20 million years ago. The focal mechanism of the 1975 Lice earthquake shows mainly reverse motion, with a clear left-lateral component, on a fault dipping north-west."),
                new("1975 Lice depremi Bitlis bindirmesindeki harekete bağlanır. 2011 Van–Tabanlı depremi de bölgenin sıkışma tektoniğiyle uyumlu, ters (bindirme) bileşenli bir faylanma gösterdi. Haritadaki izler yaklaşıktır.",
                    "The 1975 Lice earthquake is attributed to movement on the Bitlis thrust. The 2011 Van–Tabanlı earthquake also showed reverse (thrust) faulting consistent with the compressional tectonics of the region. The traces on the map are approximate."),
            ],
            ["Adıyaman", "Malatya", "Diyarbakır", "Bingöl", "Muş", "Bitlis", "Siirt", "Van", "Hakkari"],
            [(37.6, 37.7), (40, 38.0), (42.5, 38.35), (44.6, 38.3), (44.8, 37.0), (42.5, 37.1), (40, 37.3), (37.6, 37.2)],
            [
                new("Okay, A. I., Zattin, M. & Cavazza, W. (2010). Apatite fission-track data for the Miocene Arabia-Eurasia collision. Geology 38(1), 35–38", "https://doi.org/10.1130/G30234.1"),
                new("Wikipedia: 1975 Lice earthquake", "https://en.wikipedia.org/wiki/1975_Lice_earthquake"),
                new("Wikipedia: 2011 Van earthquakes", "https://en.wikipedia.org/wiki/2011_Van_earthquake"),
                Gem,
            ]),
        new(
            "helenik-ve-kibris-yaylari",
            new("Helenik ve Kıbrıs yayları", "Hellenic and Cyprus arcs"),
            new("Dalma-batma ve karmaşık levha sınırı", "Subduction and a complex plate boundary"),
            null,
            null,
            new("Afrika levhasının Ege ve Anadolu'nun altına daldığı, Türkiye'nin güneybatı ve güney kıyılarının açıklarındaki levha sınırları.",
                "Plate boundaries off Türkiye's south-west and south coasts where the African plate dips beneath the Aegean and Anatolia."),
            [
                new("Helenik yayı, Afrika levhasının Ege levhasının altına daldığı (dalma-batma) zonun üzerindeki yay biçimli kuşaktır. Batıda İyon Adaları'ndan doğuda Rodos'un hemen doğusuna kadar uzanır ve burada Kıbrıs yayına bağlanır. Girit çevresinde 365 ve 1303 yıllarında büyüklüğü 8 civarında ya da daha fazla olduğu düşünülen depremler olmuştur.",
                    "The Hellenic arc is the curved belt above the zone where the African plate is subducting beneath the Aegean plate. It runs from the Ionian Islands in the west to just east of Rhodes, where it links to the Cyprus arc. Earthquakes thought to have been around magnitude 8 or larger struck near Crete in 365 and 1303."),
                new("Kıbrıs yayı, Helenik yayından Anadolu, Arap ve Afrika levhalarının buluştuğu üçlü ekleme uzanan, eğri bir levha sınırı zonudur. Basit bir dalma-batma sınırı değildir: farklı kesimlerinde sıkışma, gerilme ve doğrultu atımlı hareketler birlikte görülür.",
                    "The Cyprus arc is a curved plate-boundary zone running from the Hellenic arc to the triple junction where the Anatolian, Arabian and African plates meet. It is not a simple subduction margin: different parts of it show compression, extension and strike-slip motion."),
                new("Rodos Adası Helenik yayı üzerindedir. Kıbrıs yayının doğusunda deformasyon yaklaşık 50 km genişliğinde bir zona yayılır ve burada hem sıkışmalı hem gerilmeli faylar bulunur.",
                    "The island of Rhodes lies on the Hellenic arc. East of the Cyprus arc, deformation is spread across a zone about 50 km wide, with both transpressional and transtensional faults."),
                new("Bu yaylar büyük ölçüde deniz altındadır ve Muğla, Antalya ve Mersin kıyılarının açıklarında uzanır. Türkiye'nin GEM veri kesitinde yalnızca kısmen yer aldıklarından haritadaki izler eksik ve yaklaşıktır.",
                    "The arcs lie mostly under the sea, off the coasts of Muğla, Antalya and Mersin. They are only partly covered by the Turkish extract of the GEM data, so the traces on the map are incomplete and approximate."),
            ],
            ["Muğla", "Antalya", "Mersin"],
            [(26.5, 34.4), (28, 35.6), (30, 35.7), (32, 35.3), (34.5, 35.0), (35.8, 35.7), (36, 35.1), (34, 34.1), (26.5, 34.0)],
            [
                new("Wikipedia: Hellenic arc", "https://en.wikipedia.org/wiki/Hellenic_arc"),
                new("Wikipedia: Cyprus Arc", "https://en.wikipedia.org/wiki/Cyprus_Arc"),
                Gem,
            ]),
    ];

    private static readonly Dictionary<string, FaultSystem> BySlug = All.ToDictionary(f => f.Slug, StringComparer.Ordinal);

    public static FaultSystem? Find(string? slug) => slug is null ? null : BySlug.GetValueOrDefault(slug.Trim().ToLowerInvariant());

    public static string IndexPath(string lang) => lang == "en" ? "/en/faults" : "/fay-hatlari";

    public static string PagePath(FaultSystem f, string lang) => lang == "en" ? $"/en/faults/{f.Slug}" : $"/fay-hatlari/{f.Slug}";
}
