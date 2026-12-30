using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Shared.World;

/// <summary>What an island is about, and what was built on it. See <see cref="TownPlan"/>.</summary>
public sealed partial class IslandShape
{
    /// <summary>
    /// What an island is about. Those from before there were such themes all have a vault and ruins, and stay as they were. Newer ones
    /// are a quarter, three of them or five eighths larger than a whole number of meters.
    /// </summary>
    public static IslandTheme ThemeOf(uint seed, float radius) => HasTheme(radius) ? Town.ThemeOf(seed, IsEarly(radius)) : IslandTheme.Vault;

    /// <summary>What the radius of an island with a theme has after the point. Those from before there were so many kinds of them have the other one, and stay as they were.</summary>
    public const float Themed = 0.625f, EarlyThemed = 0.25f, LaidThemed = 0.75f;
    public static bool HasTheme(float radius) => radius % 1f is Themed or LaidThemed or EarlyThemed;
    /// <summary>Whether gardens, rooms and small scenes are laid out by hand there. Those from before that stay as they were as well.</summary>
    internal static bool IsCrafted(float radius) => radius % 1f == Themed;
    internal static bool IsEarly(float radius) => radius % 1f == EarlyThemed;
    /// <summary>The highest roofs are not further above the ground than this.</summary>
    private const float Roofs = 38f;

    private readonly Lazy<Town?> _town;
    private readonly Lazy<Islanders> _people;
    private readonly Lazy<Nearby<SolidBox>> _nearWalls;
    private readonly Lazy<Nearby<Plot>> _nearPlots;

    public IslandTheme Theme { get; }
    public bool HasVault => Theme == IslandTheme.Vault;
    /// <summary>The buildings, or null where there are none.</summary>
    public Town? Town => _town.Value;
    private readonly Lazy<Town?> _relic;
    /// <summary>What there is to find on wild islands where hardly anything grows, or null. See <see cref="Towns.Relic"/>.</summary>
    public Town? Relic => _relic.Value;

    private Town? PlanRelic()
    {
        if (!_shaped || Nature is not { } nature || Landform == Landform.Volcano)
            return null;
        if (Landform != Landform.None)
            return Carve();
        if (nature.Full > Fullness.Sparse)
            return null;
        // Around a chest if there is one, or it would be the only thing that nobody finds
        if (Sites.FirstOrDefault(s => s.Kind == SiteKind.Chest) is { Radius: > 0f } chest)
            return Towns.Relic.Build(_seed, Biome, Flat(chest.At), GroundAt);
        var dice = DiceFor(41, 1);
        for (int i = 0; i < 60; i++)
            if (dice.InDisc(Radius * 0.4f) is var at && OnLand(at, Towns.Relic.Reach) && Vector2.Distance(at, Flat(Site(SiteKind.Wind).At)) > Towns.Relic.Reach + 9f && !ByStream(at, Towns.Relic.Reach))
                return Towns.Relic.Build(_seed, Biome, at, GroundAt);
        return null;
    }

    /// <summary>What this island is known for.</summary>
    public Landform Landform { get; }

    /// <summary>Not every island has something of the kind, or nobody would look twice.</summary>
    private Landform FormOf()
    {
        if (!_shaped || Nature is not { } nature)
            return Landform.None;
        if (Wonders.Stream == StreamKind.Lava)
            return Landform.Volcano;
        var strange = DiceFor(44, 0);
        if (Wonders is { Stream: StreamKind.None, Burns: false })
            switch (strange.Next(100))
            {
                case < 7 when nature.Full >= Fullness.Sparse:
                    return Landform.Shaft;
                case >= 7 and < 17 when Overgrown(nature):
                    return Landform.Spores;
            }
        var dice = DiceFor(43, 0);
        return dice.Next(100) switch
        {
            < 17 when nature.Full != Fullness.Bare => Landform.Islets, _ when nature.Full == Fullness.Bare || nature.Full == Fullness.Sparse && dice.Next(3) > 0 => Landform.None,
            < 45 when nature.Chests > 0 => Landform.Cave, < 62 => Landform.Arch, < 78 => Landform.Pillars, < 97 when Overgrown(nature) => Landform.Hanging, _ => Landform.None,
        };
    }

    /// <summary>Whether vines would grow there, and whether one can see far enough to look up at anything.</summary>
    private bool Overgrown(Nature nature) =>
        nature.Full >= Fullness.Usual && nature.Ground is Biome.Meadow or Biome.Forest or Biome.Highlands or Biome.Swamp or Biome.Jungle && nature.Among is not (Biome.Canyon or Biome.Volcanic) && Wonders is { Snows: false, Burns: false, Sky: null or SkyKind.Rain };

    private Town? Carve()
    {
        var carver = new Carver(_seed, Biome, Radius, GroundAt);
        var dice = DiceFor(43, 1);
        if (Landform == Landform.Islets)
            carver.Islets(way => EdgeAt(way.X, way.Y), _stream.Length > 0 ? _stream[^1].At : null);
        else if (Landform == Landform.Hanging)
            carver.Hanging(way => EdgeAt(way.X, way.Y), _stream.Length > 0 ? _stream[^1].At : null);
        else if (Landform == Landform.Shaft)
            carver.Shaft(OnPit, PitTurns - 0.4f, PitWide, PitDeep);
        else if (Landform == Landform.Spores)
        {
            // The cave first, as the rest finds room around it
            foreach (var chest in _ruins.Value.Chests.Take(1))
                carver.Cave(chest.At, chest.Yaw);
            carver.Spores((at, room) => Sites.All(s => Vector2.Distance(at, Flat(s.At)) > s.Radius + room + 2f) && EdgeAt(at.X / MathF.Max(0.01f, at.Length()), at.Y / MathF.Max(0.01f, at.Length())) > at.Length() + room, Math.Clamp((int)(Radius / 8f), 6, 16));
        }
        else if (Landform == Landform.Cave && _ruins.Value.Chests.Any(c => carver.Cave(c.At, c.Yaw)))
            return carver.Done();
        else
        {
            float room = Landform == Landform.Pillars ? 13f : 12f;
            for (int i = 0; i < 120; i++)
            {
                var at = dice.InDisc(Radius * 0.62f);
                float yaw = dice.Between(0f, MathF.Tau);
                if (!carver.Even(at, room, i < 60 ? 4.5f : 8f) || Sites.Any(s => Vector2.Distance(at, Flat(s.At)) < room + s.Radius + 3f) || ByStream(at, room + 1f))
                    continue;
                if (Landform == Landform.Pillars)
                    carver.Pillars(at);
                else if (!carver.Arch(at, yaw))
                    continue;
                break;
            }
        }
        return carver.Done();
    }

    /// <summary>What those who live there look like.</summary>
    public Islanders People => _people.Value;

    /// <summary>How the town lies in its land, or null where there is none or it comes from before that.</summary>
    public Lay? Lay { get; private set; }

    /// <summary>Still water in the land, or null, and how high above the island's origin it is.</summary>
    public Cove? Cove => Lay?.Cove;
    public float CoveLevel => Cove is { } cove ? Sites[0].At.Y + cove.Level : float.NaN;

    /// <summary>Whether a place is under that water, or this close to it.</summary>
    public bool ByCove(Vector2 at, float reach) => Cove is { } cove && cove.Outside(at - Flat(Sites[0].At)) < reach;

    /// <summary>What everything else is arranged around: the vault, the buildings, or just the middle of the island.</summary>
    public Vector3 Heart => Sites.FirstOrDefault(s => s.Kind is SiteKind.Vault or SiteKind.Town) is { Radius: > 0f } site ? site.At : new Vector3(0f, GroundAt(0f, 0f), 0f);

    private Town? PlanTown()
    {
        if (Sites.FirstOrDefault(s => s.Kind == SiteKind.Town) is not { Radius: > 0f } site)
            return null;
        return TownPlan.Build(Theme, _seed, Biome, site.At, site.Radius, Flat(Site(SiteKind.Wind).At), Far, IsEarly(Radius), Lay, Lay == null ? null : GroundAt, IsCrafted(Radius));
    }

    /// <summary>Over how many meters the ground goes back to normal around a site.</summary>
    private float BlendOf(in IslandSite site) => site.Kind == SiteKind.Town ? Math.Clamp(site.Radius * 0.5f, SiteBlend, 30f) : SiteBlend;

    /// <summary>One large level place for all buildings, as high as the ground there is on average. The wind rises at its edge.</summary>
    private IslandSite[] PlaceTown()
    {
        float room = Town.RoomFor(Theme, Radius), sum = 0f;
        // Some places are only a small part of a large island, with land all around.
        if (Radius > 70f && Theme is not (Towns.IslandTheme.Lone or Towns.IslandTheme.Labyrinth))
            room = MathF.Max(MathF.Min(room, 26f), room * DiceFor(15, 0).Next(5) switch { 0 => 0.58f, 1 => 0.78f, _ => 1f });
        room = MathF.Round(room * 4f) / 4f;
        for (int x = -4; x <= 4; x++)
            for (int z = -4; z <= 4; z++)
                sum += Wild(x * room / 5f, z * room / 5f);
        float height = MathF.Round(sum / 81f * 256f) / 256f;
        (float sin, float cos) = MathF.SinCos(DiceFor(10, 0) is var dice ? dice.Between(0f, MathF.Tau) : 0f);
        Vector2 landing = new(MathF.Round(sin * (room - 5f) * 4f) / 4f, MathF.Round(cos * (room - 5f) * 4f) / 4f);
        if (HasTheme(Radius) && !IsEarly(Radius))
            Lay = new Lay(Theme, _seed, room, landing, IsCrafted(Radius));
        return [new IslandSite(SiteKind.Town, new Vector3(0f, height, 0f), room), new IslandSite(SiteKind.Wind, new Vector3(landing.X, height + (Lay?.Above(landing) ?? 0f), landing.Y), 4f)];
    }

    private IslandSite[] PlaceWind()
    {
        var dice = DiceFor(10, 0);
        (float sin, float cos) = MathF.SinCos(dice.Between(0f, MathF.Tau));
        float far = Radius * (Landform is Landform.Volcano or Landform.Shaft ? dice.Between(0.62f, 0.72f) : dice.Between(0.3f, 0.6f));
        if (_shaped)
            far = MathF.Min(far, EdgeAt(sin, cos) - 10f);
        Vector2 at = new(MathF.Round(sin * far * 4f) / 4f, MathF.Round(cos * far * 4f) / 4f);
        // Out of narrow gorges, toward the middle
        for (int i = 0; _shaped && i < 12 && !OnLand(at, 8f); i++)
            at = new(MathF.Round(at.X * 3.4f) / 4f, MathF.Round(at.Y * 3.4f) / 4f);
        return [new IslandSite(SiteKind.Wind, new Vector3(at.X, MathF.Round(Wild(at.X, at.Y) * 256f) / 256f, at.Y), 4f)];
    }

    private static readonly string[][] Titles =
    [
        ["The {0} Wilds", "Lost {0}", "{0} Untouched", "The Quiet of {0}"], ["Ruins of {0}", "Old {0}", "Fallen {0}", "{0} That Was"], ["Castle {0}", "{0} Keep", "The Stronghold of {0}", "Fort {0}"],
        ["{0}", "Upper {0}", "Little {0}", "{0} Green"], ["The Markets of {0}", "{0} City", "Port {0}", "Great {0}"], ["{0} Farm", "The Fields of {0}", "{0} Acres", "{0} Mill"],
        ["The Temple of {0}", "{0} Sanctuary", "The Order of {0}", "High {0}"], ["The Palace of {0}", "{0} Court", "Bright {0}", "The Halls of {0}"],
        ["The Camp of {0}", "{0} Halt", "The Tents of {0}", "{0} Caravan"], ["{0} Graves", "The Rest of {0}", "Silent {0}", "{0} Barrows"], ["The Gardens of {0}", "{0} Maze", "Green {0}", "{0} in Bloom"],
        ["The Arena of {0}", "{0} Ring", "The Games of {0}", "Proud {0}"], ["The Academy of {0}", "{0} College", "Wise {0}", "The Towers of {0}"],
        ["The Hermit of {0}", "Lonely {0}", "{0} Refuge", "Far {0}"],
        ["The Labyrinth of {0}", "{0} Labyrinth", "The Lost Ways of {0}", "The Walls of {0}"],
    ];

    /// <summary>A name that tells what is there. Not on islands with a vault, which are called after their hills.</summary>
    private string TitleOf()
    {
        var dice = DiceFor(11, 0);
        string name = First[dice.Next(First.Length)] + Middle[dice.Next(Middle.Length)] + Last[dice.Next(Last.Length)];
        return string.Format((ThemeRule.All.TryGetValue(Theme, out var rule) ? rule.Titles : Titles[(int)Theme - 1])[dice.Next(4)], name);
    }

    /// <summary>What an island is like, in a few words: what kind of place it is, how its people are, and what is going on, or what grows and lives there.</summary>
    public string About => (Town is { } town ? $"{Towns.Town.PlaceNamed(town.Look, Theme)}. {Towns.Town.PeopleNamed(town.Folk)}.{People.About}{(Arms.Named(town.Defense, town.Armament) is { Length: > 0 } guns ? $" {guns}." : "")}{(Towns.Town.EventNamed(town.Event) is { Length: > 0 } also ? $" {also}." : "")}{(Towns.Town.LandmarkNamed(town.Landmark) is { Length: > 0 } mark ? $" {mark}." : "")}"
        : HasVault ? "An old vault. Its puzzle has kept it shut." : Nature!.About) + Customs.About + Tempers.About(Temper) + Wonders.About;

    /// <summary>What its people are used to, where there are any.</summary>
    public Customs Customs => !IsEarly(Radius) && Town is { } town && Folks.HasCustoms(town.Folk) ? _customs ??= Customs.Of(_seed) : Customs.Usual;
    private Customs? _customs;

    /// <summary>How the animals behave, where they are left to themselves.</summary>
    public Temper Temper => IsEarly(Radius) || !HasTheme(Radius) || !(Nature is { Life: not WildLife.None } || Town is { Folk: IslandFolk.Nobody }) ? Temper.Usual : Tempers.Of(_seed);

    /// <summary>Whether nothing was built this close to a place, not even a road.</summary>
    public bool Unbuilt(Vector2 at, float away)
    {
        if (Town == null && Relic == null)
            return true;
        foreach (int i in _nearPlots.Value.At(at, away))
            if (_nearPlots.Value.All[i].DistanceTo(at) < away)
                return false;
        return true;
    }

    /// <summary>The solid things that could be this close to a place on the ground.</summary>
    public IEnumerable<SolidBox> WallsNear(Vector2 at, float reach) => _nearWalls.Value.At(at, reach).Select(i => _nearWalls.Value.All[i]);

    /// <summary>Whether no snow lies there: on a floor, or below a roof.</summary>
    public bool Sheltered(Vector3 feet)
    {
        foreach (var wall in WallsNear(new Vector2(feet.X, feet.Z), 0.1f))
            for (float up = -0.1f; up < 9f; up += up < 0f ? 2.1f : 0.25f)
                if (wall.DistanceTo(feet + new Vector3(0f, up, 0f)) < 0.13f)
                    return true;
        return false;
    }

    /// <summary>People and animals walk through doors, so for them it matters how high something is.</summary>
    /// <param name="tall">How large they are compared with a player. Giants don't fit through doors.</param>
    public bool CoversAt(Vector2 at, float height, float reach, float tall = 1f)
    {
        if (Town == null)
            return Covers(at, reach);
        if (RootedNear(at, reach))
            return true;
        foreach (int i in _nearWalls.Value.At(at, reach))
        {
            var wall = _nearWalls.Value.All[i];
            foreach (float up in (ReadOnlySpan<float>)[0.5f, 1f, 1.6f, MathF.Max(1.6f, 1.45f * tall)])
                if (wall.DistanceTo(new Vector3(at.X, height + up, at.Y)) < reach)
                    return true;
        }
        return false;
    }

    /// <summary>Finds what is near a place without looking at all of it. There are thousands of walls in a city.</summary>
    private sealed class Nearby<T>
    {
        private const float Cell = 6f, Most = 2f;
        private readonly int _half, _wide;
        private readonly List<int>?[] _cells;
        public readonly IReadOnlyList<T> All;

        /// <param name="place">Where something is, and how far from there it reaches at most.</param>
        public Nearby(IReadOnlyList<T> all, float radius, Func<T, (Vector2 At, float Reach)> place)
        {
            (All, _half) = (all, (int)(radius / Cell) + 2);
            _wide = _half * 2 + 1;
            _cells = new List<int>?[_wide * _wide];
            for (int i = 0; i < all.Count; i++)
            {
                var (at, reach) = place(all[i]);
                // Whoever asks about a small distance then only needs to look at one cell.
                reach += Most;
                for (int x = Clamp(at.X - reach); x <= Clamp(at.X + reach); x++)
                    for (int z = Clamp(at.Y - reach); z <= Clamp(at.Y + reach); z++)
                        (_cells[x * _wide + z] ??= []).Add(i);
            }
        }

        private int Clamp(float v) => Math.Clamp((int)MathF.Floor(v / Cell) + _half, 0, _wide - 1);

        public IReadOnlyList<int> At(Vector2 at, float reach)
        {
            if (reach <= Most)
                return _cells[Clamp(at.X) * _wide + Clamp(at.Y)] ?? [];
            var found = new SortedSet<int>();
            for (int x = Clamp(at.X - reach); x <= Clamp(at.X + reach); x++)
                for (int z = Clamp(at.Y - reach); z <= Clamp(at.Y + reach); z++)
                    if (_cells[x * _wide + z] is { } cell)
                        found.UnionWith(cell);
            return [.. found];
        }
    }
}
