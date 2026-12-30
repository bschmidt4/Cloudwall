using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>What an island looks like on a map.</summary>
public enum Outline : byte
{
    Round, Long,
    /// <summary>One deep bay.</summary>
    Bay,
    /// <summary>Three to five broad arms.</summary>
    Arms,
    /// <summary>Narrow headlands that reach far out.</summary>
    Headlands,
    /// <summary>A few narrow gorges that cut into it from the edge.</summary>
    Gorges,
    /// <summary>Broken off along straight lines.</summary>
    Broken,
    /// <summary>Not much of it, as the rest are small islands around it.</summary>
    Small,
}

/// <summary>What hangs below an island.</summary>
public enum Underside : byte { Bowl, Cone, Layers, Teeth, Keel }

/// <summary>The outline of an island, its edge, the cliffs across it, and what hangs below. All of this only on newer ones.</summary>
public sealed partial class IslandShape
{
    /// <summary>Whether its edge, its cliffs and its underside have a shape of their own.</summary>
    private readonly bool _shaped;
    public bool Shaped => _shaped;
    public Outline Outline { get; }
    public Underside Underside { get; }
    /// <summary>Where its first bay, arm or corner is, how many of them there are, and how deep they are.</summary>
    private readonly float _bearing;
    private readonly int _many;
    private readonly float _deep;
    /// <summary>How high a cliff across the land is, or 0, and how wide each part of it runs.</summary>
    private readonly float _cliff, _reach;
    private readonly (Vector2 At, float Long, float Wide)[] _teeth = [];
    /// <summary>How far its edge is from the middle at each segment.</summary>
    private float[] _edges = [];
    /// <summary>What the edge is like there, from rocks that stand up to a ledge that lies below, and how far below.</summary>
    private float[] _kinds = [], _drops = [];
    /// <summary>The corners of that edge on the map.</summary>
    private Vector2[] _outer = [];

    /// <summary>Which outline suits what stands on it. Large towns need all of the land there is.</summary>
    private static Outline OutlineFor(Towns.IslandTheme theme, int roll) => theme switch
    {
        Towns.IslandTheme.Labyrinth => (Outline)(roll % 2 * (int)Outline.Broken),
        _ => (roll % 14) switch { 0 => Outline.Round, 1 or 2 => Outline.Long, 3 or 4 or 5 => Outline.Bay, 6 or 7 => Outline.Arms, 8 or 9 => Outline.Headlands, 10 or 11 => Outline.Gorges, _ => Outline.Broken },
    };

    private static float Apart(float a, float b)
    {
        float d = MathF.Abs(a - b) % MathF.Tau;
        return d > MathF.PI ? MathF.Tau - d : d;
    }

    /// <summary>How far the edge is from the middle in a direction, on newer islands.</summary>
    private float ShapedEdge(float dirX, float dirZ)
    {
        float angle = MathF.Atan2(dirZ, dirX), rough = _noise.Fractal(dirX * 1.7f + 31f, dirZ * 1.7f, 2), fine = _noise.Fractal(dirX * 7f + 5f, dirZ * 7f + 80f, 2);
        float part = 0.88f + 0.08f * rough, step = MathF.Tau / _many;
        switch (Outline)
        {
            case Outline.Small:
                part *= _deep;
                break;
            case Outline.Long:
            {
                float along = MathF.Cos(angle - _bearing), across = MathF.Sin(angle - _bearing);
                part *= 1f / MathF.Sqrt(along * along + across * across / (_deep * _deep));
                break;
            }
            case Outline.Bay:
                part *= 1f - (1f - _deep) * Smooth(1f - (Apart(angle, _bearing) + 0.06f * rough) / 0.62f);
                break;
            case Outline.Arms:
                part *= 1f - (1f - _deep) * 0.62f * (0.5f - 0.5f * MathF.Cos((angle - _bearing) * _many + rough));
                break;
            case Outline.Headlands:
            {
                float inner = 0.8f;
                for (int i = 0; i < _many; i++)
                    inner = MathF.Max(inner, 0.8f + 0.26f * Smooth(1f - Apart(angle, _bearing + i * step + 0.5f * MathF.Sin(i * 2.4f)) / (0.2f + 0.06f * (i % 3))));
                part *= inner;
                break;
            }
            case Outline.Gorges:
            {
                // Broad and round at its end, like something that water has worn out, with walls that are never straight
                float open = 1.2f;
                for (int i = 0; i < _many; i++)
                {
                    float off = Apart(angle, GorgeAt(i)), half = GorgeWide(i) * (1f + 0.7f * fine), deepest = GorgeEnd(i) * (1f + 0.12f * _noise.At(dirX * 13f - 20f, dirZ * 13f));
                    // Where its wall is in this direction. Its end is round.
                    float wall = off > half * 0.95f ? 9f : deepest + (1f - deepest) * MathF.Pow(off / (half * 0.95f), 3.6f);
                    open = MathF.Min(open, wall);
                }
                part = MathF.Min(part, open * (0.94f + 0.05f * rough));
                break;
            }
            case Outline.Broken:
            {
                // The nearest of a few straight lines, each with its own distance
                float near = 1.02f;
                for (int i = 0; i < _many; i++)
                {
                    float facing = MathF.Cos(angle - _bearing - i * step);
                    if (facing > 0.1f)
                        near = MathF.Min(near, (0.78f + 0.13f * MathF.Sin(_bearing * 7f + i * 2.7f)) / facing);
                }
                part = near * (0.985f + 0.015f * rough);
                break;
            }
        }
        part += 0.028f * fine;
        // What was built needs its room, and so does the way around it.
        float least = Sites is [{ Kind: SiteKind.Town } town, ..] ? MathF.Min(town.Radius + 5f + 2f * fine, Radius * 0.8f) : Radius * 0.44f;
        return Math.Clamp(Radius * part, least, Radius);
    }

    /// <summary>In which direction a gorge lies, how wide it is to each side as an angle, and how far from the middle it ends, as a part of the radius.</summary>
    private float GorgeAt(int i) => _bearing + i * MathF.Tau / _many + 0.6f * MathF.Sin(i * 1.9f);
    private static float GorgeWide(int i) => 0.17f + 0.06f * (i % 2);
    private float GorgeEnd(int i) => i == 0 ? _deep : _deep + (1f - _deep) * 0.35f;

    /// <summary>How far the ground has worn down beside a gorge. It goes down to it in a few broad steps, and not everywhere as far.</summary>
    private float Worn(float x, float z, float far)
    {
        float most = 0f, angle = MathF.Atan2(z, x), larger = MathF.Max(1f, Radius / Usual);
        for (int i = 0; i < _many; i++)
        {
            float off = Apart(angle, GorgeAt(i)), end = GorgeEnd(i) * Radius;
            // To its side, or to its end
            float side = MathF.Max(0f, off - GorgeWide(i)) * far, before = MathF.Max(0f, end - far), away = MathF.Sqrt(side * side + before * before);
            float wide = (11f + 6f * _noise.At(x * 0.06f - 40f, z * 0.06f)) * larger, t = Math.Clamp(1f - away / wide, 0f, 1f);
            if (t <= 0f || off > 1.2f)
                continue;
            float level = t * 3f, whole = MathF.Floor(level);
            most = MathF.Max(most, 0.5f * t * t + 0.5f * (whole + Smooth((level - whole - 0.4f) / 0.6f)) / 3f);
        }
        return most * 6.5f * larger;
    }

    /// <summary>How much higher the ground is than it would be without cliffs, and without an edge that has a shape of its own.</summary>
    /// <param name="free">How much of this may show: 0 where something stands, and 1 far from it.</param>
    private float Shaping(float x, float z, float free)
    {
        if (free <= 0f)
            return 0f;
        float far = MathF.Sqrt(x * x + z * z), more = Peaked(x, z);
        if (Outline == Outline.Gorges)
            more -= Worn(x, z, far);
        if (!Follows)
            more += Cliffs(x, z);
        if (far > Radius * 0.3f)
        {
            // Between the two segments that it lies between
            float turn = MathF.Atan2(z, x) / MathF.Tau * Segments, whole = MathF.Floor(turn), part = turn - whole;
            int a = ((int)whole % Segments + Segments) % Segments, b = (a + 1) % Segments;
            float Mixed(float[] of) => of[a] + (of[b] - of[a]) * part;
            float within = Mixed(_edges) - far;
            if (within > 13f)
                return more * free;
            float kind = Mixed(_kinds), ragged = _noise.At(x * 0.21f, z * 0.21f + 7f);
            // Along some of it a ledge lies below, along some of it rocks stand up, and elsewhere the grass bends down over the edge.
            float ledge = Smooth((kind - 0.08f) / 0.22f), crag = Smooth((-kind - 0.14f) / 0.2f), wide = 6.5f + 2.2f * ragged;
            more -= ledge * (2.6f + 1.6f * Mixed(_drops)) * Smooth((wide - within) / 1.7f + 0.5f);
            more += crag * (2.2f + 2.6f * MathF.Max(0f, ragged + 0.3f)) * Smooth(1f - MathF.Abs(within - 3.4f) / 3.2f);
            more -= (1f - MathF.Max(ledge, crag)) * 1.3f * Smooth(1f - within / 4.5f);
        }
        return more * free;
    }

    /// <summary>Whether what stands there is on top of a cliff or below it, and not in the middle of one. Towns bring level land of their own.</summary>
    private bool Follows => _shaped && (Theme is Towns.IslandTheme.Vault or Towns.IslandTheme.Wild);

    /// <summary>Land on one side of a winding line is higher. Here and there the way up is long enough to walk.</summary>
    private float Cliffs(float x, float z)
    {
        if (!_shaped || _cliff <= 0f)
            return 0f;
        float line = _noise.Fractal(x / _reach + 70f, z / _reach - 20f, 2), ramp = Smooth((_noise.At(x / 23f - 9f, z / 23f + 40f) - 0.05f) / 0.3f);
        return _cliff * Smooth(0.5f + line * _reach / (2.2f + 20f * ramp));
    }

    /// <summary>How wide the crater of a volcano is, from its middle.</summary>
    public float Crater => MathF.Max(6.5f, Radius * 0.085f);

    /// <summary>A volcano in the middle: steeper the higher it gets, with a crater in which lava stands.</summary>
    private float Cone(float x, float z)
    {
        if (Landform != Landform.Volcano)
            return 0f;
        float far = MathF.Sqrt(x * x + z * z), wide = Radius * 0.58f, crater = Crater, high = Radius * 0.66f;
        float Slope(float at) => MathF.Pow(Math.Clamp(1f - at / wide, 0f, 1f), 1.6f) * high;
        float ridges = 1f - MathF.Abs(_noise.Fractal(x * 0.06f + 50f, z * 0.06f, 3)) * 2f, up = Slope(MathF.Max(far, crater) * (1f + 0.12f * _noise.At(x * 0.05f, z * 0.05f + 60f)));
        up *= 0.88f + 0.12f * ridges;
        return far < crater ? up - MathF.Max(4.5f, crater * 0.45f) * Smooth((1f - far / crater) * 1.8f) : up;
    }

    /// <summary>How wide a shaft is from its middle, how deep, and how many times the way down goes around.</summary>
    public float PitWide => Math.Clamp(Radius * 0.34f, 15f, 46f);
    private int PitTurns => PitWide < 21f ? 2 : 3;
    private float PitDrop => PitWide * 1.45f / PitTurns;
    public float PitDeep => (PitTurns - 0.3f) * PitDrop;
    private float PitFloor => 6.5f / PitWide;
    private const float PitWall = 0.28f;

    /// <summary>A shaft with a ledge that winds down along its wall: the way in and out.</summary>
    private float Pit(float x, float z, float land)
    {
        float part = MathF.Sqrt(x * x + z * z) / PitWide;
        if (part >= 1.3f)
            return land;
        land *= Smooth((part - 0.6f) / 0.65f);
        if (part >= 1f)
            return land;
        float turn = MathF.Atan2(x, z) / MathF.Tau;
        turn -= MathF.Floor(turn);
        float Way(float at)
        {
            float round = (1f - at) / (1f - PitFloor) * PitTurns + turn, whole = MathF.Floor(round);
            return Math.Clamp(-(whole - 1f + Smooth((round - whole) / PitWall) - turn) * PitDrop, -PitDeep, 0f);
        }
        return land + (part > PitFloor ? Way(part) : float.Lerp(-PitDeep, Way(PitFloor), Smooth((part / PitFloor - 0.82f) / 0.18f)));
    }

    /// <summary>A place on that ledge.</summary>
    /// <param name="around">How many times around from where it starts.</param>
    /// <param name="across">From 0 at the wall to 1 at the edge.</param>
    private Vector2 OnPit(float around, float across)
    {
        float turn = 1f - (around - MathF.Floor(around)), whole = MathF.Floor(around) + 1f + PitWall + across * (1f - PitWall), part = 1f - (whole - turn) / PitTurns * (1f - PitFloor);
        (float sin, float cos) = MathF.SinCos(turn * MathF.Tau);
        return new Vector2(sin, cos) * part * PitWide;
    }

    /// <summary>Whether the air is poison there. It isn't inside of a cave.</summary>
    /// <param name="feet">From the middle of the island.</param>
    public bool Foul(Vector3 feet)
    {
        if (Landform != Landform.Spores || Relic is not { Airs.Count: > 0 } relic)
            return false;
        var at = Flat(feet);
        return relic.Airs.Any(a => Vector2.DistanceSquared(at, Flat(a.At)) < a.Radius * a.Radius) && feet.Y - GroundAt(at.X, at.Y) is > -1f and < BadAir.Depth
            && !Sites.Any(s => s.Kind == SiteKind.Chest && s.Radius > 5f && Vector2.Distance(at, Flat(s.At)) < 9f);
    }

    /// <summary>Where nothing grows, the land itself has to be worth a look: broad swells with a crest.</summary>
    private float Swell(float x, float z) =>
        _shaped && Nature is { Full: <= Fullness.Sparse } ? Radius * 0.075f * (1f - 2f * MathF.Abs(_noise.Fractal(x * 1.5f / Radius + 300f, z * 1.5f / Radius, 2))) : 0f;

    private readonly float _lean, _leaning;
    private readonly (Vector2 At, float High, float Wide, float Turn)[] _peaks = [];

    /// <summary>
    /// Mountains that stand beside whatever is there, so that an island isn't only a plate with something on it. They are where there is most
    /// land that nobody uses.
    /// </summary>
    private (Vector2, float, float, float)[] PeaksOf()
    {
        var dice = DiceFor(42, 0);
        int many = Landform is Landform.Volcano or Landform.Islets or >= Landform.Hanging ? 0 : dice.Next(10) switch { < 2 => 0, < 6 => 1, < 9 => 2, _ => 3 };
        var all = new List<(Vector2 At, float High, float Wide, float Turn)>();
        var lesser = new List<(Vector2 At, float High, float Wide, float Turn)>();
        bool Kept(Vector2 at, float room) => Sites.Any(s => s.Kind != SiteKind.Town && Vector2.Distance(at, Flat(s.At)) < s.Radius + room);
        for (int i = 0; i < many * 14 && all.Count < many; i++)
        {
            float angle = dice.Between(0f, MathF.Tau), edge = EdgeAt(MathF.Cos(angle), MathF.Sin(angle));
            float inner = Sites is [{ Kind: SiteKind.Town } town, ..] ? town.Radius + 5f : Radius * 0.3f, wide = Radius * dice.Between(0.17f, 0.3f), high = Radius * dice.Between(0.2f, 0.42f) * (all.Count == 0 ? 1f : 0.65f);
            // Its foot may reach over the edge, where it becomes a cliff.
            if (edge < inner + wide * 0.5f && i < many * 10)
                continue;
            var at = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * MathF.Max(inner, edge - wide * dice.Between(0.5f, 0.85f));
            if (Kept(at, wide * 0.75f) || all.Exists(p => Vector2.Distance(p.At, at) < (p.Wide + wide) * 0.6f))
                continue;
            all.Add((at, high, wide, dice.Between(0f, MathF.Tau)));
            // No mountain stands alone: a ridge runs on from it to both sides, mostly along the edge.
            float along = angle + MathF.PI / 2f + dice.Between(-0.5f, 0.5f);
            for (int side = -1; side <= 1; side += 2)
            {
                var from = at;
                float lower = high, narrower = wide;
                for (int k = dice.Next(3) + (side < 0 ? 1 : 0); k > 0; k--)
                {
                    float way = along + dice.Between(-0.45f, 0.45f);
                    from += new Vector2(MathF.Cos(way), MathF.Sin(way)) * side * narrower * dice.Between(0.5f, 0.75f);
                    (lower, narrower) = (lower * dice.Between(0.5f, 0.85f), narrower * dice.Between(0.7f, 0.95f));
                    if (Kept(from, narrower * 0.6f))
                        break;
                    lesser.Add((from, lower, narrower, dice.Between(0f, MathF.Tau)));
                }
            }
        }
        // Rocks that stick out of the ground here and there, as large as a house
        if (Nature is { Full: <= Fullness.Sparse })
            for (int i = 4 + dice.Next(5); i > 0; i--)
                if (dice.InDisc(Radius * 0.75f) is var at && dice.Between(6f, 12f) * MathF.Max(1f, Radius / Usual) is var wide && !Kept(at, wide + Towns.Relic.Reach * 0.6f))
                    lesser.Add((at, wide * dice.Between(0.35f, 0.7f), wide, dice.Between(0f, MathF.Tau)));
        return [.. all, .. lesser];
    }

    private float Peaked(float x, float z)
    {
        float most = 0f;
        if (_peaks.Length == 0)
            return 0f;
        // Nothing about them is straight.
        float bent = Radius * 0.05f, u = x, v = z;
        x += bent * _noise.Fractal(u * 0.035f + 90f, v * 0.035f, 2);
        z += bent * _noise.Fractal(u * 0.035f, v * 0.035f - 90f, 2);
        float crest = 1f - MathF.Abs(_noise.Fractal(u * 0.055f + 17f, v * 0.055f + 17f, 3)) * 2f;
        foreach (var (at, high, wide, turn) in _peaks)
        {
            Vector2 off = new(x - at.X, z - at.Y);
            float far = off.Length();
            if (far > wide * 1.5f)
                continue;
            // Longer in one direction, with ridges that run down from its top, and ledges on which something can grow
            float along = MathF.Atan2(off.Y, off.X), ridges = 1f + 0.22f * MathF.Sin(along * 3f + turn) + 0.12f * MathF.Sin(along * 7f + turn * 3f) + 0.25f * _noise.At(x * 0.09f + 11f, z * 0.09f);
            float t = Math.Clamp(1f - far / (wide * ridges), 0f, 1f), up = t * t * (1.9f - 0.9f * t) * (0.78f + 0.22f * crest), step = 5f;
            float level = up * step, whole = MathF.Floor(level);
            up = up * 0.45f + (whole + Smooth((level - whole - 0.45f) / 0.55f)) / step * 0.55f;
            // Where two of them meet, there is a saddle and no fold.
            float it = high * up, soft = 0.14f * high, near = MathF.Max(0f, soft - MathF.Abs(most - it)) / soft;
            most = MathF.Max(most, it) + (MathF.Min(most, it) > 0f ? near * near * soft * 0.25f : 0f);
        }
        return most;
    }

    /// <summary>The rings below lie closer together near the edge, where the rock has to stay under the ground.</summary>
    private static float Inward(float ring) => 1f - (1f - ring) * MathF.Sqrt(1f - ring);
    private static float Outward(float t) => 1f - MathF.Cbrt((1f - t) * (1f - t));

    /// <summary>How low the ground is around a place, as the triangles below it are larger than those above.</summary>
    private float Lowest(float x, float z, float around)
    {
        around = MathF.Min(around, Radius * 0.045f);
        return MathF.Min(TopAt(x, z), MathF.Min(MathF.Min(TopAt(x + around, z), TopAt(x - around, z)), MathF.Min(TopAt(x, z + around), TopAt(x, z - around))));
    }

    /// <summary>One point of the ground, or of the underside.</summary>
    /// <param name="low">The lowest point of all of the ground.</param>
    private Vector3 ShapedAt(int side, int ring, int s, float rim, float low)
    {
        (float z, float x) = MathF.SinCos(MathF.Tau * s / Segments);
        if (side == 0)
        {
            float far = RingAt(ring, _edges[s]);
            return Snap(new Vector3(x * far, TopAt(x * far, z * far), z * far));
        }
        float t = Inward(ring / (float)Under), r = _edges[s] * t, y = Below(x * r, z * r, t, rim * t);
        if (y > low - 2.5f)
            y = MathF.Min(y, Lowest(x * r, z * r, (1f - t) * Radius * 0.3f) - 2.5f * MathF.Min(1f, (1f - t) * 12f));
        return Snap(new Vector3(x * r, y, z * r));
    }

    /// <summary>Lowers whatever of the underside would still come through the ground. Its edge stays where it is.</summary>
    private void Sink()
    {
        int rim = Vertices.Length - Segments;
        for (int pass = 0; pass < 4; pass++)
        {
            bool all = true;
            for (int i = TopIndexCount; i < Indices.Length; i += 3)
            {
                Vector3 middle = (Vertices[Indices[i]] + Vertices[Indices[i + 1]] + Vertices[Indices[i + 2]]) / 3f;
                float over = middle.Y - GroundAt(middle.X, middle.Z);
                if (!(over > -0.05f))
                    continue;
                all = false;
                for (int k = 0; k < 3; k++)
                    if (Indices[i + k] is var v && v < rim)
                        Vertices[v] = Snap(Vertices[v] - new Vector3(0f, over + 0.6f, 0f));
            }
            if (all)
                break;
        }
    }

    /// <summary>Whether all around a place there is still land.</summary>
    private bool OnLand(Vector2 at, float around)
    {
        for (int i = 0; i < 12; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 12f);
            var p = at + new Vector2(cos, sin) * around;
            if (p.Length() is var far && far > 1f && far > EdgeAt(p.X / far, p.Y / far))
                return false;
        }
        return true;
    }

    /// <summary>How far below the middle of the island its underside is.</summary>
    /// <param name="t">How far out, from 0 in the middle to 1 at the edge.</param>
    private float Below(float x, float z, float t, float rim)
    {
        float rough = _noise.Fractal(x * 0.05f + 50f, z * 0.05f, 3), down = Underside switch
        {
            Underside.Cone => MathF.Pow(1f - t, 0.85f) * 0.94f + 0.1f * MathF.Sqrt(1f - t * t),
            // Steep steps, as the layers of the rock break off one by one
            Underside.Layers => MathF.Sqrt(1f - t * t) * 5f is var level && MathF.Floor(level) is var whole ? (whole + Smooth((level - whole) * 2.6f)) / 5f : 0f,
            Underside.Teeth => 0.42f * MathF.Sqrt(1f - t * t),
            Underside.Keel => MathF.Sqrt(1f - t * t) * (0.45f + 0.6f * Smooth(1f - MathF.Abs(x * MathF.Cos(_bearing) + z * MathF.Sin(_bearing)) / (Radius * 0.34f))),
            _ => MathF.Sqrt(1f - t * t),
        };
        // Deeper on one side than on the other
        down *= 1f + _lean * (x * MathF.Cos(_leaning) + z * MathF.Sin(_leaning)) / Radius;
        float edge = Smooth((1f - t) * 7f);
        float low = down * (Depth + rim) * (1f + 0.24f * rough) + edge * 2.4f * _noise.At(x * 0.19f + 3f, z * 0.19f);
        foreach (var (at, tall, wide) in _teeth)
            if (Vector2.Distance(at, new Vector2(x, z)) / wide is var away && away < 1f)
                low += tall * (1f - away) * (1f - away) * (1.2f - 0.2f * away) * edge;
        return rim - MathF.Min(low, Depth * 1.25f + rim);
    }

    private static (Vector2, float, float)[] TeethOf(ref Dice dice, Underside kind, float radius, float depth)
    {
        var teeth = new (Vector2, float, float)[(kind == Underside.Teeth ? 9 : 3) + dice.Next(5)];
        for (int i = 0; i < teeth.Length; i++)
        {
            var at = dice.InDisc(radius * 0.66f);
            float inner = 1f - at.Length() / radius;
            teeth[i] = (at, depth * (kind == Underside.Teeth ? dice.Between(0.3f, 0.8f) : dice.Between(0.12f, 0.3f)) * (0.35f + inner * 0.65f), radius * dice.Between(0.11f, 0.24f));
        }
        return teeth;
    }

    /// <summary>How far out the last round ring is, and which one that is.</summary>
    private float _round;
    private int _inner;

    /// <summary>How far from the middle a ring of the top is, in a direction in which the edge is this far away.</summary>
    private float RingAt(int ring, float edge) => ring <= _inner ? _round * ring / _inner : _round + (edge - _round) * (ring - _inner) / (Rings - _inner);

    /// <summary>Between which rings of the top a place in this segment is.</summary>
    private int RingOf(float x, float z, int s)
    {
        float u = _edges[s], v = _edges[(s + 1) % Segments];
        Vector2 p = _outer[s] / u, q = _outer[(s + 1) % Segments] / v;
        float area = p.X * q.Y - p.Y * q.X, a = (x * q.Y - z * q.X) / area, b = (p.X * z - p.Y * x) / area;
        if (a + b <= _round)
            return (int)((a + b) / _round * _inner);
        // Where the line between both corners of a ring goes through this place
        float du = u - _round, dv = v - _round, square = du * dv, linear = _round * (du + dv) - a * dv - b * du, rest = _round * (_round - a - b);
        float part = 2f * -rest / (linear + MathF.Sqrt(MathF.Max(0f, linear * linear - 4f * square * rest)));
        return _inner + (int)(part * (Rings - _inner));
    }

    /// <summary>In which segment and how far out a place is, measured along the triangles. Only on newer islands.</summary>
    private (int Segment, float Out) CellOf(float x, float z, int s)
    {
        for (int d = 0; d < 3; d++)
        {
            int at = ((s + d switch { 0 => 0, 1 => -1, _ => 1 }) % Segments + Segments) % Segments;
            Vector2 u = _outer[at], v = _outer[(at + 1) % Segments];
            float area = u.X * v.Y - u.Y * v.X, a = (x * v.Y - z * v.X) / area, b = (u.X * z - u.Y * x) / area;
            if (a >= -1e-3f && b >= -1e-3f)
                return (at, a + b);
        }
        return (s, 2f);
    }
}
