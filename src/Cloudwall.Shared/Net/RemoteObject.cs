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
    /// <summary>The cloud island or ship it lies on, or 0. Only dropped things move there, until they have come to rest, and nothing is solid.</summary>
    public ushort Frame { get; } = frame;
    /// <summary>Its place, measured from the island it lies on.</summary>
    public ObjectPose Placed => _samples[^1].Pose;
    /// <summary>For the chest of a ruin or camp: whether there is anything in it that can be taken.</summary>
    public bool Full => State == CacheState.Full;
    public CacheState State { get; internal init; }
    /// <summary>For a chest that opens right now: what is seen of that.</summary>
    public ChestOpening? Opening { get; internal init; }
    /// <summary>For a fire: whether it is part of a camp, so that nobody can take it apart.</summary>
    public bool Belongs { get; internal init; }
    /// <summary>What was dropped, or empty for a bag of several things. For a chest that opens or is open, the strange fruit above it.</summary>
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
    public bool Add(uint tick, in ObjectPose pose, bool resting)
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

    /// <summary>Where it must be at a moment that nothing is known about yet, and how it moves there.</summary>
    public RollingLog Foresee(double tick)
    {
        // Longer ahead than this is only a guess.
        const double most = 8.0;
        if (_samples.Count < 2)
            return new(Form, Latest, default, default);
        var (t0, a) = _samples[^2];
        var (t1, b) = _samples[^1];
        float seconds = MathF.Max(1f, t1 - t0) * SimConfig.TickDelta, ahead = (float)Math.Min(tick - t1, most) * SimConfig.TickDelta;
        var turned = Quaternion.Normalize(b.Rotation * Quaternion.Conjugate(a.Rotation));
        if (turned.W < 0f)
            turned = -turned;
        Vector3 speed = (b.Position - a.Position) / seconds, axis = new(turned.X, turned.Y, turned.Z);
        float angle = 2f * MathF.Atan2(axis.Length(), turned.W);
        Vector3 turning = angle > 1e-4f ? Vector3.Normalize(axis) * (angle / seconds) : default;
        if (ahead <= 0f)
            return new(Form, Sample(tick), speed, turning);
        var rotation = angle > 1e-4f ? Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle / seconds * ahead) * b.Rotation) : b.Rotation;
        return new(Form, new ObjectPose(b.Position + speed * ahead, rotation), speed, turning);
    }

    public ObjectPose Sample(double tick) => InWorld(Lay(tick));

    /// <summary>The same, measured from the island it is on.</summary>
    public ObjectPose Lay(double tick)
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
