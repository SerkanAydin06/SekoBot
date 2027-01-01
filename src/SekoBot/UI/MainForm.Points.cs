using SekoBot.Bot;
using SekoBot.Memory;

namespace SekoBot.UI;

/// <summary>The settings for spending stat and skill points: on / off and the order, for each.</summary>
internal sealed partial class MainForm
{
    private const string NoSkill = "Yok";
    private SettingCard _pointsCard = null!;

    private void PointRows(Panel page)
    {
        var card = _pointsCard = Group(page, "Puanlar", "bolt", 1);
        OnOff(card, "Statü puanlarını dağıt", "1. sıradaki dolunca 2.'ye, o da dolunca 3.'ye geçer.", () => _profile.SpendStats, v => _profile.SpendStats = v,
            "Otomatik: karakterin şimdiye kadar açık farkla en çok puan verilen statüsü. Belli değilse puan verilmez, günlüğe yazılır. Verilen puan geri alınamaz.");
        card.Add(new() { When = () => _profile.SpendStats, Controls =
        [
            StatBox("1. statü", "1: Otomatik", () => _profile.StatFirst, v => _profile.StatFirst = v),
            StatBox("2. statü", "2: Yok", () => _profile.StatSecond, v => _profile.StatSecond = v),
            StatBox("3. statü", "3: Yok", () => _profile.StatThird, v => _profile.StatThird = v),
        ] });
        OnOff(card, "Beceri puanlarını dağıt", "Aynı sırayla; karakterde olmayan beceri atlanır.", () => _profile.SpendSkills, v => _profile.SpendSkills = v,
            "Liste, bot oyunu okuyunca karakterin becerileriyle dolar. Verilen puan geri alınamaz.");
        card.Add(new() { When = () => _profile.SpendSkills, Controls =
        [
            SkillBox(1, () => _profile.SkillFirst, v => _profile.SkillFirst = v),
            SkillBox(2, () => _profile.SkillSecond, v => _profile.SkillSecond = v),
            SkillBox(3, () => _profile.SkillThird, v => _profile.SkillThird = v),
        ] });
    }

    private ComboBox StatBox(string name, string none, Func<int> value, Action<int> apply)
    {
        string place = none[..3];
        var box = NewList([none, .. Enum.GetValues<StatKind>().Where(k => k != StatKind.None).Select(k => place + PointPlan.Name(k))]);
        box.AccessibleName = name;
        int Now() => Math.Clamp(value(), 0, box.Items.Count - 1);
        box.SelectedIndex = Now();
        box.SelectedIndexChanged += (_, _) => { if (_reloading) return; apply(box.SelectedIndex); SaveProfile(); };
        _reloads.Add(() => box.SelectedIndex = Now());
        return box;
    }

    /// <summary>The character's skills by name, read when the list is opened; the one chosen stays in it.</summary>
    private ComboBox SkillBox(int place, Func<string> value, Action<string> apply)
    {
        var box = NewList();
        string before = place + ": ";
        string Named(int i) => ((string)box.Items[i]!)[before.Length..];
        box.AccessibleName = place + ". beceri";
        bool filling = false;
        void Fill()
        {
            filling = true;
            string now = value();
            box.BeginUpdate();
            box.Items.Clear();
            box.Items.Add(before + NoSkill);
            foreach (string skill in _engine?.SkillChoices ?? [])
                box.Items.Add(before + skill);
            int at = now.Length == 0 ? 0 : Enumerable.Range(1, box.Items.Count - 1).FirstOrDefault(i => PointPlan.SameSkill(Named(i), now), -1);
            box.SelectedIndex = at >= 0 ? at : box.Items.Add(before + now);
            box.EndUpdate();
            filling = false;
        }
        Fill();
        box.DropDown += (_, _) => Fill();
        box.SelectedIndexChanged += (_, _) =>
        {
            if (_reloading || filling) return;
            apply(box.SelectedIndex <= 0 ? "" : Named(box.SelectedIndex));
            SaveProfile();
        };
        _reloads.Add(Fill);
        return box;
    }
}
