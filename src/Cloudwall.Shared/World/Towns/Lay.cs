using System.Numerics;

namespace Cloudwall.Shared.World.Towns;

/// <summary>How the land below a town rises and falls. Halves: an upper and a lower town. Tiers: levels around a hill. Crag: a steep rock with a flat top.</summary>
public enum Relief : byte { Flat, Hill, Slope, Ridge, Valley, Bowl, Steps, Tiers, Halves, Knolls, Waves, Crag }

/// <summary>What the roads of a town look like on a map.</summary>
public enum Web : byte { Star, Street, Grid, Ladder, Crooked, Crescent, Hamlets, Twin, Spiral, Switchback, Rim, Fork, Cross, Scattered }

/// <summary>How one gets from where people arrive to the middle of a place. Fork: on two ways. Trail: nothing but grass that nobody built on.</summary>
public enum Approach : byte { Straight, Winding, Arc, Zigzag, Wander, Fork, Trail }

/// <summary>Where homes stand that belong to no road.</summary>
public enum Grouping : byte { Loose, Rows, Clusters, Arc, Along, Rim, Uphill, OneSide }

/// <summary>What an open place looks like from above.</summary>
public enum Court : byte { Round, Square, Long, Cross, Patches, Wedge }

/// <summary>How high houses are. Rising: the closer to the middle the higher. Falling: the other way around.</summary>
public enum Skyline : byte { Low, Mixed, Tall, Towers, Rising, Falling }

/// <summary>What roads are laid with: one piece, slabs with gaps, or single stones to step on.</summary>
public enum Paving : byte { Whole, Slabs, Stones }

/// <summary>
/// How a town lies in its land, decided before anything is built, because the ground is shaped after it: where its middle is, how the
/// land rises and falls, and which pattern its roads and houses follow. Measured from the middle of the level that it all began with.
/// </summary>
public sealed class Lay
{
    public Relief Relief { get; }
    /// <summary>What the land does besides that, only half as much.</summary>
    public Relief Second { get; }
    public Web Web { get; }
    public Approach Approach { get; }
    public Grouping Grouping { get; }
    public Court Court { get; }
    public Skyline Skyline { get; }
    public Paving Paving { get; }
    /// <summary>Where the middle of the town is, and how far around it there is room.</summary>
    public Vector2 Focus { get; }
    public float Reach { get; }
    /// <summary>How far the town is turned away from where people arrive.</summary>
    public float Turn { get; }
    /// <summary>The direction that streets and fields follow.</summary>
    public float Grain { get; }
    /// <summary>Whether a wall goes around a city, whether houses stand on blocks of stone even on level ground, and whether narrow ways lead to their doors.</summary>
    public bool Walled { get; }
    public bool Podiums { get; }
    /// <summary>Whether what is under houses on a slope is posts of wood instead of stone.</summary>
    public bool Stilts { get; }
    public bool Lanes { get; }
    /// <summary>What once stood where ruins are: 0 for a castle, 1 for a town, and otherwise a holy place.</summary>
    public int Ruin { get; }
    /// <summary>Whether large things only stand where the ground is level, because animals live inside of them.</summary>
    public bool Even { get; }
    /// <summary>How much space there is between houses, from 0 for none.</summary>
    public float Loose { get; }
    /// <summary>All open places. The first is the one in the middle.</summary>
    public IReadOnlyList<(Vector2 At, float Radius)> Courts { get; }
    /// <summary>Water in the middle of a harbor, or null.</summary>
    public Cove? Cove { get; private set; }
    /// <summary>The highest and the lowest ground, compared to where it all began.</summary>
    public float Highest { get; private set; }
    public float Lowest { get; private set; }

    private readonly float _room, _phase, _wide, _shift;
    private readonly int _levels;
    private readonly Vector2 _peak, _along, _across;
    private readonly (Vector2 At, float Wide, float High)[] _knolls;
    private readonly Noise _noise;
    private readonly List<(Vector2 At, float Radius, float Blend, float High)> _pads = [];
    private float _high;

    /// <param name="room">How far the ground reaches that things can be built on.</param>
    /// <param name="landing">Where people arrive.</param>
    /// <param name="crafted">Whether the island is one of the newer ones, see <see cref="IslandShape.IsCrafted"/>.</param>
    public Lay(IslandTheme theme, uint seed, float room, Vector2 landing, bool crafted = true)
    {
        var dice = new Dice(seed ^ 0x1A7E57u);
        _noise = new Noise(seed ^ 0x55AAu);
        _room = room;
        bool still = theme is IslandTheme.Labyrinth or IslandTheme.Chess, fort = theme is IslandTheme.Castle or IslandTheme.Fortress or IslandTheme.Prison or IslandTheme.Stockade;
        Even = theme is IslandTheme.Menagerie or IslandTheme.Ranch or IslandTheme.Farm or IslandTheme.Vineyard or IslandTheme.Orchard or IslandTheme.Sawmill;
        Web = (Web)dice.Next(14);
        Approach = (Approach)dice.Next(7);
        Grouping = (Grouping)dice.Next(8);
        Court = (Court)dice.Next(6);
        Skyline = dice.Next(12) switch { 0 => Skyline.Low, 1 or 2 => Skyline.Mixed, < 6 => Skyline.Tall, < 8 => Skyline.Towers, < 10 => Skyline.Rising, _ => Skyline.Falling };
        Paving = dice.Next(5) switch { 0 => Paving.Slabs, 1 => Paving.Stones, _ => Paving.Whole };
        Grain = dice.Between(0f, MathF.Tau);
        Walled = theme == IslandTheme.City && dice.Next(3) == 0 && room > 36f;
        Podiums = dice.Next(4) == 0;
        Lanes = dice.Next(3) != 0;
        Stilts = dice.Next(5) == 0;
        Loose = dice.Between(0f, 1f);
        Ruin = theme == IslandTheme.Ruins ? dice.Next(4) : -1;
        fort |= Walled || Ruin == 0;

        // Away from the middle of the island, as far as there is still room for all of it
        float least = MathF.Max(fort ? 31f : 26f, room * (fort ? 0.78f : 0.68f)), away = still ? 0f : MathF.Max(0f, room - least) * MathF.Sqrt(dice.Between(0f, 1f));
        Focus = Round(Toward(dice.Between(0f, MathF.Tau)) * away);
        Reach = MathF.Floor((room - Focus.Length()) * 4f) / 4f;
        Turn = still ? 0f : dice.Between(-1f, 1f) * (theme == IslandTheme.Fortress ? 0.3f : fort ? 0.6f : 1.1f);

        // The way to a gate is straight where there is no room between the walls and those who arrive.
        if (fort && Vector2.Distance(Focus, landing) < Reach + 3f)
            Turn = 0f;

        (_along, _across) = (Toward(Grain), new Vector2(Toward(Grain).Y, -Toward(Grain).X));
        _phase = dice.Between(0f, 100f);
        _wide = room * dice.Between(0.55f, 1.05f);
        _shift = room * dice.Between(-0.35f, 0.35f);
        _levels = 2 + dice.Next(3);
        _peak = Toward(dice.Between(0f, MathF.Tau)) * room * dice.Between(0f, 0.55f);
        if (dice.Next(3) == 0)
            _peak = Focus;
        _knolls = new (Vector2, float, float)[3 + dice.Next(4)];
        for (int i = 0; i < _knolls.Length; i++)
            _knolls[i] = (dice.InDisc(room * 0.9f), room * dice.Between(0.28f, 0.5f), dice.Between(0.45f, 1f));
        Relief = Even ? dice.Next(7) switch { 0 => Relief.Flat, 1 or 2 => Relief.Steps, 3 => Relief.Tiers, 4 or 5 => Relief.Halves, _ => Relief.Crag } : dice.Next(9) == 0 ? Relief.Flat : (Relief)(1 + dice.Next(11));
        Second = Even || dice.Next(2) == 0 ? Relief.Flat : (Relief)(1 + dice.Next(11));
        if (theme == IslandTheme.Labyrinth)
            (Relief, Second) = (Relief.Flat, Relief.Flat);

        float square = Math.Clamp(Reach * dice.Between(0.13f, 0.26f), 5f, theme == IslandTheme.City ? 14f : 11f);
        var courts = new List<(Vector2 At, float Radius)> { (Focus, square) };
        if ((theme is IslandTheme.Village or IslandTheme.City || Ruin == 1) && !Walled)
            for (int i = Web switch { Web.Hamlets => 2 + dice.Next(3), Web.Twin => 1, _ => 0 }, tries = 0; i > 0 && tries < 80; tries++)
            {
                float size = Web == Web.Twin ? square * dice.Between(0.6f, 1f) : dice.Between(4f, 6f);
                var at = Round(dice.InDisc(room - size - 7f));
                if (Vector2.Distance(at, landing) < size + 12f || courts.Exists(c => Vector2.Distance(c.At, at) < c.Radius + size + (tries < 50 ? 20f : 13f)))
                    continue;
                courts.Add((at, size));
                i--;
            }
        Courts = courts;

        // Whatever has to be level: where people arrive, open places, and everything within a wall
        float core = fort ? Reach - (theme == IslandTheme.Fortress ? 1f : 4.5f) : theme switch
        {
            IslandTheme.Arena or IslandTheme.Theatre or IslandTheme.Chess or IslandTheme.Garden => Reach * 0.82f,
            IslandTheme.Quarry => Reach * 0.9f,
            IslandTheme.Henge or IslandTheme.Spiral or IslandTheme.Pyramid => Reach * 0.6f,
            IslandTheme.Monastery or IslandTheme.Baths or IslandTheme.Palace or IslandTheme.Temple or IslandTheme.Harbor => MathF.Max(10f, Reach * 0.42f),
            IslandTheme.Village or IslandTheme.City or IslandTheme.Ruins or IslandTheme.Lone => square + 2.5f,
            _ => Math.Clamp(Reach * 0.22f + 3f, 8.5f, 14f),
        };
        _high = Relief == Relief.Flat ? 0f : room * dice.Between(0.26f, 0.7f);
        (Vector2 At, Vector2 Half, float Yaw)? water = null;
        if (crafted && theme == IslandTheme.Harbor)
        {
            // Behind the quay, as seen from where people arrive. See TownPlan.Harbor.
            float yaw = MathF.Atan2(landing.X - Focus.X, landing.Y - Focus.Y) + Turn, quay = Math.Clamp(Reach * 0.17f, 4.6f, 8f);
            var half = new Vector2(Math.Clamp(Reach * 0.48f, 11f, 28f), Math.Clamp(Reach * 0.27f, 7f, 15f));
            water = (Focus + Toward(yaw) * (Reach * 0.2f - quay - 2.2f - half.Y), half, yaw);
        }
        float steepest = Relief is Relief.Steps or Relief.Tiers or Relief.Halves or Relief.Crag ? 0.94f : 0.82f;
        for (int i = 0; i < 7 && _high > 0f; i++)
        {
            _pads.Clear();
            var pads = courts.Select((c, n) => (c.At, Radius: n == 0 ? core : c.Radius + 2f)).Append((At: landing, Radius: 5.5f)).ToList();
            if (water is { } wet)
                pads.Insert(1, (wet.At, wet.Half.Length() * 0.92f + 2f));
            // The way through the gate stays level if there is no room for a slope before it.
            bool close = Vector2.Distance(Focus, landing) < core + 5.5f + (fort ? MathF.Max(11f, room * 0.26f) : 3f);
            _pads.AddRange(pads.Select((p, n) => (p.At, p.Radius, MathF.Max(11f, room * 0.26f), Raw(close && n == pads.Count - 1 || water != null && n == 1 ? Focus : p.At) * _high)));
            float steep = Steepest();
            if (steep <= steepest)
                break;
            _high = i == 6 ? 0f : _high * MathF.Max(0.4f, steepest / steep * 0.97f);
        }
        _high = MathF.Round(_high * 256f) / 256f;
        for (int i = 0; i < _pads.Count; i++)
            _pads[i] = _pads[i] with { High = MathF.Round(_pads[i].High * 256f) / 256f };
        if (water is { } its)
            Cove = new Cove(its.At, its.Half, its.Yaw, (_high == 0f ? 0f : _pads[0].High) - Cove.Under, new Noise(seed ^ 0xC07Eu));
        for (float x = -room; x <= room; x += 2f)
            for (float z = -room; z <= room; z += 2f)
                if (x * x + z * z <= room * room && Above(new Vector2(x, z)) is var high)
                    (Highest, Lowest) = (MathF.Max(Highest, high), MathF.Min(Lowest, high));
    }

    private static Vector2 Toward(float angle) => MathF.SinCos(angle) is var (sin, cos) ? new Vector2(sin, cos) : default;
    private static Vector2 Round(Vector2 at) => new(MathF.Round(at.X * 4f) / 4f, MathF.Round(at.Y * 4f) / 4f);
    private static float Smooth(float t) => Math.Clamp(t, 0f, 1f) is var c ? c * c * (3f - 2f * c) : 0f;

    /// <summary>How much higher the ground is there than where it all began.</summary>
    public float Above(Vector2 at)
    {
        float height = Dry(at);
        if (Cove is not { } cove || cove.Outside(at) is var outside && outside >= Shore)
            return height;
        // All around water the land is as high as the quay, whatever else is close by.
        return height + (cove.Level + Cove.Under - height) * (1f - Smooth((outside - 2f) / (Shore - 2f))) - cove.Dug(at);
    }

    private const float Shore = 9f;

    private float Dry(Vector2 at)
    {
        if (_high == 0f)
            return 0f;
        float height = Raw(at) * _high;
        foreach (var (middle, radius, blend, high) in _pads)
            if (Vector2.Distance(at, middle) - radius is var away && away < blend)
                height += (high - height) * (1f - Smooth(away / blend));
        return height;
    }

    /// <summary>How high something must stand that is on level ground entirely, or null.</summary>
    public float? LevelAt(Vector2 at, float reach)
    {
        if (Cove?.Outside(at) < reach + 1.5f)
            return null;
        if (_high == 0f)
            return 0f;
        // Where two of them meet, the later one counts.
        float? high = Cove is { } cove && cove.Outside(at) < reach + Shore ? cove.Level + Cove.Under : null;
        for (int i = _pads.Count - 1; i >= 0; i--)
        {
            float away = Vector2.Distance(at, _pads[i].At);
            if (away - reach >= _pads[i].Radius + _pads[i].Blend)
                continue;
            if (high is { } other && other != _pads[i].High)
                return null;
            high = _pads[i].High;
            if (away + reach <= _pads[i].Radius - 0.5f)
                return high;
        }
        return null;
    }

    private float Steepest()
    {
        const float each = 1.5f;
        float most = 0f;
        for (float x = -_room; x <= _room; x += 2.5f)
            for (float z = -_room; z <= _room; z += 2.5f)
                if (x * x + z * z <= _room * _room && new Vector2(x, z) is var at && Above(at) is var here)
                    most = MathF.Max(most, new Vector2(Above(at + new Vector2(each, 0f)) - here, Above(at + new Vector2(0f, each)) - here).Length() / each);
        return most;
    }

    private float Raw(Vector2 at) => Second == Relief.Flat ? Of(Relief, at) : Of(Relief, at) + 0.5f * Of(Second, at);

    /// <summary>From 0 to about 1.</summary>
    private float Of(Relief relief, Vector2 at)
    {
        float along = Vector2.Dot(at, _along), across = Vector2.Dot(at, _across), far = Vector2.Distance(at, _peak);
        // Level for most of the way, and then up over a few meters
        float Stepped(float t, float each)
        {
            float whole = MathF.Floor(t), rise = Math.Clamp(6.5f / each, 0.2f, 0.65f);
            return whole + Smooth((t - whole - 1f + rise) / rise);
        }
        switch (relief)
        {
            case Relief.Hill: return 1f - Smooth(far / _wide);
            case Relief.Slope: return (along / _room + 1f) / 2f;
            case Relief.Ridge: return 1f - Smooth(MathF.Abs(across - _shift + 5f * MathF.Sin(along * 0.07f + _phase)) / (_wide * 0.8f));
            case Relief.Valley: return Smooth(MathF.Abs(across - _shift + 5f * MathF.Sin(along * 0.07f + _phase)) / (_wide * 0.8f));
            case Relief.Bowl: return Smooth(far / _wide);
            case Relief.Steps: return Stepped((along + 4f * MathF.Sin(across * 0.09f + _phase) + _room) / (2f * _room) * _levels, 2f * _room / _levels) / _levels;
            case Relief.Tiers: return Stepped(MathF.Max(0f, 1f - far / (_wide * 1.25f)) * _levels, _wide * 1.25f / _levels) / _levels;
            case Relief.Halves: return 0.6f * Smooth((along - _shift * 0.6f + 4f * MathF.Sin(across * 0.08f + _phase)) / 8f + 0.5f);
            case Relief.Knolls:
            {
                float most = 0f;
                foreach (var (middle, wide, high) in _knolls)
                    most = MathF.Max(most, high * (1f - Smooth(Vector2.Distance(at, middle) / wide)));
                return most;
            }
            case Relief.Waves: return 0.5f + 0.9f * _noise.Fractal(at.X * 0.03f + _phase, at.Y * 0.03f, 2);
            case Relief.Crag:
            {
                // Steep on all sides but the one that looks at the middle
                var to = _peak - Focus;
                float side = to.Length() < 1f || far < 0.1f ? 0f : Vector2.Dot(at - _peak, -to) / (far * to.Length());
                return 0.8f * (1f - Smooth((far - _room * 0.17f) / (8f + _room * 0.35f * MathF.Max(0f, side))));
            }
            default: return 0f;
        }
    }
}
