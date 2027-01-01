using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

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

    /// <summary>
    /// From when until when someone holds it in its place. All that it would have done in that time it does that much later: <see cref="LeavesAt"/> and
    /// <see cref="FallsAt"/> already count it. It never was if both are the same.
    /// </summary>
    public (int From, int Until) Held { get; init; }
    /// <summary>It takes this many ticks to come to a halt, and to get going again.</summary>
    public const int Easing = 5 * SimConfig.TickRate;
    /// <summary>Whether someone holds it now.</summary>
    public bool IsHeld(double tick) => tick >= Held.From && tick < Held.Until;

    /// <summary>How many ticks it is behind because of that, and how fast it goes, as a part of the usual.</summary>
    private (double Behind, float Speed) Lag(double tick)
    {
        var (from, until) = Held;
        if (until <= from || tick <= from)
            return (0.0, 1f);
        if (tick < from + Easing)
            return (tick - from) / Easing is var x ? (Easing * x * x / 2.0, (float)(1.0 - x)) : default;
        double half = Easing / 2.0;
        if (tick <= until)
            return (half + tick - from - Easing, 0f);
        return tick < until + Easing ? (tick - until) / Easing is var y ? (until - from - half + Easing * (y - y * y / 2.0), (float)y) : default : (until - from, 1f);
    }

    /// <summary>
    /// From when until when it comes up out of the clouds, and sinks into them again, in ticks along its way, see <see cref="WayAt"/>. Whatever is on it
    /// goes along, so nothing ever floats where its ground only seems to be gone. It never does if both are the same.
    /// </summary>
    public (int From, int Until) Rises { get; init; }
    public (int From, int Until) Sinks { get; init; }
    /// <summary>All of one that has sunk is below this, where the upper clouds hide it.</summary>
    private const float Hidden = -140f;

    /// <summary>For how many ticks it has been on its way. Time in which someone holds it doesn't count.</summary>
    public double WayAt(double tick) => tick - StartTick - Lag(tick).Behind;

    /// <summary>Which part of it is still or again in the clouds, from 0 to 1, and how fast that grows with each tick.</summary>
    private (float Part, float Grows) Clouded(double way)
    {
        static (float, float) Eased((int From, int Until) when, double way)
        {
            float span = when.Until - when.From, x = (float)Math.Clamp((way - when.From) / span, 0.0, 1.0);
            return (x * x * (3f - 2f * x), 6f * x * (1f - x) / span);
        }
        if (Rises.Until > Rises.From && way < Rises.Until)
            return Eased(Rises, way) is var (up, faster) ? (1f - up, -faster) : default;
        return Sinks.Until > Sinks.From && way > Sinks.From ? Eased(Sinks, way) : default;
    }

    /// <summary>How far it goes down for that.</summary>
    private float Deep => MathF.Max(0f, Origin.Y + Top - Hidden);

    /// <summary>How far below its usual height it is because it comes out of the clouds or sinks into them.</summary>
    public float SunkAt(double tick) => Clouded(WayAt(tick)) is { Part: > 0f and var part } ? part * Deep : 0f;

    /// <summary>Whoever is further than this above the ground of a falling island is left behind in the air, or it would drag them down with it.</summary>
    private const float Leap = 4f;

    /// <summary>Extra distance before something already aboard counts as having left.</summary>
    private const float LeaveMargin = 6f;

    /// <summary>In meters per second, each second. Slow enough for whoever is quick to still get away.</summary>
    private const float FallsFaster = 0.35f;
    /// <summary>This long after it broke loose it is too deep for anyone to have got away.</summary>
    public const uint FallTicks = 45 * SimConfig.TickRate;

    public Vector3 PositionAt(double tick) => RouteAt(tick) - new Vector3(0f, SunkAt(tick), 0f);

    /// <summary>Where it would be if it had never been in the clouds.</summary>
    public Vector3 RouteAt(double tick)
    {
        var at = Origin + Velocity * (float)(WayAt(tick) * SimConfig.TickDelta);
        float fell = FellFor(tick);
        at.Y -= FallsFaster / 2f * fell * fell;
        return at;
    }

    public Vector3 VelocityAt(double tick)
    {
        float speed = Lag(tick).Speed, grows = Clouded(WayAt(tick)).Grows;
        return Velocity * speed - new Vector3(0f, FallsFaster * FellFor(tick) + (grows != 0f ? grows * Deep * SimConfig.TickRate * speed : 0f), 0f);
    }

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
        w.UInt32((uint)Held.From);
        w.UInt32((uint)Held.Until);
        w.UInt32((uint)Rises.From);
        w.UInt32((uint)Rises.Until);
        w.UInt32((uint)Sinks.From);
        w.UInt32((uint)Sinks.Until);
    }

    public static MovingFrame Read(ref PacketReader r) =>
        new(r.UInt16(), r.Vector3(), r.Vector3(), r.UInt32(), r.Single(), r.Single(), r.Single(), r.UInt32(), r.Vector3(), r.Single(), r.UInt32(), false, r.UInt32(), r.Single()) { Held = ((int)r.UInt32(), (int)r.UInt32()), Rises = ((int)r.UInt32(), (int)r.UInt32()), Sinks = ((int)r.UInt32(), (int)r.UInt32()) };
}

/// <summary>
/// All that carries people through the world: islands, which follow a formula and never turn, and ships, which are steered. Frame 0 is the
/// mainland, which never moves.
/// </summary>
public sealed class FrameTable
{
    private readonly Dictionary<ushort, MovingFrame> _frames = [];
    /// <summary>In order of their numbers, so that everyone asks them in the same order.</summary>
    private readonly SortedDictionary<ushort, ShipFrame> _ships = [];

    /// <summary>The grass that burns on the land. Hot air rises there, just as wind does on some islands.</summary>
    public Wildfire Fires { get; } = new();

    private readonly SortedDictionary<ushort, Wildfire> _struck = [];

    /// <summary>What lightning set on fire on an island, measured from its middle, or null.</summary>
    public Wildfire? StruckOn(ushort island) => _struck.GetValueOrDefault(island);

    /// <summary>Lets something burn on an island, and forgets what no longer does.</summary>
    public void Strike(ushort island, (int X, int Z) square, Blaze blaze, double tick)
    {
        if (!_frames.ContainsKey(island))
            return;
        if (!_struck.TryGetValue(island, out var fire))
            _struck[island] = fire = new Wildfire();
        foreach (var old in fire.Squares.Where(s => tick > s.Value.Until + 10.0 * SimConfig.TickRate).Select(s => s.Key).ToList())
            fire.Remove(old);
        fire.Set(square, blaze);
    }

    /// <summary>How fast the air above campfires lifts a glider at a place. The server and the clients each know them in their own way.</summary>
    public Func<Vector3, double, float>? Hearths { get; set; }

    /// <summary>How hard the ground pulls on whoever is on this frame, as a part of the usual.</summary>
    public float PullAt(ushort frame) => Get(frame) is { } on ? Wonders.On(on.ShapeSeed, on.Radius).Pull : 1f;

    /// <summary>How fast the air above a fire lifts a glider: grass that burns, on the land or on an island, or a campfire.</summary>
    public float HotAirAt(Vector3 at, double tick)
    {
        foreach (var frame in _frames.Values)
            if (Wonders.On(frame.ShapeSeed, frame.Radius).Burns && at - frame.PositionAt(tick) is var local && new Vector2(local.X, local.Z).Length() < frame.Radius
                && IslandShape.Of(frame.ShapeSeed, frame.Radius).Embers?.LiftAt(local, tick) is > 0f and var lift)
                return lift;
        foreach (var (island, fire) in _struck)
            if (Get(island) is { } frame && fire.LiftAt(at - frame.PositionAt(tick), tick) is > 0f and var lift)
                return lift;
        float grass = Fires.LiftAt(at, tick);
        return grass > 0f ? grass : Hearths?.Invoke(at, tick) ?? 0f;
    }

    /// <summary>The islands.</summary>
    public IReadOnlyCollection<MovingFrame> All => _frames.Values;
    public IReadOnlyCollection<ShipFrame> Ships => _ships.Values;

    public void Set(MovingFrame frame) => _frames[frame.Id] = frame;
    /// <summary>These are now all the islands there are.</summary>
    public void Replace(IEnumerable<MovingFrame> frames)
    {
        var next = frames.ToList();
        _frames.Clear();
        foreach (var frame in next)
            _frames[frame.Id] = frame;
        foreach (ushort gone in _struck.Keys.Where(k => !_frames.ContainsKey(k)).ToList())
            _struck.Remove(gone);
    }

    public bool Remove(ushort id)
    {
        _struck.Remove(id);
        return _frames.Remove(id);
    }

    /// <summary>An island, or null if there is none with this number.</summary>
    public MovingFrame? Get(ushort id) => _frames.GetValueOrDefault(id);

    public static bool IsShip(ushort id) => id >= ShipFrame.FirstId;
    public ShipFrame? Ship(ushort id) => _ships.GetValueOrDefault(id);
    public void SetShip(ShipFrame ship) => _ships[ship.Id] = ship;
    public bool RemoveShip(ushort id) => _ships.Remove(id);
    /// <summary>Whether it is still there. The mainland always is.</summary>
    public bool Has(ushort id) => id == 0 || _frames.ContainsKey(id) || _ships.ContainsKey(id);

    /// <summary>Where a frame is and how it is turned and moves. Everything on it is measured along its own axes.</summary>
    public Placed At(ushort id, double tick) =>
        id == 0 ? default : _frames.TryGetValue(id, out var f) ? new Placed(f.PositionAt(tick), 0f, f.VelocityAt(tick), 0f) : _ships.TryGetValue(id, out var ship) ? ship.PlacedAt(tick, this) : default;

    /// <summary>Where a place on a frame is at another moment.</summary>
    public Vector3 Carry(ushort id, Vector3 world, double from, double to) => id == 0 ? world : At(id, to).ToWorld(At(id, from).ToLocal(world));

    /// <summary>Which frame something in the air belongs to. Ships come first, as they are smaller.</summary>
    public ushort FrameFor(Vector3 world, ushort current, double tick)
    {
        if (_ships.Count > 0)
        {
            if (_ships.TryGetValue(current, out var aboard) && aboard.Contains(aboard.PlacedAt(tick, this).ToLocal(world), alreadyAboard: true))
                return current;
            foreach (var ship in _ships.Values)
                if (ship.Contains(ship.PlacedAt(tick, this).ToLocal(world), alreadyAboard: false))
                    return ship.Id;
        }
        return IslandFor(world, current, tick);
    }

    /// <summary>What something belongs to that was just found on a line down or ahead.</summary>
    /// <param name="ship">The ship that was found there, or 0 for anything else.</param>
    public ushort FrameOf(Vector3 world, ushort ship, ushort current, double tick) => ship != 0 ? ship : IslandFor(world, current, tick);

    /// <summary>
    /// Which frame a character belongs to. Whoever stands or climbs belongs to what they stand on or hold on to, or people on a dock would be
    /// carried off by every ship that leaves it.
    /// </summary>
    private ushort FrameFor(in MoveState s, Vector3 world, double tick, ICollisionWorld collision)
    {
        if (_ships.Count == 0)
            return IslandFor(world, s.Frame, tick);
        // Horses, carts and boats never get on one.
        if (s.Swimming || s.Burden.Rides() || s.Burden.Pulls())
            return IslandFor(world, s.Frame, tick);
        if (!s.Grounded && !s.Climbing)
            return InAir(s, world, tick, collision);
        const float lift = 0.05f, slack = 0.03f;
        (float sin, float cos) = MathF.SinCos(s.Facing);
        Vector3 from = s.Climbing ? world : world + new Vector3(0f, lift, 0f);
        Vector3 way = s.Climbing ? new Vector3(-sin, 0f, -cos) * 0.6f : new Vector3(0f, -(Locomotion.StepHeight + lift + (s.Burden == Burden.Flyer ? Locomotion.FlyerBelow : 0f)), 0f);
        float? nearest = null;
        ushort found = 0;
        void Try(ShipFrame ship)
        {
            if (!ship.Contains(ship.PlacedAt(tick, this).ToLocal(world), alreadyAboard: true) || collision.Reaches(ship.Id, from, way) is not { } far)
                return;
            // Where two meet, both computers have to choose the same one.
            nearest ??= collision.Sweep(from, way, out var hit) ? hit.Travel.Length() : 0f;
            if (far <= nearest + slack)
                found = ship.Id;
        }
        if (_ships.TryGetValue(s.Frame, out var aboard))
            Try(aboard);
        foreach (var ship in _ships.Values)
            if (found == 0 && ship != aboard)
                Try(ship);
        if (found != 0)
            return found;
        // Without a ship around them it makes no difference what they touch, and feeling for it takes time.
        if (FrameFor(world, s.Frame, tick) is var around && !IsShip(around))
            return around;
        // Whoever pulls themselves up over an edge touches nothing for a moment, and is as good as in the air above it.
        return collision.Sweep(from, way, out _) ? IslandFor(world, s.Frame, tick) : InAir(s, world, tick, collision);
    }

    /// <summary>
    /// Whoever only jumps up beside a ship that passes must not be dragged along by it. They get onto it if they are over its deck, or go about as fast.
    /// </summary>
    private ushort InAir(in MoveState s, Vector3 world, double tick, ICollisionWorld collision)
    {
        const float alike = 2f, over = 6f;
        ushort next = FrameFor(world, s.Frame, tick);
        if (next == s.Frame || !IsShip(next))
            return next;
        Vector3 slips = s.Velocity + At(s.Frame, tick).VelocityAt(world) - At(next, tick).VelocityAt(world);
        return new Vector2(slips.X, slips.Z).Length() < alike || collision.Reaches(next, world + new Vector3(0f, 0.05f, 0f), new Vector3(0f, -over, 0f)) != null ? next : IslandFor(world, s.Frame, tick);
    }

    /// <summary>What someone who lies or stands here belongs to.</summary>
    public ushort FrameUnder(Vector3 world, ushort current, double tick, ICollisionWorld collision) =>
        FrameFor(new MoveState { Frame = current, Flags = MoveFlags.Grounded }, world, tick, collision);

    /// <summary>Which island someone at this place belongs to, or 0.</summary>
    public ushort IslandFor(Vector3 world, ushort current, double tick)
    {
        if (_frames.TryGetValue(current, out var c) && c.Contains(world - c.PositionAt(tick), alreadyAboard: true, tick))
            return current;
        foreach (var f in _frames.Values)
            if (f.Contains(world - f.PositionAt(tick), alreadyAboard: false, tick))
                return f.Id;
        return 0;
    }

    /// <summary>Moves a character between frames without changing where it is or how fast it really moves.</summary>
    /// <param name="s">Seen along the axes of the world, like everything during a step.</param>
    public void Reframe(ref MoveState s, double tick, ICollisionWorld collision)
    {
        Placed on = At(s.Frame, tick);
        Vector3 world = on.Middle + s.Position;
        ushort next = FrameFor(s, world, tick, collision);
        if (next == s.Frame)
            return;
        Placed to = At(next, tick);
        s.Velocity += on.VelocityAt(world) - to.VelocityAt(world);
        s.Position = world - to.Middle;
        s.Frame = next;
    }
}
