using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Sim;

/// <summary>Where a loose object is and how it is turned, in world space.</summary>
public readonly record struct ObjectPose(Vector3 Position, Quaternion Rotation)
{
    /// <param name="turn">The packed rotation. Packing a rounded one again can give a slightly different answer.</param>
    public void Write(PacketWriter w, uint turn)
    {
        w.Vector3(Position);
        w.UInt32(turn);
    }

    public static ObjectPose Read(ref PacketReader r) => new(r.Vector3(), PackedRotation.Unpack(r.UInt32()));

    public static ObjectPose Blend(in ObjectPose a, in ObjectPose b, float k) =>
        new(Vector3.Lerp(a.Position, b.Position, k), Quaternion.Slerp(a.Rotation, b.Rotation, k));
}

public enum ObjectKind : byte
{
    Log,
    /// <summary>Dropped items. Players can walk through these.</summary>
    Drop,
    /// <summary>A felled tree, to be cut into logs.</summary>
    Trunk,
    /// <summary>Never rolls by itself. See <see cref="CartShape"/>.</summary>
    Cart,
    /// <summary>A workbench. See <see cref="BenchShape"/>.</summary>
    Bench,
    /// <summary>See <see cref="FireShape"/>.</summary>
    Campfire,
    /// <summary>A chest in a ruin on a cloud island, or in a camp. On an island its box is part of the ruin. See <see cref="IslandShape.Chests"/>.</summary>
    Cache,
    /// <summary>Has the shape of a cart and is pulled like one. See <see cref="CannonRules"/>.</summary>
    Cannon,
    /// <summary>A tame horse that nobody rides. See <see cref="MountShape"/>.</summary>
    Horse,
    /// <summary>A boat without anyone in it. Holds a few large things.</summary>
    Boat,
    /// <summary>Something in a camp of hostile people. See <see cref="CampShape"/>.</summary>
    Camp,
    /// <summary>A tame animal that flies, and waits for its owner. See <see cref="FlyerKind"/>.</summary>
    Flyer,
}

/// <summary>What everyone can see of a chest that somebody left.</summary>
public enum CacheState : byte
{
    Empty, Full,
    /// <summary>It stays shut until those who guard it are dead.</summary>
    Guarded,
    /// <summary>Someone has just touched it. See <see cref="Items.ChestShow"/>.</summary>
    Opening,
    /// <summary>It is open, and only a strange fruit is left, which hangs in the air above it.</summary>
    Offers,
}

/// <summary>What a loose object looks like and how large it is. Trunks remember which tree they were, horses their coat, and chests their look.</summary>
/// <param name="Size">Hundredths of the tree's scale.</param>
public readonly record struct ObjectForm(ObjectKind Kind, PropKind Tree = default, byte Variant = 0, byte Size = 0)
{
    /// <summary>Half the length of the longest trunk.</summary>
    public const float LongestReach = 2f * LogShape.Length;

    public static ObjectForm Log => new(ObjectKind.Log);
    public static ObjectForm Drop => new(ObjectKind.Drop);
    public static ObjectForm Cart => new(ObjectKind.Cart);
    public static ObjectForm Bench => new(ObjectKind.Bench);
    public static ObjectForm Campfire => new(ObjectKind.Campfire);
    public static ObjectForm Cannon => new(ObjectKind.Cannon);
    public static ObjectForm Cache => new(ObjectKind.Cache);
    /// <summary>A chest that looks like this.</summary>
    public static ObjectForm CacheOf(ChestLook look) => new(ObjectKind.Cache, (PropKind)(look.Details & 255), (byte)(look.Details >> 8), (byte)(look.Details >> 16));
    public static ObjectForm BoatOf(BoatKind kind) => new(ObjectKind.Boat, Variant: (byte)kind);
    public static ObjectForm CampOf(CampThing thing) => new(ObjectKind.Camp, Variant: (byte)thing);
    /// <summary>Something a trader puts up, in two colors. See <see cref="Items.Find.PaintOf"/>.</summary>
    public static ObjectForm TradeOf(CampThing thing, int main, int second) => new(ObjectKind.Camp, Variant: (byte)thing, Size: (byte)(main | second << 4));
    public static ObjectForm HorseOf(uint coat) => new(ObjectKind.Horse, Variant: (byte)(coat % MountShape.Coats));
    public static ObjectForm TrunkOf(in Prop tree) => new(ObjectKind.Trunk, tree.Kind, tree.Variant, (byte)MathF.Round(tree.Scale * 100f));

    /// <summary>Everything about something that flies.</summary>
    public FlyerKind Flyer => new(Details);

    /// <summary>Everything about a chest.</summary>
    public ChestLook Look => ChestLook.From(Details) ?? default;

    /// <summary>Everything about a boat.</summary>
    public BoatKind Boat => (BoatKind)Variant;
    public Hull Hull => Hull.Of(Boat);

    public float Scale => Size / 100f;
    /// <summary>Stays where it is put, unless the ground below it changes.</summary>
    public bool Stands => Wheeled || Rideable || Kind is ObjectKind.Bench or ObjectKind.Campfire or ObjectKind.Camp or ObjectKind.Cache;
    /// <summary>Whether someone can get on or into it.</summary>
    public bool Rideable => Kind is ObjectKind.Horse or ObjectKind.Boat or ObjectKind.Flyer;
    /// <summary>For what stands in camps, and chests there: how large the box is that it fills. The position is the middle of its foot.</summary>
    public Vector3 Box => Kind == ObjectKind.Camp ? CampShape.SizeOf(Variant) : IslandShape.ChestSize;
    /// <summary>Whether large things can be put into it.</summary>
    public bool Carries => Kind is ObjectKind.Cart or ObjectKind.Boat;
    /// <summary>Whether everyone can see what is in it. For a cannon that is its ball.</summary>
    public bool HasCargo => Wheeled || Carries;
    /// <summary>Whether it can be pulled.</summary>
    public bool Wheeled => Kind is ObjectKind.Cart or ObjectKind.Cannon;
    /// <summary>Whether an axe can cut it.</summary>
    public bool IsWood => Kind is ObjectKind.Log or ObjectKind.Trunk;
    /// <summary>How many logs a trunk is cut into.</summary>
    public int Logs => Scale < 1.05f ? 2 : Scale < 1.25f ? 3 : 4;
    public float Length => Kind switch { ObjectKind.Drop => DropShape.Height, ObjectKind.Log => LogShape.Length, ObjectKind.Cart or ObjectKind.Cannon => CartShape.Length, ObjectKind.Bench => BenchShape.Width, ObjectKind.Campfire => FireShape.Width, ObjectKind.Cache => IslandShape.ChestSize.X, ObjectKind.Camp => CampShape.SizeOf(Variant) is var size ? MathF.Max(size.X, size.Z) : 0f, ObjectKind.Horse or ObjectKind.Boat or ObjectKind.Flyer => MountShape.SizeOf(this).Z, _ => Logs * LogShape.Length };
    public float Radius => Kind switch { ObjectKind.Drop => DropShape.Height / 2f, ObjectKind.Log => LogShape.Radius, ObjectKind.Cart or ObjectKind.Cannon => CartShape.Width / 2f, ObjectKind.Bench => BenchShape.Depth / 2f, ObjectKind.Campfire => FireShape.Width / 2f, ObjectKind.Cache => IslandShape.ChestSize.Z / 2f, ObjectKind.Camp => CampShape.SizeOf(Variant) is var size ? MathF.Min(size.X, size.Z) / 2f : 0f, ObjectKind.Horse or ObjectKind.Boat or ObjectKind.Flyer => MountShape.SizeOf(this).X / 2f, _ => Prop.TrunkRadius * Scale };
    /// <summary>Furthest it reaches from its middle.</summary>
    public float Reach => Length / 2f;
    /// <summary>From the middle to the center of the rounded end. Zero for drops, which are treated as a ball.</summary>
    public float HalfAxis => MathF.Max(0f, Length / 2f - Radius);

    /// <summary>For things that stand: how far a point is from the outside of it.</summary>
    public float DistanceOutside(in ObjectPose pose, Vector3 point) => Kind switch
    {
        ObjectKind.Cart or ObjectKind.Cannon => CartShape.DistanceTo(pose, point), ObjectKind.Campfire => FireShape.DistanceTo(pose, point), ObjectKind.Horse or ObjectKind.Boat or ObjectKind.Flyer => MountShape.DistanceTo(this, pose, point),
        ObjectKind.Camp => CampShape.DistanceTo(CampShape.SizeOf(Variant), pose, point), ObjectKind.Cache => CampShape.DistanceTo(IslandShape.ChestSize, pose, point), _ => BenchShape.DistanceTo(pose, point),
    };

    /// <summary>Whether something at this point lies on or in it, and it could be moved from there. Bags and fires hold up nothing.</summary>
    public bool Holds(in ObjectPose pose, Vector3 point) => Kind switch
    {
        ObjectKind.Cart or ObjectKind.Cannon or ObjectKind.Bench => DistanceOutside(pose, point) < 0.1f, ObjectKind.Log or ObjectKind.Trunk => DistanceTo(pose, point) < Radius + 0.1f, _ => false,
    };

    /// <summary>How far a point is from the line through the middle of this.</summary>
    public float DistanceTo(in ObjectPose pose, Vector3 point) => (Nearest(pose, point) - point).Length();

    /// <summary>The point on the line through the middle of this that is closest to another.</summary>
    public Vector3 Nearest(in ObjectPose pose, Vector3 point)
    {
        Vector3 axis = Vector3.Transform(Vector3.UnitY, pose.Rotation) * HalfAxis, a = pose.Position - axis;
        float length = 2f * axis.LengthSquared();
        return a + axis * 2f * (length > 0f ? Math.Clamp(Vector3.Dot(point - a, axis) / length, 0f, 1f) : 0f);
    }

    /// <summary>How far this is from someone's chest, or null if it isn't in front of them.</summary>
    public float? InFront(in ObjectPose pose, Vector3 feet, Vector3 forward)
    {
        Vector3 chest = feet + new Vector3(0f, 0.8f, 0f), to = Nearest(pose, chest) - chest;
        float distance = to.Length();
        to.Y = 0f;
        return Vector3.Dot(to, forward) >= to.Length() * 0.5f ? distance : null;
    }

    /// <summary>Everything but the kind, in one number for saving.</summary>
    public uint Details => (uint)(Kind switch { ObjectKind.Trunk or ObjectKind.Flyer or ObjectKind.Cache => (byte)Tree | Variant << 8 | Size << 16, ObjectKind.Camp => Variant << 8 | Size << 16, ObjectKind.Horse or ObjectKind.Boat => Variant << 8, _ => 0 });

    /// <summary>Returns null if there can be no such thing.</summary>
    public static ObjectForm? From(byte kind, uint details)
    {
        var form = new ObjectForm((ObjectKind)kind, (PropKind)(byte)details, (byte)(details >> 8), (byte)(details >> 16));
        bool ok = form.Kind switch
        {
            ObjectKind.Log or ObjectKind.Drop or ObjectKind.Cart or ObjectKind.Bench or ObjectKind.Campfire or ObjectKind.Cannon => details == 0,
            ObjectKind.Cache => ChestLook.From(details) != null,
            ObjectKind.Boat => form.Variant < Hull.Kinds && details >> 16 == 0 && (byte)details == 0,
            ObjectKind.Camp => form.Variant < CampShape.Things && details >> 24 == 0 && (byte)details == 0 && (form.Size == 0 || CampShape.IsDyed(form.Variant) && (form.Size & 15) < Items.Find.Colors && form.Size >> 4 < Items.Find.Colors),
            ObjectKind.Flyer => details < FlyerKind.Seeds,
            ObjectKind.Horse => form.Variant < MountShape.Coats && details >> 16 == 0 && (byte)details == 0,
            ObjectKind.Trunk => form.Tree <= PropKind.DeadTree && form.Variant < 3 && form.Size is >= 50 and <= 200 && details >> 24 == 0,
            _ => false,
        };
        return ok ? form : null;
    }

    public void Write(PacketWriter w)
    {
        w.Byte((byte)Kind);
        if (HasDetails(Kind))
            w.VarUInt(Details);
    }

    private static bool HasDetails(ObjectKind kind) => kind is ObjectKind.Trunk or ObjectKind.Horse or ObjectKind.Boat or ObjectKind.Camp or ObjectKind.Flyer or ObjectKind.Cache;

    /// <summary>Returns null if the message is damaged.</summary>
    public static ObjectForm? Read(ref PacketReader r)
    {
        byte kind = r.Byte();
        return From(kind, HasDetails((ObjectKind)kind) ? r.VarUInt() : 0);
    }
}

/// <summary>A log lies along its own Y axis. Its ends are rounded for collision, which rolls more steadily.</summary>
public static class LogShape
{
    public const float Length = 3f, Radius = 0.28f;
}

/// <summary>A bundle of dropped items.</summary>
public static class DropShape
{
    public const float Width = 0.4f, Height = 0.3f;
}

/// <summary>Fits a rotation into 4 bytes, accurate to about 0.2 degrees.</summary>
public static class PackedRotation
{
    // The largest of the four numbers can be worked out from the others, which are never above 0.7071.
    private const float Limit = 0.70710678f;
    private const int Steps = 1023;

    public static uint Pack(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        ReadOnlySpan<float> v = [q.X, q.Y, q.Z, q.W];
        int largest = 0;
        for (int i = 1; i < 4; i++)
            if (MathF.Abs(v[i]) > MathF.Abs(v[largest]))
                largest = i;
        float sign = v[largest] < 0f ? -1f : 1f;
        uint packed = (uint)largest;
        for (int i = 0; i < 4; i++)
            if (i != largest)
                packed = packed << 10 | (uint)Math.Clamp(MathF.Round((v[i] * sign / Limit + 1f) * 0.5f * Steps), 0f, Steps);
        return packed;
    }

    public static Quaternion Unpack(uint packed)
    {
        int largest = (int)(packed >> 30);
        Span<float> v = stackalloc float[4];
        float sum = 0f;
        for (int i = 3; i >= 0; i--)
        {
            if (i == largest)
                continue;
            v[i] = ((packed & Steps) / (float)Steps * 2f - 1f) * Limit;
            sum += v[i] * v[i];
            packed >>= 10;
        }
        v[largest] = MathF.Sqrt(MathF.Max(0f, 1f - sum));
        return Quaternion.Normalize(new Quaternion(v[0], v[1], v[2], v[3]));
    }
}
