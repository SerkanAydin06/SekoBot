using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Config;
using SekoBot.Input;
using SekoBot.Memory;
using SekoBot.Native;
using SekoBot.Recording;
using SekoBot.Update;
using SekoBot.Vision;

namespace SekoBot.UI;

/// <summary>The settings pages (Ayarlar): each page built by a method of its own, called once from the constructor.</summary>
internal sealed partial class MainForm
{
    // Every settings page on the same grid: two columns (L, R), rows 34 apart, sections with a gold caption.
    // The right column ends a few pixels inside the page (it ended on its edge: rounded up when drawn bigger, a
    // needless sideways scroll bar showed under every page).
    private const int L = 0, R = 478, ColW = 436;

    /// <summary>A potion size to buy (Küçük / Orta / Büyük) for one kind.</summary>
    private void PotionSizeBox(Control parent, int x, string kind, Func<int> value, Action<int> apply)
    {
        var box = new ComboBox
        {
            Bounds = new Rectangle(x, 96, 116, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
        };
        string colour = kind == "HP" ? "Kırmızı" : "Mavi";
        box.Items.AddRange([$"{kind} Küçük", $"{kind} Orta", $"{kind} Büyük"]);
        box.SelectedIndex = Math.Clamp(value(), 0, 2);
        box.SelectedIndexChanged += (_, _) =>
        {
            if (_reloading) return;
            apply(box.SelectedIndex);
            SaveProfile();
            WriteLog($"🧪 Bundan sonra {colour} İksir ({Bot.BotEngine.PotionSizes[box.SelectedIndex]}) alınacak.");
        };
        _reloads.Add(() => box.SelectedIndex = Math.Clamp(value(), 0, 2));
        parent.Controls.Add(box);
    }

    /// <summary>A section's gold caption. (Words two spaces apart: at this small bold size one space all but vanished — "İKSİRALMA".)</summary>
    private static void Section(Control page, string caption, int y) =>
        Theme.Label(page, caption.Replace(" ", "  "), new Rectangle(0, y, 440, 20), 8.5f, Theme.Accent, FontStyle.Bold);

    // Controls made on a settings page and kept for later (their text follows the bot). Not readonly only because a
    // page's own method makes them; [MemberNotNull] on that method has the compiler check each is made.
    private Label _bagState, _skillList, _farmState, _respawnState, _positionState, _marketState;
    private Label _calibrationState, _technical, _calibrationHint;
    private Button _findArea, _scanMarket, _record, _replay;
    private CheckBox _dryRun;

    /// <summary>Saldırı: attacking, following a character, pulling groups.</summary>
    private void BuildAttackPage(Panel attack)
    {
        Section(attack, "SALDIRI", 0);
        Check(attack, "Saldırı açık (kapalıyken sadece eşya toplar)", L, 24, ColW, () => _profile.Attack, v =>
        {
            _profile.Attack = v;
            ShowAttack();
        });
        TextRow(attack, "Takip edilecek", R, 24, () => _profile.FollowName, v => _profile.FollowName = v.Trim(), 300);
        Section(attack, "GRUP TOPLAMA", 72);
        Check(attack, "Grupları topla (üçlüleri toplayıp birden kes)", L, 96, ColW, () => _profile.PullGroups,
            v => _profile.PullGroups = v);
        NumberRow(attack, "Toplama alanı (m)", R, 96, 3, 30, () => _profile.PullAreaMetres, 0, 1,
            v => _profile.PullAreaMetres = v);
        NumberRow(attack, "Toplanacak en fazla mob", L, 130, 3, 30, () => _profile.PullMaxMobs, 0, 1,
            v => _profile.PullMaxMobs = (int)v);
        NumberRow(attack, "Toplarken can en az (%)", R, 130, 10, 100, () => Math.Round(_profile.PullMinHp * 100), 0, 5,
            v => _profile.PullMinHp = v / 100);
        Hint(attack, "Gruplar: bot en değerli üçlüden başlar, toplama alanındaki diğer üçlüleri de toplar (peşinde mob varken yalnız 10 m " +
            "içindekileri); sınıra ulaşınca, alan boşalınca ya da can düşünce hepsini birden keser. Can %40'ın altına düşen bir dövüşten " +
            "sonra kendiliğinden daha az mob toplar. Mob menzildeyken yerinde vurur; yürürken yoldaki mobların etrafından dolanır.\n\n" +
            "Saldırı kapalıyken bot \"Takip edilecek\" karakterin peşinden gider ve onun kestiklerinden düşenleri toplar. Boş bırakırsan " +
            "yakındaki kendi karakterlerinden birini (PARDUS'ta açtığın) takip eder; birden fazla ad virgülle yazılabilir.", 170);
    }

    /// <summary>Hedef: which mobs to go for.</summary>
    private void BuildTargetsPage(Panel targets)
    {
        Section(targets, "MOBLAR", 0);
        NumberRow(targets, "En yüksek mob seviyesi", L, 24, 0, 120, () => _profile.MaxMobLevel, 0, 1,
            v => _profile.MaxMobLevel = (int)v);
        Check(targets, "Önce bana saldıran mobu kes", R, 24, ColW, () => _profile.AttackersFirst, v => _profile.AttackersFirst = v);
        Theme.Label(targets, "Metin taşları", new Rectangle(L, 58, 190, 26), 9f, Theme.Muted);
        var metins = new ComboBox
        {
            Bounds = new Rectangle(L + 196, 58, 164, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
        };
        metins.Items.AddRange(["Atla", "Normal mob gibi", "Önce onlara git"]);
        metins.SelectedIndex = (int)_profile.Metins;
        metins.SelectedIndexChanged += (_, _) => { if (_reloading) return; _profile.Metins = (MetinMode)metins.SelectedIndex; SaveProfile(); };
        _reloads.Add(() => metins.SelectedIndex = (int)_profile.Metins);
        targets.Controls.Add(metins);
        var mobInfo = Theme.Button(targets, "📊  Moblar ve düşenler", new Rectangle(R, 57, 220, 28), Theme.Secondary, Theme.SecondaryHover);
        mobInfo.Click += (_, _) =>
        {
            using var form = new MobInfoForm(_engine);
            form.ShowDialog(this);
        };
        TextRow(targets, "Sadece bu moblar", L, 92, () => _profile.OnlyMobs, v => _profile.OnlyMobs = v, 300);
        TextRow(targets, "Bu mobları atla", R, 92, () => _profile.SkipMobs, v => _profile.SkipMobs = v, 300);
        Hint(targets, "Mob adları virgülle yazılır, adın bir kısmı yeter; boş = hepsi. Seviye 0 = sınırsız. " +
            "\"Moblar ve düşenler\": bu haritadaki moblar, verdikleri EXP ve botun gördüğü düşen eşyalar.", 140);
    }

    /// <summary>Eşya / Envanter: what is picked up, what is thrown away or sold when the bag fills.</summary>
    [MemberNotNull(nameof(_bagState))]
    private void BuildItemsPage(Panel items)
    {
        Check(items, "Yerdeki eşyalara yürüyüp topla", L, 0, ColW, () => _profile.PickUpDrops, v => _profile.PickUpDrops = v);
        // Three buttons across the right column; the choices two columns, four rows each (the user 2026-12-18: tidy, symmetric).
        var itemList = Theme.Button(items, "📋  Eşya listesi", new Rectangle(R, 0, 140, 28), Theme.Primary, Theme.PrimaryHover);
        var bonusList = Theme.Button(items, "✨  Efsun listesi", new Rectangle(R + 150, 0, 140, 28), Theme.Secondary, Theme.SecondaryHover);
        var presets = Theme.Button(items, "💾  Kayıtlı ayarlar", new Rectangle(R + 300, 0, 140, 28), Theme.Secondary, Theme.SecondaryHover);
        presets.Click += (_, _) =>
        {
            using var form = new LootPresetForm(_profile, _engine?.CharacterName is { Length: > 0 } me ? me + " ayarı" : "");
            if (form.ShowDialog(this) != DialogResult.OK || form.Loaded is not { } name)
                return;
            ReloadSettings();
            SaveProfile();
            WriteLog($"💾 \"{name}\" eşya ayarları yüklendi: {_profile.LootPick.Count} eşya toplanacak, {_profile.LootSkip.Count} alınmayacak, " +
                $"{_profile.LootThrow.Count} atılacak, efsun listesinde {_profile.LootBonuses.Count} efsun" +
                (_profile.LootEquipmentMinGold > 0 ? $", silah / zırh en az {_profile.LootEquipmentMinGold:N0} yang." : "."));
        };
        Section(items, "TOPLANACAKLAR", 44);
        Check(items, "Yang", L, 68, ColW, () => _profile.LootYang, v => _profile.LootYang = v);
        Check(items, "İksir", L, 102, ColW, () => _profile.LootPotions, v => _profile.LootPotions = v);
        Check(items, "Diğer (malzeme, kitap vb.)", L, 136, ColW, () => _profile.LootOther, v => _profile.LootOther = v);
        Check(items, "Etkinlik eşyalarını her zaman topla", L, 170, ColW, () => _profile.EventLoot, v => _profile.EventLoot = v);
        Check(items, "Silah / zırh", R, 68, ColW, () => _profile.LootEquipment, v => _profile.LootEquipment = v);
        Check(items, "Sadece kendi sınıfımın silah / zırhı", R, 102, ColW, () => _profile.LootOwnClass, v => _profile.LootOwnClass = v);
        Check(items, "Ödül ve özel eşyaları hep topla", R, 136, ColW, () => _profile.LootRewards, v => _profile.LootRewards = v);
        Theme.Label(items, "Silah / zırh satışta en az", new Rectangle(R, 170, 190, 26), 9f, Theme.Muted);
        var minGold = Theme.Number(items, new Rectangle(R + 196, 170, 110, 26), 0, 10_000_000,
            Math.Clamp(_profile.LootEquipmentMinGold, 0, 10_000_000), 0, 500);
        minGold.ValueChanged += (_, _) => { if (_reloading) return; _profile.LootEquipmentMinGold = (int)minGold.Value; SaveProfile(); };
        _reloads.Add(() => minGold.Value = Math.Clamp(_profile.LootEquipmentMinGold, 0, 10_000_000));
        Section(items, "ÇANTA DOLARKEN", 216);
        Check(items, "Yer azalınca 'At' işaretlileri ve ucuz silah / zırhı at", L, 240, ColW,
            () => _profile.ThrowWhenInventoryFull, v => _profile.ThrowWhenInventoryFull = v);
        Check(items, "Fiyatı için alınan efsunsuz silah / zırhı market NPC'sine götürüp sat", L, 274, 918,
            () => _profile.SellToNpc, v => _profile.SellToNpc = v);
        var throwNow = Theme.Button(items, "🗑  Şimdi at", new Rectangle(L, 310, 214, 30), Theme.Secondary, Theme.SecondaryHover);
        throwNow.Click += (_, _) => WriteLog(_engine?.CleanNow() ?? "Önce oyunu bağla.");
        _bagState = Theme.Label(items, "", new Rectangle(L + 226, 310, 692, 30), 9f, Theme.Text);
        bonusList.Click += (_, _) =>
        {
            using var form = new BonusListForm(_profile);
            form.ShowDialog(this);
            SaveProfile();
            WriteLog(_profile.LootBonuses.Count == 0
                ? "Efsun listesi boş: silah / zırh sadece fiyatına göre alınır."
                : "Efsun listesi: " + string.Join(", ", _profile.LootBonuses.Select(w =>
                      $"{Memory.ItemBonuses.NameOf(w.Type)} ≥ {w.Min}" + (w.ItemNames().Length > 0 ? $" (sadece {w.Items})" : ""))) +
                  (_profile.LootBonusMaxLevel > 0 ? $"; en fazla {_profile.LootBonusMaxLevel} seviyelik eşyalar" : "") +
                  ". Yalnız bu efsunların gelebildiği eşyalar alınır, efsunu tutmayanlar geri atılır.");
            // A name typed that is no item the game has (a typo): said at once.
            if (Memory.ItemBook.Count > 0)
            {
                var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
                var names = Memory.ItemBook.All().Select(i => i.Name).ToList();
                foreach (var unknown in _profile.LootBonuses.SelectMany(w => w.ItemNames())
                             .Where(n => !names.Any(i => tr.IndexOf(i, n, System.Globalization.CompareOptions.IgnoreCase) >= 0)).Distinct())
                    WriteLog($"⚠ Efsun listesinde \"{unknown}\" adlı eşya oyunda bulunamadı; adı kontrol et (ör. \"Deri Çizme\").");
            }
        };
        itemList.Click += (_, _) =>
        {
            using var form = new ItemListForm(_profile);
            form.ShowDialog(this);
            SaveProfile();
            WriteLog($"Eşya listesi: {_profile.LootPick.Count} eşya mutlaka toplanacak, {_profile.LootSkip.Count} eşya alınmayacak, " +
                $"{_profile.LootThrow.Count} eşya envanter dolunca atılacak.");
        };
        Hint(items, "Eşya listesi: her eşya için Topla / Alma / At seçimi. Fiyat = dükkânın verdiği satış fiyatı. Botun yanlışlıkla aldığı " +
            "istenmeyen eşyalar molada ya da yer azalınca atılır (senin eşyaların, Topla işaretliler, etkinlik ödülleri ve giyilenler hiç " +
            "atılmaz). Atma: sakin bir yere geçer, eşyaya tıklayıp \"Yere at\" der. Satışta atılacaklar yine atılır; Topla işaretli, efsunlu " +
            "ve özel eşyalar satılmaz. Bu turda alınan / atılan / satılanlar Panel'de listelenir.", 352);
    }

    /// <summary>İksir: drinking and buying potions.</summary>
    [MemberNotNull(nameof(_skillList))]
    private void BuildPotionsPage(Panel potions)
    {
        Section(potions, "İKSİR İÇME", 0);
        NumberRow(potions, "HP iksiri (% altında)", L, 24, 5, 95, () => Math.Round(_profile.PotionHpBelow * 100), 0, 1,
            v => _profile.PotionHpBelow = v / 100);
        NumberRow(potions, "MP iksiri (% altında)", R, 24, 0, 95, () => Math.Round(_profile.PotionMpBelow * 100), 0, 1,
            v => _profile.PotionMpBelow = v / 100);
        Section(potions, "İKSİR ALMA", 72);
        Check(potions, "Market NPC'sinden iksir al", L, 96, ColW, () => _profile.BuyPotions, v => _profile.BuyPotions = v);
        // Which potion is bought (the one a new character is given isn't sold): small by default.
        Theme.Label(potions, "Alınacak iksir (HP · MP)", new Rectangle(R, 96, 190, 26), 9f, Theme.Muted);
        PotionSizeBox(potions, R + 196, "HP", () => _profile.BuyHpPotionSize, v => _profile.BuyHpPotionSize = v);
        PotionSizeBox(potions, R + 196 + 122, "MP", () => _profile.BuyMpPotionSize, v => _profile.BuyMpPotionSize = v);
        NumberRow(potions, "Şu sayının altına düşünce al", L, 130, 0, 5000, () => _profile.BuyPotionsBelow, 0, 50,
            v => _profile.BuyPotionsBelow = (int)v);
        NumberRow(potions, "Şu sayıya tamamla", R, 130, 0, 10000, () => _profile.BuyPotionsUpTo, 0, 100,
            v => _profile.BuyPotionsUpTo = (int)v);
        Section(potions, "TEHLİKE", 178);
        Check(potions, "Ölünce yeniden başla", L, 202, ColW, () => _profile.ReviveOnDeath, v => _profile.ReviveOnDeath = v);
        NumberRow(potions, "Kaç HP iksiri kalınca kaç", R, 202, 0, 200, () => _profile.RetreatAtPotions, 0, 1,
            v => _profile.RetreatAtPotions = (int)v);
        NumberRow(potions, "Tehlikede kaç: can % altı", L, 236, 0, 90, () => Math.Round(_profile.FleeAtHp * 100), 0, 5,
            v => _profile.FleeAtHp = v / 100);
        Section(potions, "BECERİLER", 284);
        Check(potions, "Becerileri otomatik kullan", L, 308, ColW, () => _profile.AutoSkills, v => _profile.AutoSkills = v);
        NumberRow(potions, "Alan becerisi: en az mob", R, 308, 1, 15, () => _profile.AreaSkillMinMobs, 0, 1,
            v => _profile.AreaSkillMinMobs = (int)v);
        _skillList = Theme.Label(potions, "", new Rectangle(L, 342, 918, 54), 8.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.TopLeft);
        Hint(potions, "İksir alma: satıcıya satışa gidince eksik iksirler tamamlanır; iksir azalınca satıcıya ayrıca gidilir. " +
            "Tehlikede kaç: can bu yüzdenin altına düşer ve en az 3 mob saldırırsa bot vurmayı bırakıp moblardan uzaklaşır (iksir içmeye " +
            "devam eder); can %60'ı geçince ya da 2 sn kimse saldırmayınca (en çok 20 sn) dövüşe döner. 0 = kapalı.", 400);
    }

    /// <summary>The farm areas kept by name: one chosen (the bot goes there), a new one recorded where the character is,
    /// the chosen one deleted (the user, 2026-12-09: "birden fazla alan kaydedebilelim … seçip … o alana gidip farma başlamalı").</summary>
    private void AreaRow(Control page, int y)
    {
        // On the same grid as the rows above (caption 190, the choice from 196, the button ending with the column).
        Theme.Label(page, "Farm alanı", new Rectangle(L, y, 190, 26), 9f, Theme.Muted);
        var areas = new ComboBox
        {
            Bounds = new Rectangle(L + 196, y, 150, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
        };
        bool filling = false;
        void Fill()
        {
            filling = true;
            string chosen = SekoBot.Vision.VisionAreas.Selected;
            areas.Items.Clear();
            foreach (var name in SekoBot.Vision.VisionAreas.Names())
                areas.Items.Add(name);
            areas.SelectedItem = chosen;
            filling = false;
        }
        Fill();
        areas.DropDown += (_, _) => Fill();
        areas.SelectedIndexChanged += (_, _) =>
        {
            if (filling || areas.SelectedItem is not string name || name == SekoBot.Vision.VisionAreas.Selected)
                return;
            SekoBot.Vision.VisionAreas.Select(name);
            bool running = _engine?.BotRunning == true;
            WriteLog(SekoBot.Vision.VisionAreas.Recorded(name)
                ? $"🧭 Farm alanı seçildi: \"{name}\". " + (running ? "Bot oraya gidip farma başlayacak." : "Bot başlatınca oraya gidip farma başlayacak.")
                : $"🧭 Farm alanı seçildi: \"{name}\" (henüz kaydedilmemiş): karakterin " + (running ? "şu anki yeri" : "botu başlattığın yer") + " bu alan olarak kaydedilecek.");
        };
        page.Controls.Add(areas);
        var delete = Theme.Button(page, "🗑  Sil", new Rectangle(L + 356, y, 80, 26), Theme.Secondary, Theme.SecondaryHover);
        delete.Click += (_, _) =>
        {
            string name = SekoBot.Vision.VisionAreas.Selected;
            if (_engine?.BotRunning == true)
            {
                WriteLog("Bir farm alanını silmek için önce botu durdur.");
                return;
            }
            if (!AskBox.Ask(this, "Farm alanını sil", $"\"{name}\" farm alanı silinsin mi?",
                    "Alanın küçük harita izi ve M haritasındaki yeri silinir. Bu geri alınamaz.", "Sil", "Vazgeç", AskBox.Kind.Danger))
                return;
            SekoBot.Vision.VisionAreas.Delete(name);
            Fill();
            WriteLog($"🧭 \"{name}\" farm alanı silindi. Seçili alan: \"{SekoBot.Vision.VisionAreas.Selected}\".");
        };
        var newName = new TextBox
        {
            BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f),
            PlaceholderText = "Yeni alanın adı",
        };
        page.Controls.Add(new Field(newName) { Bounds = new Rectangle(R, y - 1, 214, 28) });
        var save = Theme.Button(page, "💾  Burayı kaydet", new Rectangle(R + 226, y, 214, 26), Theme.Secondary, Theme.SecondaryHover);
        save.Click += (_, _) =>
        {
            if (SekoBot.Vision.VisionAreas.Clean(newName.Text) is not { } name)
            {
                WriteLog("🧭 Yeni farm alanı için bir ad yaz.");
                return;
            }
            if (SekoBot.Vision.VisionAreas.Names().Any(n => string.Equals(n, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                WriteLog($"🧭 \"{name}\" adında bir farm alanı zaten var; başka bir ad yaz.");
                return;
            }
            SekoBot.Vision.VisionAreas.Select(name);
            newName.Text = "";
            Fill();
            WriteLog(_engine?.BotRunning == true
                ? $"🧭 Karakterin şu anki yeri \"{name}\" farm alanı olarak kaydediliyor; bundan sonra burada farm yapılacak."
                : $"🧭 Yeni farm alanı \"{name}\": botu karakter bu alandayken başlat, orası kaydedilecek.");
        };
    }

    /// <summary>GÖRÜNTÜ mode's Alan page (its memory Alan page is hidden): the farm area kept by the little map, the groups.</summary>
    private void BuildVisionAreaPage(Panel page)
    {
        Section(page, "FARM ALANI", 0);
        NumberRow(page, "Alan sınırı (metre)", L, 24, 0, 500, () => Math.Round(_profile.LeashMeters), 0, 5,
            v => _profile.LeashMeters = v);
        AreaRow(page, 58);
        // The obstacles put on the live map (red rings) all taken away at once.
        var forget = Theme.Button(page, "🗑  Tüm engelleri sil", new Rectangle(R + 226, 24, 214, 26), Theme.Secondary, Theme.SecondaryHover);
        forget.Click += (_, _) =>
        {
            if (_engine != null)
                _engine.ForgetObstacles();
            else
                SekoBot.Bot.VisionObstacles.Clear();
            WriteLog("🧱 Haritadaki bütün engeller silindi.");
        };
        Section(page, "MOB TOPLAMA", 106);
        Check(page, "Mobları toplayıp birden kes", L, 130, ColW, () => _profile.PullGroups, v => _profile.PullGroups = v);
        NumberRow(page, "Toplanacak en fazla mob", R, 130, 3, 30, () => _profile.PullMaxMobs, 0, 1,
            v => _profile.PullMaxMobs = (int)v);
        NumberRow(page, "Alan skili: etrafta en az mob", L, 164, 1, 15, () => _profile.VisionAreaSkillMobs, 0, 1,
            v => _profile.VisionAreaSkillMobs = (int)v);
        Check(page, "Oyunu hep önde tut", R, 164, ColW, () => _profile.KeepGameInFront, v => _profile.KeepGameInFront = v);
        Hint(page, "Oyunu hep önde tut: bot çalışırken başka bir pencere öne gelirse oyun 1 saniye içinde yeniden öne alınır " +
            "(PARDUS'un kendi pencereleri hariç). Bilgisayarı kullanmak için botu durdur (F11). Farm alanları: karakteri alana götür, ad yazıp " +
            "\"Burayı kaydet\"e bas (bot çalışıyorsa hemen, değilse başlatınca karakterin yeri merkez olur). Listeden bir alan seçince bot " +
            "nerede olursa olsun M haritasından yolu bulup oraya gider (aynı haritada olmalı); alan kendiliğinden değişmez. Bot kendisi engel " +
            "işaretlemez: girilmesin istediğin yerleri (ağaç, kaya, uçurum) Canlı harita penceresinde \"Engel düzenle\" ile sen koyarsın, bot oralara girmez. " +
            "Takılırsa sadece geri çekilip başka yöne döner. 0 = sınır yok. Toplanan mob sayısı 3'ten başlar, can iyi giderse 2'şer artar. " +
            "Skiller resminden tanınır: buff sol üstte simgesi gidince, saldırı/alan skili etrafta bu kadar mob varken basılır.", 198);
    }

    /// <summary>GÖRÜNTÜ mode's Çanta page: what is thrown when the bag fills (the saved item data and market prices; never memory).</summary>
    private void BuildVisionBagPage(Panel page)
    {
        Section(page, "ÇANTA DOLUNCA", 0);
        Check(page, "Atılacakları at", L, 24, ColW, () => _profile.VisionCleanBag, v => _profile.VisionCleanBag = v);
        NumberRow(page, "Atmaya başla: boş yer en az", R, 24, 0, 40, () => _profile.VisionCleanAtFree, 0, 1,
            v => _profile.VisionCleanAtFree = (int)v);
        Section(page, "EŞYALAR NE OLSUN", 72);
        Check(page, "Malzeme ve ruh taşlarını hep sat", L, 96, ColW, () => _profile.VisionKeepMaterials, v => _profile.VisionKeepMaterials = v);
        NumberRow(page, "Silah / zırh: bundan ucuzu at", R, 96, 0, 100_000_000, () => _profile.VisionKeepMinValue, 0, 1000,
            v => _profile.VisionKeepMinValue = (int)v);
        // Each item picked from the list of every item (the user: "isim mi yazıcaz? … seçim paneli olsa").
        var list = Theme.Button(page, "📋  Eşya listesi: tut / sat / at", new Rectangle(L, 132, ColW, 28), Theme.Secondary, Theme.SecondaryHover);
        list.Click += (_, _) =>
        {
            using var form = new VisionItemListForm(_profile);
            form.ShowDialog(this);
            SaveProfile();
            int kept = _engine?.VisionItemsChanged(_profile) ?? 0;
            WriteLog($"🎒 Eşya listesi: {_profile.VisionStayItems.Count} eşya tutulacak, {_profile.VisionSellItems.Count} eşya her zaman satılacak, " +
                $"{_profile.VisionThrowItems.Count} eşya her zaman atılacak." + (kept > 0 ? $" Çantadaki {kept} eşya artık tutuluyor." : ""));
        };
        // Event / quest items, boxes…: sold, kept in the bag or thrown (the user: "silah ve zırh harici itemler
        // atılsın ya da atılmasın gibi bi kategori").
        Theme.Label(page, "Diğer eşyalar", new Rectangle(R, 133, 190, 26), 9f, Theme.Muted);
        var others = new ComboBox
        {
            Bounds = new Rectangle(R + 196, 133, 164, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
        };
        others.Items.AddRange(["Sat", "Tut (dokunma)", "At"]);
        others.SelectedIndex = Math.Clamp(_profile.VisionOtherItems, 0, 2);
        others.SelectedIndexChanged += (_, _) =>
        {
            if (_reloading) return;
            _profile.VisionOtherItems = others.SelectedIndex;
            SaveProfile();
            _engine?.VisionItemsChanged(_profile);
            WriteLog(others.SelectedIndex switch
            {
                1 => "🎒 Silah / zırh / malzeme dışındaki eşyalar (etkinlik, görev eşyaları, sandıklar…) bundan sonra tutulacak.",
                2 => "🎒 Silah / zırh / malzeme dışındaki eşyalar (etkinlik, görev eşyaları, sandıklar…) bundan sonra atılacak.",
                _ => "🎒 Silah / zırh / malzeme dışındaki eşyalar (etkinlik, görev eşyaları, sandıklar…) bundan sonra satılacak.",
            });
        };
        _reloads.Add(() => others.SelectedIndex = Math.Clamp(_profile.VisionOtherItems, 0, 2));
        page.Controls.Add(others);
        // What the bot has learnt by the pictures, to check (the user: "hangi eşyaları kaydetmiş doğru mu diye bakıcam").
        var learnt = Theme.Button(page, "🖼  Tanınan eşyalar (resimleriyle)", new Rectangle(L, 166, ColW, 28), Theme.Secondary, Theme.SecondaryHover);
        learnt.Click += (_, _) =>
        {
            using var form = new VisionLearntForm(_engine?.IconBook ?? new VisionIconBook(Path.Combine(ProfileStore.Directory, BotEngine.IconBookFile)))
            {
                Forgot = name => WriteLog($"🖼 \"{name}\" unutuldu; bot bu eşyanın adını tekrar okuyunca yeniden öğrenecek."),
            };
            form.ShowDialog(this);
        };
        // The important items on the ground (their names read) gone for even in a fight.
        Section(page, "YERDEKİ EŞYALAR", 208);
        Check(page, "Önemli eşyayı dövüşte bile al", L, 232, ColW, () => _profile.VisionGrabImportant, v => _profile.VisionGrabImportant = v);
        NumberRow(page, "Önemli sayılan değer (yang)", R, 232, 0, 100_000_000, () => _profile.VisionImportantValue, 0, 1000,
            v => _profile.VisionImportantValue = (int)v);
        Check(page, "Atılacak eşyaları yerden hiç alma", L, 266, ColW, () => _profile.VisionSkipThrown, v => _profile.VisionSkipThrown = v);
        Check(page, "Eşyaları farm alanının dışında at", R, 266, ColW, () => _profile.VisionThrowOutside, v => _profile.VisionThrowOutside = v);
        Hint(page, "Bot yerdeki eşyaların adını okur. Alınınca atılacak olanları (listede \"At\" seçtiklerin, sınırdan ucuz silah / zırh) " +
            "yerde bırakır, boşuna toplayıp sonra atmaz; listede \"Tut\" ya da \"Sat\" seçtiklerini fiyatına bakmadan alır. Yang, iksir ve adı " +
            "okunamayan eşyalar yine alınır. Önemli eşyalar (listede \"Tut\" / \"Sat\" seçtiklerin ve değeri önemli sayılan değerin üstündekiler): " +
            "bot onları ekranın neresinde olursa olsun, mob keserken bile (can iksir sınırının üstündeyse) gidip alır, sonra dövüşe döner; " +
            "daha uzun dener. 0 yazarsan sadece listede seçtiklerin önemli sayılır. Logda 🔤 ve ⭐ ile görünür. Alanın dışında atma açıksa " +
            "bot çantayı boşaltmadan önce alan sınırının 12 m ötesine yürür, eşyaları orada atar ve o noktadaki eşyaları bir daha almaz; " +
            "sonra alana döner.", 290);
        Hint(page, "Botun topladığı her eşya satılır, atılır ya da tutulur; senin koyduğun eşyalara dokunulmaz, iksirler hiç atılmaz. Karar sırası: " +
            "1) Eşya listesinde Tut / Sat / At seçtiysen o. 2) Silah ve zırh: değeri (dükkan fiyatı ya da pazardaki en ucuzu, hangisi yüksekse) " +
            "sınırın altındaysa atılır, değilse satılır. 3) Malzemeler (Ayı Safrası, deri, çiçek gibi yükseltme malzemeleri) ve ruh taşları: " +
            "kutu açıksa hepsi satılır, kapalıysa silah / zırh gibi değere bakılır. 4) Geri kalanlar (etkinlik, görev eşyaları, sandıklar…): " +
            "\"Diğer eşyalar\" seçimi.", 210);
        Hint(page, "Çanta azalınca sakin bir yerde atılacaklar atılır. Atınca bile 10'dan az yer kalacaksa satıcıya gidilir: botun topladığı " +
            "eşyalar satılır, iksir ayardaki sayıya tamamlanır, farma dönülür (yan paneldeki \"Satışa şimdi git\" ile hemen de gider). " +
            "Harita ya da satıcı tanınmazsa eşyalar atılır. Envanterin kilitli 3. ve 4. sayfasına bakılmaz.", 270);
    }

    /// <summary>Alan: where the bot farms.</summary>
    [MemberNotNull(nameof(_findArea), nameof(_farmState), nameof(_respawnState), nameof(_positionState))]
    private void BuildAreaPage(Panel area)
    {
        // Alan: where the bot farms.
        Section(area, "FARM ALANI", 0);
        NumberRow(area, "Alan sınırı (metre)", L, 24, 0, 500, () => Math.Round(_profile.LeashMeters), 0, 5,
            v => _profile.LeashMeters = v);
        Check(area, "Kayıtlı alanda başla", R, 24, ColW, () => _profile.UseFarmSpot, v => _profile.UseFarmSpot = v);
        _findArea = Theme.Button(area, "📍  En iyi alanı bul", new Rectangle(L, 58, 214, 28), Theme.Primary, Theme.PrimaryHover);
        _findArea.Click += (_, _) => ToggleAreaScan();
        // The map's walls, houses, rocks and trees (read from the game when the character comes onto a map).
        var openMap = Theme.Button(area, "🗺  Haritayı aç", new Rectangle(L + 226, 58, 214, 28), Theme.Secondary, Theme.SecondaryHover);
        openMap.Click += (_, _) =>
        {
            if (_engine?.MapPicture is { } picture)
                OpenFile(picture);
            else
                WriteLog("Henüz kayıtlı harita yok: oyun açıkken karakter bir haritaya girince engeller kendiliğinden okunur.");
        };
        var saveSpot = Theme.Button(area, "📌  Bu alanı kaydet", new Rectangle(R, 58, 214, 28), Theme.Primary, Theme.PrimaryHover);
        saveSpot.Click += (_, _) =>
        {
            WriteLog(_engine?.SaveMySpot() ?? "Önce oyunu bağla.");
            ReloadSettings();
            SaveProfile();
        };
        var forgetSpot = Theme.Button(area, "🗑  Kaydettiğim alanı sil", new Rectangle(R + 226, 58, 214, 28), Theme.Secondary, Theme.SecondaryHover);
        forgetSpot.Click += (_, _) =>
        {
            if (_profile.MySpot == null)
            {
                WriteLog("Kaydettiğin bir alan yok.");
                return;
            }
            _profile.MySpot = null;
            SaveProfile();
            WriteLog("Kaydettiğin alan silindi" + (_profile.FarmSpot != null && _profile.UseFarmSpot
                ? "; bot başlarken botun bulduğu alana gider." : "; bot durduğu yerde başlar."));
        };
        Check(area, "Güçlü moblara gitme", L, 96, ColW, () => _profile.AutoArea, v => _profile.AutoArea = v);
        // Off by default: it took the character to odd places (user, 2026-11-19).
        Check(area, "Oyuncu gelince başka alana geç", R, 96, ColW, () => _profile.MoveAwayFromPlayers, v => _profile.MoveAwayFromPlayers = v);
        Section(area, "DURUM", 144);
        // Wrapped over as many lines as they need (the respawn times ended in "…" on one line).
        _farmState = Theme.Label(area, "", new Rectangle(L, 168, 918, 40), 8.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.TopLeft);
        _respawnState = Theme.Label(area, "", new Rectangle(L, 210, 918, 58), 8.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.TopLeft);
        _positionState = Theme.Label(area, "", new Rectangle(L, 270, 918, 58), 8.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.TopLeft);
        foreach (var state in new[] { _farmState, _respawnState, _positionState })
            state.AutoEllipsis = false;
    }

    /// <summary>Güvenlik · Mola: when to stop, the breaks, the login after a maintenance.</summary>
    private void BuildSafetyPage(Panel safety)
    {
        Section(safety, "GÜVENLİK", 0);
        Check(safety, "GM görünce dur", L, 24, ColW, () => _profile.StopNearGm, v => _profile.StopNearGm = v);
        Check(safety, "Şehre girince dur", R, 24, ColW, () => _profile.StopInSafeZone, v => _profile.StopInSafeZone = v);
        Check(safety, "Oyundayken IP değişirse oyunu kapat", R, 58, ColW, () => _profile.QuitOnIpChange, v => _profile.QuitOnIpChange = v);
        // The character's kingdom: players of another one count as a danger (the game doesn't tell its own while playing).
        Theme.Label(safety, "Irkım", new Rectangle(L, 58, 190, 26), 9f, Theme.Muted);
        var empire = new ComboBox
        {
            Bounds = new Rectangle(L + 196, 58, 164, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
        };
        empire.Items.AddRange(["Seçilmedi", "Kırmızı", "Sarı", "Mavi"]);
        empire.SelectedIndex = Math.Clamp(_profile.Empire, 0, 3);
        empire.SelectedIndexChanged += (_, _) =>
        {
            if (_reloading) return;
            _profile.Empire = empire.SelectedIndex;
            SaveProfile();
            WriteLog(empire.SelectedIndex > 0 ? $"Irk: {empire.Text}. Başka ırktan oyuncular tehlikeli sayılır." : "Irk seçilmedi: oyuncular ırklarına göre ayrılmaz.");
        };
        _reloads.Add(() => empire.SelectedIndex = Math.Clamp(_profile.Empire, 0, 3));
        safety.Controls.Add(empire);
        Section(safety, "OTURUM", 106);
        Check(safety, "Oyundan atılırsa (bakım) sunucu açılana kadar giriş yap", L, 130, 918,
            () => _profile.AutoLogin, v => _profile.AutoLogin = v);
        // The run's goal (the user: "Sv 20 olunca dur", "2 saat sonra dur"): stopped after the fight, told on Telegram too.
        NumberRow(safety, "Bu seviyede dur (0 = kapalı)", L, 164, 0, 120, () => _profile.StopAtLevel, 0, 1, v => _profile.StopAtLevel = (int)v);
        NumberRow(safety, "Saat sonra dur (0 = kapalı)", R, 164, 0, 48, () => _profile.StopAfterHours, 1, 0.5m, v => _profile.StopAfterHours = v);
        Section(safety, "MOLA", 212);
        Check(safety, "Ara sıra kısa mola ver", L, 236, ColW, () => _profile.Breaks, v => _profile.Breaks = v);
        // Out of the game now and then (the user: "1 saatte bir 10 dakika çıkış yap").
        Check(safety, "Belli aralıklarla oyundan çıkıp giriş ekranında bekle", R, 236, ColW, () => _profile.LogoutBreaks, v => _profile.LogoutBreaks = v);
        NumberRow(safety, "Çalışma süresi (dakika)", L, 270, 10, 600, () => _profile.LogoutPlayMin, 0, 5, v => _profile.LogoutPlayMin = (int)v);
        NumberRow(safety, "Mola süresi (dakika)", R, 270, 1, 180, () => _profile.LogoutRestMin, 0, 1, v => _profile.LogoutRestMin = (int)v);
        Hint(safety, "Irkım: her karakter kendi ırkını seçer; başka ırktan oyuncu yaklaşınca bot onu tehlike sayar.\n" +
            "Oturum: bot çalışırken oyun bakıma girer ya da oyundan atılırsan sunucu açılana kadar birkaç dakikada bir giriş denenir; " +
            "oyunun kayıtlı bilgileri kullanılır, şifreye dokunulmaz, açılınca haber verilir.\n" +
            "Hedef: karakter o seviyeye gelince ya da bot o kadar saat çalışınca dövüş bitirilip bot durur, Telegram'a da haber verilir " +
            "(süre bu çalışmadan sayılır; seviye hedefi bot başlarken zaten geçilmişse bir şey yapmaz).\n" +
            "Çıkış molası: çalışma süresi dolunca bot yeni mob toplamaz; saldıranları bitirip sakin bir yere çekilir, sonra oyundan çıkar " +
            "(Oturumu kapat). Mola bitince kendisi giriş yapıp aynı karakterle kaldığı yerden devam eder.", 318);
    }

    /// <summary>Pazar: the market list of the map (kept up to date), search it, walk to a shop, scan, wanted items.</summary>
    [MemberNotNull(nameof(_scanMarket), nameof(_marketState))]
    private void BuildMarketPage(Panel market)
    {
        // Pazar: the market list of the map (kept up to date), search it, walk to a shop, scan, wanted items.
        _scanMarket = Theme.Button(market, "🛒  Pazarı tara", new Rectangle(0, 0, 140, 30), Theme.Secondary, Theme.SecondaryHover);
        _scanMarket.Click += (_, _) => ToggleMarketScan();
        var marketWindow = Theme.Button(market, "🖥  Pazar penceresi", new Rectangle(146, 0, 170, 30), Theme.Primary, Theme.PrimaryHover);
        marketWindow.Click += (_, _) => OpenMarketWindow();
        var openReport = Theme.Button(market, "📊  Rapor", new Rectangle(322, 0, 96, 30), Theme.Secondary, Theme.SecondaryHover);
        openReport.Click += (_, _) =>
        {
            if (BotEngine.LatestReport is { } report)
                OpenFile(report);
            else
                WriteLog("Henüz pazar listesi yok: önce pazar haritasında \"Pazarı tara\"ya bas.");
        };
        var marketFolder = Theme.Button(market, "📂  Klasör", new Rectangle(424, 0, 90, 30), Theme.Secondary, Theme.SecondaryHover);
        marketFolder.Click += (_, _) =>
        {
            Directory.CreateDirectory(BotEngine.MarketFolder);
            OpenFile(BotEngine.MarketFolder);
        };
        var bonusGuide = Theme.Button(market, "📚  Efsun rehberi", new Rectangle(520, 0, 136, 30), Theme.Secondary, Theme.SecondaryHover);
        bonusGuide.Click += (_, _) =>
        {
            try
            {
                // Which bonus comes on which items with which values, learned from every scan (built from the old ones the first time).
                var book = BonusBook.Shared;
                Directory.CreateDirectory(BotEngine.MarketFolder);
                string page = Path.Combine(BotEngine.MarketFolder, "efsun-rehberi.html");
                File.WriteAllText(page, book.Html(), new System.Text.UTF8Encoding(false));
                OpenFile(page);
                WriteLog($"📚 Efsun rehberi: pazarda görülen {book.Listings:N0} efsunlu ilandan hangi efsunun hangi eşyalarda, hangi değerlerle geldiği.");
            }
            catch (IOException ex) { WriteLog("Efsun rehberi yazılamadı: " + ex.Message); }
        };
        _marketState = Theme.Label(market, "Pazar haritasında liste kendiliğinden güncellenir: açtığın dükkanlar eklenir, kapananlar çıkarılır.",
            new Rectangle(664, 0, 254, 32), 8.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.MiddleLeft);

        // Left: search the list, pick, walk there.
        Theme.Label(market, "PAZARDA ARA", new Rectangle(0, 40, 300, 18), 8f, Theme.Accent, FontStyle.Bold);
        var findBox = new TextBox
        {
            Bounds = new Rectangle(0, 62, 380, 26), BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9.5f), PlaceholderText = "Eşya ya da efsun yaz (ör. kavrama, kutsama, HP)",
        };
        market.Controls.Add(findBox);
        var goShop = Theme.Button(market, "🚶  Dükkana götür", new Rectangle(388, 62, 156, 26), Theme.Primary, Theme.PrimaryHover);
        // Filters: item group, a bonus of at least a value, and the order (from the bonus book: what the shops showed).
        ComboBox Pick(Rectangle at)
        {
            var box = new ComboBox
            {
                Bounds = at, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Inset, ForeColor = Theme.Text,
                FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9f), MaxDropDownItems = 20,
            };
            market.Controls.Add(box);
            return box;
        }
        var groupPick = Pick(new Rectangle(0, 94, 104, 26));
        var bonusPick = Pick(new Rectangle(108, 94, 200, 26));
        Theme.Label(market, "en az", new Rectangle(312, 94, 36, 26), 8.5f, Theme.Muted);
        var minValue = Theme.Number(market, new Rectangle(348, 94, 58, 26), -100, 100_000, 0, 0, 1);
        var sortPick = Pick(new Rectangle(410, 94, 134, 26));
        sortPick.Items.AddRange(["Sırala: en ucuz", "Sırala: efsun değeri", "Sırala: efsun puanı"]);
        sortPick.SelectedIndex = 0;
        var groupKeys = new List<string?>();
        void FillGroups()
        {
            var book = BonusBook.Shared;
            groupKeys = [null, .. book.Groups()];
            groupPick.Items.Clear();
            groupPick.Items.AddRange([.. groupKeys.Select(g => g == null ? "Her eşya" : BonusBook.GroupName(g))]);
            groupPick.SelectedIndex = 0;
        }
        void FillBonuses()
        {
            string? group = groupPick.SelectedIndex > 0 ? groupKeys[groupPick.SelectedIndex] : null;
            string? keep = bonusPick.SelectedIndex > 0 ? bonusPick.SelectedItem as string : null;
            bonusPick.Items.Clear();
            bonusPick.Items.Add("Her efsun");
            bonusPick.Items.AddRange([.. BonusBook.Shared.Names(group)]);
            bonusPick.SelectedIndex = keep != null && bonusPick.Items.IndexOf(keep) is > 0 and var i ? i : 0;
        }
        try
        {
            FillGroups();
            FillBonuses();
        }
        catch (IOException ex) { Trouble.Tell("Efsun bilgisi dosyası okunamadı; seçim listeleri boş", ex); }
        var found = new ListView
        {
            Bounds = new Rectangle(0, 124, 544, 170), View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
            BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9f),
            HeaderStyle = ColumnHeaderStyle.Nonclickable, OwnerDraw = true,
        };
        found.Columns.Add("Eşya", 150);
        found.Columns.Add("Efsun", 62, HorizontalAlignment.Right);
        found.Columns.Add("Tanesi", 78, HorizontalAlignment.Right);
        found.Columns.Add("Adet", 40, HorizontalAlignment.Right);
        found.Columns.Add("Satıcı", 92);
        found.Columns.Add("Uzaklık", 54, HorizontalAlignment.Right);
        found.Columns.Add("Okundu", 52);
        found.DrawColumnHeader += (_, e) =>
        {
            using var back = new SolidBrush(Theme.Secondary);
            e.Graphics.FillRectangle(back, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text, found.Font, Rectangle.Inflate(e.Bounds, -4, 0), Theme.Muted,
                TextFormatFlags.VerticalCenter | (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left));
        };
        found.DrawItem += (_, e) => e.DrawDefault = true;
        found.DrawSubItem += (_, e) => e.DrawDefault = true;
        market.Controls.Add(found);
        var foundRows = new List<MarketListing>();
        MarketQuery Query() => new(findBox.Text,
            groupPick.SelectedIndex > 0 ? groupKeys[groupPick.SelectedIndex] : null,
            bonusPick.SelectedIndex > 0 ? bonusPick.SelectedItem as string : null,
            (int)minValue.Value,
            (MarketSort)Math.Max(0, sortPick.SelectedIndex));
        void Search()
        {
            var query = Query();
            foundRows = _engine?.MarketFind(query) ?? [];
            var bonusBook = BonusBook.Shared;
            var me = _engine?.World?.Player;
            found.BeginUpdate();
            found.Items.Clear();
            foreach (var l in foundRows)
            {
                string away = me is { } at && (l.X != 0 || l.Y != 0) ? $"{Math.Sqrt((l.X - at.X) * (l.X - at.X) + (l.Y - at.Y) * (l.Y - at.Y)) / 100:0} m" : "—";
                int minutes = (int)(DateTime.Now - l.Seen).TotalMinutes;
                string seen = minutes < 1 ? "şimdi" : minutes < 60 ? $"{minutes} dk" : minutes < 1440 ? $"{minutes / 60} sa" : l.Seen.ToString("dd.MM");
                // The chosen bonus's value (★ = the highest seen on such items), else how good all its bonuses are.
                string bonusCell = "";
                if (query.Bonus != null && l.BonusValue is int value && BonusBook.GroupOf(l.Vnum) is string group)
                    bonusCell = (value < 0 ? "-" : "+") + Math.Abs(value) +
                                (bonusBook.Quality(query.Bonus, group, value) >= 1 ? " ★" : "");
                else if (l.Score > 0)
                    bonusCell = $"{l.Score:0.0} ✦";
                found.Items.Add(new ListViewItem([l.Name, bonusCell, BotEngine.MarketYang(l.UnitPrice), l.Count.ToString("N0"), l.Owner, away, seen])
                    { ToolTipText = bonusBook.Describe(l.Vnum, l.Bonuses) });
            }
            found.EndUpdate();
            if (!query.Empty)
                _marketState.Text = foundRows.Count == 0
                    ? (_engine == null ? "Önce oyunu bağla." : "Listede yok (bu haritanın listesi boş olabilir: önce \"Pazarı tara\").")
                    : $"{foundRows.Count} satış bulundu ({query.Sort switch { MarketSort.BonusValue => "efsunu en yüksek", MarketSort.Score => "efsun puanı en yüksek", _ => "en ucuzu" }} üstte). " +
                      "Üstüne gelince bütün efsunlar görünür. Birini seçip \"🚶 Dükkana götür\"e bas.";
        }
        var searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); Search(); };
        findBox.TextChanged += (_, _) => { searchTimer.Stop(); searchTimer.Start(); };
        groupPick.SelectedIndexChanged += (_, _) => { FillBonuses(); Search(); };
        bonusPick.SelectedIndexChanged += (_, _) =>
        {
            // A bonus chosen: by its value from now on (unless another order was picked).
            if (bonusPick.SelectedIndex > 0 && sortPick.SelectedIndex == 0)
                sortPick.SelectedIndex = 1;
            Search();
        };
        minValue.ValueChanged += (_, _) => { searchTimer.Stop(); searchTimer.Start(); };
        sortPick.SelectedIndexChanged += (_, _) => Search();
        // New bonuses learned meanwhile (a scan, the bag): the lists show them when opened.
        groupPick.DropDown += (_, _) =>
        {
            if (BonusBook.Shared.Groups().Count + 1 != groupPick.Items.Count)
            {
                string? was = groupPick.SelectedIndex > 0 ? groupKeys[groupPick.SelectedIndex] : null;
                FillGroups();
                if (was != null && groupKeys.IndexOf(was) is > 0 and var i)
                    groupPick.SelectedIndex = i;
            }
        };
        bonusPick.DropDown += (_, _) => FillBonuses();
        found.ShowItemToolTips = true;
        void GoToSelected()
        {
            if (_engine == null)
            {
                WriteLog("Önce oyun açık olmalı.");
                return;
            }
            if (found.SelectedIndices.Count == 0 || found.SelectedIndices[0] >= foundRows.Count)
            {
                WriteLog("Önce listeden bir satış seç.");
                return;
            }
            var pick = foundRows[found.SelectedIndices[0]];
            if (!_engine.StartGoToShop(pick.ShopId, pick.Name, out string error))
                WriteLog(error);
            UpdateControls();
        }
        goShop.Click += (_, _) => GoToSelected();
        found.DoubleClick += (_, _) => GoToSelected();

        // Right: wanted items and settings.
        Theme.Label(market, "ARANAN ÜRÜNLER (taramada haber verilir)", new Rectangle(560, 40, 358, 18), 8f, Theme.Accent, FontStyle.Bold);
        var wantName = new TextBox
        {
            Bounds = new Rectangle(560, 62, 358, 26), BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9f), PlaceholderText = "Eşya adı (ör. Kavrama Taşı+4)",
            AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.CustomSource,
        };
        // The game's item names (known once the game was read) as suggestions.
        wantName.Enter += (_, _) =>
        {
            if (wantName.AutoCompleteCustomSource.Count == 0 && Memory.ItemBook.Count > 0)
                wantName.AutoCompleteCustomSource.AddRange([.. Memory.ItemBook.All().Select(i => i.Name).Where(n => n.Length > 0).Distinct()]);
        };
        market.Controls.Add(wantName);
        Theme.Label(market, "tanesi en fazla", new Rectangle(560, 94, 96, 26), 9f, Theme.Muted);
        var wantMax = Theme.Number(market, new Rectangle(658, 94, 160, 26), 0, 2_000_000_000, 0, 0, 100_000);
        wantMax.ThousandsSeparator = true;
        var wantAdd = Theme.Button(market, "➕  Ekle", new Rectangle(826, 94, 92, 26), Theme.Primary, Theme.PrimaryHover);
        Theme.Label(market, "otomatik al, en çok", new Rectangle(560, 126, 120, 26), 9f, Theme.Muted);
        var wantBuy = Theme.Number(market, new Rectangle(682, 126, 80, 26), 0, 1_000_000, 0, 0, 1);
        Theme.Label(market, "tane (0 = sadece haber ver)", new Rectangle(768, 126, 150, 26), 8.5f, Theme.Muted);
        var wantList = new ListBox
        {
            Bounds = new Rectangle(560, 156, 358, 44), BackColor = Theme.Inset, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 9f), IntegralHeight = false,
        };
        market.Controls.Add(wantList);
        var wantRemove = Theme.Button(market, "✕  Seçileni çıkar", new Rectangle(560, 204, 110, 24), Theme.Secondary, Theme.SecondaryHover);
        void ShowWanted()
        {
            wantList.Items.Clear();
            foreach (var w in _profile.MarketWanted)
                wantList.Items.Add(w.MaxPrice > 0 ? $"{w.Label()}  —  tanesi ≤ {BotEngine.MarketYang(w.MaxPrice)}{w.BuyLabel()}" : $"{w.Label()}  —  her fiyat");
            if (_profile.MarketWanted.Count == 0)
                wantList.Items.Add("(boş)");
        }
        void AddWanted()
        {
            string name = wantName.Text.Trim();
            if (name.Length == 0)
                return;
            var want = new MarketWant { Name = name, MaxPrice = (long)wantMax.Value, BuyMost = (int)wantBuy.Value };
            if (want.BuyMost > 0 && want.MaxPrice <= 0)
            {
                WriteLog("Otomatik almak için \"tanesi en fazla\" fiyatını yaz.");
                return;
            }
            _profile.MarketWanted.RemoveAll(want.SameAs);
            _profile.MarketWanted.Add(want);
            SaveProfile();
            wantName.Text = "";
            wantMax.Value = 0;
            wantBuy.Value = 0;
            ShowWanted();
        }
        wantAdd.Click += (_, _) => AddWanted();
        wantName.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddWanted(); } };
        wantRemove.Click += (_, _) =>
        {
            int i = wantList.SelectedIndex;
            if (i < 0 || i >= _profile.MarketWanted.Count)
                return;
            _profile.MarketWanted.RemoveAt(i);
            SaveProfile();
            ShowWanted();
        };
        ShowWanted();
        Check(market, "Telegram'a yaz", 680, 203, 238, () => _profile.MarketNotify, v => _profile.MarketNotify = v);
        Check(market, "Kamerayı kuş bakışına al", 560, 236, 358, () => _profile.MarketBirdsEye, v => _profile.MarketBirdsEye = v);
        Check(market, "Son 2 saatte okunan dükkanları atla (taramada)", 560, 264, 358, () => _profile.MarketResume, v => _profile.MarketResume = v);
    }

    /// <summary>Bildirim: messages to the user's own Telegram bot.</summary>
    private void BuildNotifyPage(Panel notify)
    {
        Check(notify, "Telegram'a bildirim gönder (GM, ölüm, seviye, iksir bitti, bot durdu)", 0, 0, 918,
            () => _profile.TelegramEnabled, v => _profile.TelegramEnabled = v);
        var token = TextRow(notify, "Bot anahtarı", 0, 34, () => _profile.TelegramToken, v => _profile.TelegramToken = v.Trim(), 420);
        // Hidden like a password (it gives control of the Telegram bot; seen in a screenshot it could be taken).
        token.UseSystemPasswordChar = true;
        var chat = TextRow(notify, "Sohbet no", 0, 68, () => _profile.TelegramChatId, v => _profile.TelegramChatId = v.Trim(), 160);
        var findChat = Theme.Button(notify, "🔍  Sohbeti bul", new Rectangle(310, 68, 120, 26), Theme.Secondary, Theme.SecondaryHover);
        findChat.Click += async (_, _) =>
        {
            var (id, error) = await TelegramNotifier.FindChatAsync(_profile.TelegramToken);
            if (id != null)
            {
                chat.Text = id;
                WriteLog("Telegram sohbeti bulundu ✓");
            }
            else
                WriteLog(error ?? "");
        };
        var test = Theme.Button(notify, "✉  Deneme mesajı", new Rectangle(440, 68, 150, 26), Theme.Secondary, Theme.SecondaryHover);
        test.Click += async (_, _) =>
            WriteLog(await TelegramNotifier.SendAsync(_profile.TelegramToken, _profile.TelegramChatId, "✅ PARDUS bu sohbete bağlandı; bildirimler buraya gelecek.\nKomutları görmek için /yardim yaz ya da / tuşuna bas.")
                     ?? "Telegram deneme mesajı gönderildi ✓");
        Check(notify, "Telegram komutlarını kabul et", 604, 68, 314, () => _profile.TelegramCommands,
            v => _profile.TelegramCommands = v);
        Hint(notify, "Kurulum: 1) Telegram'da @BotFather'a /newbot yaz, verdiği anahtarı \"Bot anahtarı\"na yapıştır. " +
            "2) Kendi botuna \"merhaba\" yaz, \"Sohbeti bul\"a bas. 3) \"Deneme mesajı\" ile dene. " +
            "Botta / yazınca komut menüsü açılır (/durum, /ekran, /basla, /dur…); /yardim hepsini anlatır. Yalnız bu sohbete cevap verilir. " +
            "Fısıltı, istek, adının geçmesi ve GM yazması uyarı sesiyle de bildirilir; hepsi günlüğe de yazılır.", 320);
        Section(notify, "NELER BİLDİRİLSİN", 112);
        Check(notify, "Fısıltı (özel mesaj)", 0, 136, ColW, () => _profile.NotifyWhispers, v => _profile.NotifyWhispers = v);
        Check(notify, "Takas / grup / arkadaş isteği", 478, 136, ColW, () => _profile.NotifyRequests, v => _profile.NotifyRequests = v);
        Check(notify, "Sohbette adım ya da GM", 0, 170, ColW, () => _profile.NotifyMentions, v => _profile.NotifyMentions = v);
        Check(notify, "Dağıtılmamış puan", 478, 170, ColW, () => _profile.NotifyPoints, v => _profile.NotifyPoints = v);
        Check(notify, "Etkinlik başlayınca", 0, 204, ColW, () => _profile.NotifyEvents, v => _profile.NotifyEvents = v);
        Check(notify, "Topla eşyası düşünce", 478, 204, ColW, () => _profile.NotifyDrops, v => _profile.NotifyDrops = v);
        Check(notify, "Seviye atlayınca", 0, 238, ColW, () => _profile.NotifyLevelUp, v => _profile.NotifyLevelUp = v);
        Check(notify, "Şehre gidip eşya satınca", 478, 238, ColW, () => _profile.NotifySells, v => _profile.NotifySells = v);
        Check(notify, "Efsun listesindeki efsunlu eşya alınınca (✨ Efsun listesi'nde seçtiklerin)", 0, 272, 918,
            () => _profile.NotifyBonusItems, v => _profile.NotifyBonusItems = v);
        Check(notify, "Sistem ban mesajı (chat banları hariç)", 0, 306, ColW,
            () => _profile.NotifyBans, v => _profile.NotifyBans = v);
        Check(notify, "Karakter sıkışıp bot durunca", 478, 306, ColW,
            () => _profile.NotifyStuck, v => _profile.NotifyStuck = v);
    }

    /// <summary>Tuşlar: the game's keys the bot presses.</summary>
    private void BuildKeysPage(Panel keys)
    {
        var k = _profile.Keys;
        (string, Func<Keys>, Action<Keys>)[] bindings =
        [
            ("Saldırı", () => k.Attack, v => k.Attack = v),
            ("Eşya topla", () => k.Pickup, v => k.Pickup = v),
            ("HP iksiri", () => k.HpPotion, v => k.HpPotion = v),
            ("MP iksiri", () => k.MpPotion, v => k.MpPotion = v),
            ("İleri", () => k.MoveForward, v => k.MoveForward = v),
            ("Sol", () => k.MoveLeft, v => k.MoveLeft = v),
            ("Geri", () => k.MoveBack, v => k.MoveBack = v),
            ("Sağ", () => k.MoveRight, v => k.MoveRight = v),
            ("Kamera yukarı", () => k.CameraTop, v => k.CameraTop = v),
            ("Uzaklaştır", () => k.ZoomOut, v => k.ZoomOut = v),
            ("Pencere kapat", () => k.CloseWindow, v => k.CloseWindow = v),
            ("Envanter", () => k.Inventory, v => k.Inventory = v),
        ];
        for (int i = 0; i < bindings.Length; i++)
        {
            var (caption, get, set) = bindings[i];
            int x = (i / 4) * 246, y = (i % 4) * 30;
            Theme.Label(keys, caption, new Rectangle(x, y, 120, 26), 9f, Theme.Muted);
            var picker = new KeyPicker { Bounds = new Rectangle(x + 122, y, 104, 26), Key = get() };
            picker.KeyChanged += key => { set(key); SaveProfile(); WriteLog($"{caption} tuşu: {KeyPicker.KeyName(key)}"); };
            keys.Controls.Add(picker);
        }
        Theme.Label(keys, "Değiştirmek için tuşa tıkla, sonra yeni tuşa bas.", new Rectangle(0, 122, 736, 22), 8.5f, Theme.Muted);

        Check(keys, "Klavye ve fareyi Interception ile gönder (oyun önde olmalı)", 0, 152, 736,
            () => _profile.InterceptionKeys, value =>
            {
                _profile.InterceptionKeys = value;
                if (value && _profile.UsbBoardKeys)
                {
                    _profile.UsbBoardKeys = false;
                    BeginInvoke(ReloadSettings);
                }
                WriteLog("Girdi yöntemi PARDUS yeniden açıldığında değişecek.");
                if (value)
                    try { using var probe = new InterceptionKeyboard(); WriteLog("Interception klavye ve fare hazır."); }
                    catch (InvalidOperationException ex) { WriteLog(ex.Message); }
            });
        Theme.Label(keys, "Sürücü kurulu olmalı. x64 interception.dll dosyasını EXE yanına koyup PARDUS’u yeniden aç.", new Rectangle(0, 184, 875, 30), 8.5f, Theme.Muted);

        Check(keys, "Klavye ve fareyi USB kartla gönder (RP2040 kart; oyun önde olmalı)", 0, 218, 736,
            () => _profile.UsbBoardKeys, value =>
            {
                _profile.UsbBoardKeys = value;
                if (value && _profile.InterceptionKeys)
                {
                    _profile.InterceptionKeys = false;
                    BeginInvoke(ReloadSettings);
                }
                WriteLog("Girdi yöntemi PARDUS yeniden açıldığında değişecek.");
                if (value)
                    TestBoard();
            });
        Theme.Label(keys, "İlk seferde: karttaki BOOT düğmesine basılı tutarak kartı tak, sonra \"Kartı programla\". Sonraki açılışlarda kart kendiliğinden bulunur.",
            new Rectangle(0, 250, 875, 30), 8.5f, Theme.Muted);
        var flash = Theme.Button(keys, "⚡  Kartı programla", new Rectangle(0, 284, 170, 30), Theme.Primary, Theme.PrimaryHover);
        flash.Click += async (_, _) =>
        {
            flash.Enabled = false;
            try { WriteLog(await Task.Run(BoardFlasher.Flash)); }
            finally { flash.Enabled = true; }
        };
        var test = Theme.Button(keys, "🔌  Kartı dene", new Rectangle(182, 284, 130, 30), Theme.Secondary, Theme.SecondaryHover);
        test.Click += (_, _) => TestBoard();

        Check(keys, "Interception / USB kart kullanırken çalışan oyunu odakta tut", 0, 326, 736,
            () => _profile.KeepInterceptionFocus, value => _profile.KeepInterceptionFocus = value);
    }

    /// <summary>The USB board looked for and opened (no key pressed): told in the log.</summary>
    private async void TestBoard()
    {
        string told = await Task.Run(() =>
        {
            try
            {
                _ = UsbBoard.Shared;
                return "✅ USB kart hazır: klavye ve fare olarak tuş gönderebilir.";
            }
            catch (InvalidOperationException ex) { return ex.Message; }
        });
        WriteLog(told);
    }

    /// <summary>Gelişmiş: reports, this computer, the settings folder, updates.</summary>
    [MemberNotNull(nameof(_dryRun), nameof(_calibrationState), nameof(_technical), nameof(_calibrationHint), nameof(_record), nameof(_replay))]
    private void BuildAdvancedPage(Panel advanced)
    {
        advanced.AutoScroll = true;
        _dryRun = new Toggle
        {
            Text = "Kuru çalışma (tuş göndermez)",
            Checked = false,
            Bounds = new Rectangle(0, 0, 300, 26),
            ForeColor = Theme.Text,
            BackColor = advanced.BackColor,
            Font = new Font("Segoe UI", 9f)
        };
        advanced.Controls.Add(_dryRun);
        _calibrationState = Theme.Label(advanced, "", new Rectangle(310, 0, 340, 26), 9f, Theme.Muted);
        _technical = Theme.Label(advanced, "", new Rectangle(658, 0, 260, 26), 8.5f, Theme.Muted, FontStyle.Regular, ContentAlignment.MiddleRight);
        _calibrationHint = Theme.Label(advanced, "", new Rectangle(0, 30, 918, 22), 8.5f, Theme.Muted);
        _record = Theme.Button(advanced, "⏺  Kaydet", new Rectangle(740, 60, 178, 30), Theme.Secondary, Theme.SecondaryHover);
        _record.Click += (_, _) => ToggleRecording();
        _replay = Theme.Button(advanced, "▶  Kaydı oynat", new Rectangle(150, 100, 142, 30), Theme.Secondary, Theme.SecondaryHover);
        _replay.Click += async (_, _) => await ReplayAsync();
        _replay.Visible = false; // a developer tool
        var reports = Theme.Button(advanced, "📊  Oturum raporları", new Rectangle(0, 60, 178, 30), Theme.Secondary, Theme.SecondaryHover);
        reports.Click += (_, _) =>
        {
            if (!File.Exists(SessionLog.FilePath))
            {
                WriteLog("Henüz oturum raporu yok: bot en az 1 dakika çalışıp durunca ilk satır yazılır.");
                return;
            }
            try { Processes.Open(new ProcessStartInfo(SessionLog.FilePath) { UseShellExecute = true }); }
            catch (Exception ex) { WriteLog("Rapor açılamadı: " + ex.Message); }
        };
        // ── This computer: what the game sees, what Windows shows (a window of its own) ──
        var machine = Theme.Button(advanced, "🖥  Bilgisayar bilgileri", new Rectangle(185, 60, 178, 30), Theme.Secondary, Theme.SecondaryHover);
        machine.Click += (_, _) => OpenMachineWindow();
        var openFolder = Theme.Button(advanced, "📁  Ayar klasörü", new Rectangle(370, 60, 178, 30), Theme.Secondary, Theme.SecondaryHover);
        openFolder.Click += (_, _) => OpenProfileFolder();
        // Every bot's log side by side (the other machines' through the shared folder, see AllLogs).
        var allLogs = Theme.Button(advanced, "📋  Tüm günlükler", new Rectangle(555, 60, 178, 30), Theme.Secondary, Theme.SecondaryHover);
        allLogs.Click += (_, _) => new AllLogsForm().Show();
        BuildProfileSettings(advanced, 112);
        BuildPoolSettings(advanced, 254);
    }

    /// <summary>Pencere · Başlangıç: the window layout for one game on the computer; starting with Windows.</summary>
    private void BuildWindowPage(Panel windowPage)
    {
        // ── Pencere · Başlangıç: the window layout for one game on the computer; starting with Windows ──
        Section(windowPage, "PENCERE DÜZENİ", 0);
        Check(windowPage, "Tek oyun düzeni: oyun sabit boyutta sol üstte, PARDUS ve küçük mod paneli yanında", 0, 24, 918,
            () => _profile.SingleGame, v => _profile.SingleGame = v);
        Theme.Label(windowPage, "Oyunun boyutu", new Rectangle(0, 58, 190, 26), 9f, Theme.Muted);
        // (A size that is no longer in the list — set by hand — shows as automatic.)
        (int W, int H)[] sizes = [(1024, 576), (1280, 720), (1366, 768), (1600, 900), (1920, 1080)];
        var gameSize = new ComboBox
        {
            Bounds = new Rectangle(196, 58, 230, 26),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Inset,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
        };
        // First: automatic (each computer the biggest its screen holds).
        gameSize.Items.Add("Otomatik (ekrana göre)");
        gameSize.Items.AddRange([.. sizes.Select(z => $"{z.W} × {z.H}")]);
        int SizeIndex() => _profile.SingleGameWidth <= 0 ? 0 : Array.FindIndex(sizes, z => z.W == _profile.SingleGameWidth && z.H == _profile.SingleGameHeight) + 1;
        gameSize.SelectedIndex = SizeIndex();
        gameSize.SelectedIndexChanged += (_, _) =>
        {
            if (_reloading) return;
            (_profile.SingleGameWidth, _profile.SingleGameHeight) = gameSize.SelectedIndex == 0 ? (0, 0) : sizes[gameSize.SelectedIndex - 1];
            SaveProfile();
        };
        _reloads.Add(() => gameSize.SelectedIndex = SizeIndex());
        windowPage.Controls.Add(gameSize);
        var placeNow = Theme.Button(windowPage, "⤢  Şimdi yerleştir", new Rectangle(478, 57, 214, 28), Theme.Secondary, Theme.SecondaryHover);
        placeNow.Click += (_, _) => ArrangeAll();
        Section(windowPage, "OTOMATİK BAŞLAMA", 102);
        Check(windowPage, "Bilgisayar açılınca PARDUS'u başlat ve son karakterle kaldığı yerden devam et", 0, 126, 918,
            () => _profile.AutoStart, v =>
            {
                string? error = AutoStart.Set(v);
                if (error != null)
                {
                    WriteLog("Otomatik başlama ayarlanamadı: " + error);
                    return;
                }
                _profile.AutoStart = v;
                WriteLog(v ? "🖥 Bilgisayar açılınca PARDUS da açılacak ve son karakterle kaldığı yerden devam edecek."
                           : "Bilgisayar açılınca PARDUS artık kendiliğinden açılmayacak.");
            });
        Hint(windowPage, "Tek oyun düzeni: bu bilgisayarda tek oyun açıkken oyun seçtiğin boyutta sol üst köşeye yerleşir, PARDUS sağında durur; " +
            "küçük mod da oyunun yanında bir panel olur (ne yapıyor, HP / MP, çanta, iksir, mola, başlat / durdur). Birden fazla oyun açılırsa " +
            "eski ızgara düzeni kullanılır. Oyunu oyunun ayarlarından pencere (başlıklı) modunda aç.\n" +
            "Otomatik başlama: Windows'a giriş yapılınca PARDUS yönetici olarak açılır, oyunu başlatıcıdan açar, oyunun kayıtlı bilgileriyle " +
            "giriş yapar (şifreye dokunmaz) ve son karakterle devam eder. Bilgisayar kendi başına açılacaksa Windows'un kendiliğinden " +
            "oturum açması gerekir (bunu Windows ayarlarından sen açmalısın).", 170);
    }
}
