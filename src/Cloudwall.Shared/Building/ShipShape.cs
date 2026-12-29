using System.Text.Json.Serialization;

namespace Cloudwall.Shared.Building;

/// <summary>What can be built as a ship, and how such ships fly.</summary>
/// <param name="Pieces">How many pieces one has at most.</param>
/// <param name="Long">How many cells long it is at most, along the way it flies, and how many wide and high.</param>
/// <param name="Each">How many ships one player can have.</param>
/// <param name="OnServer">How many there can be in the whole world.</param>
/// <param name="TopSpeed">What a ship that weighs nothing would reach, in meters per second.</param>
/// <param name="Climb">How fast one rises that lifts a quarter more than it weighs, or yet more.</param>
/// <param name="Turn">How fast one turns that is no longer than 12 m, in radians per second.</param>
/// <param name="Burns">How many times faster than a campfire an engine burns what is in it.</param>
public sealed record ShipRules(int Pieces, int Long, int Wide, int High, int Each, int OnServer, float TopSpeed, float Climb, float Turn, float Burns)
{
    /// <summary>One that lifts this much more than it weighs climbs as fast as it can.</summary>
    private const float Plenty = 0.25f;
    /// <summary>How fast one sinks that lifts half of what it weighs, or yet less.</summary>
    private const float SinkFastest = 2f;
    private const float Nimble = 12f;

    [JsonIgnore]
    public string? Problem => Pieces is < 1 or > 500 ? "pieces must be 1 to 500"
        : Long is < 1 or > 30 || Wide is < 1 or > 30 || High is < 1 or > Place.MaxLevel ? $"long and wide must be 1 to 30, and high 1 to {Place.MaxLevel}"
        : Each is < 0 or > 1000 || OnServer is < 0 or > 10_000 ? "each must be 0 to 1000, and onServer 0 to 10000"
        : TopSpeed is not (>= 1f and <= 30f) || Climb is not (>= 0.1f and <= 10f) || Turn is not (>= 0.01f and <= 1f) ? "topSpeed must be 1 to 30, climb 0.1 to 10, and turn 0.01 to 1"
        : Burns is not (>= 0.01f and <= 100f) ? "burns must be 0.01 to 100" : null;

    /// <summary>How fast a ship can rise. Less than 0 if it can't stay up.</summary>
    /// <param name="cargo">What is aboard, in grams.</param>
    public float Rise(in ShipShape shape, long cargo = 0)
    {
        float weight = shape.Grams + cargo, spare = weight > 0f ? shape.LiftGrams / weight - 1f : 0f;
        return spare >= 0f ? Climb * MathF.Min(spare / Plenty, 1f) : MathF.Max(spare * 2f, -1f) * SinkFastest;
    }

    /// <summary>How fast it flies in the end, if this is what moves it.</summary>
    public float Speed(float push, in ShipShape shape, long cargo = 0) => push > 0f ? TopSpeed * push / (push + (shape.Grams + cargo) / 1e6f) : 0f;

    /// <summary>How hard the wind blows up there, from 0 to 1.</summary>
    /// <param name="weather">What the weather makes of it over land, or null over the void, where it is always the same.</param>
    public static float WindOver(float? weather) => weather is { } wind ? 0.4f + 0.6f * wind : 0.6f;

    /// <summary>How much of the wind sails catch: all of it from behind, and some even against it.</summary>
    /// <param name="along">1 if the ship looks the way that the wind blows, and -1 if it looks against it.</param>
    public static float Catches(float along) => 0.35f + 0.65f * (1f + along) / 2f;

    /// <summary>How near someone has to stand to steer.</summary>
    private const float HelmReach = 1.6f;
    public static bool AtHelm(System.Numerics.Vector3 helm, System.Numerics.Vector3 feet, float slack = 0f) =>
        new System.Numerics.Vector2(helm.X - feet.X, helm.Z - feet.Z).Length() < HelmReach + slack && MathF.Abs(helm.Y - feet.Y) < 1.5f;

    /// <summary>How fast it can turn.</summary>
    public float Spin(in ShipShape shape) => Turn * shape.Turns * MathF.Min(1f, Nimble / MathF.Max(shape.Length, 1f));
}

/// <summary>What the pieces of a ship add up to.</summary>
/// <param name="Grams">What it weighs, with nothing aboard.</param>
/// <param name="LiftGrams">What its balloons can carry.</param>
/// <param name="Sails">How hard all sails push in the strongest wind.</param>
/// <param name="Engines">How hard all engines push while they burn.</param>
/// <param name="Turns">How many times as fast it turns as with a plain helm.</param>
/// <param name="Figure">What its figurehead does, or null without one.</param>
/// <param name="Length">How many meters it is from end to end, the longer way.</param>
public readonly record struct ShipShape(long Grams, long LiftGrams, float Sails, float Engines, bool Helm, float Length, float Turns = 1f, Items.PartKind? Figure = null)
{
    /// <param name="worn">How broken each of its pieces is, from 0 to 1. Holes in a balloon let out what lifts, and a broken engine or sail pushes less.</param>
    public static ShipShape Of(Building hull, Func<uint, double>? worn = null)
    {
        long grams = 0, lift = 0;
        float sails = 0f, engines = 0f;
        float turns = 1f;
        Items.PartKind? figure = null;
        bool helm = false;
        foreach (var piece in hull.Pieces)
        {
            grams += piece.Kind.Item.Grams;
            double whole = worn == null || piece.Kind is { Lift: 0, Push: 0f } ? 1.0 : 1.0 - Math.Clamp(worn(piece.Id), 0.0, 1.0);
            lift += (long)(piece.Kind.Lift * 1000L * whole);
            sails += PieceForm.IsSail(piece.Shape) ? piece.Kind.Push * (float)whole : 0f;
            engines += piece.Shape == PieceShape.Engine ? piece.Kind.Push : 0f;
            helm |= piece.Shape == PieceShape.Helm;
            turns *= piece.Kind.Item.Part?.Turns ?? 1f;
            if (piece.Shape == PieceShape.Figurehead)
                figure = piece.Kind.Item.Part;
        }
        var (x0, x1, z0, z1) = hull.Span();
        return new ShipShape((long)(grams * (figure?.Weighs ?? 1f)), lift, sails, engines, helm, Math.Max(x1 - x0, z1 - z0) * PieceForm.Grid, turns * (figure?.Nimble ?? 1f), figure);
    }
}
