using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Sim;

/// <summary>
/// Where something that carries people is at some moment, which way it is turned, and how it moves. Turns between its own axes and those of
/// the world. The mainland and islands never turn, and for them this adds and subtracts exactly as if there were no turning at all.
/// </summary>
/// <param name="Spin">How fast it turns, in radians per second.</param>
public readonly record struct Placed(Vector3 Middle, float Yaw, Vector3 Speed, float Spin)
{
    private readonly float _sin = MathF.Sin(Yaw), _cos = MathF.Cos(Yaw);
    private bool Turned => Yaw != 0f;

    /// <summary>A direction or speed along its own axes, as seen from the world. A yaw of 0 looks along -Z, like everywhere.</summary>
    public Vector3 Out(Vector3 way) => Turned ? new(way.X * _cos + way.Z * _sin, way.Y, way.Z * _cos - way.X * _sin) : way;
    public Vector3 In(Vector3 way) => Turned ? new(way.X * _cos - way.Z * _sin, way.Y, way.Z * _cos + way.X * _sin) : way;
    public Vector3 ToWorld(Vector3 local) => Middle + Out(local);
    public Vector3 ToLocal(Vector3 world) => In(world - Middle);
    public float FacingOut(float facing) => Turned ? MathF.IEEERemainder(facing + Yaw, MathF.Tau) : facing;
    public float FacingIn(float facing) => Turned ? MathF.IEEERemainder(facing - Yaw, MathF.Tau) : facing;
    public ObjectPose ToWorld(in ObjectPose pose) => new(ToWorld(pose.Position), Turned ? Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw) * pose.Rotation) : pose.Rotation);
    public ObjectPose ToLocal(in ObjectPose pose) => new(ToLocal(pose.Position), Turned ? Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, -Yaw) * pose.Rotation) : pose.Rotation);

    public Building.SolidBox ToWorld(in Building.SolidBox box) => new(ToWorld(box.Center), box.Size, Turned ? Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw) * box.Turn) : box.Turn);
    public Building.SolidBox ToLocal(in Building.SolidBox box) => new(ToLocal(box.Center), box.Size, Turned ? Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, -Yaw) * box.Turn) : box.Turn);

    /// <summary>How fast a point of it moves that is here in the world now.</summary>
    public Vector3 VelocityAt(Vector3 world) => Spin == 0f ? Speed : Speed + new Vector3(world.Z - Middle.Z, 0f, Middle.X - world.X) * Spin;
}

/// <summary>
/// A stretch of a ship's way, as a formula. The server decides each one some ticks ahead and never changes it, so everyone has the ship in the
/// same place. Whoever has not heard of the next one yet goes on with this one.
/// </summary>
/// <param name="Parent">What it is tied to and moves along with: an island, or 0 for the world. Never another ship.</param>
/// <param name="At">Where it is at the start, measured from what it is tied to.</param>
/// <param name="Push">How its speed changes, each second.</param>
/// <param name="Twist">How its turning changes, each second.</param>
/// <param name="Lasts">For how many ticks both do. After that it goes on as fast as it is by then.</param>
public readonly record struct ShipLeg(uint Start, ushort Parent, Vector3 At, float Yaw, Vector3 Speed, float Spin, Vector3 Push, float Twist, byte Lasts)
{
    /// <summary>How many bytes one takes in a message.</summary>
    public const int Bytes = 55;

    /// <summary>The last digits have to agree between computers, so it is worked out more finely than it is used.</summary>
    public Placed PlacedAt(double tick, FrameTable frames)
    {
        double h = Math.Max(0.0, (tick - Start) / SimConfig.TickRate), a = Math.Min(h, Lasts / (double)SimConfig.TickRate), q = a * h - a * a / 2;
        var middle = new Vector3((float)(At.X + Speed.X * h + Push.X * q), (float)(At.Y + Speed.Y * h + Push.Y * q), (float)(At.Z + Speed.Z * h + Push.Z * q));
        var speed = new Vector3((float)(Speed.X + Push.X * a), (float)(Speed.Y + Push.Y * a), (float)(Speed.Z + Push.Z * a));
        if (Parent != 0 && frames.Get(Parent) is { } on)
            (middle, speed) = (middle + on.PositionAt(tick), speed + on.VelocityAt(tick));
        return new Placed(middle, (float)Math.IEEERemainder(Yaw + Spin * h + Twist * q, Math.Tau), speed, (float)(Spin + Twist * a));
    }

    public void Write(PacketWriter w)
    {
        w.UInt32(Start);
        w.UInt16(Parent);
        w.Vector3(At);
        w.Single(Yaw);
        w.Vector3(Speed);
        w.Single(Spin);
        w.Vector3(Push);
        w.Single(Twist);
        w.Byte(Lasts);
    }

    public static ShipLeg Read(ref PacketReader r) => new(r.UInt32(), r.UInt16(), r.Vector3(), r.Single(), r.Vector3(), r.Single(), r.Vector3(), r.Single(), r.Byte());

    public bool Sound => Finite(At) && Finite(Speed) && Finite(Push) && float.IsFinite(Yaw + Spin + Twist) && Parent < ShipFrame.FirstId;
    private static bool Finite(Vector3 v) => float.IsFinite(v.X + v.Y + v.Z);
}

/// <summary>A ship as something that moves and turns and carries whatever is on it.</summary>
public sealed class ShipFrame(ushort id)
{
    /// <summary>Ships have numbers from here on, and islands those below.</summary>
    public const ushort FirstId = 0x8000;
    /// <summary>For how long what it did is remembered: longer than an arrow flies or an answer takes.</summary>
    private const uint Remembers = 8 * SimConfig.TickRate;
    /// <summary>How far around its hull someone in the air still belongs to it, at the sides and above, and how much further they may get before they no longer do.</summary>
    private const float Beside = 1f, Over = 2f, LeaveMargin = 2f;

    public readonly ushort Id = id;
    /// <summary>Whether the player may build on it.</summary>
    public bool Mine { get; set; }
    /// <summary>Whether sky pirates built it, so that everyone can tell from afar.</summary>
    public bool Pirates { get; init; }
    private readonly List<ShipLeg> _legs = [];
    /// <summary>What it did lately and will do, in order.</summary>
    public IReadOnlyList<ShipLeg> Legs => _legs;
    public ShipLeg Last => _legs[^1];

    /// <summary>Where the corner of its first cell is. It turns around the middle of that cell, and everything on it is measured from there.</summary>
    public static readonly Vector3 Corner = new(-PieceForm.Grid / 2f, 0f, -PieceForm.Grid / 2f);
    private BuildingMap? _hull;
    /// <summary>What it is built of: one building, along the axes of the ship.</summary>
    public BuildingMap? Hull
    {
        get => _hull;
        init
        {
            _hull = value;
            if (value == null)
                return;
            value.Added += (_, _) => _box = null;
            value.Removed += (_, _) => _box = null;
        }
    }

    private (Vector3 Least, Vector3 Most)? _box;
    /// <summary>The corners of its hull, along its own axes.</summary>
    public (Vector3 Least, Vector3 Most) Box
    {
        get => _box ??= Around();
        set => _box = value;
    }

    private (Vector3, Vector3) Around()
    {
        Vector3 least = new(float.MaxValue), most = new(float.MinValue);
        foreach (var building in _hull?.Buildings.Values ?? [])
            foreach (var box in building.Pieces.SelectMany(p => building.BoxesOf(p)))
            {
                Vector3 half = Vector3.Abs(Vector3.Transform(Vector3.UnitX, box.Turn)) * box.Size.X / 2f + Vector3.Abs(Vector3.Transform(Vector3.UnitY, box.Turn)) * box.Size.Y / 2f + Vector3.Abs(Vector3.Transform(Vector3.UnitZ, box.Turn)) * box.Size.Z / 2f;
                (least, most) = (Vector3.Min(least, box.Center - half), Vector3.Max(most, box.Center + half));
            }
        return least.X > most.X ? default : (least, most);
    }

    /// <summary>They may come late, twice or in any order. Returns whether it was news.</summary>
    public bool Add(in ShipLeg leg)
    {
        int i = _legs.Count;
        while (i > 0 && _legs[i - 1].Start > leg.Start)
            i--;
        if (i > 0 && _legs[i - 1].Start == leg.Start)
            return false;
        _legs.Insert(i, leg);
        while (_legs.Count > 1 && _legs[1].Start + Remembers <= _legs[^1].Start)
            _legs.RemoveAt(0);
        return true;
    }

    public ShipLeg LegAt(double tick)
    {
        int i = _legs.Count - 1;
        while (i > 0 && _legs[i].Start > tick)
            i--;
        return _legs[i];
    }

    public Placed PlacedAt(double tick, FrameTable frames) => LegAt(tick).PlacedAt(tick, frames);

    /// <summary>Whether someone in the air here belongs to it.</summary>
    public bool Contains(Vector3 local, bool alreadyAboard)
    {
        float more = alreadyAboard ? LeaveMargin : 0f;
        return local.X > Box.Least.X - Beside - more && local.X < Box.Most.X + Beside + more && local.Z > Box.Least.Z - Beside - more && local.Z < Box.Most.Z + Beside + more
            && local.Y > Box.Least.Y - more && local.Y < Box.Most.Y + Over + more;
    }
}
