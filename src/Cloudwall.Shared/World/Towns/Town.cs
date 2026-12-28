using System.Numerics;
using Cloudwall.Shared.Building;

namespace Cloudwall.Shared.World.Towns;

/// <summary>What kind of place an island is. Each is one only. Vaults are those with a puzzle and small ruins with treasure.</summary>
public enum IslandTheme : byte { Vault, Wild, Ruins, Castle, Village, City, Farm, Temple, Palace }

/// <summary>What it looks like there: the first half of how one would describe an island in two words, such as a white palace.</summary>
public enum IslandLook : byte { Plain, White, Golden, Crimson, Azure, Rosy, Jade, Dark, Flowery, Overgrown }

/// <summary>How those who live there treat whoever comes: the other half of what an island is about.</summary>
public enum IslandFolk : byte
{
    /// <summary>Everyone left. Animals moved in.</summary>
    Nobody,
    /// <summary>They greet people and trade.</summary>
    Friendly,
    /// <summary>They think they are better than everyone, look past strangers and deal with none, but have their guards take care of thieves.</summary>
    Haughty,
    /// <summary>Warriors who want to fight, one after the other while the rest watches. Whoever beats all of them may open their chests.</summary>
    Warlike,
    /// <summary>Bandits took it over, and attack together.</summary>
    Robbers,
    /// <summary>They are afraid and keep away from strangers.</summary>
    Shy,
}

/// <summary>What is going on there right now: the third thing one would mention. To add another, give it a line in each of the tables of <see cref="Town"/>, something to see in <see cref="TownPlan"/> and something to do on the server.</summary>
public enum IslandEvent : byte
{
    None,
    /// <summary>Lanterns and strings of flags. Everyone is at the square, and traders have all their goods and many coins.</summary>
    Feast,
    /// <summary>Gold lies about and there are twice as many chests. Whoever guards them is stronger.</summary>
    Rich,
    /// <summary>Bandits camp outside. Whoever beats them is thanked with coins.</summary>
    Besieged,
    /// <summary>Nothing grew. Traders want everything that can be eaten.</summary>
    Hungry,
}

/// <summary>All that was built on one island, worked out from its seed. Places are measured from the middle of the island.</summary>
public sealed class Town
{
    public required IslandTheme Theme { get; init; }
    public required IslandLook Look { get; init; }
    public required IslandFolk Folk { get; init; }
    public required IslandEvent Event { get; init; }
    /// <summary>Where bandits lie outside of a besieged place.</summary>
    public Vector2? Siege { get; init; }
    public required IReadOnlyList<Part> Parts { get; init; }
    public required IReadOnlyList<SolidBox> Solids { get; init; }
    public required IReadOnlyList<ChestSpot> Chests { get; init; }
    /// <summary>The sails of mills. The client turns them.</summary>
    public required IReadOnlyList<(Vector3 At, float Yaw, float Reach, Vector3 Tint)> Sails { get; init; }
    /// <summary>Floors above the ground that stairs lead to: their middle, and how far around it someone is surely still on them.</summary>
    public required IReadOnlyList<(Vector3 At, float Reach)> Levels { get; init; }
    /// <summary>Where someone could sell things, and which way they look.</summary>
    public required IReadOnlyList<(Vector2 At, float Yaw)> Stands { get; init; }
    /// <summary>Open places where people gather.</summary>
    public required IReadOnlyList<(Vector2 At, float Radius)> Squares { get; init; }
    /// <summary>Where trees grow between the houses.</summary>
    public required IReadOnlyList<Vector2> Trees { get; init; }
    /// <summary>The first plots are those of houses.</summary>
    public required IReadOnlyList<Plot> Plots { get; init; }
    public required int Houses { get; init; }

    /// <summary>Whether nothing was built this close to a place.</summary>
    public bool Clear(Vector2 at, float away)
    {
        foreach (var plot in Plots)
            if (plot.DistanceTo(at) < away)
                return false;
        return true;
    }

    /// <summary>What islands are about, and how many of a hundred. Change them, and only islands that come later are different.</summary>
    private static readonly (IslandTheme Theme, int Share)[] Shares =
        [(IslandTheme.Wild, 15), (IslandTheme.Vault, 16), (IslandTheme.Ruins, 11), (IslandTheme.Village, 15), (IslandTheme.Farm, 10), (IslandTheme.Castle, 10), (IslandTheme.City, 8), (IslandTheme.Temple, 8), (IslandTheme.Palace, 7)];

    /// <summary>What an island with this seed is about, whatever its size.</summary>
    public static IslandTheme ThemeOf(uint seed)
    {
        var dice = new Dice(seed ^ 0x5EED70E5u);
        int roll = dice.Next(Shares.Sum(s => s.Share));
        foreach (var (theme, share) in Shares)
            if ((roll -= share) < 0)
                return theme;
        return IslandTheme.Wild;
    }

    /// <summary>How people treat strangers in each kind of place, in shares.</summary>
    public static (IslandFolk Folk, int Share)[] FolkIn(IslandTheme theme) => theme switch
    {
        IslandTheme.Palace => [(IslandFolk.Haughty, 60), (IslandFolk.Friendly, 10), (IslandFolk.Warlike, 10), (IslandFolk.Robbers, 10), (IslandFolk.Nobody, 10)],
        IslandTheme.Temple => [(IslandFolk.Warlike, 60), (IslandFolk.Friendly, 10), (IslandFolk.Shy, 12), (IslandFolk.Nobody, 18)],
        IslandTheme.Castle => [(IslandFolk.Warlike, 28), (IslandFolk.Haughty, 22), (IslandFolk.Robbers, 22), (IslandFolk.Friendly, 15), (IslandFolk.Nobody, 13)],
        IslandTheme.Village => [(IslandFolk.Friendly, 52), (IslandFolk.Shy, 18), (IslandFolk.Robbers, 18), (IslandFolk.Nobody, 12)],
        IslandTheme.City => [(IslandFolk.Friendly, 50), (IslandFolk.Haughty, 22), (IslandFolk.Robbers, 16), (IslandFolk.Nobody, 12)],
        IslandTheme.Farm => [(IslandFolk.Friendly, 45), (IslandFolk.Shy, 25), (IslandFolk.Robbers, 18), (IslandFolk.Nobody, 12)],
        IslandTheme.Ruins => [(IslandFolk.Nobody, 55), (IslandFolk.Robbers, 45)],
        _ => [(IslandFolk.Nobody, 1)],
    };

    /// <summary>What each kind of place can look like.</summary>
    public static IslandLook[] LooksOf(IslandTheme theme) => theme switch
    {
        IslandTheme.Palace => [IslandLook.White, IslandLook.White, IslandLook.Golden, IslandLook.Rosy, IslandLook.Azure, IslandLook.Jade],
        IslandTheme.Temple => [IslandLook.White, IslandLook.Crimson, IslandLook.Crimson, IslandLook.Golden, IslandLook.Jade, IslandLook.Dark, IslandLook.Overgrown],
        IslandTheme.Castle => [IslandLook.Plain, IslandLook.White, IslandLook.Crimson, IslandLook.Azure, IslandLook.Dark, IslandLook.Golden, IslandLook.Overgrown],
        IslandTheme.Village => [IslandLook.Flowery, IslandLook.Flowery, IslandLook.Plain, IslandLook.White, IslandLook.Azure, IslandLook.Rosy, IslandLook.Jade, IslandLook.Overgrown],
        IslandTheme.City => [IslandLook.Plain, IslandLook.White, IslandLook.Golden, IslandLook.Crimson, IslandLook.Azure, IslandLook.Rosy, IslandLook.Jade, IslandLook.Flowery],
        IslandTheme.Farm => [IslandLook.Plain, IslandLook.Flowery, IslandLook.Crimson, IslandLook.Golden, IslandLook.Overgrown],
        IslandTheme.Ruins => [IslandLook.White, IslandLook.Overgrown, IslandLook.Overgrown, IslandLook.Dark, IslandLook.Golden, IslandLook.Plain],
        _ => [IslandLook.Plain],
    };

    public static IslandFolk FolkOf(IslandTheme theme, uint seed)
    {
        var all = FolkIn(theme);
        int roll = new Dice(seed ^ 0xF01CF01Cu).Next(all.Sum(f => f.Share));
        foreach (var (folk, share) in all)
            if ((roll -= share) < 0)
                return folk;
        return IslandFolk.Nobody;
    }

    public static IslandLook LookOf(IslandTheme theme, uint seed) => LooksOf(theme) is var all ? all[new Dice(seed ^ 0x100C100Cu).Next(all.Length)] : default;

    /// <summary>What can go on among each kind of people, in shares.</summary>
    public static (IslandEvent Event, int Share)[] EventsAmong(IslandFolk folk) => folk switch
    {
        IslandFolk.Friendly => [(IslandEvent.None, 40), (IslandEvent.Feast, 22), (IslandEvent.Besieged, 20), (IslandEvent.Hungry, 18)],
        IslandFolk.Haughty => [(IslandEvent.None, 40), (IslandEvent.Feast, 30), (IslandEvent.Rich, 30)],
        IslandFolk.Warlike => [(IslandEvent.None, 60), (IslandEvent.Rich, 40)], IslandFolk.Robbers => [(IslandEvent.None, 65), (IslandEvent.Rich, 35)],
        IslandFolk.Shy => [(IslandEvent.None, 45), (IslandEvent.Besieged, 55)], _ => [(IslandEvent.None, 75), (IslandEvent.Rich, 25)],
    };

    public static IslandEvent EventOf(IslandTheme theme, uint seed)
    {
        var all = EventsAmong(FolkOf(theme, seed));
        int roll = new Dice(seed ^ 0xE7E27E27u).Next(all.Sum(e => e.Share));
        foreach (var (what, share) in all)
            if ((roll -= share) < 0)
                return what;
        return IslandEvent.None;
    }

    /// <summary>What someone would hear about, or nothing.</summary>
    public static string EventNamed(IslandEvent what) => what switch
    {
        IslandEvent.Feast => "They are having a feast", IslandEvent.Rich => "It is full of riches", IslandEvent.Besieged => "Bandits lie before it", IslandEvent.Hungry => "They have nothing to eat", _ => "",
    };

    /// <summary>Such as "A white palace". What people are told when they arrive.</summary>
    public static string PlaceNamed(IslandLook look, IslandTheme theme)
    {
        string how = look switch { IslandLook.Plain => "quiet", IslandLook.Azure => "sky-blue", IslandLook.Jade => "jade-green", _ => $"{look}".ToLowerInvariant() };
        string what = theme switch { IslandTheme.City => "market city", IslandTheme.Farm => "farm", IslandTheme.Ruins => "ruin", _ => $"{theme}".ToLowerInvariant() };
        return $"{("aeiou".Contains(how[0]) ? "An" : "A")} {how} {what}";
    }

    /// <summary>What someone would notice about its people.</summary>
    public static string PeopleNamed(IslandFolk folk) => folk switch
    {
        IslandFolk.Friendly => "The people are friendly and like to trade", IslandFolk.Haughty => "Its people look right past you, as if you were a peasant",
        IslandFolk.Warlike => "Its warriors want to fight you, one at a time", IslandFolk.Robbers => "Bandits have taken it over",
        IslandFolk.Shy => "Its people are afraid of strangers", _ => "Nobody lives here any more",
    };

    /// <summary>How far the level ground reaches that everything stands on, or 0 for islands without buildings.</summary>
    public static float RoomFor(IslandTheme theme, float radius) => theme switch
    {
        // Not much wider than small ones, so that it looks high rather than wide
        IslandTheme.Castle => MathF.Max(MathF.Min(radius * 0.62f, 32f), MathF.Min(radius * 0.42f, 50f)), IslandTheme.City => MathF.Min(radius * 0.63f, 82f), IslandTheme.Village => MathF.Min(radius * 0.58f, 66f),
        IslandTheme.Palace => MathF.Min(radius * 0.6f, 52f), IslandTheme.Temple => MathF.Min(radius * 0.58f, 46f),
        IslandTheme.Farm => MathF.Min(radius * 0.56f, 56f), IslandTheme.Ruins => MathF.Min(radius * 0.58f, 58f), _ => 0f,
    };
}

/// <summary>A piece of ground that something stands on, turned like it. No two of them overlap.</summary>
public readonly record struct Plot(Vector2 At, Vector2 Half, float Yaw)
{
    /// <summary>Its own directions on the map: toward +X, and toward +Z.</summary>
    private (Vector2 X, Vector2 Z) Axes => MathF.SinCos(Yaw) is var (sin, cos) ? (new Vector2(cos, -sin), new Vector2(sin, cos)) : default;

    public float DistanceTo(Vector2 point)
    {
        var (x, z) = Axes;
        Vector2 to = point - At, local = new(MathF.Abs(Vector2.Dot(to, x)), MathF.Abs(Vector2.Dot(to, z)));
        return Vector2.Max(local - Half, Vector2.Zero).Length();
    }

    public bool Meets(in Plot other, float gap)
    {
        var (ax, az) = Axes;
        var (bx, bz) = other.Axes;
        Vector2 to = other.At - At;
        foreach (var axis in (ReadOnlySpan<Vector2>)[ax, az, bx, bz])
        {
            float mine = MathF.Abs(Vector2.Dot(ax, axis)) * Half.X + MathF.Abs(Vector2.Dot(az, axis)) * Half.Y;
            float theirs = MathF.Abs(Vector2.Dot(bx, axis)) * other.Half.X + MathF.Abs(Vector2.Dot(bz, axis)) * other.Half.Y;
            if (MathF.Abs(Vector2.Dot(to, axis)) >= mine + theirs + gap)
                return false;
        }
        return true;
    }

    /// <summary>How far its furthest corner is from the middle of everything.</summary>
    public float Reach(Vector2 middle)
    {
        var (x, z) = Axes;
        float far = 0f;
        foreach (var (i, k) in (ReadOnlySpan<(int, int)>)[(1, 1), (1, -1), (-1, 1), (-1, -1)])
            far = MathF.Max(far, Vector2.Distance(At + x * (Half.X * i) + z * (Half.Y * k), middle));
        return far;
    }
}
