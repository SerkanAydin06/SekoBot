namespace SekoBot.Vision;

/// <summary>
/// The farm area of the GÖRÜNTÜ mode, kept in a file (the user: "alanı kaydetsin"): its middle, the little map's
/// ground every few steps (to know the place again after an update or a restart) and the spots not to go into (trees
/// the character got caught in). One area: another place not known as it, a new one is made there.
/// </summary>
internal sealed record VisionAreaFile(Point Home, List<(ScreenMinimap.Disk Disk, int X, int Y)> Marks, List<Point> Bad)
{
    private const int Magic = 0x31415650; // "PVA1"
    /// <summary>At most this many marks kept (the oldest: round the middle).</summary>
    internal const int MostMarks = 150;

    public static string FilePath => Path.Combine(Config.ProfileStore.Directory, "gorunum-alan.bin");

    public static VisionAreaFile? Load(string? path = null)
    {
        try
        {
            path ??= FilePath;
            if (!File.Exists(path))
                return null;
            using var reader = new BinaryReader(File.OpenRead(path));
            if (reader.ReadInt32() != Magic)
                return null;
            var home = new Point(reader.ReadInt32(), reader.ReadInt32());
            var bad = new List<Point>();
            for (int i = reader.ReadInt32(); i > 0; i--)
                bad.Add(new Point(reader.ReadInt32(), reader.ReadInt32()));
            var marks = new List<(ScreenMinimap.Disk, int, int)>();
            for (int i = reader.ReadInt32(); i > 0; i--)
            {
                int x = reader.ReadInt32(), y = reader.ReadInt32(), size = reader.ReadInt32();
                double scale = reader.ReadDouble();
                var bytes = reader.ReadBytes(size * size);
                var light = new float[size * size];
                for (int j = 0; j < light.Length; j++)
                    light[j] = bytes[j] == 255 ? float.NaN : bytes[j];
                marks.Add((new ScreenMinimap.Disk(light, size, scale), x, y));
            }
            return new VisionAreaFile(home, marks, bad);
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Save(string? path = null)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        using (var writer = new BinaryWriter(File.Create(temp)))
        {
            writer.Write(Magic);
            writer.Write(Home.X);
            writer.Write(Home.Y);
            writer.Write(Bad.Count);
            foreach (var b in Bad)
            {
                writer.Write(b.X);
                writer.Write(b.Y);
            }
            var marks = Marks.Take(MostMarks).ToList();
            writer.Write(marks.Count);
            foreach (var (disk, x, y) in marks)
            {
                writer.Write(x);
                writer.Write(y);
                writer.Write(disk.Size);
                writer.Write(disk.Scale);
                var bytes = new byte[disk.Light.Length];
                for (int j = 0; j < bytes.Length; j++)
                    bytes[j] = float.IsNaN(disk.Light[j]) ? (byte)255 : (byte)Math.Clamp((int)Math.Round(disk.Light[j]), 0, 254);
                writer.Write(bytes);
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    public static void Delete()
    {
        try { File.Delete(FilePath); }
        catch (IOException) { }
    }
}
