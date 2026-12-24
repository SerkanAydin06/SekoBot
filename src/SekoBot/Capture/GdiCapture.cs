using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace SekoBot.Capture;

/// <summary>
/// Fallback: copies visible screen pixels. Needs the game to be visible and unobstructed.
/// One bitmap is reused for the whole session.
/// </summary>
internal sealed class GdiCapture : ICaptureSource
{
    private readonly WindowInfo _window;
    private volatile int _maxFps;

    private volatile Func<bool>? _wantsPixels;
    public Func<bool>? WantsPixels { set => _wantsPixels = value; }
    public int MaxFps { set => _maxFps = Math.Clamp(value, 1, 60); }
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public GdiCapture(WindowInfo window, int maxFps)
    {
        _window = window;
        _maxFps = Math.Clamp(maxFps, 1, 60);
    }

    public string Name => "GDI (ekran kopyası)";
    public event Action<string>? Failed;

    public void Start(ChannelWriter<Frame> output) =>
        _loop = Task.Run(() => Run(output, _cts.Token));

    private async Task Run(ChannelWriter<Frame> output, CancellationToken token)
    {
        Bitmap? buffer = null;
        long sequence = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var step = Stopwatch.StartNew();
                if (WindowService.IsAlive(_window, out _) && WindowService.IsMinimized(_window))
                {
                    // Windows does not draw minimized windows; wait until it is restored.
                    await Task.Delay(250, token);
                    continue;
                }
                if (!WindowService.TryGetClientScreenRect(_window, out var area, out var error))
                {
                    Failed?.Invoke(error);
                    return;
                }
                if (_wantsPixels?.Invoke() == false && area is { Width: > 0, Height: > 0 })
                {
                    output.TryWrite(Frame.Blind(area.Width, area.Height, ++sequence));
                    await Task.Delay(Math.Max(1, (int)(1000.0 / _maxFps - step.Elapsed.TotalMilliseconds)), token);
                    continue;
                }
                if (buffer == null || buffer.Width != area.Width || buffer.Height != area.Height)
                {
                    buffer?.Dispose();
                    buffer = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
                }
                using (var g = Graphics.FromImage(buffer))
                    g.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);

                var frame = Frame.Rent(area.Width, area.Height, ++sequence);
                var bits = buffer.LockBits(new Rectangle(0, 0, area.Width, area.Height),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                try
                {
                    for (int y = 0; y < area.Height; y++)
                        Marshal.Copy(bits.Scan0 + y * bits.Stride, frame.Data, y * frame.Stride, frame.Stride);
                }
                finally
                {
                    buffer.UnlockBits(bits);
                }
                if (!output.TryWrite(frame))
                    frame.Dispose();

                int wait = (int)(1000.0 / _maxFps - step.Elapsed.TotalMilliseconds);
                await Task.Delay(Math.Max(1, wait), token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Failed?.Invoke("GDI yakalama hatası: " + ex.Message);
        }
        finally
        {
            buffer?.Dispose();
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        Background.WaitToEnd(_loop, TimeSpan.FromSeconds(1), "GDI görüntü yakalama");
        _cts.Dispose();
    }
}
