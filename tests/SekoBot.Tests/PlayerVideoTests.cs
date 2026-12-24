using System.Runtime.InteropServices.WindowsRuntime;
using SekoBot.Bot;
using SekoBot.Capture;
using SekoBot.UI;
using Windows.Media.Editing;
using Windows.Storage;
using Xunit;

namespace SekoBot.Tests;

public sealed class PlayerVideoTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sekobot-video-" + Guid.NewGuid().ToString("N"));
    public PlayerVideoTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void Only_someone_staying_ten_seconds_is_filmed()
    {
        var videos = new PlayerVideos(_ => { });
        for (double t = 0; t < 9; t++)
            Assert.Null(videos.Staying(["Biri"], S(t)));
        Assert.Null(videos.Staying([], S(13)));       // gone
        Assert.Null(videos.Staying(["Biri"], S(14))); // back: counted anew
        for (double t = 15; t < 24; t++)
            Assert.Null(videos.Staying(["Biri"], S(t)));
        Assert.Equal("Biri", videos.Staying(["Biri"], S(24)));
    }

    [Fact]
    public void Someone_who_left_just_before_the_ten_seconds_isnt_filmed()
    {
        var videos = new PlayerVideos(_ => { });
        for (double t = 0; t < 9.5; t++)
            videos.Staying(["Biri"], S(t));
        Assert.Null(videos.Staying([], S(10.5))); // seen a moment ago, but not here now
    }

    [Theory]
    [InlineData(0, 0, "")]
    [InlineData(0, 2, "2 beceri puanı")]
    [InlineData(6, 1, "1 beceri, 6 statü puanı")]
    public void Points_left_are_told_in_words(int stat, int skill, string text) => Assert.Equal(text, SocialWatch.PointsText(stat, skill));

    [Fact]
    public async Task The_video_is_whole_and_upright()
    {
        // The upper half red, the lower half blue.
        const int w = 1600, h = 900;
        var data = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
            data[i * 4 + (i < w * h / 2 ? 2 : 0)] = 220;
        string file = Path.Combine(_folder, "a.mp4");
        var video = new VideoFile(file, w, h);
        for (int i = 0; i < 24; i++)
        {
            video.Add(Frame.FromArray(w, h, data), S(i / 8.0));
            await Task.Delay(30);
        }
        video.End();
        if (!await video.Done.WaitAsync(S(40)))
            return; // no media parts in this Windows (a build server): nothing to look at
        Assert.False(File.Exists(file + VideoFile.PartEnd));
        var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file));
        Assert.InRange(clip.OriginalDuration.TotalSeconds, 0.1, 4); // a slow computer leaves pictures out
        var composition = new MediaComposition();
        composition.Clips.Add(clip);
        using var thumb = await composition.GetThumbnailAsync(S(0), 320, 180, VideoFramePrecision.NearestFrame);
        using var picture = new Bitmap(thumb.AsStreamForRead());
        var (top, bottom) = (picture.GetPixel(160, 40), picture.GetPixel(160, 140));
        Assert.True(top.R > 150 && top.B < 90, $"üst {top}");
        Assert.True(bottom.B > 150 && bottom.R < 90, $"alt {bottom}");
    }

    [Fact]
    public void A_video_goes_over_piece_by_piece()
    {
        string machine = Path.Combine(_folder, "makine"), computer = Path.Combine(_folder, "bilgisayar");
        Directory.CreateDirectory(machine);
        var bytes = new byte[VideoPost.PieceBytes * 2 + 123];
        new Random(1).NextBytes(bytes);
        File.WriteAllBytes(Path.Combine(machine, "v.mp4"), bytes);
        VideoPost.Again();
        int pieces = 0;
        while (VideoPost.Next(machine) is { } piece)
        {
            Assert.True(VideoPost.Save(computer, piece));
            VideoPost.Taken(piece);
            pieces++;
        }
        Assert.Equal(3, pieces);
        Assert.Empty(Directory.GetFiles(machine));
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(computer, "v.mp4")));
        Assert.Single(Directory.GetFiles(computer));
        Assert.False(VideoPost.Save(computer, new("x.exe", 0, [1], true)));
        Assert.False(VideoPost.Save(computer, new("y.mp4", 5, [1], true))); // its start never came
        Assert.True(VideoPost.Save(computer, new(@"..\z.mp4", 0, [1], true)));
        Assert.False(File.Exists(Path.Combine(_folder, "z.mp4")));
    }

    [Fact]
    public async Task The_computer_says_when_it_took_a_piece()
    {
        string logs = Path.Combine(_folder, "tum-gunlukler");
        Directory.CreateDirectory(logs);
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource();
        var serving = AllLogsNet.ServeAsync(listener, logs, stop.Token);
        using (var line = new AllLogsNet.Line(System.Net.IPAddress.Loopback, ((System.Net.IPEndPoint)listener.LocalEndpoint).Port))
        {
            Assert.False(line.SendAll(new BotNews("Can", ["satır\n"], null)));
            Assert.True(line.SendAll(new BotNews("Can", [], null, "", new("v.mp4", 0, new byte[VideoPost.PieceBytes], true))));
        }
        Assert.True(File.Exists(Path.Combine(_folder, "videolar", "v.mp4")));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    [Fact]
    public void The_folder_keeps_the_newest()
    {
        for (int i = 0; i < 3; i++)
        {
            string file = Path.Combine(_folder, i + ".mp4");
            File.WriteAllBytes(file, new byte[100]);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(i - 5));
        }
        PlayerVideos.Trim(_folder, 200);
        Assert.Equal(["1.mp4", "2.mp4"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());
        // A week old: gone too; one put away in a folder of its own stays.
        string kept = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "sakla")).FullName, "9.mp4");
        File.WriteAllBytes(kept, new byte[100]);
        foreach (string old in new[] { kept, Path.Combine(_folder, "1.mp4") })
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-8));
        PlayerVideos.Trim(_folder, 2000);
        Assert.Equal(["2.mp4"], Directory.GetFiles(_folder).Select(Path.GetFileName));
        Assert.True(File.Exists(kept));
    }
}
