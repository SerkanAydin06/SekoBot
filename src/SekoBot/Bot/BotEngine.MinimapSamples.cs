using SekoBot.Capture;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>
/// To learn finding the character on the map from the picture alone (the minimap in the top right): now and then the
/// minimap's corner of the screen is kept beside where memory has the character, the camera's turn and how the map's
/// picture lies over the world (veri/konum-ornek/&lt;map&gt;). Only kept while the screen is compared with memory;
/// nothing the bot does changes.
/// </summary>
internal sealed partial class BotEngine
{
    private static string SamplesFolder => Path.Combine(Config.ProfileStore.Directory, "konum-ornek");
    private const int SamplesMost = 800;
    private static readonly TimeSpan SampleEvery = TimeSpan.FromSeconds(3);
    private TimeSpan _sampleAt = TimeSpan.FromDays(-1);
    private Vec3? _sampleWhere;
    private int _samples = -1;
    private (double OffsetX, double OffsetY, double ScaleX, double ScaleY, double Texture)? _mapTransform;
    private string _mapTransformOf = "";

    private void KeepMinimapSample(Frame frame, WorldSnapshot world, TimeSpan now)
    {
        if (now - _sampleAt < SampleEvery || world.Dead || world.MapName.Length == 0 || IsLoginScreen(world.MapName) || world.Camera is not { } camera)
            return;
        // Moved a little since the last one (standing still adds nothing).
        if (_sampleWhere is { } was && was.DistanceXY(world.Player) < 300)
            return;
        _sampleAt = now;
        try
        {
            string folder = Path.Combine(SamplesFolder, world.MapName);
            if (_samples < 0)
                _samples = Directory.Exists(SamplesFolder) ? Directory.GetFiles(SamplesFolder, "*.png", SearchOption.AllDirectories).Length : 0;
            if (_samples >= SamplesMost)
                return;
            if (_mapTransformOf != world.MapName || _mapTransform == null)
            {
                lock (_worldGate)
                    _mapTransform = _world?.ReadMapTransform();
                _mapTransformOf = world.MapName;
            }
            // The top right corner (the minimap, the server name and the clock under it).
            int w = frame.Width, h = frame.Height, size = Math.Min(h * 30 / 100, w / 3);
            var corner = new Rectangle(w - size, 0, size, size);
            Directory.CreateDirectory(folder);
            string name = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}";
            Recording.RecordingFormat.SavePng(frame, Path.Combine(folder, name + ".png"), corner);
            var t = _mapTransform;
            string line = string.Join(";", name, w, h, world.Player.X.ToString("0.0", Inv), world.Player.Y.ToString("0.0", Inv),
                world.Player.Z.ToString("0.0", Inv), camera.Yaw.ToString("0.00", Inv), camera.Pitch.ToString("0.00", Inv),
                t is { } m ? string.Join(";", new[] { m.OffsetX, m.OffsetY, m.ScaleX, m.ScaleY, m.Texture }.Select(v => v.ToString("0.######", Inv))) : "");
            File.AppendAllText(Path.Combine(folder, "konumlar.csv"), line + Environment.NewLine);
            _samples++;
            _sampleWhere = world.Player;
            if (_samples == 1 || _samples % 100 == 0)
                _log($"🗺 Küçük harita örneği kaydedildi ({_samples}/{SamplesMost}; haritada konum bulmayı öğrenmek için).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException) { }
    }

    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
}
