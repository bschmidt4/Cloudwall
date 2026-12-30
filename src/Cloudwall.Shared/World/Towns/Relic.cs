using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>
/// What there is to find on a wild island where hardly anything grows: one thing that can be seen from afar, and that makes people wonder how
/// it got there. Nobody lives there, and nothing explains it.
/// </summary>
public static class Relic
{
    /// <summary>How many kinds of them there are, and how far they reach from their middle.</summary>
    public const int Kinds = 12;
    public const float Reach = 13f;

    private const float Tau = MathF.Tau;

    public static Town Build(uint seed, Biome biome, Vector2 middle, Func<float, float, float> ground)
    {
        var dice = new Dice(seed ^ 0x5E11Cu);
        int kind = dice.Next(Kinds);
        var its = Style.Of((IslandLook)dice.Next(Enum.GetValues<IslandLook>().Length), biome, ref dice);
        // Not in bright colors, as it has been there for a long time
        var stone = its.InStone;
        stone = stone with { Rock = Vector3.Lerp(stone.Rock, new Vector3(0.8f, 0.79f, 0.76f), 0.6f), Accent = Vector3.Lerp(stone.Accent, new Vector3(0.6f), 0.3f) };
        var yard = new Yard();
        var plots = new List<Plot>();
        var noise = new Noise(seed);
        float turn = dice.Between(0f, Tau);
        Vector2 ahead = new(MathF.Sin(turn), MathF.Cos(turn)), aside = new(ahead.Y, -ahead.X);

        Mason? At(float x, float z, float yaw = 0f, float sink = 0f, float room = 0.8f)
        {
            var at = middle + aside * x + ahead * z;
            at = new Vector2(MathF.Round(at.X * 16f) / 16f, MathF.Round(at.Y * 16f) / 16f);
            float y = ground(at.X, at.Y);
            // Nothing hangs over the edge.
            if (!float.IsFinite(y) || !float.IsFinite(ground(at.X + 3f, at.Y)) || !float.IsFinite(ground(at.X - 3f, at.Y)) || !float.IsFinite(ground(at.X, at.Y + 3f)) || !float.IsFinite(ground(at.X, at.Y - 3f)))
                return null;
            var place = new Vector3(at.X, MathF.Round((y - sink) * 64f) / 64f, at.Y);
            plots.Add(new Plot(at, new Vector2(room), turn + yaw));
            return new Mason(yard, new Mason.Job(new Dice(seed + (uint)plots.Count), noise) { Rich = true, Middle = place }, place, turn + yaw);
        }
        void Put(Kit of, float x, float z, float yaw = 0f, float size = 1f, float sink = 0f, Style? style = null)
        {
            if (At(x, z, yaw, sink, MathF.Max(TownPlan.Props[of].Half.X, TownPlan.Props[of].Half.Y) * size * 0.8f) is { } m)
                TownPlan.Set(m, of, style ?? stone, size);
        }
        // Something that lies there: its model turned over, and a box about as large
        void Lie(Kit of, float x, float z, float yaw, float roll, float size, float up, Vector3 box, Style? style = null, Vector3 off = default) =>
            At(x, z, yaw, 0f, MathF.Max(box.X, box.Z) / 2f)?.Show(of, style ?? stone, 0f, up, 0f, 0f, new Vector3(size), roll: roll).Box(off.X, off.Y, off.Z, box.X, box.Y, box.Z, Stuff.Stone);

        switch (kind)
        {
            case 0:
                // Something very large once lay down here.
                Put(Kit.Skull, 0f, 9f, 0.25f, 1.7f, 0.4f);
                for (int i = 0; i < 5; i++)
                    Put(Kit.Ribs, MathF.Sin(i * 0.5f) * 0.9f, 3.6f - i * 3f, 0.06f * i, 1.35f - 0.14f * i, 0.25f + 0.1f * i);
                Put(Kit.Bone, 4.8f, -4f, 0.7f, 1.5f);
                Put(Kit.Bone, -5.4f, 1f, 2.1f, 1.2f);
                Put(Kit.Bone, 1f, -12f, 1.4f, 1.1f);
                break;
            case 1:
                // A ring of stones, one of which has fallen
                for (int i = 0; i < 11; i++)
                    if (i * Tau / 11f is var a && i != 3)
                        Put(Kit.Menhir, MathF.Sin(a) * 8f, MathF.Cos(a) * 8f, a, dice.Between(0.95f, 1.4f), 0.2f);
                    else
                        Lie(Kit.Menhir, MathF.Sin(a) * 9.6f, MathF.Cos(a) * 9.6f, a, MathF.PI / 2f, 1.25f, 0.4f, new(5f, 0.9f, 0.95f), off: new(-2.4f, 0f, 0f));
                Put(Kit.Blocks, 0f, 3.2f, 0f, 1.7f);
                break;
            case 2:
            {
                // Crystals that grow out from one place, the smaller the farther away
                var gem = stone with { Accent = Style.Hue(dice.Between(0f, 1f), 0.75f, 1.4f) };
                Put(Kit.Crystal, 0f, 4.4f, 0.3f, 4.6f, 0.4f, gem);
                for (int i = 0; i < 15; i++)
                    if (i * 2.4f is var a && 3.2f + i * 0.6f is var far)
                        Put(Kit.Crystal, MathF.Sin(a) * far, 4.4f + MathF.Cos(a) * far * 0.8f, a, MathF.Max(0.6f, 2.9f - i * 0.17f) * dice.Between(0.8f, 1.1f), 0.2f, gem);
                break;
            }
            case 3:
                Put(Kit.Nest, 0f, 5f, 0f, 1.9f);
                for (int i = 0; i < 3; i++)
                    if (i * Tau / 3f + 0.4f is var a)
                        At(MathF.Sin(a) * 1.4f, 5f + MathF.Cos(a) * 1.4f)?.Within(0f, 0.9f, 0f).Show(Kit.Egg, stone, size: new Vector3(1.7f), roll: 0.2f);
                Put(Kit.Bone, 5.8f, 1f, 0.5f, 1.3f);
                Put(Kit.Skull, -7f, 2f, 0.9f, 0.6f, 0.1f);
                Put(Kit.Bone, -4.6f, -2.4f, 2.4f, 1f);
                break;
            case 4:
            {
                // Gates, one behind the other, that lead nowhere
                var red = its with { Accent = new Vector3(0.78f, 0.13f, 0.08f), Wood = new Vector3(0.78f, 0.2f, 0.14f) };
                for (int i = 0; i < 6; i++)
                    Put(Kit.Torii, MathF.Sin(i * 0.55f) * 1.5f, 3.2f + i * 2.9f - 5f, MathF.Cos(i * 0.55f) * 0.28f, 1.15f, 0.1f, red);
                for (int s = -1; s <= 1; s += 2)
                    Put(Kit.StoneLamp, s * 3.4f, -3.6f, 0f, 1.2f);
                break;
            }
            case 5:
            {
                // It once stood here, and was as high as a tower.
                const float size = 3.6f;
                At(-7.5f, 3.6f, 0f, 0.2f, 3f)?.Box(0f, 0f, 0f, 4.6f, 2.3f, 4.6f, Stuff.Stone, stone.Rock);
                Lie(Kit.Statue, 7.6f, 3.6f, 0.12f, 1.66f, size * 0.55f, 1.9f, new(8.4f, 2.7f, 2.6f), off: new(-4.6f, 0f, 0f));
                Put(Kit.Blocks, -4f, 7.4f, 0.6f, 1.7f);
                Put(Kit.Blocks, -3f, -0.6f, 1.9f, 1.4f);
                Put(Kit.Blocks, -10.4f, 7.4f, 2.6f, 1.2f);
                break;
            }
            case 6:
                // A ship, far from any water
                Lie(Kit.Skiff, 0f, 6f, 0.5f, 0.42f, 2f, 0.55f, new(3.6f, 1.9f, 11f), its);
                Put(Kit.Mast, 6.4f, 3f, 0.9f, 1.1f, 0.05f, its);
                Lie(Kit.Crate, -4.6f, 2.2f, 0.4f, 0.3f, 1f, -0.06f, new(0.75f, 0.6f, 0.75f), its);
                Lie(Kit.Barrel, -5.6f, 5f, 0.9f, MathF.PI / 2f, 1f, 0.31f, new(0.85f, 0.6f, 0.6f), its, new(-0.4f, 0f, 0f));
                Put(Kit.Swords, 4f, 9.4f, 0f, 1.1f, 0f, its);
                break;
            case 7:
            {
                // Mushrooms as large as trees, and a ring of small ones
                var cap = its with { Accent = Style.Hue(dice.Between(0f, 1f), 0.7f, 0.95f) };
                foreach (var (x, z, size) in (ReadOnlySpan<(float, float, float)>)[(0f, 6.4f, 5.2f), (4.8f, 3f, 3.4f), (-4.4f, 3.6f, 2.8f), (6.4f, 8.4f, 2f), (-6.8f, 7.6f, 1.6f)])
                    Put(Kit.Toadstool, x, z, x, size, 0.2f, cap);
                for (int i = 0; i < 12; i++)
                    if (i * Tau / 12f is var a)
                        Put(Kit.Toadstool, MathF.Sin(a) * 3f, MathF.Cos(a) * 3f - 2.4f, a, 0.4f + 0.08f * (i * 5 % 4), 0f, cap);
                break;
            }
            case 8:
            {
                // A sword that no one of our size could lift. It is stuck in the ground up to where it is widest.
                var steel = its with { Accent = Style.Hue(dice.Between(0f, 1f), 0.6f, 0.7f) };
                if (At(0f, 5.4f, 0.2f, 0f, 2f) is { } m)
                {
                    m.Box(0f, -0.5f, 0f, 1.5f, 6.4f, 0.36f, Stuff.Iron, new Vector3(1.5f), solid: true);
                    m.Box(0f, -0.5f, 0f, 0.34f, 6.4f, 0.48f, Stuff.Iron, new Vector3(1.05f), solid: false);
                    m.Box(0f, 5.9f, 0f, 4.2f, 0.62f, 0.85f, Stuff.Iron, new Vector3(1.7f, 1.2f, 0.5f));
                    m.Box(0f, 6.5f, 0f, 0.52f, 2.5f, 0.52f, Stuff.Canvas, steel.Accent);
                    m.Drum(0f, 8.9f, 0f, 1.15f, 0.95f, Stuff.Iron, new Vector3(1.7f, 1.2f, 0.5f));
                }
                for (int i = 0; i < 7; i++)
                    if (i * Tau / 7f + 0.3f is var a)
                        Put(Kit.Blocks, MathF.Sin(a) * dice.Between(2.4f, 3.6f), 5.4f + MathF.Cos(a) * dice.Between(2.4f, 3.6f), a * 2f, dice.Between(0.7f, 1.2f), 0.2f);
                break;
            }
            case 9:
                // Steps up to a gate, with nothing behind it
                if (At(0f, 6.4f, MathF.PI, 0.3f, 3.6f) is { } stairs)
                {
                    for (int i = 0; i < 8; i++)
                        stairs.Box(0f, 0f, 2.6f - i * 0.62f, 3.4f, 0.55f + i * 0.28f, 0.64f, Stuff.Carved, stone.Rock * (i % 2 == 0 ? 1f : 0.93f));
                    stairs.Box(0f, 0f, -3.6f, 5.2f, 2.52f, 2.9f, Stuff.Stone, stone.Rock);
                    for (int s = -1; s <= 1; s += 2)
                        stairs.Box(s * 1.85f, 2.5f, -3.9f, 0.85f, 4.2f, 0.85f, Stuff.Carved, stone.Rock);
                    stairs.Box(0f, 6.7f, -3.9f, 5.2f, 0.85f, 1.1f, Stuff.Carved, stone.Rock);
                    stairs.Box(0f, 7.55f, -3.9f, 4.2f, 0.4f, 0.8f, Stuff.Carved, stone.Rock * 0.93f);
                }
                Put(Kit.Blocks, 4.8f, 3.4f, 0.5f, 1.2f);
                Put(Kit.StoneLamp, -3.6f, 1.2f, 0f, 1.2f);
                break;
            case 10:
                // Someone who slept here was looking for something. Their fire has long gone out.
                Put(Kit.Dig, -4.4f, 5f, 0.7f, 1.1f, 0f, its);
                Put(Kit.Dig, 4.8f, 1.4f, 2.2f, 1f, 0f, its);
                Put(Kit.Dig, 1f, -5.4f, 1.2f, 1f, 0f, its);
                At(3.4f, 6f, 0.4f)?.Show(Kit.Telescope, its).Box(0f, 0f, 0f, 1.2f, 2.4f, 1.2f, Stuff.Timber);
                Put(Kit.Signpost, -1.6f, 7.6f, 0.2f, 1f, 0f, its);
                Put(Kit.Barrow, -2f, -3f, 0.9f, 1f, 0f, its);
                break;
            default:
                // Pieces of a game that nobody finished
                for (int i = 0; i < 9; i++)
                {
                    var side = stone with { Rock = i % 2 == 0 ? new Vector3(1.25f, 1.2f, 1.05f) : new Vector3(0.34f, 0.32f, 0.36f) };
                    Kit piece = (i % 5) switch { 0 => Kit.King, 1 => Kit.Queen, 2 => Kit.Rook, 3 => Kit.Knight, _ => Kit.Pawn };
                    float x = (i % 3 - 1) * 5.2f, z = i / 3 * 5.2f - 4.6f;
                    if (x == 0f && z is > -3f and < 3f)
                        continue;
                    if (i == 5)
                        Lie(piece, x, z, 0.5f, MathF.PI / 2f, 2.4f, 1.1f, new(5.6f, 2.2f, 2.2f), side, new(-2.8f, 0f, 0f));
                    else
                        Put(piece, x, z, i * 0.7f, 2.4f, 0.1f, side);
                }
                break;
        }
        return new Town
        {
            Ground = ground, Theme = IslandTheme.Wild, Look = default, Folk = IslandFolk.Nobody, Event = IslandEvent.None, Landmark = IslandLandmark.None, Fires = [], Pens = [], Works = [],
            Parts = yard.Parts, Solids = yard.Solids, Chests = [], Sails = [], Levels = [], Stands = [], Squares = [], Trees = [], Plots = plots, Houses = 0,
        };
    }
}
