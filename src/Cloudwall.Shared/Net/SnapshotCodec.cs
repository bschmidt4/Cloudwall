using System.Numerics;

namespace Cloudwall.Shared.Net;

/// <summary>What other players see of an entity. Position is relative to its frame.</summary>
public readonly record struct EntityPose(ushort Frame, Vector3 Position, float Facing, byte Flags, byte Strike = 0);

/// <summary>
/// Packs poses into about 12 bytes each. Positions are sent relative to the viewer in 1 cm steps,
/// which covers 327 m each way: more than the distance anything is visible from.
/// </summary>
public static class SnapshotCodec
{
    private const float Scale = 100f;
    /// <summary>Upper bound for one entity: 5 id + 1 marker + 2 frame + 6 position + 3 look.</summary>
    public const int MaxEntityBytes = 17;

    /// <param name="viewerFrame">The viewer's own frame; matching entities skip sending theirs.</param>
    /// <param name="origin">The viewer's position in the entity's frame.</param>
    public static void Write(PacketWriter w, uint id, in EntityPose pose, ushort viewerFrame, Vector3 origin)
    {
        w.VarUInt(id);
        bool sameFrame = pose.Frame == viewerFrame;
        w.Bool(sameFrame);
        if (!sameFrame)
            w.UInt16(pose.Frame);
        WriteOffset(w, pose.Position - origin);
        w.Byte((byte)(int)MathF.Round(pose.Facing / MathF.Tau * 256f));
        w.Byte(pose.Flags);
        w.Byte(pose.Strike);
    }

    public static (uint Id, ushort Frame, Vector3 Offset, float Facing, byte Flags, byte Strike) Read(ref PacketReader r, ushort viewerFrame)
    {
        uint id = r.VarUInt();
        ushort frame = r.Bool() ? viewerFrame : r.UInt16();
        Vector3 offset = ReadOffset(ref r);
        return (id, frame, offset, r.Byte() / 256f * MathF.Tau, r.Byte(), r.Byte());
    }

    /// <summary>A position near the viewer, in 6 bytes.</summary>
    public static void WriteOffset(PacketWriter w, Vector3 offset)
    {
        offset *= Scale;
        w.Int16(Quantize(offset.X));
        w.Int16(Quantize(offset.Y));
        w.Int16(Quantize(offset.Z));
    }

    public static Vector3 ReadOffset(ref PacketReader r) => new(r.Int16() / Scale, r.Int16() / Scale, r.Int16() / Scale);

    private static short Quantize(float v) => (short)Math.Clamp(MathF.Round(v), short.MinValue, short.MaxValue);
}
