using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Items;

/// <summary>The body of something that was dropped. The physics moves this, and what people see is made to fill it.</summary>
/// <param name="Size">How far it reaches along each of its own axes when it lies flat, in meters. Y is up, and anything long lies along Z.</param>
/// <param name="Round">Whether it is a ball that rolls. X says how thick.</param>
public readonly record struct Lump(Vector3 Size, bool Round, float Kg)
{
    /// <summary>Half of its thinnest side.</summary>
    public float Thin => MathF.Min(Size.X, MathF.Min(Size.Y, Size.Z)) / 2f;
    /// <summary>Furthest it reaches from its middle.</summary>
    public float Reach => Round ? Size.X / 2f : Size.Length() / 2f;

    /// <summary>Its longest axis, half as long as it is, without the ends that <see cref="Thin"/> covers.</summary>
    public Vector3 Half(in Quaternion turn)
    {
        float most = MathF.Max(Size.X, MathF.Max(Size.Y, Size.Z));
        Vector3 along = most == Size.Z ? Vector3.UnitZ : most == Size.X ? Vector3.UnitX : Vector3.UnitY;
        return Vector3.Transform(along, turn) * MathF.Max(0f, most / 2f - Thin);
    }

    /// <summary>How far its middle is from a surface that it touches.</summary>
    /// <param name="normal">Which way that surface faces.</param>
    public float Above(in Quaternion turn, Vector3 normal)
    {
        if (Round)
            return Size.X / 2f;
        var n = Vector3.Transform(normal, Quaternion.Conjugate(turn));
        return (MathF.Abs(n.X) * Size.X + MathF.Abs(n.Y) * Size.Y + MathF.Abs(n.Z) * Size.Z) / 2f;
    }

    /// <summary>The nearest way to lie flat on a surface. Something thin rather falls over than that it stands on its edge.</summary>
    public Quaternion Flat(in Quaternion turn, Vector3 normal)
    {
        if (Round)
            return turn;
        Vector3 best = Vector3.UnitY;
        float most = -1f;
        foreach (var (axis, size) in new[] { (Vector3.UnitY, Size.Y), (Vector3.UnitX, Size.X), (Vector3.UnitZ, Size.Z) })
        {
            var way = Vector3.Transform(axis, turn);
            float dot = Vector3.Dot(way, normal), narrow = 2f * Thin / size, k = MathF.Abs(dot) * narrow * narrow;
            if (k > most + 1e-4f)
                (best, most) = (dot < 0f ? -way : way, k);
        }
        var over = Vector3.Cross(best, normal);
        float sin = over.Length();
        return sin < 1e-5f ? turn : Quaternion.Normalize(Quaternion.CreateFromAxisAngle(over / sin, MathF.Atan2(sin, Vector3.Dot(best, normal))) * turn);
    }
}

/// <summary>How large things are while they lie around. Server and client ask the same table, so that what one sees is what falls.</summary>
public static class Lying
{
    /// <summary>A sack with several things in it.</summary>
    public static readonly Vector3 Sack = new(0.46f, 0.52f, 0.46f);
    /// <summary>A pile never shows more than this many.</summary>
    public const int MostShown = 5;

    /// <summary>How many of a pile are there to be seen.</summary>
    public static int Shown(int count) => count switch { <= 1 => 1, 2 => 2, <= 5 => 3, <= 11 => 4, _ => MostShown };

    // In widths and heights of one: a row below, and the rest on top of it.
    private static readonly Vector2[][] Rows =
    [
        [new(0f, 0f)], [new(-0.5f, 0f), new(0.5f, 0f)], [new(-0.5f, 0f), new(0.5f, 0f), new(0f, 1f)],
        [new(-0.5f, 0f), new(0.5f, 0f), new(-0.45f, 1f), new(0.45f, 1f)], [new(-1f, 0f), new(0f, 0f), new(1f, 0f), new(-0.5f, 1f), new(0.5f, 1f)],
    ];

    /// <summary>One thing of a kind.</summary>
    public static Vector3 One(ItemKind kind)
    {
        if (kind.Find.Made)
            return kind.Toy ? Toy(kind.Find.Form) : Found(kind.Find);
        if (kind.Lies != default)
            return kind.Lies;
        // Nobody said, so about as large as something of that weight
        float side = Math.Clamp(MathF.Cbrt(kind.Grams / 600_000f), 0.12f, 1.2f);
        return new Vector3(side, side * 0.7f, side);
    }

    /// <summary>Where each one of a pile is that can be seen, from the middle of the pile.</summary>
    public static Vector3[] Places(ItemKind kind, int count)
    {
        var one = One(kind);
        var rows = Rows[Shown(count) - 1];
        float high = rows[^1].Y;
        return [.. rows.Select(r => new Vector3(r.X * one.X, (r.Y - high / 2f) * one.Y * (kind.Rolls ? 0.87f : 1f), 0f))];
    }

    /// <summary>The body of whatever is in one bag or pile.</summary>
    public static Lump Of(IReadOnlyList<ItemStack> contents, GameData data)
    {
        float kg = 0f;
        foreach (var stack in contents)
            kg += data.Items[stack.Item].Grams / 1000f * stack.Count;
        // Light things would otherwise be thrown about by anything heavier that touches them.
        kg = Math.Clamp(kg, 0.5f, 60f);
        if (contents is not [var only])
            return new Lump(Sack, false, kg);
        var kind = data.KindOf(only);
        var one = One(kind);
        var places = Places(kind, only.Count);
        if (places.Length == 1)
            return new Lump(one, kind.Rolls, kg);
        return new Lump(one + 2f * new Vector3(places.Max(p => p.X), places.Max(p => p.Y), 0f), false, kg);
    }

    /// <summary>What was thrown to see how it falls. A die has to be as long as it is wide, or it would not be fair.</summary>
    private static Vector3 Toy(BladeForm form) => form switch { BladeForm.Dice => new(0.13f, 0.13f, 0.13f), BladeForm.TwoFates => new(0.17f, 0.045f, 0.17f), _ => new(0.24f, 0.3f, 0.24f) };

    /// <summary>What was found is as large as it was made.</summary>
    private static Vector3 Found(in Find find) => find.Family switch
    {
        FindSort.Fruit => new(0.46f, 0.46f, 0.46f),
        FindSort.Spear => new(0.24f, 0.06f, find.Reach * 0.9f - 0.69f),
        FindSort.Club => new(0.32f, 0.17f, find.Reach * 0.55f - 0.23f),
        FindSort.Bow => new(0.26f, 0.06f, 1.4f),
        FindSort.Shield => new(0.67f, 0.18f, 0.8f),
        FindSort.Hat => new(0.23f + 2f * find.Brim, MathF.Max(0.1f, find.Tall + find.Drop), 0.27f + 2f * find.Brim),
        FindSort.Top => new(find.Form is BladeForm.Vest or BladeForm.RibPlate ? 0.46f : 0.66f, 0.21f, find.Form is BladeForm.Tunic or BladeForm.WrapCoat or BladeForm.PetalTunic or BladeForm.MailShirt or BladeForm.Lamellar or BladeForm.Brigandine or BladeForm.Gambeson or BladeForm.StuddedCoat or BladeForm.HunterJacket ? 0.74f : find.Form is BladeForm.LongCoat or BladeForm.Robe or BladeForm.Regalia ? 1.1f : 0.62f),
        FindSort.Bottom => new(0.46f, 0.19f, find.Form is BladeForm.Breeches or BladeForm.Skirt or BladeForm.Kilt or BladeForm.Layered or BladeForm.Tassets ? 0.6f : 0.88f),
        FindSort.Boots => new(0.5f, find.Form switch { BladeForm.Shoes or BladeForm.CurledShoes or BladeForm.Sandals => 0.18f, BladeForm.TallBoots => 0.45f, BladeForm.Sabatons => 0.4f, BladeForm.PlateBoots or BladeForm.ClawBoots or BladeForm.FurBoots => 0.34f, _ => 0.25f }, 0.36f),
        FindSort.Gloves => new(0.34f, 0.13f, find.Form is BladeForm.LongGloves or BladeForm.PlateArms ? 0.38f : find.Form == BladeForm.Bracers ? 0.18f : 0.28f),
        FindSort.Back => new(0.68f, 0.24f, find.Form is BladeForm.ShortCape or BladeForm.Scarf ? 0.45f : find.Form == BladeForm.Poncho ? 0.7f : 0.97f),
        FindSort.Staff => new(0.29f, 0.11f, 2f),
        FindSort.Charm => new(0.19f, 0.09f, 0.31f),
        FindSort.Metal => new(0.16f, 0.16f, 0.25f),
        FindSort.Engine => new(0.35f, 0.32f, 0.45f),
        FindSort.Orb => new(0.26f, 0.26f, 0.26f),
        FindSort.Figurehead => new(0.97f, 1.4f, 1.65f),
        FindSort.ShipEngine => new(0.8f, 1.25f, 0.71f),
        FindSort.ShipCannon => new(0.71f, 1.26f, 1.39f),
        FindSort.Helm => new(1.12f, 0.18f, 1.09f),
        FindSort.Sail => new(0.29f, 0.28f, 1.58f),
        FindSort.Luck => find.Form switch { BladeForm.Dice => new(0.3f, 0.13f, 0.17f), BladeForm.TwoFates => new(0.17f, 0.045f, 0.17f), BladeForm.Deck => new(0.16f, 0.07f, 0.23f), BladeForm.MusicBox => new(0.3f, 0.2f, 0.22f), _ => new(0.24f, 0.3f, 0.24f) },
        _ => new(0.21f, 0.08f, find.Reach * 0.78f - 0.9f),
    };
}
