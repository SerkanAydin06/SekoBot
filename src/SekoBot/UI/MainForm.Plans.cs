using SekoBot.Bot;
using SekoBot.Update;

namespace SekoBot.UI;

/// <summary>The plans (<see cref="Plans"/>) done when their time comes, on the computer that keeps the bots' logs.</summary>
internal sealed partial class MainForm
{
    private DateTime _plansLookedAt;

    private void PlansTick()
    {
        if (DateTime.UtcNow - _plansLookedAt < TimeSpan.FromSeconds(10) || !Instance.IsFirst || !AllLogs.Listening || _updating)
            return;
        _plansLookedAt = DateTime.UtcNow;
        if (!File.Exists(Plans.File) || Plans.Load() is not { } plans || !plans.Any(p => Plans.Came(p, DateTime.Now) != null))
            return;
        List<Plan> todo = [], missed = [];
        // Not written: not done either, or it would be done again every ten seconds.
        if (!Plans.Change(all => (todo, missed) = Plans.Take(all, DateTime.Now)))
            return;
        foreach (var p in missed)
            Background.Forget(TellPlanAsync($"⚠ Plan atlandı, PARDUS o saatte kapalıydı: {Plans.Words(p)}"), "Planlar");
        foreach (var p in todo)
            Background.Forget(DoPlanAsync(p), "Planlar");
    }

    private async Task DoPlanAsync(Plan plan)
    {
        WriteLog($"🗓 Planın saati geldi: {Plans.Words(plan)}");
        string text;
        try { text = await PlanWorkAsync(plan); }
        catch (Exception ex)
        {
            Background.Fault("Plan", ex);
            text = "⚠ Yapılamadı: " + ex.Message;
        }
        Plans.Change(all =>
        {
            if (all.Find(p => p.Id == plan.Id) is { } kept)
                kept.Result = $"{DateTime.Now:d MMM HH:mm} · {text.ReplaceLineEndings(" ")}";
        });
        await TellPlanAsync($"🗓 {Plans.Words(plan)}\n{text}");
    }

    private async Task<string> PlanWorkAsync(Plan plan)
    {
        if (plan.Machine)
        {
            if (!Native.Machines.Here)
                return "⚠ Bu bilgisayarda sanal makine yok.";
            bool open = plan.What == "makineac";
            var rows = MachineCare.Meant(plan.Who, await Care.LookAsync());
            if (rows.Count == 0)
                return "⚠ Makine bulunamadı.";
            rows = [.. rows.Where(r => r.Machine.On != open)];
            if (rows.Count == 0)
                return open ? "Zaten açık." : "Zaten kapalı.";
            var told = new List<string>();
            if (open)
                foreach (var r in rows) // one after the other: each start is heavy on the disk
                    told.Add(await Care.OpenAsync(r.Machine));
            else
                told.AddRange((await Task.WhenAll(rows.Select(r => Care.CloseAsync(r, cut: true)))).Select(t => t.Text));
            return string.Join("\n", told);
        }
        var bots = (await Task.Run(HubBots)).Where(b => b.Age <= TelegramHub.Late && (plan.Who == Plans.All || b.Name.Equals(plan.Who, StringComparison.OrdinalIgnoreCase))).ToList();
        if (bots.Count == 0)
            return plan.Who == Plans.All ? "⚠ Haber veren bot yok." : "⚠ Bottan haber yok; makinesi kapalı olabilir.";
        var answers = await Task.WhenAll(bots.Select(async b => (b.Name, (await HubOrderAsync(b.Name, plan.What, _engine?.CharacterName ?? "")).Text)));
        return string.Join("\n", answers.Select(a => $"{a.Name}: {a.Text}"));
    }

    private async Task TellPlanAsync(string text)
    {
        WriteLog(text.ReplaceLineEndings(" "));
        if (_profile is { TelegramEnabled: true, TelegramToken.Length: > 0, TelegramChatId.Length: > 0 }
            && await TelegramNotifier.SendSurelyAsync(_profile.TelegramToken, _profile.TelegramChatId, text) is string error)
            WriteLog(error);
    }

    /// <summary>"/planlar", "/plan 09:00 …", "/plansil [no]".</summary>
    private async Task<(string Text, TelegramButton[][]? Buttons)> TelegramPlansAsync(string command, string words)
    {
        string said = "";
        if (command == "plansil")
        {
            bool gone = false;
            Plans.Change(all => gone = all.RemoveAll(p => p.Id == words.Trim()) > 0);
            said = gone ? "🗑 Plan silindi.\n\n" : "Plan bulunamadı.\n\n";
        }
        else if (command == "plan" && words.Trim().Length > 0)
        {
            var (bots, machines) = (await Task.Run(HubBots), Native.Machines.Here ? await Care.LookAsync() : []);
            var (plan, wrong) = Plans.Parse(words, bots.ConvertAll(b => b.Name), machines.ConvertAll(r => r.Machine.Name), DateTime.Now);
            if (plan == null)
                return (wrong, null);
            bool full = false;
            if (!Plans.Change(all => { full = all.Count >= Plans.Most; if (!full) all.Add(plan); }) || full)
                return (full ? "Çok fazla plan var; önce birini sil." : "⚠ Plan kaydedilemedi; biraz sonra yeniden dene.", null);
            WriteLog($"🗓 Telegram'dan plan eklendi: {Plans.Words(plan)}");
            said = $"✅ Plan eklendi: {Plans.Words(plan)}" + (plan.What == "makinekapat" ? "\nWindows normal kapanır; kapanmazsa gücü kesilir." : "") + "\n\n";
        }
        return PlansText.List(Plans.Load() ?? [], said, DateTime.Now);
    }
}

internal static class PlansText
{
    internal static (string Text, TelegramButton[][]? Buttons) List(IReadOnlyList<Plan> plans, string said, DateTime now)
    {
        if (plans.Count == 0)
            return (said + "🗓 Plan yok.\nEklemek için: /plan 09:00 her gün makine kapat hepsi", null);
        return (said + "🗓 Planlar\n" + string.Join("\n", plans.Select((p, i) => $"{i + 1}. {(p.On ? "🟢" : "⚪")} {Plans.Words(p)}{(Plans.Next(p, now) is { } next ? $" · {When(next, now)}" : "")}")),
            [.. plans.Take(20).Select((p, i) => new TelegramButton($"🗑 {i + 1}", "plansil " + p.Id)).Chunk(5), [new("🔄 Yenile", "planlar")]]);
    }

    internal static string When(DateTime at, DateTime now)
    {
        var left = at - now;
        return left < TimeSpan.FromMinutes(1) ? "birazdan" : left < TimeSpan.FromHours(1) ? $"{(int)Math.Ceiling(left.TotalMinutes)} dk sonra" : left < TimeSpan.FromHours(24) ? $"{(int)left.TotalHours} sa {left.Minutes} dk sonra"
            : at.ToString("dddd HH:mm", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
    }
}
