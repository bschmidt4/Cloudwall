using System.Numerics;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The animals of one cloud island. They live there from when it appears, and nothing new comes. All places are measured from the island.</summary>
public sealed partial class WorldCreatures
{
    /// <summary>How likely a ruin is guarded, and how far from its middle its guards stand.</summary>
    private const float Guarded = 0.8f, GuardsFrom = 6.5f, GuardsTo = 11f;
    /// <summary>How far they stay from the edge.</summary>
    private const float FromEdge = 1.5f;
    private const int LeastHarmless = 3, MostHarmless = 7;

    /// <summary>Puts guards near the ruins, and a few harmless animals anywhere.</summary>
    internal void Settle(uint tick)
    {
        var guards = Kinds.Where(k => k.Attack is { InCaves: 0 } && k.Lives.GetValueOrDefault(island!.Biome) > 0f).ToList();
        var harmless = Kinds.Where(k => k.Attack == null && k.Lives.GetValueOrDefault(island!.Biome) > 0f).ToList();
        foreach (var site in island!.Sites)
        {
            if (site.Kind != SiteKind.Ruin || guards.Count == 0 || !island.Far && _random.NextSingle() >= Guarded)
                continue;
            var kind = Pick(guards);
            var middle = new Vector2(site.At.X, site.At.Z);
            for (int left = _random.Next(kind.Attack!.PackLeast, kind.Attack.PackMost + 1), tries = 60; left > 0 && tries > 0; tries--)
                if (middle + Around(GuardsFrom, GuardsTo) is var at && CanStand(at, null, out _))
                {
                    Add(kind, at, tick, site: Array.IndexOf([.. island.Sites], site));
                    left--;
                }
        }
        for (int left = harmless.Count == 0 ? 0 : _random.Next(LeastHarmless, MostHarmless + 1) * (island.Far ? 3 : 1), tries = 100; left > 0 && tries > 0; tries--)
            if (Around(0f, island.Radius * 0.8f) is var at && CanStand(at, null, out _))
            {
                Add(Pick(harmless), at, tick);
                left--;
            }
    }

    private Vector2 Around(float least, float most)
    {
        (float sin, float cos) = MathF.SinCos(_random.NextSingle() * MathF.Tau);
        return new Vector2(cos, sin) * (least + (most - least) * MathF.Sqrt(_random.NextSingle()));
    }

    private CreatureRules Pick(List<CreatureRules> kinds)
    {
        float roll = _random.NextSingle() * kinds.Sum(k => k.Lives[island!.Biome]);
        return kinds.Find(k => (roll -= k.Lives[island!.Biome]) < 0f) ?? kinds[^1];
    }

    private bool IsDryAboard(Vector2 at)
    {
        // There is little room on a deck, and its edge is straight.
        float edge = deck != null ? 0.4f : FromEdge;
        foreach (var (x, z) in (ReadOnlySpan<(float, float)>)[(0f, 0f), (edge, 0f), (-edge, 0f), (0f, edge), (0f, -edge)])
            if (float.IsNaN(_on!.GroundAt(at.X + x, at.Y + z)))
                return false;
        return true;
    }
}
