using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>Where a ship is, and what became of it, for whoever it belongs to.</summary>
/// <param name="Manned">Whether anyone is aboard.</param>
public readonly record struct ShipSpot(ushort Id, Vector3 At, bool Moored, bool Tied, bool Sinks, bool Manned)
{
    public void Write(PacketWriter w)
    {
        w.UInt16(Id);
        w.Vector3(At);
        w.Byte((byte)((Moored ? 1 : 0) | (Tied ? 2 : 0) | (Sinks ? 4 : 0) | (Manned ? 8 : 0)));
    }

    public static ShipSpot Read(ref PacketReader r)
    {
        var (id, at, flags) = (r.UInt16(), r.Vector3(), r.Byte());
        return new ShipSpot(id, at, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0);
    }
}
