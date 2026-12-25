using System.Numerics;

namespace Cloudwall.Shared.Net;

/// <summary>What other players see of an entity. Position is relative to its frame.</summary>
public readonly record struct EntityPose(ushort Frame, Vector3 Position, float Facing, byte Flags);

/// <summary>
/// Packs poses into about 11 bytes each. Positions are sent relative to the viewer in 1 cm steps,
/// which covers 327 m each way: more than the distance anything is visible from.
/// </summary>
public static class SnapshotCodec
{
    private const float Scale = 100f;
    /// <summary>Upper bound for one entity: 5 id + 1 marker + 2 frame + 6 position + 2 look.</summary>
    public const int MaxEntityBytes = 16;

    /// <param name="viewerFrame">The viewer's own frame; matching entities skip sending theirs.</param>
    /// <param name="origin">The viewer's position in the entity's frame.</param>
    public static void Write(PacketWriter w, uint id, in EntityPose pose, ushort viewerFrame, Vector3 origin)
    {
        w.VarUInt(id);
        bool sameFrame = pose.Frame == viewerFrame;
        w.Bool(sameFrame);
        if (!sameFrame)
            w.UInt16(pose.Frame);
        Vector3 d = (pose.Position - origin) * Scale;
        w.Int16(Quantize(d.X));
        w.Int16(Quantize(d.Y));
        w.Int16(Quantize(d.Z));
        w.Byte((byte)(int)MathF.Round(pose.Facing / MathF.Tau * 256f));
        w.Byte(pose.Flags);
    }

    public static (uint Id, ushort Frame, Vector3 Offset, float Facing, byte Flags) Read(ref PacketReader r, ushort viewerFrame)
    {
        uint id = r.VarUInt();
        ushort frame = r.Bool() ? viewerFrame : r.UInt16();
        Vector3 offset = new(r.Int16() / Scale, r.Int16() / Scale, r.Int16() / Scale);
        return (id, frame, offset, r.Byte() / 256f * MathF.Tau, r.Byte());
    }

    private static short Quantize(float v) => (short)Math.Clamp(MathF.Round(v), short.MinValue, short.MaxValue);
}
