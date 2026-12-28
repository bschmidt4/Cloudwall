using System.Numerics;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;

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
        if (island!.Town is { Pens.Count: > 0 } keepers)
            FillPens(keepers, tick);
        var guards = Kinds.Where(k => k.Attack is { InCaves: 0 } && k.Lives.GetValueOrDefault(island!.Biome) > 0f).ToList();
        var harmless = Kinds.Where(k => k.Attack == null && k.Lives.GetValueOrDefault(island!.Biome) > 0f).ToList();
        // Where people live there are no wild ones that attack them.
        if (island!.Town is { Folk: IslandFolk.Nobody } town)
            SettleRuins(town, guards, tick);
        else if (island.Nature is { Life: WildLife.Hunters or WildLife.Both } nature)
        {
            // Where none of them live on land others have come.
            if (guards.Count == 0)
                guards = [.. Kinds.Where(k => k.Attack is { InCaves: 0 })];
            for (int packs = guards.Count == 0 ? 0 : (island.Far ? 4 : 1) + (nature.Full == Fullness.Teeming ? 1 : 0) + (_temper == Temper.Feuding ? 1 : 0), number = 0; number < packs; number++)
            {
                var kind = Pick(guards);
                var middle = Vector2.Zero;
                int pack = _random.Next(kind.Attack!.PackLeast, kind.Attack.PackMost + 1);
                for (int left = pack, tries = 0; left > 0 && tries < 200; tries++)
                {
                    // Somewhere else, if there is no room for any of them.
                    if (left == pack && tries % 10 == 0)
                        middle = Around(island.Radius * 0.15f, island.Radius * 0.6f);
                    if (middle + Around(1f, 8f) is var at && Vector2.Distance(at, new Vector2(island.Doorstep.X, island.Doorstep.Z)) > 25f && CanStand(at, null, out _))
                    {
                        Add(kind, at, tick, site: 100 + number);
                        left--;
                    }
                }
            }
        }
        Crown(tick);
        int many = island.Nature?.Life switch { WildLife.None => 0, WildLife.Herds or WildLife.Both => 3, _ => 1 };
        // A herd is large, and there are often some among it that can be ridden.
        if (many > 1 && harmless.Count == 0)
            harmless = [.. Kinds.Where(k => k.Attack == null && k.Lives.Count > 0)];
        if (many > 1 && Kinds.FirstOrDefault(k => k.Tame != null) is { } horse && _random.Next(3) == 0)
            for (int left = island.Far ? 4 : 2, tries = 40; left > 0 && tries > 0; tries--)
                if (Around(0f, island.Radius * 0.6f) is var at && CanStand(at, null, out _))
                {
                    Add(horse, at, tick);
                    left--;
                }
        foreach (var site in island.Sites)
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
        for (int left = harmless.Count == 0 ? 0 : _random.Next(LeastHarmless, MostHarmless + 1) * (island.Far ? 3 : 1) * many, tries = 200; left > 0 && tries > 0; tries--)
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
        float roll = _random.NextSingle() * kinds.Sum(k => k.Lives.GetValueOrDefault(island!.Biome));
        return kinds.Find(k => (roll -= k.Lives.GetValueOrDefault(island!.Biome)) < 0f) ?? kinds[_random.Next(kinds.Count)];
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
