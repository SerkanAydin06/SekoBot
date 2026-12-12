using System.Drawing.Imaging;
using SekoBot.Capture;
using SekoBot.Vision;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The little map (where the character is, the mobs on it) and the skill bar, from real screen pieces.</summary>
public class ScreenMapSkillTests
{
    private const int W = 1558, H = 1000;

    private static Frame Screen(params (string File, int X, int Y)[] pieces)
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(40, 70, 30));
            foreach (var (file, x, y) in pieces)
            {
                using var piece = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Ekran", file));
                g.DrawImageUnscaled(piece, x, y);
            }
        }
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[W * H * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        return Frame.FromArray(W, H, bytes);
    }

    [Fact]
    public void The_little_maps_ground_slides_the_other_way_the_character_walked()
    {
        // Seen in the game: the character walked 77 east, 290 south (units; ~1 and ~4.4 of the little map's pixels).
        using var before = Screen(("kucuk-harita-1.png", W - 300, 0));
        using var after = Screen(("kucuk-harita-2.png", W - 300, 0));
        var a = ScreenMinimap.Read(before)!;
        var b = ScreenMinimap.Read(after)!;
        var (dx, dy, alike) = ScreenMinimap.Slide(a, b, MinimapTracker.MostSlide);
        Assert.Equal((-1, -5), (dx, dy));
        Assert.True(alike > 0.95);
        var tracker = new MinimapTracker();
        tracker.Feed(a);
        tracker.Feed(b);
        Assert.True(tracker.Known);
        Assert.Equal((1, 5), (tracker.X, tracker.Y));
        // Back where it started: the first mark found, the place as at the start.
        tracker.Feed(a);
        Assert.Equal((0, 0), (tracker.X, tracker.Y));
    }

    [Fact]
    public void A_place_far_from_the_start_is_kept_by_summing_the_slides()
    {
        // A made-up ground (smooth hills of light) looked at from places further and further east.
        var tracker = new MinimapTracker();
        for (int step = 0; step <= 30; step++)
            tracker.Feed(Ground(step * 4, step * 2));
        Assert.True(tracker.Known);
        Assert.InRange(tracker.X, 118, 122);
        Assert.InRange(tracker.Y, 58, 62);
        // Walked back to the start: as at the start (the first mark found again).
        for (int step = 29; step >= 0; step--)
            tracker.Feed(Ground(step * 4, step * 2));
        Assert.Equal((0, 0), (tracker.X, tracker.Y));
    }

    [Fact]
    public void The_area_is_known_only_by_its_own_marks_not_by_a_copy_kept_far_off()
    {
        // 2026-12-13: the place gone wrong on a trip, the area's ground kept again ~240 px off; from the town the area
        // was "found" where it wasn't. Only the marks round the middle are matched.
        var here = Ground(0, 0);
        List<(ScreenMinimap.Disk Disk, int X, int Y)> marks = [(here, 0, 0), (Ground(8, 4), 8, 4), (here, -60, 230)];
        var near = MinimapTracker.Round(marks, new Point(0, 0), 61);
        Assert.Equal(2, near.Count);
        var tracker = new MinimapTracker();
        Assert.True(tracker.Recognize(here, near));
        Assert.Equal((0, 0), (tracker.X, tracker.Y));
        Assert.DoesNotContain(tracker.Marks, m => m.Y == 230);
    }

    [Fact]
    public void The_farm_area_is_kept_in_a_file_and_known_again()
    {
        var tracker = new MinimapTracker();
        for (int step = 0; step <= 20; step++)
            tracker.Feed(Ground(step * 4, step * 2));
        string path = Path.Combine(Path.GetTempPath(), $"alan-{Guid.NewGuid():N}.bin");
        try
        {
            new VisionAreaFile(new Point(0, 0), [.. tracker.Marks], [new Point(40, 20)]).Save(path);
            var kept = VisionAreaFile.Load(path)!;
            Assert.Equal([new Point(40, 20)], kept.Bad);
            Assert.Equal(tracker.Marks.Count, kept.Marks.Count);
            // Started again somewhere in it: the place is that area's.
            var again = new MinimapTracker();
            Assert.True(again.Recognize(Ground(50, 27), kept.Marks));
            Assert.InRange(again.X, 49, 51);
            Assert.InRange(again.Y, 26, 28);
            // Somewhere else (another ground): not known.
            Assert.False(new MinimapTracker().Recognize(Ground(30, 10, other: true), kept.Marks));
        }
        finally { File.Delete(path); }
    }

    /// <summary>The little map's disk as seen from (x, y) of a made-up ground.</summary>
    private static ScreenMinimap.Disk Ground(int x, int y, bool other = false)
    {
        const int r = 87, size = 2 * r + 1;
        var light = new float[size * size];
        for (int j = 0; j < size; j++)
            for (int i = 0; i < size; i++)
            {
                int dx = i - r, dy = j - r;
                double d = Math.Sqrt(dx * dx + dy * dy);
                double gx = x + dx, gy = y + dy;
                light[j * size + i] = d > r * 0.85 || d < r * 0.14 ? float.NaN
                    : other ? (float)(100 + 35 * Math.Cos(gx / 6.0 + gy / 17.0) + 30 * Math.Sin(gy / 8.0) * Math.Sin(gx / 15.0))
                    : (float)(100 + 40 * Math.Sin(gx / 9.0) * Math.Cos(gy / 13.0) + 25 * Math.Sin((gx + 2 * gy) / 21.0) + 15 * Math.Cos(gx / 5.0 - gy / 7.0));
            }
        return new ScreenMinimap.Disk(light, size, 1);
    }

    [Fact]
    public void The_skill_slots_show_which_are_filled_and_which_wait()
    {
        using var ready = Screen(("beceri-hazir.png", 800, 950), ("buff-satiri.png", 0, 0));
        using var waiting = Screen(("beceri-bekliyor.png", 800, 950));
        var r = ScreenSkills.Read(ready)!;
        var w = ScreenSkills.Read(waiting)!;
        // F1, F2 have skills; F3–F5 are empty.
        Assert.Equal([true, true, false, false, false], r.Select(s => s.Filled));
        Assert.Equal([true, true, false, false, false], w.Select(s => s.Filled));
        // F1 used a moment ago: its picture dark (well under its light when it can be used).
        Assert.True(w[0].Light < r[0].Light * 0.5);
        Assert.True(w[1].Light > r[1].Light * 0.9);
        // F1's buff is on (its picture at the top left); F2's isn't (an attack skill).
        Assert.True(ScreenSkills.InBuffRow(ready, r[0].Icon) > 0.8);
        Assert.True(ScreenSkills.InBuffRow(ready, r[1].Icon) < 0.6);
    }
}
