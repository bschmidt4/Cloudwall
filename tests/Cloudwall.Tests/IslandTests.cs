using Cloudwall.Shared.World;
using Xunit;

namespace Cloudwall.Tests;

public class IslandTests
{
    [Fact]
    public void Same_seed_same_island_and_different_seeds_differ()
    {
        var a = new IslandShape(5, 40);
        Assert.Equal(a.Vertices, new IslandShape(5, 40).Vertices);
        Assert.NotEqual(a.Vertices, new IslandShape(6, 40).Vertices);
    }

    [Fact]
    public void Island_is_watertight_apart_from_the_shared_rim()
    {
        for (uint seed = 0; seed < 30; seed++)
        {
            var island = new IslandShape(seed, 50);
            // Every edge must be shared by exactly two triangles, or players could fall through.
            var edges = new Dictionary<(System.Numerics.Vector3, System.Numerics.Vector3), int>();
            for (int i = 0; i < island.Indices.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    var from = island.Vertices[island.Indices[i + k]];
                    var to = island.Vertices[island.Indices[i + (k + 1) % 3]];
                    edges[(from, to)] = edges.GetValueOrDefault((from, to)) + 1;
                }
            Assert.All(edges, e => Assert.True(e.Value == 1 && edges.ContainsKey((e.Key.Item2, e.Key.Item1))));
        }
    }
}
