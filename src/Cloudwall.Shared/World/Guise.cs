using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.World;

/// <summary>Everything about a face and a body that can be more or less than usual. Only looks differ, never what someone can do.</summary>
public enum Shape : byte
{
    // The head as a whole
    HeadSize, HeadWidth, HeadHeight, HeadDepth, Forehead, ForeheadSlope, Temples, FaceLength,
    // Brows
    BrowHeight, BrowRidge, BrowSpacing, BrowTilt, BrowThickness, BrowArch,
    // Eyes
    EyeSize, EyeOpen, EyeSpacing, EyeHeight, EyeTilt, EyeDepth, Lids, Pupils, EyeWidth, InnerCorners, EyeBags,
    // Nose
    NoseWidth, NoseLength, NoseOut, NoseBridge, NoseTip, Nostrils, BridgeWidth, BridgeHump, TipSize, Crooked, NoseRoot,
    // Mouth
    MouthWidth, MouthHeight, UpperLip, LowerLip, MouthOut, MouthCorners, CupidBow, Smirk,
    // Cheeks, jaw and ears
    CheekBones, CheekFullness, JawWidth, JawHeight, ChinLength, ChinWidth, ChinOut, CheekHollow, JawAngle, ChinCleft, UnderChin, EarSize, EarOut, EarPoint, EarLobe, EarTilt, EarHeight,
    // The body
    Height, Muscle, Fat, Shoulders, Chest, Waist, Hips, Arms, Legs, Neck,
    // Hair
    HairLength, HairVolume, HairWaves, HairLine, HairPart, BeardLength,
}

/// <summary>Everywhere on a head where someone can take hold of it and pull it wherever they want, beyond what the shapes can do.</summary>
public enum Spot : byte
{
    // In the middle
    Crown, Forehead, BetweenBrows, NoseBridge, NoseTip, NoseBase, UpperLip, LowerLip, BelowLip, Chin, Throat, BackOfHead,
    // On both sides, each for itself
    TopSide, SideOfHead, SideOfForehead, Temple, InnerBrow, Brow, OuterBrow, InnerEye, UpperLid, OuterEye, LowerLid, UnderEye, SideOfNose, Nostril, Cheekbone, FrontOfCheek, Cheek, BesideMouth, MouthCorner,
    LipPeak, Jaw, JawLine, SideOfChin, EarTop, EarEdge, EarLobe,
}

/// <summary>How far one place was pulled: outwards, or to the left of someone in the middle, up and forward, each from -1 to 1.</summary>
public readonly record struct Pulled(Spot Spot, bool Right, float X, float Y, float Z);

/// <summary>What can be seen a little, a lot or not at all, from 0 to 100.</summary>
public enum Mark : byte { Stubble, Freckles, Age, LipColor, EyeShadow, Blush, Dirt }

public enum HairStyle : byte
{
    Bald, Shaved, Messy, Crop, SidePart, SweptBack, Quiff, Bowl, Curls, Afro, Mohawk, Undercut, Spikes, Bob, Shoulder, Long, Ponytail, HighTail, Bun, TopKnot, Pigtails, Braid, Dreads,
    // Short
    Buzz, Fade, FlatTop, FauxHawk, Pompadour, SlickUndercut, Curtains, Sweep, Pixie, CombOver, Balding, Tonsure, ShortDreads,
    // Longer
    Mullet, Shag, Mane, Waves, Ringlets, LongCurls, LongBack, Hime, BoxBraids, Cornrows, TiedDreads,
    // Put up
    HalfUp, LowTail, SideTail, BubbleTail, LowBun, SpaceBuns, Puffs, TwinBraids, CrownBraid, WarriorBraid, LibertySpikes,
}

/// <summary>What hangs over the forehead, with any hair.</summary>
public enum FringeStyle : byte { None, Straight, Short, Wispy, Side, Curtain, Long, Strands }

public enum BeardStyle : byte { None, Moustache, Handlebar, Goatee, VanDyke, ChinStrap, Short, Full, Long, Braided, SideBurns }

public enum ScarStyle : byte { None, Brow, Cheek, Nose, Lip, Cross, Claws }

/// <summary>How far each shape goes, finer than a guise can tell. For working on faces.</summary>
/// <param name="pulls">Only the places that were pulled at all.</param>
public readonly struct Shares(float[] all, Pulled[]? pulls = null)
{
    public ReadOnlySpan<Pulled> Pulls => pulls;
    /// <summary>From -1 to 1, with 0 for what is usual.</summary>
    public float this[Shape shape] => all[(int)shape];
}

/// <summary>
/// What someone looks like: chosen before they first join a world, and theirs there for good. It never changes, so whatever is made from it can be kept.
/// </summary>
public sealed class Guise : IEquatable<Guise>
{
    public static readonly int Shapes = Enum.GetValues<Shape>().Length, Marks = Enum.GetValues<Mark>().Length;
    /// <summary>How far each shape goes, both ways from the middle.</summary>
    public const int Most = 100;
    /// <summary>The figure, four styles, skin, its warmth, and six colors.</summary>
    private const int Styles = 7, Others = Styles + 6 * 3;
    /// <summary>The first place that there are two of.</summary>
    public const Spot FirstPair = Spot.TopSide;
    public static readonly int Spots = Enum.GetValues<Spot>().Length;
    /// <summary>Without places that were pulled, which most never do. Then nothing is said about them.</summary>
    private static readonly int Short = Others + Shapes + Marks;
    /// <summary>The most bytes that someone's looks take.</summary>
    public static readonly int Size = Short + (2 * Spots - (int)FirstPair) * 3;

    /// <summary>How tall the shortest and the tallest are, in meters. Others see them hit where everyone is hit, so it stays close to that.</summary>
    public const float Shortest = 1.60f, Tallest = 1.95f;

    private readonly byte[] _all;

    private Guise(byte[] all) => _all = all;

    public Figure Figure => (Figure)_all[0];
    public HairStyle Hair => (HairStyle)_all[1];
    public BeardStyle Beard => (BeardStyle)_all[2];
    public ScarStyle Scar => (ScarStyle)_all[3];
    public FringeStyle Fringe => (FringeStyle)_all[4];
    /// <summary>0 is the lightest skin and 100 the darkest.</summary>
    public int Skin => _all[5];
    /// <summary>From cool and rosy at 0 to golden at 100.</summary>
    public int Warmth => _all[6];
    /// <summary>Red, green and blue in one number.</summary>
    public uint HairColor => Color(0);
    public uint BeardColor => Color(1);
    /// <summary>Of the left eye, and mostly of both</summary>
    public uint EyeColor => Color(2);
    public uint LipColor => Color(3);
    public uint RightEyeColor => Color(4);
    /// <summary>Of the ends of the hair, and mostly of all of it</summary>
    public uint TipColor => Color(5);

    private uint Color(int which) => (uint)(_all[Styles + which * 3] << 16 | _all[Styles + 1 + which * 3] << 8 | _all[Styles + 2 + which * 3]);

    /// <summary>From -1 to 1, with 0 for what is usual.</summary>
    public float this[Shape shape] => (sbyte)_all[Others + (int)shape] / (float)Most;
    private float[]? _shares;
    /// <summary>All shapes at once.</summary>
    public Shares Shares => new(_shares ??= Array.ConvertAll(Enum.GetValues<Shape>(), s => this[s]), _pulls ??= [.. Pulls()]);
    private Pulled[]? _pulls;
    /// <summary>From 0 to 1.</summary>
    public float this[Mark mark] => _all[Others + Shapes + (int)mark] / (float)Most;

    private static int Where(Spot spot, bool right) => Short + 3 * (spot < FirstPair ? (int)spot : 2 * (int)spot - (int)FirstPair + (right ? 1 : 0));

    /// <summary>How far a place was pulled.</summary>
    /// <param name="right">For those that there are two of: the one on their right side.</param>
    public Pulled At(Spot spot, bool right = false)
    {
        int at = Where(spot, right);
        return new Pulled(spot, right && spot >= FirstPair, (sbyte)_all[at] / (float)Most, (sbyte)_all[at + 1] / (float)Most, (sbyte)_all[at + 2] / (float)Most);
    }

    private IEnumerable<Pulled> Pulls()
    {
        for (int i = 0; i < Spots; i++)
            for (int side = 0; side < ((Spot)i < FirstPair ? 1 : 2); side++)
                if (At((Spot)i, side == 1) is var p && (p.X, p.Y, p.Z) != (0f, 0f, 0f))
                    yield return p;
    }

    /// <summary>Whether any place was pulled at all.</summary>
    public bool Sculpted => _all.AsSpan(Short).ContainsAnyExcept((byte)0);

    /// <summary>In meters.</summary>
    public float Tall => Usual(Figure) + this[Shape.Height] * (this[Shape.Height] < 0f ? Usual(Figure) - Shortest : Tallest - Usual(Figure));

    /// <summary>How tall each figure is unless someone changes it.</summary>
    public static float Usual(Figure figure) => figure == Figure.Woman ? 1.74f : 1.8f;

    // --- Changing ------------------------------------------------------------------------------

    private Guise With(int at, params ReadOnlySpan<byte> values)
    {
        byte[] all = [.. _all];
        values.CopyTo(all.AsSpan(at));
        return new Guise(all);
    }

    public Guise With(Figure figure) => With(0, (byte)figure);
    public Guise With(HairStyle hair) => With(1, (byte)hair);
    public Guise With(BeardStyle beard) => With(2, (byte)beard);
    public Guise With(ScarStyle scar) => With(3, (byte)scar);
    public Guise With(FringeStyle fringe) => With(4, (byte)fringe);
    public Guise WithSkin(int skin, int warmth) => With(5, (byte)Math.Clamp(skin, 0, Most), (byte)Math.Clamp(warmth, 0, Most));
    /// <summary>The ends go along unless they have a color of their own.</summary>
    public Guise WithHairColor(uint color) => TipColor == HairColor ? WithColor(0, color).WithColor(5, color) : WithColor(0, color);
    public Guise WithTipColor(uint color) => WithColor(5, color);
    public Guise WithBeardColor(uint color) => WithColor(1, color);
    /// <summary>The right one goes along unless it has a color of its own.</summary>
    public Guise WithEyeColor(uint color) => RightEyeColor == EyeColor ? WithColor(2, color).WithColor(4, color) : WithColor(2, color);
    public Guise WithRightEyeColor(uint color) => WithColor(4, color);
    public Guise WithLipColor(uint color) => WithColor(3, color);
    private Guise WithColor(int which, uint color) => With(Styles + which * 3, (byte)(color >> 16), (byte)(color >> 8), (byte)color);
    public Guise With(Shape shape, float much) => With(Others + (int)shape, (byte)(sbyte)MathF.Round(Math.Clamp(much, -1f, 1f) * Most));
    public Guise With(Mark mark, float much) => With(Others + Shapes + (int)mark, (byte)MathF.Round(Math.Clamp(much, 0f, 1f) * Most));

    /// <summary>With one place pulled so far, and no further than it goes.</summary>
    public Guise With(Pulled to)
    {
        static byte Of(float much) => (byte)(sbyte)MathF.Round(Math.Clamp(much, -1f, 1f) * Most);
        return With(Where(to.Spot, to.Right), Of(to.X), Of(to.Y), Of(to.Z));
    }
    /// <summary>With no place pulled anywhere.</summary>
    public Guise Smooth() => With(Short, new byte[Size - Short]);

    /// <summary>The same person with the other body: whatever was changed about the usual one is changed about that.</summary>
    public Guise As(Figure figure)
    {
        Guise was = Plain(Figure), now = Plain(figure), made = With(figure);
        if (figure == Figure)
            return this;
        for (int i = 0; i < Shapes; i++)
            made = made.With((Shape)i, now[(Shape)i] + this[(Shape)i] - was[(Shape)i]);
        for (int i = 0; i < Marks; i++)
            made = made.With((Mark)i, now[(Mark)i] + this[(Mark)i] - was[(Mark)i]);
        if (Hair == was.Hair)
            made = made.With(now.Hair);
        if (HairColor == was.HairColor && BeardColor == was.BeardColor)
            made = made.WithHairColor(now.HairColor).WithBeardColor(now.BeardColor);
        return made;
    }

    /// <summary>What someone is who changed nothing: the castaways from the beginning.</summary>
    public static Guise Plain(Figure figure)
    {
        var guise = new Guise(new byte[Size]).With(figure).WithSkin(26, 55).WithEyeColor(0x5B3E26).WithLipColor(0xB5534F);
        return figure == Figure.Woman
            ? guise.With(HairStyle.Ponytail).WithHairColor(0x2A1C16).WithBeardColor(0x2A1C16)
                .With(Shape.JawWidth, -0.35f).With(Shape.BrowRidge, -0.4f).With(Shape.UpperLip, 0.25f).With(Shape.LowerLip, 0.2f).With(Shape.EyeSize, 0.2f).With(Shape.NoseWidth, -0.25f).With(Shape.BrowThickness, -0.35f)
                .With(Shape.ChinWidth, -0.3f).With(Mark.LipColor, 0.3f)
            : guise.With(HairStyle.Messy).WithHairColor(0x4A3020).WithBeardColor(0x4A3020)
                .With(Shape.JawWidth, 0.35f).With(Shape.BrowRidge, 0.45f).With(Shape.ChinWidth, 0.3f).With(Shape.BrowThickness, 0.3f).With(Shape.NoseWidth, 0.1f).With(Shape.EyeOpen, -0.15f).With(Mark.Stubble, 0.65f);
    }

    /// <summary>Somebody.</summary>
    public static Guise Any(Figure figure, Random random)
    {
        var guise = Plain(figure);
        // Most of what adds up to a face is a little off the middle, and nothing is all the way.
        float Off(float most) => (random.NextSingle() + random.NextSingle() - 1f) * most;
        for (int i = 0; i < Shapes; i++)
            guise = guise.With((Shape)i, guise[(Shape)i] + Off((Shape)i is Shape.Fat or Shape.Muscle or Shape.Height ? 1f : (Shape)i switch { Shape.EarPoint => 0f, Shape.HeadSize or Shape.Crooked or Shape.Smirk or Shape.ChinCleft or Shape.HairLine => 0.3f, _ => 0.65f }));
        uint[] hairs = [0x15110F, 0x2A1C16, 0x4A3020, 0x6B4426, 0x8A5A2B, 0xB98A4B, 0xD9B878, 0xA8431F, 0x7A2A18, 0x8E8E90, 0xD8D8DC];
        uint[] eyes = [0x5B3E26, 0x3A2616, 0x7A5A2E, 0x4F7A4A, 0x4A78A8, 0x7FA6C4, 0x6E7780];
        uint hair = hairs[random.Next(hairs.Length)];
        guise = guise.WithSkin(random.Next(Most + 1), 25 + random.Next(51)).WithHairColor(hair).WithBeardColor(hair).WithEyeColor(eyes[random.Next(eyes.Length)])
            .With((HairStyle)random.Next(Enum.GetValues<HairStyle>().Length)).With(random.Next(3) == 0 ? (FringeStyle)random.Next(Enum.GetValues<FringeStyle>().Length) : FringeStyle.None).With(Mark.Freckles, random.Next(4) == 0 ? random.NextSingle() : 0f).With(Mark.Age, MathF.Max(0f, random.NextSingle() - 0.4f));
        if (random.Next(5) == 0)
            guise = guise.With((ScarStyle)random.Next(Enum.GetValues<ScarStyle>().Length));
        return figure == Figure.Woman ? guise : guise.With(random.Next(2) == 0 ? BeardStyle.None : (BeardStyle)random.Next(Enum.GetValues<BeardStyle>().Length)).With(Mark.Stubble, random.NextSingle());
    }

    // --- Telling others and remembering ----------------------------------------------------------

    public ReadOnlySpan<byte> Bytes => Sculpted ? _all : _all.AsSpan(0, Short);

    /// <summary>Null if nobody can look like that.</summary>
    public static Guise? Parse(ReadOnlySpan<byte> all)
    {
        if (all.Length != Size && all.Length != Short || all[0] > (byte)Figure.Woman || all[1] >= Enum.GetValues<HairStyle>().Length || all[2] >= Enum.GetValues<BeardStyle>().Length || all[3] >= Enum.GetValues<ScarStyle>().Length || all[4] >= Enum.GetValues<FringeStyle>().Length)
            return null;
        foreach (byte b in all[5..Styles])
            if (b > Most)
                return null;
        foreach (byte b in all.Slice(Others, Shapes))
            if ((sbyte)b is < -Most or > Most)
                return null;
        foreach (byte b in all[(Others + Shapes)..Short])
            if (b > Most)
                return null;
        foreach (byte b in all[Short..])
            if ((sbyte)b is < -Most or > Most)
                return null;
        byte[] its = new byte[Size];
        all.CopyTo(its);
        return new Guise(its);
    }

    public void Write(PacketWriter writer) => writer.Bytes(Bytes);

    public static Guise? Read(ref PacketReader reader) => Parse(reader.Bytes(Size));

    /// <summary>As text, for files. New shapes and marks can only be added if this is changed to know the old ones.</summary>
    public override string ToString() => Convert.ToBase64String(Bytes);

    /// <summary>Null for anything that isn't the text of one.</summary>
    public static Guise? Parse(string text)
    {
        Span<byte> all = stackalloc byte[Size + 3];
        return text.Length <= (Size + 2) / 3 * 4 && Convert.TryFromBase64String(text, all, out int length) ? Parse(all[..length]) : null;
    }

    public bool Equals(Guise? other) => other != null && _all.AsSpan().SequenceEqual(other._all);
    public override bool Equals(object? other) => Equals(other as Guise);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(_all);
        return hash.ToHashCode();
    }
}
