using System.Text.Json;
using System.Text.Json.Nodes;

namespace SekoBot.Config;

/// <summary>
/// Changes to the item lists the user asked for in chat, put into the settings files once, before they are read (the
/// running PARDUS keeps its settings in hand and writes them back, so the files aren't changed under it). Each change
/// is done once: its name is kept in "duzeltmeler.txt".
/// </summary>
internal static class ListFixes
{
    internal sealed record Fix(string Id, string[] Stay, string[] Throw);

    internal static readonly Fix[] All =
    [
        // 2026-12-09: the treasure boxes picked and kept, never sold; the hair dyes and arrows never picked.
        new("2026-12-09-sandik-boya-ok",
            ["Define Sandığı", "Gümüş Define Sandığı", "Altın Define Sandığı"],
            ["Beyaz Saç Boyası", "Kahverengi Saç Boyası", "Kırmızı Saç Boyası", "Sarı Saç Boyası", "Siyah Saç Boyası",
             "Saç Boyası Temizleyici", "Saç Boyası(Beyaz)", "Saç Boyası(Kahverengi)", "Saç Boyası(Kırmızı)", "Saç Boyası(Sarışın)",
             "Saç Boyası(Siyah)", "Ateşli Ok", "Bambu Ok", "Buzdan Ok", "Demir Ok", "Gümüş Ok", "Lanetli Ok", "Tahta Ok", "Taş Ok",
             "Zehirli Ok", "Çelik Ok"]),
        // 2026-12-09: the ones the user didn't know picked and kept, to be seen ("alınsın tutulsun satılmasın göreyim").
        new("2026-12-09-bilinmeyenler-tut",
            ["YeşimTaşı", "Gümüş", "Bakır", "Altın", "Abanoz", "Safir", "Görev Kitabı(Kolay)", "Kırmızı Ot", "Kırmızı Tarak", "Güç Sandığı",
             "Gül", "Zen Fasulye"],
            []),
        // 2026-12-10: the quest books are junk to the user ("Görev kitabı çöp item alınmayacak"): never picked.
        new("2026-12-10-gorev-kitabi-at", [], ["Görev Kitabı(Kolay)", "Görev Kitabı(Orta)", "Görev Kitabı(Zor)", "Görev Kitabı"]),
    ];

    private const string Stay = "VisionStayItems", Sell = "VisionSellItems", Throw = "VisionThrowItems";

    /// <summary>The fixes not done yet put into the settings file and every character's own file in the folder.</summary>
    public static void Apply(string folder)
    {
        try
        {
            string done = Path.Combine(folder, "duzeltmeler.txt");
            var made = File.Exists(done) ? File.ReadAllLines(done).ToHashSet() : [];
            var todo = All.Where(f => !made.Contains(f.Id)).ToList();
            if (todo.Count == 0)
                return;
            var files = new List<string> { Path.Combine(folder, "profile.json") };
            string characters = Path.Combine(folder, "karakterler");
            if (System.IO.Directory.Exists(characters))
                files.AddRange(System.IO.Directory.GetFiles(characters, "*.json"));
            foreach (var file in files.Where(File.Exists))
                if (Changed(File.ReadAllText(file), todo) is { } json)
                    Trouble.WriteSafely(file, json);
            File.AppendAllLines(done, todo.Select(f => f.Id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Trouble.Tell("Eşya listesi düzeltmesi yapılamadı", e);
        }
    }

    /// <summary>A change to this computer's settings only, left in this file: which settings files, what is taken out of
    /// their lists and what is set. Put in once, at the start, then the file is renamed.</summary>
    internal const string OrderFile = "ayar-degisikligi.json";

    public static void ApplyOrder(string folder)
    {
        string order = Path.Combine(folder, OrderFile);
        try
        {
            if (!File.Exists(order))
                return;
            if (JsonNode.Parse(File.ReadAllText(order)) is JsonObject what && what["Files"] is JsonArray files)
                foreach (var name in files.Select(n => n!.GetValue<string>()))
                {
                    string file = Path.GetFullPath(Path.Combine(folder, name));
                    if (file.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(file))
                    {
                        File.Copy(file, file + ".onceki", true);
                        Trouble.WriteSafely(file, Ordered(File.ReadAllText(file), what));
                    }
                }
            File.Move(order, order + ".yapildi", true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Trouble.Tell("Ayar değişikliği yapılamadı", e);
        }
    }

    /// <summary>The settings with "Remove" (list → numbers taken out) and "Set" (setting → its new value) done.</summary>
    internal static string Ordered(string json, JsonObject what)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        foreach (var (key, gone) in what["Remove"] as JsonObject ?? [])
            if (root[key] is JsonArray list && gone is JsonArray numbers)
            {
                var take = numbers.Select(n => n!.GetValue<int>()).ToHashSet();
                foreach (var node in list.Where(n => take.Contains(n!.GetValue<int>())).ToList())
                    list.Remove(node);
            }
        foreach (var (key, value) in what["Set"] as JsonObject ?? [])
            root[key] = value?.DeepClone();
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>The settings with the fixes made (null: nothing to change, no item lists in it).</summary>
    internal static string? Changed(string json, IEnumerable<Fix> fixes)
    {
        if (JsonNode.Parse(json) is not JsonObject root || root[Stay] is not JsonArray)
            return null;
        JsonArray List(string key) => root[key] as JsonArray ?? (JsonArray)(root[key] = new JsonArray());
        static string Plain(string s) => s.Trim().ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
        void Put(string name, string to)
        {
            foreach (var key in new[] { Stay, Sell, Throw })
            {
                var list = List(key);
                var same = list.Where(n => n?.GetValue<string>() is string v && Plain(v) == Plain(name)).ToList();
                if (key == to && same.Count > 0)
                    continue;
                foreach (var node in same)
                    list.Remove(node);
                if (key == to)
                    list.Add(name);
            }
        }
        foreach (var fix in fixes)
        {
            foreach (var name in fix.Stay)
                Put(name, Stay);
            foreach (var name in fix.Throw)
                Put(name, Throw);
        }
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}
