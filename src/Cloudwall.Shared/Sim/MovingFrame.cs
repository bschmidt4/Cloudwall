using System.Numerics;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// Something large that drifts through the world and carries whatever is on it. Its path is a formula,
/// so clients work out its position themselves instead of being sent updates. Some end by falling.
/// </summary>
/// <param name="WindFrom">Where a column of rising wind starts.</param>
/// <param name="Wind">How high it reaches above that, or 0 if there is none.</param>
/// <param name="Open">Whether the vault on it is open. Not sent with the rest, as only those nearby may know.</param>
/// <param name="LeavesAt">The tick from which on it is out of reach of the mainland or falls, or 0 if it stays for good.</param>
/// <param name="FallsAt">The tick at which it breaks loose and falls, or 0 if it never does.</param>
/// <param name="Top">How high its highest ground is.</param>
public sealed record MovingFrame(ushort Id, Vector3 Origin, Vector3 Velocity, uint StartTick, float Radius, float Below, float Above, uint ShapeSeed = 0, Vector3 WindFrom = default, float Wind = 0f, uint LeavesAt = 0, bool Open = false, uint FallsAt = 0, float Top = float.MaxValue)
{
    /// <summary>Balls of stone that belong to its puzzle, each solid from some tick on. Not sent with the rest either.</summary>
    public (Vector3 At, uint From)[] Balls { get; init; } = [];

    /// <summary>Whoever is further than this above the ground of a falling island is left behind in the air, or it would drag them down with it.</summary>
    private const float Leap = 4f;

    /// <summary>Extra distance before something already aboard counts as having left.</summary>
    private const float LeaveMargin = 6f;

    /// <summary>In meters per second, each second. Slow enough for whoever is quick to still get away.</summary>
    private const float FallsFaster = 0.35f;
    /// <summary>This long after it broke loose it is too deep for anyone to have got away.</summary>
    public const uint FallTicks = 45 * SimConfig.TickRate;

    public Vector3 PositionAt(double tick)
    {
        var at = Origin + Velocity * (float)((tick - StartTick) * SimConfig.TickDelta);
        float fell = FellFor(tick);
        at.Y -= FallsFaster / 2f * fell * fell;
        return at;
    }

    public Vector3 VelocityAt(double tick) => Velocity - new Vector3(0f, FallsFaster * FellFor(tick), 0f);

    /// <summary>For how many seconds it has been falling.</summary>
    public float FellFor(double tick) => FallsAt == 0 || tick <= FallsAt ? 0f : (float)((tick - FallsAt) * SimConfig.TickDelta);

    /// <summary>What its fall adds to its place and speed after this many seconds.</summary>
    public static (float Down, float Speed) Fallen(float seconds) => (FallsFaster / 2f * seconds * seconds, FallsFaster * seconds);

    public bool Contains(Vector3 local, bool alreadyAboard, double tick)
    {
        float above = FallsAt != 0 && tick > FallsAt ? MathF.Min(Above, Top + Leap) : Above;
        float margin = alreadyAboard ? LeaveMargin : 0f;
        float r = Radius + margin;
        return local.X * local.X + local.Z * local.Z <= r * r
            && local.Y >= -Below - margin && local.Y <= above + margin;
    }

    public void Write(PacketWriter w)
    {
        w.UInt16(Id);
        w.Vector3(Origin);
        w.Vector3(Velocity);
        w.UInt32(StartTick);
        w.Single(Radius);
        w.Single(Below);
        w.Single(Above);
        w.UInt32(ShapeSeed);
        w.Vector3(WindFrom);
        w.Single(Wind);
        w.UInt32(LeavesAt);
        w.UInt32(FallsAt);
        w.Single(Top);
    }

    public static MovingFrame Read(ref PacketReader r) =>
        new(r.UInt16(), r.Vector3(), r.Vector3(), r.UInt32(), r.Single(), r.Single(), r.Single(), r.UInt32(), r.Vector3(), r.Single(), r.UInt32(), false, r.UInt32(), r.Single());
}

/// <summary>All the moving frames in the world. Frame 0 is the mainland, which never moves.</summary>
public sealed class FrameTable
{
    private readonly Dictionary<ushort, MovingFrame> _frames = [];

    public IReadOnlyCollection<MovingFrame> All => _frames.Values;

    public void Set(MovingFrame frame) => _frames[frame.Id] = frame;
    /// <summary>These are now all there are.</summary>
    public void Replace(IEnumerable<MovingFrame> frames)
    {
        var next = frames.ToList();
        _frames.Clear();
        foreach (var frame in next)
            _frames[frame.Id] = frame;
    }

    public bool Remove(ushort id) => _frames.Remove(id);
    public MovingFrame? Get(ushort id) => _frames.GetValueOrDefault(id);

    public Vector3 PositionAt(ushort id, double tick) =>
        _frames.TryGetValue(id, out var f) ? f.PositionAt(tick) : Vector3.Zero;

    public Vector3 VelocityOf(ushort id, double tick) =>
        _frames.TryGetValue(id, out var f) ? f.VelocityAt(tick) : Vector3.Zero;

    /// <summary>Which frame a character at this world position belongs to.</summary>
    public ushort FrameFor(Vector3 world, ushort current, double tick)
    {
        if (_frames.TryGetValue(current, out var c) && c.Contains(world - c.PositionAt(tick), alreadyAboard: true, tick))
            return current;
        foreach (var f in _frames.Values)
            if (f.Contains(world - f.PositionAt(tick), alreadyAboard: false, tick))
                return f.Id;
        return 0;
    }

    /// <summary>Moves a character between frames without changing where it is or how fast it really moves.</summary>
    public void Reframe(ref MoveState s, double tick)
    {
        Vector3 world = PositionAt(s.Frame, tick) + s.Position;
        ushort next = FrameFor(world, s.Frame, tick);
        if (next == s.Frame)
            return;
        s.Velocity += VelocityOf(s.Frame, tick) - VelocityOf(next, tick);
        s.Position = world - PositionAt(next, tick);
        s.Frame = next;
    }
}
