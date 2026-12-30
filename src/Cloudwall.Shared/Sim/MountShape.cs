using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// Horses and boats without anyone on them. Their position is the ground or water below their middle, and they point along -Z.
/// Nothing bumps into them, or someone could shut others in with a horse.
/// </summary>
public static class MountShape
{
    /// <summary>How many coats a horse can have. Each is another number that fits into a byte.</summary>
    public const int Coats = 256;
    private static readonly Vector3 Horse = new(0.7f, 1.6f, 2.2f), Flyer = new(1.1f, 1.3f, 2.4f);

    public static Vector3 SizeOf(in ObjectForm form) => form.Kind switch { ObjectKind.Boat => form.Hull.Size, ObjectKind.Flyer => Flyer, _ => Horse };

    /// <summary>How deep it lies in water that is deep enough.</summary>
    public static float DraftOf(in ObjectForm form) => form.Kind switch { ObjectKind.Boat => form.Hull.Draft, ObjectKind.Flyer => Locomotion.FlyerDraft, _ => Locomotion.HorseDraft };

    /// <summary>How far a point is from the outside of it.</summary>
    public static float DistanceTo(in ObjectForm form, in ObjectPose pose, Vector3 point)
    {
        Vector3 size = SizeOf(form), local = Vector3.Transform(point - pose.Position, Quaternion.Conjugate(pose.Rotation)) - new Vector3(0f, size.Y / 2f, 0f);
        return Vector3.Max(Vector3.Abs(local) - size / 2f, Vector3.Zero).Length();
    }

    public static ObjectPose Pose(Vector3 at, float facing) => new(at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing));

    public static float FacingOf(in ObjectPose pose) => Vector3.Transform(-Vector3.UnitZ, pose.Rotation) is var ahead ? MathF.Atan2(-ahead.X, -ahead.Z) : 0f;
}

/// <summary>What someone rides, as everyone near can see it.</summary>
/// <param name="Driver">Whoever rows, for someone who only sits in the boat. 0 otherwise.</param>
/// <param name="Cargo">How many large things are in it.</param>
/// <param name="Seat">Which seat they have, if they don't row.</param>
public readonly record struct Ridden(ObjectForm Form, uint Driver = 0, byte Cargo = 0, byte Seat = 0)
{
    /// <summary>Where they sit, seen from whoever rows.</summary>
    public Vector3 SeatAt(float facing) => Form.Hull.SeatAt(Seat, facing);

    public static void Write(Net.PacketWriter w, Ridden? what)
    {
        w.Byte(what is not { } it ? (byte)0 : it.Driver != 0 ? (byte)3 : it.Form.Kind switch { ObjectKind.Horse => (byte)1, ObjectKind.Flyer => (byte)4, _ => (byte)2 });
        if (what is not { } ridden)
            return;
        if (ridden.Form.Kind == ObjectKind.Boat)
            w.Byte((byte)(ridden.Form.Variant | ridden.Seat << 4));
        if (ridden.Driver != 0)
            w.VarUInt(ridden.Driver);
        else if (ridden.Form.Kind == ObjectKind.Flyer)
            w.VarUInt(ridden.Form.Details);
        else
            w.Byte(ridden.Form.Kind == ObjectKind.Horse ? ridden.Form.Variant : ridden.Cargo);
    }

    public static Ridden? Read(ref Net.PacketReader r) => r.Byte() switch
    {
        1 => new Ridden(new ObjectForm(ObjectKind.Horse, Variant: r.Byte())),
        2 => new Ridden(BoatOf(r.Byte(), out _), Cargo: r.Byte()),
        3 => new Ridden(BoatOf(r.Byte(), out byte seat), Driver: r.VarUInt(), Seat: seat),
        4 => new Ridden(new FlyerKind(r.VarUInt() % FlyerKind.Seeds).Form),
        _ => null,
    };

    private static ObjectForm BoatOf(byte both, out byte seat)
    {
        seat = (byte)(both >> 4);
        return ObjectForm.BoatOf((BoatKind)((both & 15) % Hull.Kinds));
    }
}
