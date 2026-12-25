using System.Numerics;
using Cloudwall.Shared.Net;
using Xunit;

namespace Cloudwall.Tests;

public class InterestGridTests
{
    [Fact]
    public void Query_finds_everything_a_full_scan_would()
    {
        var random = new Random(3);
        var grid = new InterestGrid();
        var positions = new Dictionary<uint, Vector3>();
        Vector3 Anywhere() => new(random.Next(-1000, 1000), 0, random.Next(-1000, 1000));
        for (int step = 0; step < 5000; step++)
        {
            uint id = (uint)random.Next(1, 300);
            if (random.Next(5) == 0) { grid.Remove(id); positions.Remove(id); }
            else grid.Set(id, positions[id] = Anywhere());
        }
        Assert.Equal(positions.Count, grid.Count);
        for (int i = 0; i < 100; i++)
        {
            Vector3 center = Anywhere();
            var found = new List<uint>();
            grid.Query(center, 160, found);
            Assert.Equal(found.Count, found.Distinct().Count());
            foreach (var (id, p) in positions)
                if (Vector3.Distance(p, center) <= 160)
                    Assert.Contains(id, found);
        }
    }
}
