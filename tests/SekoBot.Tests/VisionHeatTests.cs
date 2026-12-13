using SekoBot.Bot;
using Xunit;

namespace SekoBot.Tests;

/// <summary>The heat map: the time on the way / farming and the caught spots counted cell by cell, kept in a shared file.</summary>
public class VisionHeatTests
{
    [Fact]
    public void Time_and_caught_spots_are_counted_in_their_2_m_cells_and_kept_in_the_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), "isi-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "isi-haritasi.json");
        try
        {
            var heat = new VisionHeat(path);
            heat.Add("c2", 23590, 51440, trip: true, 0.5);
            heat.Add("c2", 23599, 51450, trip: true, 0.5);   // the same 2 m cell
            heat.Add("c2", 23590, 51440, trip: false, 9);    // one look counted at most 1.5 s
            heat.Stuck("c2", 23590, 51440);
            heat.Add("c2", 30000, 40000, trip: true, 1);
            var cells = heat.Cells("c2");
            Assert.Equal(2, cells.Count);
            var one = cells.Single(c => Math.Abs(c.X - 23500) < 1 && Math.Abs(c.Y - 51500) < 1);
            Assert.Equal(1.0, one.Trip, 3);
            Assert.Equal(VisionHeat.MostSeconds, one.Farm, 3);
            Assert.Equal(1, one.Stuck);
            heat.Save();
            // Another PARDUS's run adds to it.
            var other = new VisionHeat(path);
            other.Add("c2", 23590, 51440, trip: true, 1);
            other.Save();
            var again = new VisionHeat(path).Cells("c2").Single(c => Math.Abs(c.X - 23500) < 1 && Math.Abs(c.Y - 51500) < 1);
            Assert.Equal(2.0, again.Trip, 3);
            Assert.Equal(1, again.Stuck);
            Assert.Empty(new VisionHeat(path).Cells("c3"));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
