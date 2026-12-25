using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;

namespace SekoBot.Capture;

/// <summary>
/// The game's picture written into an mp4 (Windows' own H.264 encoder, in software: a machine in VMware has no other).
/// Few pictures a second, none wider than <see cref="MostWidth"/>: many bots run on one computer. A picture the encoder has no
/// time for is left out, the bot never waits. Written as ".part", named right only when it is whole.
/// </summary>
internal sealed class VideoFile
{
    public const int Fps = 8, MostWidth = 1280;
    private const uint Bitrate = 1_200_000;
    public const string PartEnd = ".part";

    private readonly Channel<(Frame Frame, TimeSpan At)> _frames = Channel.CreateBounded<(Frame, TimeSpan)>(
        new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    private readonly int _width, _height;
    private readonly Queue<(Frame Frame, TimeSpan At)> _before;
    private TimeSpan? _start, _last;

    /// <summary>Done when the file is whole; false: it couldn't be written (told through <c>Background.Quiet</c>).</summary>
    public Task<bool> Done { get; }
    public string Path { get; }

    /// <param name="before">Pictures from before the start (oldest first, any size of the same shape); the video disposes them.</param>
    public VideoFile(string path, int width, int height, IReadOnlyList<(Frame Frame, TimeSpan At)>? before = null)
    {
        _before = new(before ?? []);
        if (_before.TryPeek(out var first))
            _start = first.At;
        Path = path;
        (_width, _height) = SizeOf(width, height);
        Done = Task.Run(WriteAsync);
    }

    /// <summary>As wide as allowed, the same shape, both even (the encoder needs it).</summary>
    internal static (int Width, int Height) SizeOf(int width, int height)
    {
        double by = Math.Min(1.0, (double)MostWidth / width);
        return (Math.Max(2, (int)(width * by) / 2 * 2), Math.Max(2, (int)(height * by) / 2 * 2));
    }

    /// <summary>A picture due now is copied and handed over (the caller keeps its own).</summary>
    public void Add(Frame frame, TimeSpan now)
    {
        if (_last is { } last && now - last < TimeSpan.FromSeconds(0.9 / Fps) || Done.IsCompleted)
            return;
        _start ??= now;
        _last = now;
        var copy = frame.Clone();
        if (!_frames.Writer.TryWrite((copy, now - _start.Value)))
            copy.Dispose();
    }

    /// <summary>No more pictures: the file is finished on its own thread.</summary>
    public void End() => _frames.Writer.TryComplete();

    private async Task<bool> WriteAsync()
    {
        string part = Path + PartEnd;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var raw = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, (uint)_width, (uint)_height);
            raw.FrameRate.Numerator = Fps;
            raw.FrameRate.Denominator = 1;
            var source = new MediaStreamSource(new VideoStreamDescriptor(raw)) { BufferTime = TimeSpan.Zero, IsLive = false };
            source.SampleRequested += async (_, e) =>
            {
                var wait = e.Request.GetDeferral();
                try
                {
                    bool early = _before.TryDequeue(out var next);
                    if (early)
                        next.At -= _start!.Value;
                    if (early || await _frames.Reader.WaitToReadAsync() && _frames.Reader.TryRead(out next))
                        using (next.Frame)
                        {
                            var sample = MediaStreamSample.CreateFromBuffer(Nv12(Scaled(next.Frame, _width, _height), _width, _height).AsBuffer(), next.At);
                            sample.Duration = TimeSpan.FromSeconds(1.0 / Fps);
                            e.Request.Sample = sample;
                        }
                }
                catch (Exception ex) { Background.Quiet("Video karesi", ex); } // no sample: the file ends here
                finally { wait.Complete(); }
            };
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
            profile.Audio = null;
            profile.Video.Width = (uint)_width;
            profile.Video.Height = (uint)_height;
            profile.Video.Bitrate = Bitrate;
            profile.Video.FrameRate.Numerator = Fps;
            profile.Video.FrameRate.Denominator = 1;
            using (var file = new FileStream(part, FileMode.Create, FileAccess.ReadWrite))
            using (IRandomAccessStream to = file.AsRandomAccessStream())
            {
                var ready = await new MediaTranscoder { HardwareAccelerationEnabled = false }.PrepareMediaStreamSourceTranscodeAsync(source, to, profile);
                if (!ready.CanTranscode)
                    throw new InvalidOperationException("Windows'un video yazıcısı kullanılamıyor: " + ready.FailureReason);
                await ready.TranscodeAsync();
            }
            File.Move(part, Path, overwrite: true);
            return true;
        }
        // Whatever Windows' media parts refuse (an N edition, no encoder): only no video, the bot goes on.
        catch (Exception ex)
        {
            Background.Quiet("Video yazılamadı", ex);
            try { File.Delete(part); } catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { }
            return false;
        }
        finally
        {
            _frames.Writer.TryComplete();
            while (_frames.Reader.TryRead(out var left))
                left.Frame.Dispose();
        }
    }

    /// <summary>
    /// The picture in the encoder's own colours (NV12, BT.709): turned here and not by Windows, which in the machines in VMware
    /// made everything pink and green (2026-12-23), and wanted the rows upside down.
    /// </summary>
    internal static byte[] Nv12(byte[] bgra, int width, int height)
    {
        var to = new byte[width * height * 3 / 2];
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i += 4)
                to[y * width + x] = (byte)(16 + (47 * bgra[i + 2] + 157 * bgra[i + 1] + 16 * bgra[i] + 128 >> 8));
        int row = width * 4, at = width * height;
        for (int y = 0; y < height; y += 2)
            for (int x = 0; x < width; x += 2)
            {
                int i = y * row + x * 4, j = i + row;
                int b = bgra[i] + bgra[i + 4] + bgra[j] + bgra[j + 4], g = bgra[i + 1] + bgra[i + 5] + bgra[j + 1] + bgra[j + 5],
                    r = bgra[i + 2] + bgra[i + 6] + bgra[j + 2] + bgra[j + 6];
                to[at++] = (byte)(128 + (-26 * r - 86 * g + 112 * b + 512 >> 10));
                to[at++] = (byte)(128 + (112 * r - 102 * g - 10 * b + 512 >> 10));
            }
        return to;
    }

    /// <summary>The picture in the video's size, BGRA rows one under another (a fresh array: the encoder keeps it a while).</summary>
    /// <param name="into">An array nobody needs any more, used again when it is the right size.</param>
    internal static byte[] Scaled(Frame frame, int width, int height, byte[]? into = null)
    {
        var data = into?.Length == width * height * 4 ? into : new byte[width * height * 4];
        var from = GCHandle.Alloc(frame.Data, GCHandleType.Pinned);
        var to = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            using var image = new Bitmap(frame.Width, frame.Height, frame.Stride, PixelFormat.Format32bppRgb, from.AddrOfPinnedObject());
            using var small = new Bitmap(width, height, width * 4, PixelFormat.Format32bppRgb, to.AddrOfPinnedObject());
            using var g = Graphics.FromImage(small);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, new Rectangle(0, 0, width, height), new Rectangle(0, 0, frame.Width, frame.Height), GraphicsUnit.Pixel);
        }
        finally
        {
            from.Free();
            to.Free();
        }
        return data;
    }
}
