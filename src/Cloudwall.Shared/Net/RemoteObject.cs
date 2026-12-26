using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Net;

/// <summary>A loose object as this client knows it.</summary>
public sealed class RemoteObject(uint id, ObjectForm form, ItemStack items = default)
{
    private readonly List<(uint Tick, ObjectPose Pose)> _samples = [];

    public uint Id { get; } = id;
    public ObjectForm Form { get; } = form;
    public ObjectKind Kind => Form.Kind;
    /// <summary>What was dropped, or empty for a bag of several things.</summary>
    public ItemStack Items { get; } = items;
    /// <summary>What is in it, if this is a cart.</summary>
    public ItemStack[] Cargo { get; internal set; } = [];
    /// <summary>The tick at which it runs out of wood, if this is a fire.</summary>
    public double BurnsUntil { get; internal set; }
    /// <param name="tick">Such as from <see cref="ClientSession.ServerTick"/>.</param>
    public float SecondsLeft(double tick) => (float)Math.Max(0, (BurnsUntil - tick) * SimConfig.TickDelta);
    /// <summary>At rest, so solid and exactly where the server has it.</summary>
    public bool Resting { get; private set; }
    public ObjectPose Latest => _samples[^1].Pose;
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
                _samples.Add((tick - SimConfig.SnapshotEveryTicks, Latest));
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
                return a;
            var (t1, b) = _samples[i + 1];
            return ObjectPose.Blend(a, b, (float)((tick - t0) / (t1 - t0)));
        }
        return _samples[0].Pose;
    }
}
