using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Net;

/// <summary>A loose object as this client knows it.</summary>
/// <param name="island">Where the island or ship it lies on is now, or null if it isn't on one.</param>
public sealed class RemoteObject(uint id, ObjectForm form, ItemStack items = default, ushort frame = 0, Func<Placed>? island = null)
{
    private readonly List<(uint Tick, ObjectPose Pose)> _samples = [];

    public uint Id { get; } = id;
    public ObjectForm Form { get; } = form;
    public ObjectKind Kind => Form.Kind;
    /// <summary>The cloud island it lies on, or 0. It never moves there, and isn't solid.</summary>
    public ushort Frame { get; } = frame;
    /// <summary>Its place, measured from the island it lies on.</summary>
    public ObjectPose Placed => _samples[^1].Pose;
    /// <summary>For the chest of a ruin or camp: whether there is anything in it that can be taken.</summary>
    public bool Full => State == CacheState.Full;
    public CacheState State { get; internal init; }
    /// <summary>For a fire: whether it is part of a camp, so that nobody can take it apart.</summary>
    public bool Belongs { get; internal init; }
    /// <summary>What was dropped, or empty for a bag of several things.</summary>
    public ItemStack Items { get; } = items;
    /// <summary>What is in it, if this is a cart.</summary>
    public ItemStack[] Cargo { get; internal set; } = [];
    /// <summary>What stands on it, if this is a fire with a pot or pan.</summary>
    public PotView? Pot { get; internal set; }
    /// <summary>The tick at which it runs out of wood, if this is a fire.</summary>
    public double BurnsUntil { get; internal set; }
    /// <param name="tick">Such as from <see cref="ClientSession.ServerTick"/>.</param>
    public float SecondsLeft(double tick) => (float)Math.Max(0, (BurnsUntil - tick) * SimConfig.TickDelta);
    /// <summary>At rest, so solid and exactly where the server has it.</summary>
    public bool Resting { get; private set; }
    /// <summary>Where it is in the world.</summary>
    public ObjectPose Latest => InWorld(_samples[^1].Pose);
    private ObjectPose InWorld(in ObjectPose pose) => island == null ? pose : island().ToWorld(pose);
    public uint LatestTick => _samples[^1].Tick;

    /// <summary>Returns false if this is older than what is already known.</summary>
    internal bool Add(uint tick, in ObjectPose pose, bool resting)
    {
        if (_samples.Count > 0)
        {
            uint last = _samples[^1].Tick;
            if (tick < last || (tick == last && !resting))
                return false;
            if (tick == last)
                _samples.RemoveAt(_samples.Count - 1);
            // It lay still until just now, rather than creeping here ever since it came to rest.
            else if (Resting && tick > last + SimConfig.SnapshotEveryTicks)
                _samples.Add((tick - SimConfig.SnapshotEveryTicks, Placed));
        }
        Resting = resting;
        _samples.Add((tick, pose));
        if (_samples.Count > 24)
            _samples.RemoveAt(0);
        return true;
    }

    public ObjectPose Sample(double tick)
    {
        for (int i = _samples.Count - 1; i >= 0; i--)
        {
            var (t0, a) = _samples[i];
            if (t0 > tick)
                continue;
            if (i == _samples.Count - 1)
                return InWorld(a);
            var (t1, b) = _samples[i + 1];
            return InWorld(ObjectPose.Blend(a, b, (float)((tick - t0) / (t1 - t0))));
        }
        return InWorld(_samples[0].Pose);
    }
}
