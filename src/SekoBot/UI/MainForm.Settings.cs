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
    // Controls made on a settings page and kept for later (their text follows the bot). Not readonly only because a
    // page's own method makes them; [MemberNotNull] on that method has the compiler check each is made.
    private Label _bagState, _skillList, _farmState, _respawnState, _positionState, _marketState;
    private Label _calibrationState, _technical, _calibrationHint;
    private Button _findArea, _scanMarket, _record, _replay;
    private CheckBox _dryRun;

    /// <summary>Saldırı: attacking, following a character, pulling groups.</summary>
    private void BuildAttackPage(Panel page)
    {
        var fight = Group(page, "Saldırı", "sword", 0);
        OnOff(fight, "Saldırı açık", "Kapalıyken bot hiçbir moba vurmaz, sadece eşya toplar.", () => _profile.Attack, v =>
        {
            _profile.Attack = v;
            ShowAttack();
        }, "Mob menzildeyken bot yerinde vurur; yürürken yoldaki mobların etrafından dolanır.");
        Words(fight, "Takip edilecek karakter", "Saldırı kapalıyken peşinden gidilir.", () => _profile.FollowName, v => _profile.FollowName = v.Trim(), "karakter adı",
            "Saldırı kapalıyken bot bu karakterin peşinden gider ve onun kestiklerinden düşenleri toplar. Boş bırakırsan yakındaki kendi " +
            "karakterlerinden birini (PARDUS'ta açtığın) takip eder; birden fazla ad virgülle yazılabilir.", () => !_profile.Attack);
        var pull = Group(page, "Grup toplama", "target", 1);
        OnOff(pull, "Grupları topla", "Üçlüleri toplayıp hepsini birden keser.", () => _profile.PullGroups, v => _profile.PullGroups = v,
            "Bot en değerli üçlüden başlar, toplama alanındaki diğer üçlüleri de toplar (peşinde mob varken yalnız 10 m içindekileri); sınıra " +
            "ulaşınca, alan boşalınca ya da can düşünce hepsini birden keser.");
        Number(pull, "Toplama alanı (metre)", "Bu uzaklıktaki gruplara gidilir.", 3, 30, () => _profile.PullAreaMetres, 0, 1,
            v => _profile.PullAreaMetres = v, when: () => _profile.PullGroups);
        Number(pull, "En fazla mob", "Peşte bu kadar mob olunca kesmeye başlar.", 3, 30, () => _profile.PullMaxMobs, 0, 1,
            v => _profile.PullMaxMobs = (int)v, "Can %40'ın altına düşen bir dövüşten sonra bot kendiliğinden daha az mob toplar.", () => _profile.PullGroups);
        Number(pull, "Can en az (%)", "Can bunun altındayken mob toplanmaz.", 10, 100, () => Math.Round(_profile.PullMinHp * 100), 0, 5,
            v => _profile.PullMinHp = v / 100, when: () => _profile.PullGroups);
    }

    /// <summary>Hedef: which mobs to go for.</summary>
    private void BuildTargetsPage(Panel page)
    {
        var mobs = Group(page, "Moblar", "target", 0);
        Number(mobs, "En yüksek mob seviyesi", "0 = sınırsız.", 0, 120, () => _profile.MaxMobLevel, 0, 1, v => _profile.MaxMobLevel = (int)v);
        OnOff(mobs, "Önce bana saldıranı kes", "Vuran mob varken yenisine gidilmez.", () => _profile.AttackersFirst, v => _profile.AttackersFirst = v);
        Choice(mobs, "Metin taşları", "Görülen taşa ne yapılsın?", ["Atla", "Normal mob gibi", "Önce onlara git"],
            () => (int)_profile.Metins, v => _profile.Metins = (MetinMode)v);
        var names = Group(page, "İsimle seçme", "edit", 1);
        Words(names, "Sadece bu moblar", "Boş = hepsi.", () => _profile.OnlyMobs, v => _profile.OnlyMobs = v, "ör. Kurt, Ayı",
            "Mob adları virgülle yazılır, adın bir kısmı yeter. Boş bırakılırsa bütün moblara gidilir.");
        Words(names, "Bu mobları atla", "Bunlara hiç gidilmez.", () => _profile.SkipMobs, v => _profile.SkipMobs = v, "ör. Kaplan",
            "Mob adları virgülle yazılır, adın bir kısmı yeter.");
        Buttons(names, "Hangi mob ne kazandırıyor?", "Düşürdükleri ve yang getirisi.", 172, ("📊  Moblar ve düşenler", false, () => OpenInsight(InsightForm.Tab.Mobs)));
    }

    private void OpenInsight(InsightForm.Tab tab) => InsightForm.Open(tab, key => _engine?.MarketJunk(key) == true);

    /// <summary>Eşya / Envanter: what is picked up, what is thrown away or sold when the bag fills.</summary>
    [MemberNotNull(nameof(_bagState))]
    private void BuildItemsPage(Panel page)
    {
        var pick = Group(page, "Toplanacaklar", "bag", 0);
        OnOff(pick, "Yerdeki eşyaları topla", "Kapalıyken hiçbir şeye yürünmez.", () => _profile.PickUpDrops, v => _profile.PickUpDrops = v);
        bool Picks() => _profile.PickUpDrops;
        OnOff(pick, "Yang", "", () => _profile.LootYang, v => _profile.LootYang = v, when: Picks);
        OnOff(pick, "İksir", "", () => _profile.LootPotions, v => _profile.LootPotions = v, when: Picks);
        OnOff(pick, "Etkinlik eşyaları", "Her zaman, her şeyden önce.", () => _profile.EventLoot, v => _profile.EventLoot = v, when: Picks);
        OnOff(pick, "Ödül ve özel eşyalar", "Sandık, define, özel düşenler.", () => _profile.LootRewards, v => _profile.LootRewards = v, when: Picks);
        OnOff(pick, "Diğer eşyalar", "Malzeme, kitap ve benzerleri.", () => _profile.LootOther, v => _profile.LootOther = v, when: Picks);
        var gear = Group(page, "Silah ve zırh", "sword", 1);
        OnOff(gear, "Silah / zırh topla", "", () => _profile.LootEquipment, v => _profile.LootEquipment = v, when: Picks);
        OnOff(gear, "Sadece kendi sınıfım", "Karakterin giyemeyeceği alınmaz.", () => _profile.LootOwnClass, v => _profile.LootOwnClass = v, when: Picks);
        Number(gear, "Satış fiyatı en az (yang)", "Bundan ucuzu alınmaz; 0 = sınır yok.", 0, 10_000_000, () => _profile.LootEquipmentMinGold, 0, 500,
            v => _profile.LootEquipmentMinGold = (int)v, "Fiyat: dükkânın verdiği satış fiyatı.", Picks);
        var lists = Group(page, "Listeler", "list", 1);
        Buttons(lists, "", "Her eşya için Topla / Alma / At seçimi ve aranan efsunlar.", 0,
            ("📋  Eşyalar", true, OpenItemList), ("✨  Efsunlar", false, OpenBonusList), ("💾  Kayıtlılar", false, OpenLootPresets));
        var full = Group(page, "Çanta dolarken", "box", 2);
        OnOff(full, "Yer azalınca at", "'At' işaretli eşyalar ve ucuz silah / zırh atılır.",
            () => _profile.ThrowWhenInventoryFull, v => _profile.ThrowWhenInventoryFull = v,
            "Botun yanlışlıkla aldığı istenmeyen eşyalar molada ya da yer azalınca atılır: sakin bir yere geçer, eşyaya tıklayıp \"Yere at\" der. " +
            "Senin eşyaların, Topla işaretliler, etkinlik ödülleri ve giyilenler hiç atılmaz.");
        OnOff(full, "Satıcıya götürüp sat", "Fiyatı için alınan efsunsuz silah / zırh market NPC'sine satılır.",
            () => _profile.SellToNpc, v => _profile.SellToNpc = v,
            "Satışta atılacaklar yine atılır; Topla işaretli, efsunlu ve özel eşyalar satılmaz. Bu turda alınan / atılan / satılanlar Panel'de listelenir.");
        var state = Theme.Label(full, "", Rectangle.Empty, 9f, Theme.Text);
        _bagState = state;
        var throwNow = Theme.Button(full, "🗑  Şimdi at", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        throwNow.Click += (_, _) => WriteLog(_engine?.CleanNow() ?? "Önce oyunu bağla.");
        full.Add(new() { Title = "Çantayı şimdi temizle", Note = "Atılacaklar beklemeden atılır.", Controls = [state, throwNow], Width = 420, Tall = 30 });
    }

    /// <summary>Whole ready sets of what is picked up, saved by name.</summary>
    private void OpenLootPresets()
    {
        using var form = new LootPresetForm(_profile, _engine?.CharacterName is { Length: > 0 } me ? me + " ayarı" : "");
        if (form.ShowDialog(this) != DialogResult.OK || form.Loaded is not { } name)
            return;
        ReloadSettings();
        SaveProfile();
        WriteLog($"💾 \"{name}\" eşya ayarları yüklendi: {_profile.LootPick.Count} eşya toplanacak, {_profile.LootSkip.Count} alınmayacak, " +
            $"{_profile.LootThrow.Count} atılacak, efsun listesinde {_profile.LootBonuses.Count} efsun" +
            (_profile.LootEquipmentMinGold > 0 ? $", silah / zırh en az {_profile.LootEquipmentMinGold:N0} yang." : "."));
    }

    /// <summary>The bonuses looked for on weapons and armour.</summary>
    private void OpenBonusList()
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
    }

    /// <summary>Each item: picked up, left or thrown away.</summary>
    private void OpenItemList()
    {
        using var form = new ItemListForm(_profile);
        form.ShowDialog(this);
        SaveProfile();
        WriteLog($"Eşya listesi: {_profile.LootPick.Count} eşya mutlaka toplanacak, {_profile.LootSkip.Count} eşya alınmayacak, " +
            $"{_profile.LootThrow.Count} eşya envanter dolunca atılacak.");
    }

    /// <summary>İksir: drinking and buying potions.</summary>
    [MemberNotNull(nameof(_skillList))]
    private void BuildPotionsPage(Panel page)
    {
        var drink = Group(page, "İksir içme", "flask", 0);
        Number(drink, "HP iksiri (%)", "Can bunun altına düşünce içilir.", 5, 95, () => Math.Round(_profile.PotionHpBelow * 100), 0, 1,
            v => _profile.PotionHpBelow = v / 100);
        Number(drink, "MP iksiri (%)", "Mana bunun altına düşünce içilir.", 0, 95, () => Math.Round(_profile.PotionMpBelow * 100), 0, 1,
            v => _profile.PotionMpBelow = v / 100);
        var buy = Group(page, "İksir alma", "cart", 0);
        OnOff(buy, "Satıcıdan iksir al", "", () => _profile.BuyPotions, v => _profile.BuyPotions = v,
            "Satıcıya satışa gidince eksik iksirler tamamlanır; iksir azalınca satıcıya ayrıca gidilir.");
        bool Buys() => _profile.BuyPotions;
        // Which potion is bought (the one a new character is given isn't sold): small by default.
        buy.Add(new() { Title = "Alınacak boy", Note = "HP · MP", When = Buys, Width = 218,
            Controls = [PotionSizeBox("HP", () => _profile.BuyHpPotionSize, v => _profile.BuyHpPotionSize = v),
                        PotionSizeBox("MP", () => _profile.BuyMpPotionSize, v => _profile.BuyMpPotionSize = v)] });
        Number(buy, "Şu sayının altında al", "İksir bu sayının altına düşünce gidilir.", 0, 5000, () => _profile.BuyPotionsBelow, 0, 50,
            v => _profile.BuyPotionsBelow = (int)v, when: Buys);
        Number(buy, "Şu sayıya tamamla", "", 0, 10000, () => _profile.BuyPotionsUpTo, 0, 100, v => _profile.BuyPotionsUpTo = (int)v, when: Buys);
        var danger = Group(page, "Tehlike", "alert", 1);
        OnOff(danger, "Ölünce yeniden başla", "", () => _profile.ReviveOnDeath, v => _profile.ReviveOnDeath = v);
        Number(danger, "Kaç HP iksiri kalınca kaç", "", 0, 200, () => _profile.RetreatAtPotions, 0, 1, v => _profile.RetreatAtPotions = (int)v);
        Number(danger, "Kaçma sınırı (can %)", "0 = kapalı.", 0, 90, () => Math.Round(_profile.FleeAtHp * 100), 0, 5, v => _profile.FleeAtHp = v / 100,
            "Can bu yüzdenin altına düşer ve en az 3 mob saldırırsa bot vurmayı bırakıp moblardan uzaklaşır (iksir içmeye devam eder); can %60'ı " +
            "geçince ya da 2 sn kimse saldırmayınca (en çok 20 sn) dövüşe döner.");
        var skills = Group(page, "Beceriler", "spark", 0);
        OnOff(skills, "Becerileri kendisi kullansın", "", () => _profile.AutoSkills, v => _profile.AutoSkills = v);
        Number(skills, "Alan becerisi: en az mob", "", 1, 15, () => _profile.AreaSkillMinMobs, 0, 1,
            v => _profile.AreaSkillMinMobs = (int)v, when: () => _profile.AutoSkills);
        _skillList = Live(skills, "", 3);
        PointRows(page);
    }

    /// <summary>A potion size to buy (Küçük / Orta / Büyük) for one kind.</summary>
    private ComboBox PotionSizeBox(string kind, Func<int> value, Action<int> apply)
    {
        string colour = kind == "HP" ? "Kırmızı" : "Mavi";
        var box = NewList($"{kind} Küçük", $"{kind} Orta", $"{kind} Büyük");
        box.SelectedIndex = Math.Clamp(value(), 0, 2);
        box.SelectedIndexChanged += (_, _) =>
        {
            if (_reloading) return;
            apply(box.SelectedIndex);
            SaveProfile();
            WriteLog($"🧪 Bundan sonra {colour} İksir ({Bot.BotEngine.PotionSizes[box.SelectedIndex]}) alınacak.");
        };
        _reloads.Add(() => box.SelectedIndex = Math.Clamp(value(), 0, 2));
        return box;
    }

    /// <summary>The farm areas kept by name: one chosen (the bot goes there), a new one recorded where the character is,
    /// the chosen one deleted (the user, 2026-12-09: "birden fazla alan kaydedebilelim … seçip … o alana gidip farma başlamalı").</summary>
    private void AreaRows(SettingCard card)
    {
        var areas = NewList();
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
        var delete = Theme.Button(card, "🗑  Sil", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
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
        card.Add(new() { Title = "Farm alanı", Note = "Bot seçilen alana gider.", Controls = [areas, delete], Width = 226, Tall = 28,
            Help = "Listeden bir alan seçince bot nerede olursa olsun M haritasından yolu bulup oraya gider (aynı haritada olmalı); alan kendiliğinden değişmez." });
        var newName = NewText("yeni alanın adı");
        var save = Theme.Button(card, "💾  Kaydet", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        card.Add(new() { Title = "Burayı kaydet", Note = "Karakterin durduğu yer.", Controls = [new Field(newName), save], Width = 226, Tall = 28,
            Help = "Karakteri alana götür, ad yazıp \"Kaydet\"e bas (bot çalışıyorsa hemen, değilse başlatınca karakterin yeri merkez olur)." });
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
        var area = Group(page, "Farm alanı", "pin", 0);
        Number(area, "Alan sınırı (metre)", "0 = sınır yok.", 0, 500, () => Math.Round(_profile.LeashMeters), 0, 5, v => _profile.LeashMeters = v);
        AreaRows(area);
        // The obstacles put on the live map (red rings) all taken away at once.
        Buttons(area, "Haritadaki engeller", "Hepsi birden silinir.", 150, ("🗑  Hepsini sil", false, () =>
        {
            if (_engine != null)
                _engine.ForgetObstacles();
            else
                SekoBot.Bot.VisionObstacles.Clear();
            WriteLog("🧱 Haritadaki bütün engeller silindi.");
        }));
        var pull = Group(page, "Mob toplama", "target", 1);
        OnOff(pull, "Mobları toplayıp birden kes", "", () => _profile.PullGroups, v => _profile.PullGroups = v);
        Number(pull, "En fazla mob", "3'ten başlar, can iyi giderse artar.", 3, 30, () => _profile.PullMaxMobs, 0, 1,
            v => _profile.PullMaxMobs = (int)v, when: () => _profile.PullGroups);
        Number(pull, "Alan skili: en az mob", "Etrafta bu kadar mob varken basılır.", 1, 15, () => _profile.VisionAreaSkillMobs, 0, 1,
            v => _profile.VisionAreaSkillMobs = (int)v, "Skiller resminden tanınır: buff sol üstte simgesi gidince, saldırı / alan skili etrafta bu kadar mob varken basılır.");
        OnOff(pull, "Oyunu hep önde tut", "Bilgisayarı kullanmak için botu durdur (F11).", () => _profile.KeepGameInFront, v => _profile.KeepGameInFront = v,
            "Bot çalışırken başka bir pencere öne gelirse oyun 1 saniye içinde yeniden öne alınır (PARDUS'un kendi pencereleri hariç).");
        Live(Group(page, "Engeller", "map", 2), "", 2, "Girilmesin istediğin yerleri (ağaç, kaya, uçurum) Canlı harita penceresinde \"Engel düzenle\" ile sen koyarsın, " +
            "bot oralara girmez. Takılırsa sadece geri çekilip başka yöne döner.");
    }

    /// <summary>GÖRÜNTÜ mode's Çanta page: what is thrown when the bag fills (the saved item data and market prices; never memory).</summary>
    private void BuildVisionBagPage(Panel page)
    {
        var full = Group(page, "Çanta dolunca", "box", 0);
        OnOff(full, "Atılacakları at", "Sakin bir yerde, çanta azalınca.", () => _profile.VisionCleanBag, v => _profile.VisionCleanBag = v,
            "Atınca bile 10'dan az yer kalacaksa satıcıya gidilir: botun topladığı eşyalar satılır, iksir ayardaki sayıya tamamlanır, farma dönülür " +
            "(yan paneldeki \"Satışa şimdi git\" ile hemen de gider). Harita ya da satıcı tanınmazsa eşyalar atılır.");
        Number(full, "Boş yer bunun altına inince", "", 0, 40, () => _profile.VisionCleanAtFree, 0, 1, v => _profile.VisionCleanAtFree = (int)v,
            when: () => _profile.VisionCleanBag);
        OnOff(full, "Farm alanının dışında at", "Atılan eşyalar bir daha alınmaz.", () => _profile.VisionThrowOutside, v => _profile.VisionThrowOutside = v,
            "Bot çantayı boşaltmadan önce alan sınırının 12 m ötesine yürür, eşyaları orada atar ve o noktadaki eşyaları bir daha almaz; sonra alana döner.");
        var ground = Group(page, "Yerdeki eşyalar", "bag", 0);
        OnOff(ground, "Önemliyi dövüşte bile al", "", () => _profile.VisionGrabImportant, v => _profile.VisionGrabImportant = v,
            "Önemli eşyalar (listede \"Tut\" / \"Sat\" seçtiklerin ve değeri aşağıdaki sayının üstündekiler): bot onları ekranın neresinde olursa olsun, " +
            "mob keserken bile (can iksir sınırının üstündeyse) gidip alır, sonra dövüşe döner.");
        Number(ground, "Önemli sayılan değer (yang)", "0 = sadece listede seçtiklerin.", 0, 100_000_000, () => _profile.VisionImportantValue, 0, 1000,
            v => _profile.VisionImportantValue = (int)v, when: () => _profile.VisionGrabImportant);
        OnOff(ground, "Atılacakları yerden alma", "Boşuna toplanıp sonra atılmaz.", () => _profile.VisionSkipThrown, v => _profile.VisionSkipThrown = v,
            "Bot yerdeki eşyaların adını okur; alınınca atılacak olanları yerde bırakır. Yang, iksir ve adı okunamayan eşyalar yine alınır.");
        var what = Group(page, "Eşyalar ne olsun", "coin", 1);
        OnOff(what, "Malzeme ve ruh taşlarını hep sat", "Kapalıysa değerine bakılır.", () => _profile.VisionKeepMaterials, v => _profile.VisionKeepMaterials = v);
        Number(what, "Silah / zırh: bundan ucuzu at", "", 0, 100_000_000, () => _profile.VisionKeepMinValue, 0, 1000, v => _profile.VisionKeepMinValue = (int)v,
            "Değer: dükkan fiyatı ya da pazardaki en ucuzu, hangisi yüksekse. Sınırın altındaysa atılır, değilse satılır.");
        // Event / quest items, boxes…: sold, kept in the bag or thrown (the user: "silah ve zırh harici itemler
        // atılsın ya da atılmasın gibi bi kategori").
        Choice(what, "Diğer eşyalar", "Etkinlik, görev eşyaları, sandıklar…", ["Sat", "Tut (dokunma)", "At"], () => _profile.VisionOtherItems, v =>
        {
            _profile.VisionOtherItems = v;
            _engine?.VisionItemsChanged(_profile);
            WriteLog(v switch
            {
                1 => "🎒 Silah / zırh / malzeme dışındaki eşyalar (etkinlik, görev eşyaları, sandıklar…) bundan sonra tutulacak.",
                2 => "🎒 Silah / zırh / malzeme dışındaki eşyalar (etkinlik, görev eşyaları, sandıklar…) bundan sonra atılacak.",
                _ => "🎒 Silah / zırh / malzeme dışındaki eşyalar (etkinlik, görev eşyaları, sandıklar…) bundan sonra satılacak.",
            });
        });
        // Each item picked from the list of every item (the user: "isim mi yazıcaz? … seçim paneli olsa").
        Buttons(what, "Eşya eşya seç", "Tut / sat / at listesi.", 172, ("📋  Eşya listesi", true, () =>
        {
            using var form = new VisionItemListForm(_profile);
            form.ShowDialog(this);
            SaveProfile();
            int kept = _engine?.VisionItemsChanged(_profile) ?? 0;
            WriteLog($"🎒 Eşya listesi: {_profile.VisionStayItems.Count} eşya tutulacak, {_profile.VisionSellItems.Count} eşya her zaman satılacak, " +
                $"{_profile.VisionThrowItems.Count} eşya her zaman atılacak." + (kept > 0 ? $" Çantadaki {kept} eşya artık tutuluyor." : ""));
        }));
        // What the bot has learnt by the pictures, to check (the user: "hangi eşyaları kaydetmiş doğru mu diye bakıcam").
        Buttons(what, "Tanınan eşyalar", "Botun resminden öğrendikleri.", 172, ("🖼  Resimleri gör", false, () =>
        {
            using var form = new VisionLearntForm(_engine?.IconBook ?? new VisionIconBook(Path.Combine(ProfileStore.Directory, BotEngine.IconBookFile)))
            {
                Forgot = name => WriteLog($"🖼 \"{name}\" unutuldu; bot bu eşyanın adını tekrar okuyunca yeniden öğrenecek."),
            };
            form.ShowDialog(this);
        }));
        Live(what, "", 5, "Botun topladığı her eşya satılır, atılır ya da tutulur; senin koyduğun eşyalara dokunulmaz, iksirler hiç atılmaz. " +
            "Önce listede seçtiğine, sonra silah / zırh, malzeme ve diğer eşya kurallarına bakılır.");
    }

    /// <summary>Alan: where the bot farms.</summary>
    [MemberNotNull(nameof(_findArea), nameof(_farmState), nameof(_respawnState), nameof(_positionState))]
    private void BuildAreaPage(Panel page)
    {
        var area = Group(page, "Farm alanı", "pin", 0);
        Number(area, "Alan sınırı (metre)", "0 = sınır yok.", 0, 500, () => Math.Round(_profile.LeashMeters), 0, 5, v => _profile.LeashMeters = v);
        OnOff(area, "Güçlü moblara gitme", "", () => _profile.AutoArea, v => _profile.AutoArea = v);
        // Off by default: it took the character to odd places (user, 2026-11-19).
        OnOff(area, "Oyuncu gelince başka alana geç", "", () => _profile.MoveAwayFromPlayers, v => _profile.MoveAwayFromPlayers = v);
        var spot = Group(page, "Kayıtlı alan", "save", 1);
        OnOff(spot, "Kayıtlı alanda başla", "Bot başlatılınca oraya yürür.", () => _profile.UseFarmSpot, v => _profile.UseFarmSpot = v);
        Buttons(spot, "", "", 0, ("📌  Bu alanı kaydet", true, () =>
        {
            WriteLog(_engine?.SaveMySpot() ?? "Önce oyunu bağla.");
            ReloadSettings();
            SaveProfile();
        }), ("🗑  Kaydı sil", false, () =>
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
        }));
        // The map's walls, houses, rocks and trees (read from the game when the character comes onto a map).
        _findArea = Buttons(spot, "", "", 0, ("📍  En iyi alanı bul", false, ToggleAreaScan), ("🗺  Haritayı aç", false, () =>
        {
            if (_engine?.MapPicture is { } picture)
                OpenFile(picture);
            else
                WriteLog("Henüz kayıtlı harita yok: oyun açıkken karakter bir haritaya girince engeller kendiliğinden okunur.");
        }))[0];
        var state = Group(page, "Şu an", "eye", 2);
        // Wrapped over as many lines as they need (the respawn times ended in "…" on one line).
        _farmState = Live(state, "", 2, "Oyuna bağlanınca alan, yeniden doğma ve konum bilgisi burada görünür.");
        _respawnState = Live(state, "", 3);
        _positionState = Live(state, "", 3);
    }

    /// <summary>Güvenlik · Mola: when to stop, the breaks, the login after a maintenance.</summary>
    private void BuildSafetyPage(Panel page)
    {
        var safe = Group(page, "Güvenlik", "shield", 0);
        OnOff(safe, "GM görünce dur", "", () => _profile.StopNearGm, v => _profile.StopNearGm = v);
        OnOff(safe, "Şehre girince dur", "", () => _profile.StopInSafeZone, v => _profile.StopInSafeZone = v);
        OnOff(safe, "IP değişirse oyunu kapat", "Oyundayken dış IP değişince.", () => _profile.QuitOnIpChange, v => _profile.QuitOnIpChange = v);
        OnOff(safe, "Aynı IP'den girişi yasakla", "Kapalıysa aynı IP'den birden fazla oyuna izin verilir.", () => _profile.ForbidSameIp, v => _profile.ForbidSameIp = v,
            "Açıkken: başka makinen aynı IP ile oyundaysa bu oyun açılmaz ve giriş yapılmaz; ikisi de oyundaysa sonradan giren kapatılır. " +
            "Kapalıyken: aynı IP'den istediğin kadar oyun açık kalabilir. Aynı profili kullanan bütün botlarda birlikte değişir.");
        // The character's kingdom: players of another one count as a danger (the game doesn't tell its own while playing).
        Choice(safe, "Irkım", "Başka ırktan oyuncu tehlike sayılır.", ["Seçilmedi", "Kırmızı", "Sarı", "Mavi"], () => _profile.Empire, v =>
        {
            _profile.Empire = v;
            string name = v switch { 1 => "Kırmızı", 2 => "Sarı", _ => "Mavi" };
            WriteLog(v > 0 ? $"Irk: {name}. Başka ırktan oyuncular tehlikeli sayılır." : "Irk seçilmedi: oyuncular ırklarına göre ayrılmaz.");
        });
        var login = Group(page, "Oyundan atılınca", "plug", 0);
        OnOff(login, "Kendisi yeniden giriş yapsın", "Sunucu açılana kadar dener.", () => _profile.AutoLogin, v => _profile.AutoLogin = v,
            "Bot çalışırken oyun bakıma girer ya da oyundan atılırsan sunucu açılana kadar birkaç dakikada bir giriş denenir; oyunun kayıtlı " +
            "bilgileri kullanılır, şifreye dokunulmaz, açılınca haber verilir.");
        OnOff(login, "Pazarda oyun ağırlaşınca yeniden açsın", "Oyun donup durunca kapatıp açar, takip sürer.", () => _profile.MarketFreshGame, v => _profile.MarketFreshGame = v,
            "Sürekli pazar takibinde oyun, açılan dükkânlarla birlikte ağırlaşıp donmaya başlar. Son 10 dakikanın üçte birinden çoğunda donuk kaldıysa oyun kapatılıp " +
            "açılır, aynı karakterle girilip takibe devam edilir. En sık 45 dakikada bir; \"Kendisi yeniden giriş yapsın\" açık olmalı.");
        AccountRows(page);
        var goal = Group(page, "Hedef", "target", 1);
        // The run's goal (the user: "Sv 20 olunca dur", "2 saat sonra dur"): stopped after the fight, told on Telegram too.
        const string Goal = "Hedefe gelince dövüş bitirilip bot durur, Telegram'a da haber verilir (süre bu çalışmadan sayılır; seviye hedefi bot başlarken " +
            "zaten geçilmişse bir şey yapmaz).";
        Number(goal, "Bu seviyede dur", "0 = kapalı.", 0, 120, () => _profile.StopAtLevel, 0, 1, v => _profile.StopAtLevel = (int)v, Goal);
        Number(goal, "Şu kadar saat sonra dur", "0 = kapalı.", 0, 48, () => _profile.StopAfterHours, 1, 0.5m, v => _profile.StopAfterHours = v, Goal);
        var rest = Group(page, "Mola", "clock", 1);
        OnOff(rest, "Ara sıra kısa mola ver", "Oyunda, birkaç saniye.", () => _profile.Breaks, v => _profile.Breaks = v);
        // Out of the game now and then (the user: "1 saatte bir 10 dakika çıkış yap").
        OnOff(rest, "Belli aralıkla oyundan çık", "Mola bitince kendisi girip sürdürür.", () => _profile.LogoutBreaks, v => _profile.LogoutBreaks = v,
            "Çalışma süresi dolunca bot yeni mob toplamaz; saldıranları bitirip sakin bir yere çekilir, sonra oyundan çıkar (Oturumu kapat). Mola " +
            "bitince kendisi giriş yapıp aynı karakterle kaldığı yerden devam eder.");
        Number(rest, "Çalışma süresi (dakika)", "", 10, 600, () => _profile.LogoutPlayMin, 0, 5, v => _profile.LogoutPlayMin = (int)v, when: () => _profile.LogoutBreaks);
        Number(rest, "Mola süresi (dakika)", "", 1, 180, () => _profile.LogoutRestMin, 0, 1, v => _profile.LogoutRestMin = (int)v, when: () => _profile.LogoutBreaks);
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
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); Background.Step("Ayar arama", Search); };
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
    private void BuildNotifyPage(Panel page)
    {
        var link = Group(page, "Telegram bağlantısı", "chat", 0);
        OnOff(link, "Bildirim gönder", "Telegram'daki kendi botundan gelir.", () => _profile.TelegramEnabled, v => _profile.TelegramEnabled = v,
            "Kurulum: 1) Telegram'da @BotFather'a /newbot yaz, verdiği anahtarı \"Bot anahtarı\"na yapıştır. 2) Kendi botuna \"merhaba\" yaz, " +
            "\"Sohbeti bul\"a bas. 3) \"Deneme mesajı\" ile dene.");
        Words(link, "Bot anahtarı", "@BotFather'ın verdiği.", () => _profile.TelegramToken, v => _profile.TelegramToken = v.Trim(), secret: true);
        var chat = Words(link, "Sohbet no", "", () => _profile.TelegramChatId, v => _profile.TelegramChatId = v.Trim());
        Buttons(link, "", "", 0, ("🔍  Sohbeti bul", false, async () =>
        {
            var (id, error) = await TelegramNotifier.FindChatAsync(_profile.TelegramToken);
            if (id != null)
            {
                chat.Text = id;
                WriteLog("Telegram sohbeti bulundu ✓");
            }
            else
                WriteLog(error ?? "");
        }), ("✉  Deneme mesajı", false, async () =>
            WriteLog(await TelegramNotifier.SendAsync(_profile.TelegramToken, _profile.TelegramChatId, "✅ PARDUS bu sohbete bağlandı; bildirimler buraya gelecek.\nKomutları görmek için /yardim yaz ya da / tuşuna bas.")
                     ?? "Telegram deneme mesajı gönderildi ✓")));
        OnOff(link, "Telegram'dan komut al", "/durum, /ekran, /basla, /dur…", () => _profile.TelegramCommands, v => _profile.TelegramCommands = v,
            "Botta / yazınca komut menüsü açılır; /yardim hepsini anlatır. Yalnız bu sohbete cevap verilir.\n" +
            "Birden çok bilgisayar: hepsine aynı bot anahtarını yaz, bunu yalnız ana bilgisayarda (\"Tüm günlükler\"in açık olduğu) açık bırak. " +
            "Oradan /botlar hepsini listeler, \"/dur ali\" öbür makinedeki botu durdurur.");
        var reports = Group(page, "Rapor ve sistem", "trend", 0);
        OnOff(reports, "Sabah raporu", "Her sabah 09:00'da dünün özeti (resim).", () => _profile.TelegramReport, v => _profile.TelegramReport = v);
        OnOff(reports, "Bot susarsa haber ver", "Haber gelmeyen, mob kesmeyen ya da duran bot.", () => _profile.TelegramWatch, v => _profile.TelegramWatch = v,
            "\"Tüm günlükler\"in açık olduğu bilgisayar bakar: 10 dakika haber gelmeyen, 15 dakika hiç mob kesmeyen, pazarda 30 dakika ilerlemeyen ya da kendiliğinden durup 10 dakika başlamayan botu Telegram'a yazar. Düzelince de yazar. Senin durdurduğun bot yazılmaz.");
        OnOff(reports, "PARDUS güncellenince", "", () => _profile.NotifyUpdates, v => _profile.NotifyUpdates = v);
        var people = Group(page, "Oyuncular", "user", 1);
        OnOff(people, "Fısıltı (özel mesaj)", "", () => _profile.NotifyWhispers, v => _profile.NotifyWhispers = v,
            "Fısıltı, istek, adının geçmesi ve GM yazması uyarı sesiyle de bildirilir; hepsi günlüğe de yazılır.");
        OnOff(people, "Takas / grup / arkadaş isteği", "", () => _profile.NotifyRequests, v => _profile.NotifyRequests = v);
        OnOff(people, "Sohbette adım, GM ya da yanımızda yazan", "Farmda yanında yazan oyuncu da bildirilir.", () => _profile.NotifyMentions, v => _profile.NotifyMentions = v,
            "Aynı oyuncudan 10 dakikada en çok 3 satır bildirilir.");
        OnOff(people, "Ban mesajı", "Sohbet banları hariç.", () => _profile.NotifyBans, v => _profile.NotifyBans = v);
        var game = Group(page, "Oyundaki olaylar", "bell", 1);
        OnOff(game, "Karakter sıkışıp bot durunca", "", () => _profile.NotifyStuck, v => _profile.NotifyStuck = v);
        OnOff(game, "Etkinlik başlayınca", "", () => _profile.NotifyEvents, v => _profile.NotifyEvents = v);
        OnOff(game, "Topla eşyası düşünce", "", () => _profile.NotifyDrops, v => _profile.NotifyDrops = v);
        OnOff(game, "Aranan efsunlu eşya alınınca", "", () => _profile.NotifyBonusItems, v => _profile.NotifyBonusItems = v,
            "Eşya sayfasındaki \"Efsunlar\" listesinde seçtiğin efsunlar.");
        OnOff(game, "Şehre gidip eşya satınca", "", () => _profile.NotifySells, v => _profile.NotifySells = v);
        OnOff(game, "Seviye atlayınca", "", () => _profile.NotifyLevelUp, v => _profile.NotifyLevelUp = v);
        OnOff(game, "Dağıtılmamış puan kalınca", "", () => _profile.NotifyPoints, v => _profile.NotifyPoints = v);
        OnOff(game, "Bonus bitince ya da değişince", "", () => _profile.NotifyBonus, v => _profile.NotifyBonus = v,
            "5. yuvadaki bonus veren eşya (ör. Punç) 2 taneye düşünce ve bitince, ayrıca oyunun gösterdiği EXP bonusu en az 20 puan yükselince ya da düşünce yazar.");
    }

    /// <summary>Tuşlar: the game's keys the bot presses.</summary>
    private void BuildKeysPage(Panel page)
    {
        var k = _profile.Keys;
        var fight = Group(page, "Dövüş ve iksir", "sword", 0);
        KeyRow(fight, "Saldırı", "", () => k.Attack, v => k.Attack = v);
        KeyRow(fight, "Eşya topla", "", () => k.Pickup, v => k.Pickup = v);
        KeyRow(fight, "HP iksiri", "", () => k.HpPotion, v => k.HpPotion = v);
        KeyRow(fight, "MP iksiri", "", () => k.MpPotion, v => k.MpPotion = v);
        var windows = Group(page, "Kamera ve pencereler", "eye", 0);
        KeyRow(windows, "Kamera yukarı", "", () => k.CameraTop, v => k.CameraTop = v);
        KeyRow(windows, "Uzaklaştır", "", () => k.ZoomOut, v => k.ZoomOut = v);
        KeyRow(windows, "Envanter", "", () => k.Inventory, v => k.Inventory = v);
        KeyRow(windows, "Pencere kapat", "", () => k.CloseWindow, v => k.CloseWindow = v);
        var walk = Group(page, "Yürüme", "walk", 1);
        KeyRow(walk, "İleri", "", () => k.MoveForward, v => k.MoveForward = v);
        KeyRow(walk, "Geri", "", () => k.MoveBack, v => k.MoveBack = v);
        KeyRow(walk, "Sol", "", () => k.MoveLeft, v => k.MoveLeft = v);
        KeyRow(walk, "Sağ", "", () => k.MoveRight, v => k.MoveRight = v);

        var way = Group(page, "Tuşlar nasıl gönderilsin", "key", 1);
        OnOff(way, "USB kartla", "RP2040 kart takılı, oyun önde olmalı.", () => _profile.UsbBoardKeys, value =>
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
        }, "İlk seferde: karttaki BOOT düğmesine basılı tutarak kartı tak, sonra \"Kartı programla\"ya bas. Sonraki açılışlarda kart kendiliğinden bulunur.");
        Button flash = null!;
        flash = Buttons(way, "", "", 0, ("⚡  Kartı programla", false, async () =>
        {
            flash.Enabled = false;
            try { WriteLog(await Task.Run(BoardFlasher.Flash)); }
            finally { flash.Enabled = true; }
        }), ("🔌  Kartı dene", false, TestBoard))[0];
        OnOff(way, "Interception sürücüsüyle", "Sürücü kurulu, oyun önde olmalı.", () => _profile.InterceptionKeys, value =>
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
        }, "x64 interception.dll dosyasını EXE yanına koyup PARDUS'u yeniden aç.");
        OnOff(way, "Çalışan oyunu önde tut", "USB kart / Interception kullanılırken.", () => _profile.KeepInterceptionFocus, value => _profile.KeepInterceptionFocus = value);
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
            // The port busy, refused, pulled out meanwhile: told; an error here (async void) would close PARDUS.
            catch (Exception ex) { Background.Quiet("USB kart denemesi", ex); return "⚠ USB kart açılamadı: " + ex.Message; }
        });
        WriteLog(told);
    }

    /// <summary>Gelişmiş: reports, this computer, the settings folder, updates.</summary>
    [MemberNotNull(nameof(_dryRun), nameof(_calibrationState), nameof(_technical), nameof(_calibrationHint), nameof(_record), nameof(_replay))]
    private void BuildAdvancedPage(Panel page)
    {
        BuildProfileSettings(page);
        BuildPoolSettings(page);
        var tools = Group(page, "Araçlar", "grid", 1);
        Buttons(tools, "", "", 0, ("🖥  Bilgisayar", false, OpenMachineWindow), ("📁  Ayar klasörü", false, OpenProfileFolder));
        var technical = Group(page, "Teknik", "cog", 1);
        _dryRun = new Toggle { Checked = false, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9f) };
        technical.Add(new() { Title = "Kuru çalışma", Note = "Bot düşünür ama hiçbir tuşa basmaz.", Controls = [_dryRun], Width = 30, Tall = 22 });
        _record = Theme.Button(technical, "⏺  Kaydet", Rectangle.Empty, Theme.Secondary, Theme.SecondaryHover);
        _record.Click += (_, _) => ToggleRecording();
        technical.Add(new() { Title = "Oyun kaydı", Note = "Sorun incelemek için.", Controls = [_record], Width = 150, Tall = 30 });
        _calibrationState = Live(technical, "", 1);
        _calibrationHint = Live(technical, "", 2);
        _technical = Live(technical, "", 1);
        _replay = Theme.Button(page, "▶  Kaydı oynat", new Rectangle(0, 0, 142, 30), Theme.Secondary, Theme.SecondaryHover);
        _replay.Click += async (_, _) => await ReplayAsync();
        _replay.Visible = false; // a developer tool
    }

    /// <summary>Pencere · Açılış: the window layout for one game on the computer; starting with Windows.</summary>
    private void BuildWindowPage(Panel page)
    {
        var layout = Group(page, "Pencere düzeni", "layers", 0);
        OnOff(layout, "Tek oyun düzeni", "Oyun sol üstte, PARDUS ve yan panel yanında.", () => _profile.SingleGame, v => _profile.SingleGame = v,
            "Bu bilgisayarda tek oyun açıkken oyun seçtiğin boyutta sol üst köşeye yerleşir, PARDUS sağında durur; yan panel de oyunun yanına gelir. " +
            "Birden fazla oyun açılırsa eski ızgara düzeni kullanılır. Oyunu oyunun ayarlarından pencere (başlıklı) modunda aç.");
        // First: automatic (each computer the biggest its screen holds). A size no longer in the list shows as automatic.
        (int W, int H)[] sizes = [(1024, 576), (1280, 720), (1366, 768), (1600, 900), (1920, 1080)];
        Choice(layout, "Oyunun boyutu", "", ["Otomatik (ekrana göre)", .. sizes.Select(z => $"{z.W} × {z.H}")],
            () => _profile.SingleGameWidth <= 0 ? 0 : Array.FindIndex(sizes, z => z.W == _profile.SingleGameWidth && z.H == _profile.SingleGameHeight) + 1,
            v => (_profile.SingleGameWidth, _profile.SingleGameHeight) = v == 0 ? (0, 0) : sizes[v - 1], when: () => _profile.SingleGame);
        Buttons(layout, "Pencereleri yerleştir", "", 172, ("⤢  Şimdi yerleştir", false, ArrangeAll));
        var look = Group(page, "Görünüm", "spark", 0);
        var colours = new AccentPicker { Font = new Font("Segoe UI", 9f) };
        colours.Picked += name => { Accent.Use(name); _profile.AccentColor = name; SaveProfile(); };
        look.Add(new() { Title = "Renk", Note = "Düğmeler, başlıklar ve yan panel.", Controls = [colours], Width = 206, Tall = 34,
            Help = "Seçtiğin renk hemen bütün pencerelere uygulanır; yalnız bu bilgisayar için. Durum renkleri (yeşil iyi, turuncu uyarı, kırmızı sorun) değişmez." });
        var start = Group(page, "Bilgisayar açılınca", "play", 1);
        OnOff(start, "PARDUS kendisi başlasın", "Son karakterle kaldığı yerden devam eder.", () => _profile.AutoStart, v =>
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
        Live(start, "", 6, "Windows'a giriş yapılınca PARDUS yönetici olarak açılır, oyunu başlatıcıdan açar, oyunun kayıtlı bilgileriyle giriş yapar " +
            "(şifreye dokunmaz) ve son karakterle devam eder.\n\nBilgisayar kendi başına açılacaksa Windows'un kendiliğinden oturum açması gerekir " +
            "(bunu Windows ayarlarından sen açmalısın).");
    }
}
