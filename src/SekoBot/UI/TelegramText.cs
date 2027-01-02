namespace SekoBot.UI;

/// <summary>
/// The words PARDUS writes to Telegram: the command list ("/yardim"), the menu Telegram shows under "/", the answer
/// to an unknown command and the pieces of "durum". Kept in one place so every answer reads the same way.
/// </summary>
internal static class TelegramText
{
    /// <summary>The menu Telegram shows when "/" is typed (setMyCommands): command and one short line each.</summary>
    internal static readonly (string Command, string Description)[] Menu =
    [
        ("botlar", "Bütün botlar tek listede, düğmelerle: durum, ekran, durdur, başlat"),
        ("makineler", "Sanal makineler: aç, kapat"),
        ("planlar", "Saati gelince kendiliğinden yapılacaklar"),
        ("durum", "Bot ne yapıyor: can, EXP, çanta, iksir, kazanç"),
        ("ekran", "Oyun ekranının fotoğrafı"),
        ("pano", "Bütün botların şu anki durumu, tek resimde"),
        ("rapor", "Bütün botların kazancı, grafikli resim (rapor dün / hafta / ay / toplam)"),
        ("ara", "Pazarda eşya ara: /ara dolunay +8"),
        ("fiyat", "Eşyanın fiyatı gün gün, grafikli resim: /fiyat kutsama"),
        ("izle", "Ucuza çıkınca haber ver: /izle dolunay +8 5m"),
        ("arananlar", "İzlenen eşyalar ve şu anki en ucuzları"),
        ("alislar", "Botların pazardan kendiliğinden aldıkları"),
        ("oneri", "Kayıtlardan çıkan öneriler: farm yeri, satılacaklar, puanlar"),
        ("firsat", "Pazarda ucuza duran, kâr bırakacak eşyalar"),
        ("servet", "Her karakterin yangı ve çantasının değeri"),
        ("olum", "Son 24 saatin ölümleri ve sebepleri"),
        ("hedef", "Seviye ve yang hedeflerine ne kadar kaldı"),
        ("oyuncular", "Son 24 saatte saldıran, yazan, yanımızda duran oyuncular"),
        ("ping", "Botların bağlantısı: gecikme, dalgalanma, düşme"),
        ("sat", "Satıcıya git: sat, iksir al, farma dön"),
        ("kanal", "Dövüş bitince başka kanala geç"),
        ("basla", "Farmı başlat (oyun kapalıysa açıp girer)"),
        ("dur", "Botu durdur (dövüş bitince)"),
        ("restart", "Oyunu yeniden başlat; bot kaldığı yerden sürer"),
        ("kapat", "Oyunu kapat"),
        ("guncelle", "Yeni sürüm varsa kur, bot devam etsin"),
        ("yardim", "Bütün komutlar ve nasıl kullanıldıkları"),
    ];

    /// <summary>"/yardim": every command with what it does, grouped.</summary>
    internal const string Help =
        "🤖 PARDUS komutları\n" +
        "\n" +
        "🤖 Bütün botlar\n" +
        "/botlar — hepsi tek listede; altındaki düğmelerle her birinin durumu, ekranı, durdur / başlat.\n" +
        "Komutun yanına botun adını yaz: /ekran ali, /dur ali, /basla ali, /durum ali. Adın başı da yeter; \"hepsi\" de olur (/dur hepsi).\n" +
        "/basla ali pazar — işi de seçer: farm, pazar ya da balık.\n" +
        "/makineler — ana bilgisayardaki sanal makineler; düğmelerle açılır, kapatılır.\n" +
        "/plan 09:00 her gün makine kapat hepsi — saati gelince kendisi yapar (farm, pazar, balık, dur, sat).  /planlar — liste.\n" +
        "\n" +
        "📊 Bilgi\n" +
        "/durum — bot ne yapıyor; can, mana, EXP, çanta, iksir, kazanılan yang, kesilen mob, ölüm\n" +
        "/ekran — oyun ekranının o anki fotoğrafı\n" +
        "/pano — bütün botların şu anki durumu tek resimde: can, EXP, mob, yang, çanta, son 12 saat.\n" +
        "/rapor — bütün botların bugünkü kazancı, çalışma süresi ve iksiri, grafikli resim. \"/rapor dün\", \"/rapor hafta\", \"/rapor ay\", \"/rapor toplam\" da olur.\n" +
        "/oneri — kayıtlardan çıkan öneriler: daha verimli farm yeri, satılacak değerli eşya, dağıtılmamış puan, yavaş bağlantı.\n" +
        "/servet — her karakterin yangı, çantasının ve üstündekilerin değeri.\n" +
        "/olum — son 24 saatin ölümleri ve sebepleri.  /hedef — hedeflere ne kadar kaldı.\n" +
        "/oyuncular — son 24 saatte bize saldıran, yazan ya da yanımızda duran oyuncular.\n" +
        "/ping — botların oyun sunucusuna gecikmesi, dalgalanması, oyundan düşmesi.\n" +
        "\n" +
        "🛒 Pazar\n" +
        "/firsat — satıldığı fiyattan belirgin ucuza duran eşyalar ve tahmini kârları.\n" +
        "/ara dolunay +8 — en ucuz satıcılar. Efsunla da (\"/ara küpe max hp\"), fiyat sınırıyla da (\"/ara kutsama <5m\") aranır.\n" +
        "/fiyat kutsama — eşyanın fiyatı gün gün, grafikli resim.\n" +
        "/izle dolunay +8 5m — o fiyata ya da daha ucuza çıkınca haber verir (satın almaz).  /arananlar — izlenenler, çıkarma düğmeleriyle.\n" +
        "/alislar — botların pazardan kendiliğinden aldıkları: ne, kaç tane, kaça, kimden.\n" +
        "\n" +
        "🎮 Kontrol\n" +
        "/basla — farmı başlatır. Oyun kapalıysa açar, giriş ekranındaysa girer, sonra başlar.\n" +
        "/dur — botu durdurur; dövüşteyse dövüş bitince durur.\n" +
        "/sat — satıcıya gider: satar, iksirleri tamamlar, farma döner.\n" +
        "/kanal — dövüş bitince başka kanala geçer.\n" +
        "/restart — oyunu kapatıp yeniden açar, aynı karakterle girer, bot kaldığı yerden sürer.\n" +
        "/kapat — oyunu kapatır (bot çalışıyorsa önce satışı bitirip sakin bir yere çekilir).\n" +
        "/guncelle — yeni PARDUS sürümü varsa kurar; bot kaldığı yerden devam eder.\n" +
        "\n" +
        "💬 Fısıltı\n" +
        "yaz İsim mesaj — oyunda o oyuncuya fısıltı gönderir.\n" +
        "Fısıltı bildirimine \"Yanıtla\" deyip yazarsan cevap doğrudan o oyuncuya gider.\n" +
        "\n" +
        "/yardim — bu liste\n" +
        "\n" +
        "Ad yazılmazsa komut bu Telegram botunun bağlı olduğu PARDUS içindir.\n" +
        "Komutlar / ile ya da düz yazılabilir; büyük-küçük harf ve Türkçe harf fark etmez (başla = basla = /BASLA).";

    /// <summary>The answer to something that is no command: what was not understood, then the list.</summary>
    internal static string Unknown(string written)
    {
        string shown = written.Trim();
        if (shown.Length > 30)
            shown = shown[..30] + "…";
        // Not the whole list for every "tamam": one line, the list one command away.
        return shown.Length > 0 ? $"❓ \"{shown}\" bir komut değil.\nKomutların listesi için: /yardim" : Help;
    }

    /// <summary>"%62" with a ten-step bar: "▰▰▰▰▰▰▱▱▱▱ %62".</summary>
    internal static string Bar(double share)
    {
        share = Math.Clamp(share, 0, 1);
        int full = (int)Math.Round(share * 10);
        return new string('▰', full) + new string('▱', 10 - full) + $" %{share * 100:0}";
    }
}
