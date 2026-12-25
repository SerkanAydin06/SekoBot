using System.Globalization;
using System.Text.RegularExpressions;

namespace SekoBot.UI;

/// <summary>What a log line is about: its colour, its sign and the filter it goes under.</summary>
internal enum LogTopic { Death, Trouble, Special, Item, Sale, Fight, Potion, Way, Market, Message, Break, System, Detail }

/// <summary>
/// A line of a bot's log made easy to read (the user 2026-12-23: "çok daha detaylı, açıklayıcı, kullanıcı dostu"): what it is
/// about, a short sentence, the technical rest apart (shown when the line is opened), the item it tells of, and in plain
/// words what it means.
/// </summary>
internal sealed record LogStory(DateTime At, LogTopic Topic, string Title, string Rest, string Item, bool Important, string Full)
{
    private static readonly CultureInfo Turkish = new("tr-TR");

    public static LogStory Of(DateTime at, string text)
    {
        string full = text.Trim(), plain = Bare(full);
        var topic = TopicOf(full, plain);
        var (title, rest) = Split(plain);
        return new(at, topic, title, rest, ItemOf(plain), IsImportant(topic, full, plain), full);
    }

    /// <summary>Without the sign (emoji) in front: the line gets a drawn one.</summary>
    internal static string Bare(string text)
    {
        int i = 0;
        while (i < text.Length && !char.IsLetterOrDigit(text[i]) && text[i] is not ('"' or '(' or '%' or '\'' or '+' or '-'))
            i++;
        return i >= text.Length ? text.Trim() : text[i..].Trim();
    }

    private static bool Starts(string text, params string[] signs) => signs.Any(s => text.StartsWith(s, StringComparison.Ordinal));

    internal static LogTopic TopicOf(string full, string plain)
    {
        string l = plain.ToLower(Turkish);
        bool Has(params string[] words) => words.Any(w => l.Contains(w, StringComparison.Ordinal));
        if (Starts(full, "🔬", "📏", "🎯", "⏱", "🖥", "❄"))
            return LogTopic.Detail;
        if (Starts(full, "🛒", "🛍", "🔁", "💹", "🏪") || Has("dükkân okunmadı", "pazar tara", "pazar takib", "kelepir"))
            return LogTopic.Market;
        if (Starts(full, "💬", "🗣", "🎮", "📢") || Has("fısıltı", "ticaret isteği", "arkadaşlık isteği"))
            return Has("seviye atla") ? LogTopic.Special : LogTopic.Message;
        if (Starts(full, "🚧") || Has("takılma videosu"))
            return LogTopic.Way;
        if (Has("video"))
            return LogTopic.Message; // somebody stood by us
        // Every farm has them all the time: no trouble.
        if (Has("alan sınırı", "başlangıç alanına", "bir şeye takıldı"))
            return LogTopic.Way;
        if (Has("gruba ulaşılamadı", "moba ulaşılamıyor", "basıldı ama oyunda"))
            return LogTopic.Fight;
        if (Has("yerdeki eşya"))
            return LogTopic.Item;
        if (Starts(full, "💀") || Has("karakter öldü", "öldürdü", "ölüm penceresi", "ölüm ekranı", "canlan", "dirildi"))
            return LogTopic.Death;
        if (Starts(full, "💎", "⭐", "🎁", "🎉", "🪨", "🏁") || Has("özel eşya yerde", "seviye atladı"))
            return LogTopic.Special;
        if (Starts(full, "💰") || Has("satıcı", "satıldı", "market npc"))
            return LogTopic.Sale;
        if (Starts(full, "🧪", "🍹") || Has("iksir"))
            return LogTopic.Potion;
        if (Starts(full, "☕") || Has("mola", "oturum:") && !Has("yakalama"))
            return LogTopic.Break;
        if (Starts(full, "🌐", "⬆", "🔄", "👤", "🟢", "🪟", "📋", "📷", "📊") || Has("güncelleme", "profil", "bağlandı:", "yakalama yöntemi", "beceriler öğrenildi", "karakter sınıfı", "boyutunda",
                "bot başladı", "bot durdu", "başlangıç yeri", "kamera", "giriş denendi", "giriş ekranında", "haritasının yükseklik"))
            return Has("ulaşılamadı", "bağlanılamadı", "başarısız") ? LogTopic.Trouble : LogTopic.System;
        if (Starts(full, "⚠", "🔴", "⛔", "🧱", "🚪") || Has("uyarı:", "hata", "takıldı", "bulunamadı", "okunamı", "waıt!", "yazılamadı", "vazgeçildi", "ulaşılamadı", "ulaşılamıyor", "eklenemedi", "başkasının", "beklenmeyen"))
            return LogTopic.Trouble;
        if (Starts(full, "🗑", "🔍", "👁") || Has("envanter", "çanta", "yerdeki eşya", "atılıyor", "atıldı"))
            return LogTopic.Item;
        if (Starts(full, "🚶", "🛣", "🗺", "🧭") || Has("yürü", "alana dön", "alanı aşıldı", "alan sınırı", "farm alanı"))
            return LogTopic.Way;
        if (Has("mob", "grup", "gruba", "dövüş", "buff", "can azaldı", "can toparlandı", "basıldı", "ruh vuruşu", "vuruş"))
            return LogTopic.Fight;
        return LogTopic.System;
    }

    private static bool IsImportant(LogTopic topic, string full, string plain) => topic switch
    {
        LogTopic.Death or LogTopic.Special or LogTopic.Message => !plain.StartsWith("Özel eşya yerde", StringComparison.Ordinal) && !plain.Contains("hemen yanımızda", StringComparison.Ordinal),
        LogTopic.Sale => true,
        LogTopic.Break => full.StartsWith('☕') || plain.StartsWith("Oturum", StringComparison.Ordinal),
        LogTopic.Trouble => Starts(full, "⚠", "🔴", "⛔", "🧱", "🚪") || plain.StartsWith("Uyarı", StringComparison.Ordinal),
        LogTopic.Market => Starts(full, "🛍", "⭐", "💹", "🏪") || plain.Contains("elepir", StringComparison.Ordinal),
        LogTopic.Potion => full.StartsWith("🧪", StringComparison.Ordinal) || full.StartsWith("🍹", StringComparison.Ordinal),
        LogTopic.System => plain.StartsWith("Bot ba", StringComparison.Ordinal) || plain.StartsWith("Bot durdu", StringComparison.Ordinal) || plain.StartsWith("Yeni sürüm", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>The sentence, and what only somebody looking into it needs: a bracket of measures, what follows a semicolon
    /// in a long line, the lines after the first.</summary>
    internal static (string Title, string More) Split(string text)
    {
        string title = text, rest = "";
        int line = title.IndexOfAny(['\r', '\n']);
        if (line >= 0)
            (title, rest) = (title[..line].TrimEnd(), title[line..].Trim());
        foreach (Match m in Regex.Matches(title, @"\s*\((?:[^()]|\([^()]*\))*\)"))
        {
            string inside = m.Value.Trim();
            // "(Sv 69)", "(3 m, 3.000 yang)" say something at a glance; "(toplama tuşu: … px)" doesn't.
            if (inside.Length < 34 && !Regex.IsMatch(inside, @"\bpx\b|\bZ\b"))
                continue;
            title = title.Replace(m.Value, "", StringComparison.Ordinal);
            rest = (inside[1..^1].Trim() + (rest.Length > 0 ? "\n" + rest : "")).Trim();
        }
        if (title.Length > 78 && title.IndexOf("; ", 24, StringComparison.Ordinal) is var cut and > 0)
        {
            rest = (title[(cut + 2)..].Trim() + (rest.Length > 0 ? "\n" + rest : "")).Trim();
            title = title[..cut].TrimEnd() + ".";
        }
        return (title, rest);
    }

    private static readonly Regex[] Items =
    [
        new(@"^(?:Yere düştü|Alınamadı|İstenmeyen eşya alındı|Efsununa bakmak için alındı|Efsunlu eşya alındı|Satın alındı|Satılmış): (?<n>[^;—,]+?)(?= \(\d| \(toplama| —|;|,|\.|$)", RegexOptions.CultureInvariant),
        new(@"^(?<n>[^:;]{3,40}?)(?: hemen yanımızda|: yerine geri dön)", RegexOptions.CultureInvariant),
        new(@"en pahalısı (?<n>.+?) [\d.,]+ ?(?:milyon|milyar|bin)? ?yang", RegexOptions.CultureInvariant),
        new(@"^İksir alındı: \d+ (?<n>[^.]+?) \([\d.]+", RegexOptions.CultureInvariant),
        new(@"^(?<n>Punç) kullanıldı", RegexOptions.CultureInvariant),
    ];

    /// <summary>The item the line is about (its picture stands beside it); empty: none.</summary>
    internal static string ItemOf(string plain)
    {
        foreach (var pattern in Items)
            if (pattern.Match(plain) is { Success: true } m)
                return m.Groups["n"].Value.Trim();
        return "";
    }

    /// <summary>The line without its numbers: the same thing told again and again goes in one row.</summary>
    public string Same => _same ??= Regex.Replace(Title, @"\d+", "#");
    private string? _same;

    // ── In plain words ──

    private static readonly (string Has, string Means)[] Meanings =
    [
        ("Bu bölgede başka", "Bot çevrede toplayacak yeni mob grubu bulamadı; peşindeki mobları kesmeye başladı. Olağan bir satır, hata değil."),
        ("Gruplar toplanıyor", "Bot dağınık duran mob gruplarına birer kez vurup hepsini peşine takıyor. Sonra bir arada kesecek; böylece daha çok EXP gelir."),
        ("mob toplandı", "Yeterince mob peşe takıldı; şimdi hepsi birden kesiliyor."),
        ("Gruba ulaşılamadı", "Bot o mob grubuna yürüyemedi (araya engel girdi ya da başkası kesti). Başka gruba geçer. Arada bir olması olağandır."),
        ("Moba ulaşılamıyor", "Seçilen moba yürünemedi; bot başka moba bakıyor. Arada bir olması olağandır."),
        ("Yanda uyuyan grup", "Yakında toplanabilecek mob var ama can düşük olduğu için bot önce canının dolmasını bekliyor."),
        ("Etrafta mob yok", "Yakındaki moblar bitti; bot daha önce çok mob gördüğü yere yürüyor."),
        ("Can azaldı", "Can ayardaki sınırın altına indi. Bot yeni mob toplamayı bırakıp peşindekileri kesiyor ve iksir içiyor."),
        ("Can toparlandı", "Can yeniden yeterli; bot normal çalışmasına döndü."),
        ("İki dövüş üst", "Bot iki dövüşü rahat bitirdi; bundan sonra biraz daha çok mob toplamayı deniyor. Bunu kendisi öğreniyor."),
        ("artık pazarda yok; son", "Dükkânın pazar listesinden çıktı. Pazardan yalnız kapandığı görülür: hepsi satılmış, süresi dolmuş ya da sen kapatmış olabilirsin."),
        ("Al-sat fırsatı", "Bu ilan, eşyanın son günlerde gerçekten satıldığı fiyatın çok altında. Kâr tahmindir; almak sana kalmış."),
        ("Dükkânından", "Dükkânın yeniden okununca bu ürün eksilmişti. Dükkândan sen geri aldıysan o da satılmış görünür."),
        ("mobla can", "Bu kadar mobla can fazla düştü; bot bundan sonra daha az mob toplayacak. Bunu kendisi öğreniyor."),
        ("Yere düştü", "Alınmaya değer bir eşya yere düştü. Bot yerini aklında tutar; hemen alamazsa dövüş bitince geri döner."),
        ("hemen yanımızda", "Eşya çok yakında olduğu için bot dövüşü bırakmadan alıyor."),
        ("yerine geri dönülüyor", "Bot dövüş sırasında gördüğü değerli eşyayı almak için düştüğü yere dönüyor."),
        ("Özel eşya yerde", "Etkinlik eşyası ya da değerli bir eşya düştü; bot vurmayı bırakıp önce onu alıyor."),
        ("Alınamadı", "Eşya alınamadı. Ayrıntıda sebebi yazar: çoğu zaman eşya başkasınındı ya da bot varmadan biri aldı."),
        ("Efsunlu eşya alındı", "Aranan efsunu taşıyan bir eşya bulundu. Çantada tutulur, satılmaz."),
        ("Efsununa bakmak", "Yerdeki eşyanın efsunu görünmez. Bot eşyayı alıp bakıyor; aradığın efsun yoksa satar ya da atar."),
        ("İstenmeyen eşya alındı", "Toplama tuşu yakındaki çöpü aldı (oyun hangisini alacağını kendi seçiyor). Bot çöpü sakin bir yerde atacak ya da satacak."),
        ("eşya atıldı", "Çöpler yere atıldı, çantada yer açıldı. Bot kısa süre o yığına yaklaşmaz ki yeniden almasın."),
        ("Envanterde yer azaldı", "Çanta dolmak üzere. Çöpü atmak yetiyorsa atılır, yetmiyorsa satıcıya gidilir."),
        ("Envanter boşaltılacak", "Bot çantayı boşaltmak için mobların olmadığı sakin bir yere gidiyor."),
        ("Sakin bir yerdeyiz", "Yakında mob yok; bot şimdi çantayla uğraşabilir."),
        ("Envanterde", "Çantada kalan boş yer sayısı."),
        ("Yerdeki eşyaya", "Eşyaya giderken bir engele takıldı ve o eşyayı bıraktı. Aynı noktaya düşenlere bir süre gitmez."),
        ("Yerdeki eşya başkasının", "Oyun \"toplayamazsın\" dedi: eşya başka oyuncunun. Bot bıraktı."),
        ("sn'de alındı", "Yerdeki paranın ne kadar sürede alındığı. Yavaş alınanlar botu geliştirmek için yazılır."),
        ("Bir şeye takıldı", "Karakter ağaç, taş gibi bir engele dayandı; bot yandan dolanıyor. Arada bir olması olağandır."),
        ("Alan sınırı", "Karakter farm alanının dışına çıktı; bot geri dönüyor."),
        ("Başlangıç alanına", "Bot farm alanına geri döndü, avlanmaya devam ediyor."),
        ("Yol: kalan", "Uzun yürüyüşte yarım dakikada bir yazılır: hedefe kaç metre kaldığı."),
        ("Yürüyüş bitti", "Satıcıya ya da farm alanına yürüyüşün özeti."),
        ("Çantada satılacak", "Çantada satılacak eşya birikti; bot satıcıya gidiyor."),
        ("Market dükkanı açıldı", "Satıcının dükkânı açıldı, eşyalar satılıyor."),
        ("satılmadan kalan", "Satıştan sonra çanta yeniden kontrol edildi."),
        ("satıldı", "Eşyalar satıcıya satıldı."),
        ("İksir alındı", "Satıcıdan iksir alındı; iksirler ayardaki sayıya tamamlanıyor."),
        ("Punç", "5. yuvadaki etkinlik eşyası kullanıldı: yarım saat daha çok EXP verir."),
        ("oyundan çıkılacak", "Ayarlardaki çıkış molası: bot bir süre oyundan çıkar, sonra kendisi girer ve kaldığı yerden sürer."),
        ("Mola bitti", "Bot yeniden giriş yapıyor; kaldığı yerden devam edecek."),
        ("Bot bekliyor", "Bot şu an çalışmıyor ama işi bırakmadı; bekleme bitince kendisi devam eder."),
        ("Oturum:", "Bu çalışmanın özeti: süre, mob, EXP, yang, ölüm."),
        ("Yeni sürüm", "PARDUS'un yenisi çıktı. Kendini günceller, yeniden açılır ve kaldığı yerden devam eder."),
        ("Güncelleme", "PARDUS kendini güncel tutuyor. Yapman gereken bir şey yok."),
        ("Bot durdu", "Bot durdu; sebebi satırda yazar. Güncelleme içinse kendisi yeniden başlar."),
        ("Bot başladı", "Bot çalışmaya başladı."),
        ("IP denetimi", "Öbür makinelerin duyulup duyulmadığı. Aynı internet adresiyle iki bot birden oyuna girmesin diye bakılır."),
        ("profil", "Ayarlar başka bir bilgisayarda değişti ya da seçili profil yüklendi; bu bot da aynı ayarları kullanıyor."),
        ("Ortak havuz", "Bilgisayarlar arasında ayar, pazar ve harita paylaşımının durumu."),
        ("WAIT!", "Oyun çok sık tuşa basıldığını söyledi; bot biraz bekliyor."),
        ("oyunun belleği okunamıyor", "Oyun yükleniyor ya da giriş ekranında; bot oyunun bilgilerini o an okuyamıyor. Kısa sürerse sorun değil."),
        ("yeniden okunuyor", "Oyunun bilgileri yine okunabiliyor; sorun geçti."),
        ("yolu kapattı", "Yeni bir mob grubuna giderken peşteki moblar önünü kesti. Önce onlar kesiliyor, gruba sonra gidilecek."),
        ("Beceriler (yarım saatte)", "Beceri tuşlarına kaç kez basıldığı ve kaçını oyunun kullandığı."),
        ("saatlik farm", "Son bir saatin neye gittiği: dövüş, yürüme, eşya alma, bekleme. Analiz → Gelişim → Farm süresi'nde de görünür."),
        ("basıldı ama oyunda kullanılmadı", "Beceri tuşuna basıldı ama oyun o an kullanmadı. Bot birazdan yeniden dener."),
        ("dükkân okunmadı", "Pazarda bir süredir yeni dükkân açılamadı; sebebi satırda yazar."),
        ("ürün, en pahalısı", "Pazarda bir oyuncunun dükkânı okundu. Fiyatlar Pazar penceresine eklendi."),
        ("Satın alındı", "Aradığın ürün belirlediğin fiyattan alındı."),
        ("Fısıltı", "Bir oyuncu karakterine özel mesaj yazdı."),
        ("Oyun mesajı", "Oyunun ekrana yazdığı mesaj."), ("Eski mesaj yeniden geldi", "Oyun eski bir mesajı yeniden gösterdi; Telegram'a bir daha gönderilmedi."),
        ("Karakter öldü", "Karakter öldü; bot kendisi canlanıp devam eder."),
        ("Ölüm ekranı", "Ölüm anının resmi kaydedildi; sonradan ne olduğuna bakmak için."),
        ("🚧 Takılma", "Karakter yürümek isterken birkaç saniye ilerleyemedi. Satırda önünde ne durduğu yazar; kısa bir videosu da çekilir (8 dakikada en çok bir)."),
        ("Takılma videosu", "Karakterin takıldığı anın videosu; öncesindeki birkaç saniye de içinde. \"Videolar\" düğmesinden izleyebilirsin."),
        ("video", "Yanında uzun duran oyuncu olduğu için oyunun videosu çekildi. \"Videolar\" düğmesinden izleyebilirsin."),
        ("kara liste", "Kara listedeki bir oyuncu görüldü; bot bir süre oyundan çıkar."),
        ("Bufflar", "Güçlendirme becerileri basılıyor ya da açık."),
        ("bufflar", "Güçlendirme becerileri basılıyor ya da açık."),
        ("kanal", "Karakterin oyundaki kanalı ile ilgili."),
    ];

    /// <summary>What it means, in plain words; empty: the line says it itself.</summary>
    public string Means
    {
        get
        {
            if (Topic == LogTopic.Detail)
                return "Toplama tuşuna her basışın teknik kaydı: yakındaki eşyalar ve uzaklıkları. Eşya alma sorunlarını bulmak için tutulur.";
            foreach (var (has, means) in Meanings)
                if (Full.Contains(has, StringComparison.Ordinal))
                    return means;
            return "";
        }
    }

    // ── Its look ──

    public static (string Name, string Icon, Color Color) Look(LogTopic topic) => topic switch
    {
        LogTopic.Death => ("Ölüm", "skull", Theme.Red),
        LogTopic.Trouble => ("Sorun", "alert", Theme.Yellow),
        LogTopic.Special => ("Özel eşya", "gem", Theme.Gold),
        LogTopic.Item => ("Eşya", "bag", Color.FromArgb(120, 170, 190)),
        LogTopic.Sale => ("Satış", "coin", Theme.Green),
        LogTopic.Fight => ("Dövüş", "sword", Color.FromArgb(214, 138, 108)),
        LogTopic.Potion => ("İksir", "flask", Color.FromArgb(240, 120, 150)),
        LogTopic.Way => ("Yol", "walk", Theme.Violet),
        LogTopic.Market => ("Pazar", "store", Theme.Blue),
        LogTopic.Message => ("Mesaj, oyuncu", "chat", Color.FromArgb(94, 214, 214)),
        LogTopic.Break => ("Mola", "clock", Color.FromArgb(200, 170, 130)),
        LogTopic.Detail => ("Ayrıntı", "search", Theme.Faint),
        _ => ("Sistem", "cog", Theme.Muted),
    };
}

/// <summary>Which lines a log shows.</summary>
internal sealed record LogFilter(string Name, string Icon, Func<LogStory, bool> Takes)
{
    /// <summary>The filters over "Tüm günlükler".</summary>
    public static readonly LogFilter[] All =
    [
        new("Hepsi", "list", _ => true),
        new("Önemli", "spark", s => s.Important),
        new("Eşya", "gem", s => s.Topic is LogTopic.Special or LogTopic.Item),
        new("Satış", "coin", s => s.Topic is LogTopic.Sale or LogTopic.Potion),
        new("Dövüş", "sword", s => s.Topic is LogTopic.Fight or LogTopic.Death),
        new("Pazar", "store", s => s.Topic == LogTopic.Market),
        new("Sorun", "alert", s => s.Topic is LogTopic.Trouble or LogTopic.Death),
        new("Mesaj", "chat", s => s.Topic == LogTopic.Message),
        new("Sistem", "cog", s => s.Topic is LogTopic.System or LogTopic.Break),
    ];
}
