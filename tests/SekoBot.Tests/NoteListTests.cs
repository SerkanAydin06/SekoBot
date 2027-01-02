using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using SekoBot.UI;
using Xunit;

namespace SekoBot.Tests;

public class NoteListTests
{
    private const BindingFlags Inner = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>2027-01-02: 12 failures take 710 pixels, the panel beside a small game window has 648: the last weren't shown.</summary>
    [Fact]
    public void Failures_that_do_not_fit_are_scrolled_to()
    {
        Exception? bad = null;
        var thread = new Thread(() => { try { Scroll(); } catch (Exception ex) { bad = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(bad);
    }

    private static void Scroll()
    {
        var t = new DateTime(2027, 1, 2, 9, 0, 0);
        var now = new SidePanel.Summary("", default, []) { Failures = [.. Enumerable.Range(0, 20).Select(i => new FailureList.Entry(t, t.AddMinutes(-i), $"Olmadı {i}", 1))] };
        using var map = new Panel();
        using var panel = new SidePanel(() => new MiniInfo("", "", Color.White, null, null, "", "", true, null), () => now, () => [], map,
            () => { }, () => { }, () => { }, () => { }, () => { }, () => { }) { Size = new Size(360, 648) };
        typeof(SidePanel).GetField("_now", Inner)!.SetValue(panel, now);
        typeof(SidePanel).GetField("_notesOpen", Inner)!.SetValue(panel, true);
        using var picture = new Bitmap(360, 648);
        using var g = Graphics.FromImage(picture);
        float Draw(int wheel)
        {
            for (int i = 0; i < Math.Abs(wheel); i++)
                typeof(SidePanel).GetMethod("OnMouseWheel", Inner)!.Invoke(panel, [new MouseEventArgs(MouseButtons.None, 0, 50, 200, Math.Sign(wheel) * 120)]);
            typeof(SidePanel).GetMethod("DrawNotes", Inner)!.Invoke(panel, [g, 60f]);
            return (float)typeof(SidePanel).GetField("_noteScroll", Inner)!.GetValue(panel)!;
        }
        Assert.Equal(0, Draw(0));
        float some = Draw(-1), end = Draw(-100);
        Assert.InRange(some, 1, end - 1);
        Assert.Equal(end, Draw(-1)); // not past the last one
        Assert.Equal(0, Draw(100));
    }
}
