using System.Numerics;
using Cloudwall.Shared.Net;
using Xunit;

namespace Cloudwall.Tests;

public class PacketTests
{
    [Fact]
    public void Values_survive_a_round_trip()
    {
        var w = new PacketWriter(4);
        w.VarUInt(0); w.VarUInt(300); w.VarUInt(uint.MaxValue);
        w.String("Zoë"); w.Vector3(new(1.5f, -2, 3)); w.Int16(-5); w.UInt64(ulong.MaxValue);
        var r = new PacketReader(w.Span);
        Assert.Equal(0u, r.VarUInt());
        Assert.Equal(300u, r.VarUInt());
        Assert.Equal(uint.MaxValue, r.VarUInt());
        Assert.Equal("Zoë", r.String(16));
        Assert.Equal(new Vector3(1.5f, -2, 3), r.Vector3());
        Assert.Equal(-5, r.Int16());
        Assert.Equal(ulong.MaxValue, r.UInt64());
        Assert.True(r.Complete);
    }

    [Fact]
    public void Random_garbage_never_throws()
    {
        var random = new Random(7);
        for (int i = 0; i < 20_000; i++)
        {
            var data = new byte[random.Next(0, 40)];
            random.NextBytes(data);
            var r = new PacketReader(data);
            r.String(64); r.Vector3(); r.VarUInt(); r.Bytes(1000);
        }
    }

    [Fact]
    public void Invalid_numbers_are_refused()
    {
        var w = new PacketWriter();
        w.Single(float.NaN);
        var r = new PacketReader(w.Span);
        Assert.Equal(0f, r.Single());
        Assert.True(r.Failed);
    }

    [Fact]
    public void Poses_keep_centimeter_accuracy()
    {
        var pose = new EntityPose(3, new(120.123f, 4.567f, -88.9f), 1.2f, 5, 9);
        var origin = new Vector3(100, 0, -50);
        var w = new PacketWriter();
        SnapshotCodec.Write(w, 9000, pose, 0, origin);
        Assert.True(w.Length <= SnapshotCodec.MaxEntityBytes);
        var r = new PacketReader(w.Span);
        var (id, frame, offset, facing, flags, strike) = SnapshotCodec.Read(ref r, 0);
        Assert.Equal((9000u, (ushort)3, (byte)5, (byte)9), (id, frame, flags, strike));
        Assert.True(Vector3.Distance(origin + offset, pose.Position) < 0.01f);
        Assert.Equal(1.2f, facing, 0.02f);
    }
}
