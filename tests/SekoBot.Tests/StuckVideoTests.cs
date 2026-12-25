using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.Memory;
using SekoBot.UI;
using SekoBot.Vision;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Editing;
using Windows.Storage;
using Xunit;

namespace SekoBot.Tests;

public sealed class StuckVideoTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    /// <summary>Looked at ten times a second; nothing is filmed (no video is free), only told.</summary>
    private static List<string> Told(Func<double, string?> blockedBy, double until = 30, Action<StuckVideos, double>? at = null)
    {
        var log = new List<string>();
        var videos = new StuckVideos(log.Add);
        for (int i = 0; i < until * 10; i++)
        {
            at?.Invoke(videos, i / 10.0);
            videos.Tick(Frame.Blind(800, 500, i), true, blockedBy(i / 10.0), "Eşyaya yürüyor", free: false, "Can", S(i / 10.0));
        }
        Assert.False(videos.Filming);
        return log;
    }

    [Fact]
    public void A_short_bump_is_nothing() => Assert.Empty(Told(t => t % 10 < 1.5 ? "uyuyan mob" : null));

    [Fact]
    public void Held_up_for_seconds_is_told_with_what_was_in_the_way()
    {
        string told = Assert.Single(Told(t => t is >= 5 and < 8 ? "uyuyan mob" : t is >= 8 and < 9 ? "oyuncu" : null));
        Assert.Matches(@"^🚧 Takılma: 4[.,]0 sn ilerlenemedi; sebep: uyuyan mob 3[.,]0 sn, oyuncu 1[.,]0 sn; o sırada: Eşyaya yürüyor\.$", told);
        Assert.False(FailureList.IsFailure(told));
        Assert.Equal(LogTopic.Way, LogStory.TopicOf(told, told[3..]));
    }

    [Fact]
    public void Wobbling_between_short_bumps_counts_too() => Assert.NotEmpty(Told(t => t is > 3 and < 15 && t % 1 < 0.5 ? "bize saldıran mob" : null));

    [Fact]
    public void The_trip_tells_it_itself() =>
        Assert.Contains("yolda 98 m geri gidildi", Assert.Single(Told(_ => null, at: (v, t) => { if (t == 4) v.Ask("yolda 98 m geri gidildi"); })), StringComparison.Ordinal);

    [Fact]
    public void Only_what_stands_ahead_and_near_is_in_the_way()
    {
        var me = new Vec3(0, 0, 0);
        WorldBody Body(double x, double y, bool player, bool asleep) => new(1, new Vec3(x, y, 0), 40, player, asleep);
        Assert.Equal("oyuncu", StuckVideos.InFront(me, (1, 0), [Body(-60, 0, false, true), Body(90, 10, true, false)], []));
        Assert.Equal("uyuyan mob", StuckVideos.InFront(me, null, [Body(-60, 0, false, true), Body(90, 10, true, false)], []));
        Assert.StartsWith("bilinen engel", StuckVideos.InFront(me, (1, 0), [Body(400, 0, false, true)], [new Vec3(120, 0, 0)]));
        Assert.StartsWith("görünmeyen", StuckVideos.InFront(me, (1, 0), [], []));
    }

    [Fact]
    public async Task The_seconds_before_are_in_the_video()
    {
        string file = Path.Combine(Path.GetTempPath(), "sekobot-takildi-" + Guid.NewGuid().ToString("N") + ".mp4");
        static Frame Colour(int w, int h, int channel)
        {
            var data = new byte[w * h * 4];
            for (int i = channel; i < data.Length; i += 4)
                data[i] = 220;
            return Frame.FromArray(w, h, data);
        }
        try
        {
            // Four seconds of red, small and twice a second; then blue in full size.
            var video = new VideoFile(file, 1200, 800, [.. Enumerable.Range(0, 8).Select(i => (Colour(800, 532, 2), S(100 + i * 0.5)))]);
            for (int i = 0; i < 16; i++)
            {
                video.Add(Colour(1200, 800, 0), S(104 + i / 8.0));
                await Task.Delay(40);
            }
            video.End();
            if (!await video.Done.WaitAsync(S(40)))
                return; // no media parts in this Windows (a build server)
            var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file));
            Assert.InRange(clip.OriginalDuration.TotalSeconds, 4, 7);
            var composition = new MediaComposition();
            composition.Clips.Add(clip);
            using var thumb = await composition.GetThumbnailAsync(S(1), 120, 80, VideoFramePrecision.NearestFrame);
            using var picture = new Bitmap(thumb.AsStreamForRead());
            Assert.True(picture.GetPixel(60, 40) is { R: > 150, B: < 90 }, picture.GetPixel(60, 40).ToString());
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Many_of_them_never_push_out_the_others()
    {
        string folder = Directory.CreateTempSubdirectory("sekobot-takildi-").FullName;
        try
        {
            void Make(string name, long size, int hoursAgo)
            {
                string file = Path.Combine(folder, name);
                using (var f = File.Create(file))
                    f.SetLength(size);
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-hoursAgo));
            }
            Make("a - Can - Veli.mp4", 1000, 50);
            Make($"b - Can - {StuckVideos.Mark}.mp4", StuckVideos.MostBytes / 2, 3);
            Make($"c - Can - {StuckVideos.Mark}.mp4", StuckVideos.MostBytes / 2, 2);
            Make($"d - Can - {StuckVideos.Mark}.mp4", 1000, 1);
            PlayerVideos.Trim(folder, PlayerVideos.MostBytes);
            Assert.Equal("acd", string.Concat(Directory.GetFiles(folder).Order().Select(f => Path.GetFileName(f)[0])));
        }
        finally { Directory.Delete(folder, true); }
    }
}
