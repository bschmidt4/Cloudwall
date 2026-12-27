using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// Horses and boats without anyone on them. Their position is the ground or water below their middle, and they point along -Z.
/// Nothing bumps into them, or someone could shut others in with a horse.
/// </summary>
public static class MountShape
{
    /// <summary>How many coats a horse can have.</summary>
    public const int Coats = 4;
    private static readonly Vector3 Horse = new(0.7f, 1.6f, 2.2f), Boat = new(1.2f, 0.6f, 3.6f), Flyer = new(1.1f, 1.3f, 2.4f);

    public static Vector3 SizeOf(ObjectKind kind) => kind switch { ObjectKind.Boat => Boat, ObjectKind.Flyer => Flyer, _ => Horse };

    /// <summary>How deep it lies in water that is deep enough.</summary>
    public static float DraftOf(ObjectKind kind) => kind switch { ObjectKind.Boat => Locomotion.BoatDraft, ObjectKind.Flyer => Locomotion.FlyerDraft, _ => Locomotion.HorseDraft };

    /// <summary>How far a point is from the outside of it.</summary>
    public static float DistanceTo(ObjectKind kind, in ObjectPose pose, Vector3 point)
    {
        Vector3 size = SizeOf(kind), local = Vector3.Transform(point - pose.Position, Quaternion.Conjugate(pose.Rotation)) - new Vector3(0f, size.Y / 2f, 0f);
        return Vector3.Max(Vector3.Abs(local) - size / 2f, Vector3.Zero).Length();
    }

    /// <summary>Where whoever sits behind the one who rows is, seen from the middle of the boat.</summary>
    public static Vector3 SeatOf(float facing)
    {
        (float sin, float cos) = MathF.SinCos(facing);
        return new Vector3(sin, 0f, cos) * 1.15f;
    }

    public static ObjectPose Pose(Vector3 at, float facing) => new(at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing));

    public static float FacingOf(in ObjectPose pose) => Vector3.Transform(-Vector3.UnitZ, pose.Rotation) is var ahead ? MathF.Atan2(-ahead.X, -ahead.Z) : 0f;
}

/// <summary>What someone rides, as everyone near can see it.</summary>
/// <param name="Driver">Whoever rows, for someone who only sits in the boat. 0 otherwise.</param>
/// <param name="Cargo">How many large things are in it.</param>
public readonly record struct Ridden(ObjectForm Form, uint Driver = 0, byte Cargo = 0)
{
    public static void Write(Net.PacketWriter w, Ridden? what)
    {
        w.Byte(what is not { } it ? (byte)0 : it.Driver != 0 ? (byte)3 : it.Form.Kind switch { ObjectKind.Horse => (byte)1, ObjectKind.Flyer => (byte)4, _ => (byte)2 });
        if (what is not { } ridden)
            return;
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
        2 => new Ridden(ObjectForm.Boat, Cargo: r.Byte()),
        3 => new Ridden(ObjectForm.Boat, Driver: r.VarUInt()),
        4 => new Ridden(new FlyerKind(r.VarUInt() % FlyerKind.Seeds).Form),
        _ => null,
    };
}
