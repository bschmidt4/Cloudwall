using System.Collections.Concurrent;
using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>What the top of an island looks like.</summary>
/// <remarks>Those after Spires are only found where nobody ever built.</remarks>
public enum IslandStyle : byte { Rolling, Bowl, Terraces, Ridge, Spires, Level, Dunes, Crater, Mesas, Peak }

/// <summary>Town: a large one, for all buildings of an island. Chest: where one stands by itself in the open.</summary>
public enum SiteKind : byte { Wind, Vault, Ruin, Town, Chest }

/// <summary>A level place on an island where something stands.</summary>
public readonly record struct IslandSite(SiteKind Kind, Vector3 At, float Radius);

/// <summary>
/// A cloud island's solid shape, built entirely from its seed: ground on top, tapering rock
/// below. Server and client each build it and must get the same result.
/// </summary>
public sealed partial class IslandShape : IFooting
{
    /// <summary>Larger ones are only found far out. They hold more, and are more dangerous.</summary>
    public const float FarFrom = 100f;
    /// <summary>The hills of islands up to this size are as wide as those on land. Larger ones have wider hills, or they would be too steep.</summary>
    private const float Usual = 85f;
    /// <summary>How many triangles there are around it, and from the middle to the edge, above and below. More on far islands.</summary>
    private readonly int Segments = 96, Rings = 28, Under = 28;
    /// <summary>How far around a site the ground is level too, and over how many meters it then goes back to normal.</summary>
    private const float SiteBlend = 8f;
    /// <summary>More on far islands, whose triangles are larger.</summary>
    private float SiteRoom => Far ? 9f : 5f;

    public float Radius { get; }
    public bool Far => Radius > FarFrom;
    public float Depth { get; }
    public IslandStyle Style { get; }
    /// <summary>What grows there.</summary>
    public Biome Biome { get; }
    /// <summary>What an island without buildings is about, or null on all others.</summary>
    public Nature? Nature { get; }
    public string Name { get; }
    public IReadOnlyList<IslandSite> Sites { get; }
    public Vector3[] Vertices { get; }
    /// <summary>Triangles, clockwise from outside. The first <see cref="TopIndexCount"/> indices are the walkable top.</summary>
    public int[] Indices { get; }
    public int TopIndexCount { get; }

    private readonly Noise _noise;
    private readonly uint _seed;
    public uint Seed => _seed;
    private readonly float _ridge;
    private readonly (Vector2 At, float Height, float Width)[] _spires = [];

    private static readonly ConcurrentDictionary<(uint, float), WeakReference<IslandShape>> Known = new();

    /// <summary>The shape of an island. Working one out takes several milliseconds, so whoever needs the same one shares it.</summary>
    public static IslandShape Of(uint seed, float radius)
    {
        if (Known.TryGetValue((seed, radius), out var known) && known.TryGetTarget(out var shape))
            return shape;
        foreach (var (key, old) in Known)
            if (!old.TryGetTarget(out _))
                Known.TryRemove(key, out _);
        shape = new IslandShape(seed, radius);
        Known[(seed, radius)] = new(shape);
        return shape;
    }

    public IslandShape(uint seed, float radius)
    {
        _seed = seed;
        _rooted = new(GrowRooted);
        _ruins = new(Build);
        _vault = new(PlanVault);
        _town = new(PlanTown);
        _relic = new(PlanRelic);
        _people = new(() => new Towns.Islanders(seed, radius, Town));
        _walls = new(() => [.. _ruins.Value.Walls, .. _vault.Value.Walls, .. (Town ?? Relic)?.Solids ?? []]);
        _nearWalls = new(() => new Nearby<Building.SolidBox>(Walls, radius, w => (Flat(w.Center), w.Size.Length() / 2f)));
        _nearPlots = new(() => new Nearby<Towns.Plot>((Town ?? Relic) is { } built ? [.. built.Plots, .. built.Meadows] : [], radius, p => (p.At, p.Half.Length())));
        _hideout = new(PlanHideout);
        _camp = new(BuildCamp);
        Radius = radius;
        Theme = ThemeOf(seed, radius);
        Wonders = Wonders.On(seed, radius);
        _embers = new(LayFires);
        if (Far)
            (Segments, Rings, Under) = (128, 40, 14);
        Depth = radius * 0.7f;
        _noise = new Noise(seed);
        var dice = new Dice(seed);
        Style = (IslandStyle)dice.Next(5);
        Biome = (Biome)(1 + dice.Next(5));
        // Snow huts stand in the snow, and what is grown in rows needs green land.
        if (Theme == Towns.IslandTheme.Igloos)
            Biome = Biome.Mountains;
        else if (Theme is Towns.IslandTheme.Vineyard or Towns.IslandTheme.Orchard && Biome is Biome.Canyon or Biome.Mountains)
            Biome = Biome.Meadow;
        else if (Theme == Towns.IslandTheme.Harbor && Biome == Biome.Mountains && IsCrafted(radius))
            Biome = Biome.Highlands;
        Name = NameFrom(ref dice, Style);
        if (Theme == Towns.IslandTheme.Wild)
        {
            Nature = new Nature(seed, Wonders.Snows);
            (Style, Biome) = (Nature.Style, Nature.Ground);
        }
        _ridge = dice.Between(0f, MathF.PI);
        if (_shaped = IsCrafted(radius))
        {
            var form = DiceFor(40, 0);
            Outline = OutlineFor(Theme, form.Next(14));
            Underside = (Underside)form.Next(5);
            _bearing = form.Between(0f, MathF.Tau);
            _many = Outline switch { Outline.Arms => 3 + form.Next(3), Outline.Broken => 5 + form.Next(3), Outline.Headlands => 2 + form.Next(3), _ => 2 + form.Next(2) };
            _deep = Outline switch { Outline.Long => form.Between(0.6f, 0.75f), Outline.Arms => form.Between(0.35f, 0.6f), _ => form.Between(0.42f, 0.62f) };
            // Not where hills are cut into steps already
            _cliff = Style is IslandStyle.Terraces or IslandStyle.Mesas or IslandStyle.Dunes || form.Next(5) < 2 ? 0f : form.Between(3.5f, 7.5f) * MathF.Max(1f, radius / Usual);
            _reach = form.Between(34f, 60f) * MathF.Max(1f, radius / Usual);
            // Some hang far down, and some are hardly more than a crust.
            Depth *= form.Between(0.6f, 1.25f);
            _teeth = TeethOf(ref form, Underside, radius, Depth);
            (_lean, _leaning) = (form.Between(0.1f, 0.55f), form.Between(0f, MathF.Tau));
        }
        Landform = FormOf();
        if (Landform is Landform.Islets or Landform.Hanging)
            (Outline, _deep, _cliff) = (Outline.Small, 0.62f, 0f);
        else if (Landform == Landform.Volcano)
            (Outline, _cliff, Style) = (Outline.Round, 0f, IslandStyle.Rolling);
        else if (Landform == Landform.Shaft)
            (Outline, _cliff, Style, Depth) = (Outline.Round, 0f, IslandStyle.Rolling, PitDeep * 1.3f + 9f);
        else if (Landform == Landform.Spores)
            (_cliff, Style) = (0f, IslandStyle.Rolling);
        if (Style == IslandStyle.Spires)
        {
            float larger = MathF.Max(1f, radius / Usual);
            _spires = new (Vector2, float, float)[4 + dice.Next(4) + (Far ? 5 : 0)];
            for (int i = 0; i < _spires.Length; i++)
                _spires[i] = (dice.InDisc(radius * 0.7f), dice.Between(9f, 18f) * larger, dice.Between(9f, 13f) * larger);
        }
        Sites = Theme switch { Towns.IslandTheme.Vault => PlaceSites(ref dice), Towns.IslandTheme.Wild => PlaceWild(), _ => PlaceTown() };
        if (_shaped)
            _peaks = PeaksOf();
        if (!HasVault)
            Name = TitleOf();
        if (Wonders.Stream != StreamKind.None && (_stream = PlanStream()).Length == 0)
            Wonders = Wonders with { Stream = StreamKind.None };
        // A bed that is only a few meters wide would fall through between larger triangles.
        if (_stream.Length > 0 || Lay is { Relief: not Towns.Relief.Flat })
            (Segments, Rings) = Far ? (240, 80) : (168, 56);
        if (_shaped)
            (Segments, Rings, Under) = Far ? (288, 88, 30) : (216, 60, 26);

        _edges = new float[Segments];
        for (int s = 0; s < Segments; s++)
            _edges[s] = MathF.SinCos(MathF.Tau * s / Segments) is var (sin, cos) ? EdgeAt(cos, sin) : 0f;
        _outer = [.. _edges.Select((far, s) => MathF.SinCos(MathF.Tau * s / Segments) is var (sin, cos) ? new Vector2(cos * far, sin * far) : default)];
        if (_shaped)
        {
            (_kinds, _drops) = (new float[Segments], new float[Segments]);
            for (int s = 0; s < Segments; s++)
            {
                (float sin, float cos) = MathF.SinCos(MathF.Tau * s / Segments);
                (_kinds[s], _drops[s]) = (_noise.Fractal(cos * 2.3f - 60f, sin * 2.3f + 13f, 2), _noise.At(cos * 3f, sin * 3f - 30f));
            }
            // Rings are round as far as towns reach, and only those farther out follow the outline.
            _round = _edges.Min() * 0.97f;
            _inner = Math.Clamp((int)MathF.Round(Rings * _round / (_edges.Average() * 0.6f + _edges.Max() * 0.4f)), Rings / 3, Rings - 6);
        }
        var rims = new float[Segments];
        for (int s = 0; s < Segments; s++)
            rims[s] = MathF.SinCos(MathF.Tau * s / Segments) is var (sin, cos) && _edges[s] is var far ? TopAt(cos * far, sin * far) : 0f;
        float low = float.MaxValue;
        var vertices = new List<Vector3>();
        for (int side = 0; side < 2; side++)
        {
            // A shaft is deepest in the middle, so the rock below has to know of it from there on.
            if (side == 1 && Landform == Landform.Shaft)
                low = vertices.Min(v => v.Y);
            vertices.Add(Snap(new Vector3(0, side == 0 ? TopAt(0, 0) : _shaped ? MathF.Min(Below(0f, 0f, 0f, 0f), low - 2.5f) : -Depth, 0)));
            int rings = side == 0 ? Rings : Under;
            if (_shaped)
            {
                // The many points of these are worked out side by side.
                if (side == 1)
                    low = vertices.Min(v => v.Y);
                var some = new Vector3[rings * Segments];
                System.Threading.Tasks.Parallel.For(0, rings, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, row =>
                {
                    for (int s = 0; s < Segments; s++)
                        some[row * Segments + s] = ShapedAt(side, row + 1, s, rims[s], low);
                });
                vertices.AddRange(some);
                continue;
            }
            for (int ring = 1; ring <= rings; ring++)
                for (int s = 0; s < Segments; s++)
                {
                    float angle = MathF.Tau * s / Segments, t = ring / (float)rings;
                    float x = MathF.Cos(angle), z = MathF.Sin(angle), edge = _edges[s], r = edge * t;
                    float rim = rims[s];
                    float y = side == 0
                        ? TopAt(x * r, z * r)
                        : rim - (Depth + rim) * MathF.Sqrt(1f - t * t) * (1f + 0.25f * _noise.At(x * r * 0.12f + 50f, z * r * 0.12f));
                    vertices.Add(Snap(new Vector3(x * r, y, z * r)));
                }
        }
        Vertices = [.. vertices];

        var indices = new List<int>();
        AddSide(indices, 0, Rings, flip: false);
        TopIndexCount = indices.Count;
        AddSide(indices, 1 + Rings * Segments, Under, flip: true);
        Indices = [.. indices];
        if (_shaped)
            Sink();
        Highest = Vertices.Max(v => v.Y);
        if (Sites[0].Kind == SiteKind.Town)
            Highest = MathF.Max(Highest, Sites[0].At.Y + (Lay?.Highest ?? 0f) + Roofs);
    }

    /// <summary>The highest point above the island's origin. With buildings, a little above the highest of them.</summary>
    public float Highest { get; }

    public IslandSite Site(SiteKind kind) => Sites.First(s => s.Kind == kind);

    /// <summary>About how high the ground is above the island's origin. The solid ground is made of triangles between such points,
    /// so ask <see cref="GroundAt"/> for where something stands.</summary>
    public float TopAt(float x, float z)
    {
        float height = Wild(x, z), free = 1f;
        foreach (var site in Sites ?? [])
        {
            float away = Vector2.Distance(new(x, z), new(site.At.X, site.At.Z)) - site.Radius - SiteRoom;
            float level = site.At.Y;
            if (site.Kind == SiteKind.Town && Lay is { } lay && away < BlendOf(site))
                level += lay.Above(new Vector2(x - site.At.X, z - site.At.Z));
            if (away <= 0f)
                return level;
            if (BlendOf(site) is var blend && away < blend)
            {
                height += (level - height) * (1f - Smooth(away / blend));
                free = MathF.Min(free, Smooth(away / blend * 1.6f - 0.3f));
            }
        }
        if (_shaped)
            height += Shaping(x, z, free);
        return Cut(x, z, height);
    }

    /// <summary>The ground without any sites.</summary>
    private float Wild(float x, float z) => !Follows ? Formed(x, z) : Landform == Landform.Volcano ? Formed(x, z) * Math.Clamp(MathF.Sqrt(x * x + z * z) / (Radius * 0.58f), 0.15f, 1f) + Cone(x, z) : Landform == Landform.Shaft ? Pit(x, z, Formed(x, z)) : Formed(x, z) + Cliffs(x, z);

    private float Formed(float x, float z) => Nature is { } nature ? Bare(x, z) * nature.Relief + Swell(x, z) : Bare(x, z);

    private float Bare(float x, float z)
    {
        float wide = 0.03f * MathF.Min(1f, Usual / Radius), hills = _noise.Fractal(x * wide, z * wide, 3), out2 = (x * x + z * z) / (Radius * Radius);
        switch (Style)
        {
            case IslandStyle.Bowl:
                return Radius * (0.15f * (out2 - 0.4f) + 0.05f * hills);
            case IslandStyle.Terraces:
            {
                const float step = 3.5f;
                float level = hills * Radius * 0.28f / step, whole = MathF.Floor(level);
                return (whole + Smooth((level - whole - 0.7f) / 0.3f)) * step;
            }
            case IslandStyle.Ridge:
            {
                float across = MathF.Abs(x * MathF.Cos(_ridge) + z * MathF.Sin(_ridge)) / Radius;
                return Radius * (0.3f * Smooth(1f - across * 1.8f) - 0.08f + 0.07f * hills);
            }
            case IslandStyle.Spires:
            {
                float height = hills * Radius * 0.08f;
                foreach (var (at, tall, width) in _spires)
                    height += tall * (_shaped ? Horn(x - at.X, z - at.Y, width) : Smooth(1f - Vector2.Distance(at, new(x, z)) / width));
                return height;
            }
            case IslandStyle.Level:
                return hills * Radius * 0.035f;
            case IslandStyle.Dunes:
            {
                // Long waves of sand that lean over a little
                float along = (x * MathF.Cos(_ridge) + z * MathF.Sin(_ridge)) / (34f * MathF.Max(1f, Radius / Usual)) + _noise.At(x * 0.012f, z * 0.012f) * 0.9f, part = along - MathF.Floor(along);
                float wave = part < 0.68f ? Smooth(part / 0.68f) : Smooth((1f - part) / 0.32f);
                return (wave * (0.6f + 0.4f * _noise.At(x * 0.02f + 9f, z * 0.02f)) * 4.6f + hills * 2f) * MathF.Max(1f, Radius / Usual);
            }
            case IslandStyle.Crater:
            {
                float rim = (MathF.Sqrt(out2) - 0.6f) / 0.27f;
                return Radius * (0.17f * Smooth(1f - MathF.Abs(rim)) + 0.05f * hills);
            }
            case IslandStyle.Mesas:
                // Level on top and below, with a way up where the slope is long
                return Radius * (0.13f * Smooth((hills - 0.02f) / 0.16f) + 0.03f * hills);
            case IslandStyle.Peak:
                return Radius * (0.34f * Smooth(1f - MathF.Sqrt(out2) / 0.72f) - 0.03f + 0.06f * hills);
            default:
                return hills * Radius * 0.13f;
        }
    }

    /// <summary>A rock that stands up from the land, from 0 to 1. Each has edges and a ledge of its own.</summary>
    private float Horn(float x, float z, float width)
    {
        float far = MathF.Sqrt(x * x + z * z) / width, own = width * 37f, angle = MathF.Atan2(z, x);
        if (far >= 1.4f)
            return 0f;
        float edges = 0.16f * MathF.Abs(MathF.Sin(angle * 2.5f + own)) + 0.22f * MathF.Sin(angle + own * 3f) + 0.12f * _noise.At((x + own) * 0.22f, z * 0.22f), up = Math.Clamp(1f - far * (1f + edges), 0f, 1f);
        float ledge = 0.3f + 0.3f * (own - MathF.Floor(own));
        return up < ledge ? 0.62f * Smooth(up / ledge * 1.5f) : 0.62f + 0.38f * Smooth((up - ledge) / (0.85f - ledge));
    }

    private IslandSite[] PlaceSites(ref Dice dice)
    {
        var sites = new List<IslandSite>();
        void Place(ref Dice dice, SiteKind kind, float radius, float least, float most)
        {
            for (int i = 0; i < 400; i++)
            {
                float angle = dice.Between(0f, MathF.Tau), far = Radius * dice.Between(least, most);
                far = MathF.Min(far, EdgeAt(MathF.Cos(angle), MathF.Sin(angle)) - radius - 3f);
                Vector2 at = new(MathF.Round(MathF.Cos(angle) * far * 4f) / 4f, MathF.Round(MathF.Sin(angle) * far * 4f) / 4f);
                // The more often that fails, the closer together they may be.
                float apart = 2f * SiteRoom + SiteBlend * (1f - i / 400f);
                if (sites.All(s => Vector2.Distance(at, new(s.At.X, s.At.Z)) > s.Radius + radius + apart) && (!_shaped || OnLand(at, radius + 2.5f)))
                {
                    sites.Add(new IslandSite(kind, new Vector3(at.X, MathF.Round(Wild(at.X, at.Y) * 256f) / 256f, at.Y), radius));
                    return;
                }
            }
        }
        Place(ref dice, SiteKind.Vault, 8f, 0f, 0.2f);
        Place(ref dice, SiteKind.Wind, 4f, 0.45f, 0.7f);
        for (int i = Far ? 4 + (int)((Radius - FarFrom) / 20f) : 3; i > 0; i--)
            Place(ref dice, SiteKind.Ruin, 5f, Far ? 0.2f : 0.3f, Far ? 0.85f : 0.7f);
        return [.. sites];
    }

    internal static Nature NatureOf(uint seed, float radius) => new(seed, Wonders.On(seed, radius).Snows);

    /// <summary>Height of the solid ground above the island's origin, or NaN past its edge.</summary>
    public float GroundAt(float x, float z) => SurfaceAt(x, z, 0, Rings);

    /// <summary>The same for people and animals that live there, who also stand on what guns are on.</summary>
    public float GroundNear(float x, float z, float near)
    {
        if (Theme is not (Towns.IslandTheme.Vault or Towns.IslandTheme.Wild) && Town is { Guns: { Count: > 0 } guns })
            foreach (var gun in guns)
                if (Vector2.DistanceSquared(new Vector2(x, z), new Vector2(gun.At.X, gun.At.Z)) < gun.Room * gun.Room)
                    return gun.At.Y;
        return GroundAt(x, z);
    }

    /// <summary>Whether a box that stands upright reaches into its rock or soil. Trees and walls don't count.</summary>
    public bool Meets(in Building.SolidBox box)
    {
        foreach (var core in Relic?.Cores ?? [])
            if (core.Overlaps(box, 0f))
                return true;
        float reach = new Vector2(box.Size.X, box.Size.Z).Length() / 2f, low = box.Center.Y - box.Size.Y / 2f, high = box.Center.Y + box.Size.Y / 2f;
        if (new Vector2(box.Center.X, box.Center.Z).Length() > Radius + reach || low > Highest || high < Depth * -1.3f)
            return false;
        // Asks at enough points that nothing worth stopping for fits in between.
        int wide = Math.Max(1, (int)MathF.Ceiling(box.Size.X / 0.75f)), deep = Math.Max(1, (int)MathF.Ceiling(box.Size.Z / 0.75f));
        for (int i = 0; i <= wide; i++)
            for (int k = 0; k <= deep; k++)
            {
                var at = box.Center + Vector3.Transform(new Vector3(((float)i / wide - 0.5f) * box.Size.X, 0f, ((float)k / deep - 0.5f) * box.Size.Z), box.Turn);
                float top = GroundAt(at.X, at.Z);
                if (top >= low && SurfaceAt(at.X, at.Z, 1 + Rings * Segments, Under) <= high)
                    return true;
            }
        return false;
    }

    /// <param name="start">The first vertex of its top or its underside, which has this many rings.</param>
    private float SurfaceAt(float x, float z, int start, int rings)
    {
        float far = MathF.Sqrt(x * x + z * z), turn = MathF.Atan2(z, x) / MathF.Tau * Segments;
        int s = (int)MathF.Floor(turn);
        int near;
        if (_shaped)
        {
            (s, float part) = CellOf(x, z, s);
            if (part > 1.002f)
                return float.NaN;
            near = Math.Clamp(start == 0 ? RingOf(x, z, s) : (int)(Outward(MathF.Min(part, 1f)) * rings), 0, rings - 1);
        }
        else
            near = Math.Clamp((int)(far / (far < 1e-4f ? Radius : EdgeAt(x / far, z / far)) * rings), 0, rings - 1);
        for (int d = 0; d < 9; d++)
        {
            // The cell it should be in first, and then its neighbors, as the edges between cells aren't quite straight.
            int ring = near + (d / 3) switch { 0 => 0, 1 => -1, _ => 1 }, at = s + (d % 3) switch { 0 => 0, 1 => -1, _ => 1 };
            if (ring < 0 || ring >= rings)
                continue;
            if (ring == 0 ? Over(x, z, start, start + At(1, at), start + At(1, at + 1), out float y)
                : Over(x, z, start + At(ring, at), start + At(ring + 1, at), start + At(ring + 1, at + 1), out y) || Over(x, z, start + At(ring, at), start + At(ring + 1, at + 1), start + At(ring, at + 1), out y))
                return y;
        }
        return float.NaN;
    }

    private bool Over(float x, float z, int a, int b, int c, out float y)
    {
        Vector3 p = Vertices[a], u = Vertices[b] - p, v = Vertices[c] - p;
        float area = u.X * v.Z - u.Z * v.X, dx = x - p.X, dz = z - p.Z;
        float i = (dx * v.Z - dz * v.X) / area, j = (u.X * dz - u.Z * dx) / area;
        y = p.Y + u.Y * i + v.Y * j;
        return i >= -1e-3f && j >= -1e-3f && i + j <= 1.001f;
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private float EdgeAt(float dirX, float dirZ) => _shaped ? ShapedEdge(dirX, dirZ) : Radius * (0.86f + 0.14f * _noise.Fractal(dirX * 1.7f + 31f, dirZ * 1.7f, 2));

    /// <summary>Rounds to 1/256 m to absorb tiny differences between processors.</summary>
    private static Vector3 Snap(Vector3 v) =>
        new(MathF.Round(v.X * 256f) / 256f, MathF.Round(v.Y * 256f) / 256f, MathF.Round(v.Z * 256f) / 256f);

    /// <summary>The vertex of the top at a ring from 1 and a segment.</summary>
    private int At(int ring, int s) => 1 + (ring - 1) * Segments + (s % Segments + Segments) % Segments;

    private void AddSide(List<int> indices, int start, int rings, bool flip)
    {
        void Triangle(int a, int b, int c)
        {
            indices.Add(start + a);
            indices.Add(start + (flip ? c : b));
            indices.Add(start + (flip ? b : c));
        }
        for (int s = 0; s < Segments; s++)
        {
            Triangle(0, At(1, s), At(1, s + 1));
            for (int ring = 1; ring < rings; ring++)
            {
                Triangle(At(ring, s), At(ring + 1, s), At(ring + 1, s + 1));
                Triangle(At(ring, s), At(ring + 1, s + 1), At(ring, s + 1));
            }
        }
    }

    private static readonly string[] First = ["Ae", "Bel", "Cor", "Dae", "El", "Fen", "Gal", "Hae", "Il", "Ka", "Lor", "Mae", "Nim", "Or", "Pel", "Ru", "Sol", "Tha", "Ul", "Ve", "Wyn", "Ys", "Zeph"],
        Middle = ["", "", "la", "ri", "no", "sha", "ve", "mi", "dra", "lo"], Last = ["dor", "lin", "mar", "neth", "ra", "rion", "sil", "thas", "vane", "wen", "lune", "mere"];
    private static readonly string[][] Kinds = [["Fields", "Meads", "Hills"], ["Hollow", "Cradle", "Basin"], ["Steps", "Stair", "Shelves"], ["Spine", "Crest", "Ridge"], ["Teeth", "Needles", "Spires"]];

    private static string NameFrom(ref Dice dice, IslandStyle style)
    {
        string name = First[dice.Next(First.Length)] + Middle[dice.Next(Middle.Length)] + Last[dice.Next(Last.Length)], kind = Kinds[(int)style][dice.Next(3)];
        return dice.Next(2) == 0 ? $"The {kind} of {name}" : $"{name} {kind}";
    }
}

/// <summary>Random numbers from a seed that are the same on every computer.</summary>
public struct Dice(uint seed)
{
    /// <summary>From something that nobody may be able to guess, not even by trying every seed until the first few numbers match.</summary>
    /// <param name="what">A different number for each use.</param>
    public static Dice Secret(ulong secret, uint what) => new(0) { _state = secret ^ what * 0xD6E8FEB86659FD93UL };

    private ulong _state = seed + 0x9E3779B97F4A7C15UL;

    public uint Roll()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (uint)((z ^ (z >> 31)) >> 32);
    }

    /// <summary>From 0 up to but without the limit.</summary>
    public int Next(int limit) => (int)((ulong)Roll() * (uint)limit >> 32);
    public float Between(float least, float most) => least + (most - least) * (Roll() >> 8) / 16777216f;

    public Vector2 InDisc(float radius)
    {
        float angle = Between(0f, MathF.Tau), far = radius * MathF.Sqrt(Between(0f, 1f));
        return new Vector2(MathF.Cos(angle) * far, MathF.Sin(angle) * far);
    }
}
