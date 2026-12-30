using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Shared.World;

internal sealed partial class Carver
{
    // --- A shaft ------------------------------------------------------------------------------

    /// <summary>What lies along the way down a shaft, stranger the deeper it is, and a chest at its end.</summary>
    /// <param name="on">Where the way down is: after so many times around, and how far across it from the wall, from 0 to 1.</param>
    /// <param name="end">After how many times around it reaches the ground of the shaft.</param>
    public void Shaft(Func<float, float, Vector2> on, float end, float wide, float deep)
    {
        var its = Colors(Style.Hue(_dice.Between(0.45f, 0.85f), 0.75f, 1.5f));
        Kit[][] layers = [[Kit.Ribs, Kit.Bone, Kit.Menhir, Kit.Skull], [Kit.Toadstool, Kit.Nest, Kit.Egg, Kit.Toadstool], [Kit.Crystal, Kit.Crystal, Kit.Menhir, Kit.Crystal]];
        int which = 0;
        for (float t = 0.22f; t < end - 0.12f; t += 0.14f + _dice.Between(0f, 0.05f))
        {
            var layer = layers[Math.Min(2, (int)(t / end * 3f))];
            var at = on(t, 0.12f);
            TownPlan.Set(At(Up(at, ground(at.X, at.Y) - 0.06f), _dice.Between(0f, Tau)), layer[which++ % layer.Length], its, _dice.Between(0.55f, 0.85f));
        }
        for (int i = 0; i < 5; i++)
            if (Toward(i * Tau / 5f + 0.4f) * 5f is var at)
                TownPlan.Set(At(Up(at, ground(at.X, at.Y) - 0.06f), i), Kit.Crystal, its, _dice.Between(0.8f, 1.2f));
        Chest(Vector2.Zero, _dice.Between(0f, Tau));
        // Halfway down there is another for those who turn around there.
        if (on(end * 0.55f, 0.16f) is var half)
            Chest(half, MathF.Atan2(-half.X, -half.Y));
        for (int i = 0; i < 26; i++)
        {
            var way = Toward((i + _dice.Between(-0.4f, 0.4f)) * Tau / 26f);
            float far = wide * 1.1f, length = deep * _dice.Between(0.08f, 0.22f), broad = _dice.Between(0.35f, 0.7f);
            float Land(float at) => ground(way.X * at, way.Y * at);
            // Down from the edge itself: the first place from outside where the ground falls away
            while (far > wide * 0.5f && Land(far) - Land(far - 0.6f) < 1.1f)
                far -= 0.2f;
            if (Land(far) - Land(far - 3f) is var fall && far > wide * 0.5f && fall > 2.5f)
                _hangs.Add(new Hang(Up(way * far, Land(far) - 0.05f), -way, MathF.Min(length, fall * 0.85f), broad, false));
        }
    }

    private void Chest(Vector2 at, float yaw)
    {
        var place = Snap(Up(at, ground(at.X, at.Y)));
        _chests.Add(new ChestSpot(place, yaw));
        _yard.Solids.Add(new SolidBox(place + new Vector3(0f, IslandShape.ChestSize.Y / 2f, 0f), IslandShape.ChestSize, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)));
        _plots.Add(new Plot(at, new Vector2(1f), yaw));
    }

    // --- A forest of giant mushrooms ----------------------------------------------------------

    private readonly List<BadAir.Hollow> _airs = [];

    /// <summary>Mushrooms as high as houses. One has a stair of smaller ones around its stem, up to a chest. The air between them is poison.</summary>
    /// <param name="free">Whether nothing else is within a number of meters of a place.</param>
    public void Spores(Func<Vector2, float, bool> free, int many)
    {
        var all = new List<(Vector2 At, float Cap)>();
        for (int tries = 0; tries < many * 40 && all.Count < many; tries++)
        {
            bool main = all.Count == 0;
            var at = _dice.InDisc(radius * (main ? 0.5f : 0.74f));
            float high = main ? _dice.Between(15f, 19f) : _dice.Between(6f, 21f), stem = high * _dice.Between(0.065f, 0.09f) + 0.35f, cap = MathF.Min(high * _dice.Between(0.42f, 0.62f), 9.5f);
            if (main)
                (stem, cap) = (MathF.Max(1.5f, stem), MathF.Max(6.5f, cap));
            if (!Even(at, stem * 2.5f + (main ? 2f : 0f), 3f) || !free(at, stem * 2f + 2.5f) || all.Exists(o => Vector2.Distance(o.At, at) < (o.Cap + cap) * 0.8f))
                continue;
            all.Add((at, cap));
            Mushroom(at, high, stem, cap, main);
            // Where they stand close together, the air doesn't move.
            float reach = _dice.Between(8f, 13f);
            if (_airs.Count < 7 && all.Count > 1 && free(at, reach + 6f))
                _airs.Add(new BadAir.Hollow(Snap(Up(at, ground(at.X, at.Y))), reach));
        }
    }

    private void Mushroom(Vector2 at, float high, float stem, float cap, bool stairs)
    {
        float foot = ground(at.X, at.Y), turn = _dice.Between(0f, Tau), tall = cap * _dice.Between(0.42f, 0.6f);
        var lean = stairs ? Vector2.Zero : Toward(turn) * _dice.Between(0f, 0.12f) * high;
        // Out and up from the middle of its foot, and what it is there: 0 for the stem, 0.5 below the cap, and 1 on it
        (float Out, float Up, float Part)[] line = [(stem * 1.7f, -1.5f, 0f), (stem * 1.45f, 0.2f, 0f), (stem, high * 0.25f, 0f), (stem * 0.85f, high * 0.6f, 0f), (stem * 0.95f, high - tall * 0.25f, 0f), (stem * 1.05f, high - tall * 0.24f, 0.5f), (cap * 0.55f, high - tall * 0.2f, 0.5f), (cap * 0.95f, high - tall * 0.42f, 0.5f),
            (cap, high - tall * 0.4f, 1f), (cap * 0.97f, high - tall * 0.12f, 1f), (cap * 0.84f, high + tall * 0.16f, 1f), (cap * 0.6f, high + tall * 0.36f, 1f), (cap * 0.42f, high + tall * 0.42f, 1f), (0f, high + tall * 0.42f, 1f)];
        const int columns = 56;
        Vector3 Mid(float up) => Up(at + lean * MathF.Pow(MathF.Max(0f, up / high), 1.6f), foot + up);
        Surface(line.Length, columns, true, (r, c) =>
        {
            var way = Up(Toward(turn + c * Tau / columns), 0f);
            var p = Mid(line[r].Up) + way * line[r].Out;
            return r >= line.Length - 2 ? p : p + way * Rough(p, line[r].Out > stem * 2f ? cap * 1.2f : 3f) * line[r].Out * 0.12f;
        }, p => p.Y > foot + high * 0.8f ? p - Mid(high - tall * 0.15f) : (p - Mid(p.Y - foot)) with { Y = 0f }, r => line[r].Part, CragSkin.Mushroom);
        for (int k = 0; k < 3; k++)
            if (Mid(high * (0.15f + 0.3f * k)) is var p)
                Upright(new Vector2(p.X, p.Z), foot + high * 0.3f * k - (k == 0 ? 1.5f : 0f), foot + high * 0.3f * (k + 1), stem * 1.75f, turn);
        var top = Mid(high);
        foreach (var (part, low, up) in (ReadOnlySpan<(float, float, float)>)[(0.95f, -0.4f, -0.02f), (0.8f, -0.1f, 0.19f), (0.6f, 0.1f, 0.42f)])
            for (int k = 0; k < 2; k++)
                Upright(new Vector2(top.X, top.Z), top.Y + tall * low, top.Y + tall * up, cap * part * (part < 0.7f ? 1.18f : 1.5f), turn + k * Pi / 4f);
        _plots.Add(new Plot(at, new Vector2(stem * 1.6f), turn));
        if (!stairs)
            return;

        // A root winds around the stem, farther and farther out, until it lies on the cap.
        float crown = high + tall * 0.42f, around = turn, beside = cap * 1.08f + 1.1f, rise = -0.4f;
        var path = new List<Vector3>();
        const float each = 0.5f;
        for (; rise < crown + 0.12f; rise += each * 0.33f)
        {
            float close = Math.Clamp((rise - high * 0.1f) / (high * 0.45f), 0f, 1f), out1 = float.Lerp(stem * 1.35f + 1f, beside, close * close * (3f - 2f * close));
            path.Add(Up(at + Toward(around) * out1, foot + rise));
            around += each / out1;
        }
        for (float d = beside - 0.2f; d > cap * 0.24f; d -= each)
        {
            path.Add(Up(at + Toward(around) * d, foot + crown + 0.12f));
            around += each * 0.4f / d;
        }
        // Without a corner where it turns onto the cap
        for (int pass = 0; pass < 6; pass++)
            for (int i = 1; i + 1 < path.Count; i++)
                path[i] = Vector3.Lerp(path[i], (path[i - 1] + path[i + 1]) / 2f, 0.6f);
        Root(path, 0.95f);
        var place = Snap(Up(at, foot + crown));
        _chests.Add(new ChestSpot(place, around));
        _yard.Solids.Add(new SolidBox(place + new Vector3(0f, IslandShape.ChestSize.Y / 2f, 0f), IslandShape.ChestSize, Quaternion.CreateFromAxisAngle(Vector3.UnitY, around)));
    }

    /// <summary>A root as thick as a path is wide, level enough on top to walk on.</summary>
    private void Root(List<Vector3> path, float wide)
    {
        const int columns = 12;
        (Vector3 Way, Vector3 Aside) Along(int i)
        {
            var way = Vector3.Normalize(path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)]);
            return (way, Vector3.Normalize(new Vector3(way.Z, 0f, -way.X)));
        }
        Surface(path.Count, columns, true, (r, c) =>
        {
            var (_, aside) = Along(r);
            float q = c * Tau / columns, end = MathF.Min(1f, MathF.Min(r, path.Count - 1 - r) / 5f), thick = wide * (0.15f + 0.85f * MathF.Sqrt(end));
            var off = aside * MathF.Cos(q) * thick + Vector3.UnitY * (MathF.Sin(q) > 0f ? MathF.Sin(q) * 0.16f : MathF.Sin(q) * thick * 1.1f);
            var p = path[r] + off - Vector3.UnitY * 0.16f;
            return p + (MathF.Sin(q) > 0.1f ? default : off * 0.35f * Rough(p, 1.6f));
        }, p => p - path.MinBy(m => Vector3.DistanceSquared(m, p)) + Vector3.UnitY * 0.5f, _ => 0f, CragSkin.Mushroom);
        for (int i = 2; i + 2 < path.Count; i += 2)
        {
            var (way, aside) = Along(i);
            var above = Vector3.Cross(way, aside);
            Solid(path[i] - above * 0.3f, new Vector3(wide * 1.7f, 0.6f, 1.25f), aside, above, way);
        }
    }
}
