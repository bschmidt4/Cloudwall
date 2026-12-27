using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks boats and horses. "rower" loads a boat, rows out with "passenger" behind them and leaves them the oars. Then they tame a wild
/// horse, gallop, follow a road and pull a cart, while the other watches how smooth that looks. "stabler" looks for all of it once the
/// server was killed and restarted.
/// </summary>
public sealed class RidePilot(ClientSession session, string role) : IPilot
{
    private readonly List<string> _problems = [], _notes = [];
    private readonly HashSet<string> _taken = [];
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    private int _meals, _jerks, _frames;
    private float _slip, _worst;
    private bool _done, _riding;
    private (double Tick, NVector3 At)? _seen;
    private NVector3? _way;

    public string? Picture { get; private set; }
    private NVector3 Me => session.Predicted.Position;
    private Burden On => session.Predicted.Burden;
    private LandMap Land => session.Terrain!.Land;
    private RemoteObject? The(ObjectKind kind) => session.Objects.Values.Where(o => o.Kind == kind).MinBy(o => NVector3.Distance(o.Latest.Position, Me));

    private void Check(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private void Shoot(string name)
    {
        if (_taken.Add(name))
            Picture = $"{role}-{name}";
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (_script == null)
        {
            session.Fed += (_, meals, _) => _meals = meals;
            _script = (role == "rower" ? Rower() : role == "passenger" ? Passenger() : Stabler()).GetEnumerator();
        }
        if (_riding)
            _slip = MathF.Max(_slip, session.VisualOffset.Length());
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    private float Toward(NVector3 at) => MathF.Atan2(Me.X - at.X, Me.Z - at.Z);

    private static IEnumerable<(Vector2, float, Buttons)> Wait(int ticks, float yaw = 0f)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, yaw, Buttons.None);
    }

    /// <summary>Asks now and then, until it is so.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Until(Func<bool> so, string what, float seconds, Action? ask = null, float yaw = 0f)
    {
        for (int i = 0; i < seconds * 30 && !so(); i++)
        {
            if (i % 15 == 0)
                ask?.Invoke();
            yield return (Vector2.Zero, yaw, Buttons.None);
        }
        Check(so(), $"waited in vain until {what} (at {Me}, {On})");
    }

    private IEnumerable<(Vector2, float, Buttons)> Walk(Func<NVector3> to, float near, float seconds, Buttons buttons = Buttons.None)
    {
        float Left() => new Vector2(to().X - Me.X, to().Z - Me.Z).Length();
        for (int i = 0; i < seconds * 30 && Left() > near; i++)
            yield return (new Vector2(0, 1), Toward(to()), buttons);
        Check(Left() <= near, $"did not get to {to()} from {Me}");
    }

    /// <summary>In knee-deep water at the side of a lake, with dry land behind and the middle of the lake before them.</summary>
    private (NVector3 Wet, NVector3 Dry, NVector3 Middle) Shore()
    {
        foreach (var lake in Land.Places.Where(p => p.Name.StartsWith("Lake")))
            for (int i = 0; i < 16; i++)
            {
                var way = new NVector3(MathF.Cos(i * 0.39f), 0f, MathF.Sin(i * 0.39f));
                var middle = new NVector3(lake.X, 0f, lake.Z);
                NVector3 At(float r) => middle + way * r;
                float Depth(float r) => Land.WaterAt(At(r).X, At(r).Z, out _) - Land.SurfaceAt(At(r).X, At(r).Z) is var d && d > 0f ? d : 0f;
                float edge = 1f;
                while (edge < 200f && Depth(edge) > 0.6f)
                    edge += 0.5f;
                if (edge is < 25f or >= 200f || Depth(edge) < 0.3f)
                    continue;
                float dry = edge;
                while (dry < edge + 8f && Depth(dry) > 0f)
                    dry += 0.5f;
                if (dry < edge + 6f && MathF.Abs(Land.SurfaceAt(At(dry + 2f).X, At(dry + 2f).Z) - Land.SurfaceAt(At(edge).X, At(edge).Z)) < 1.6f)
                    return (At(edge), At(dry + 1.5f), middle);
            }
        throw new InvalidOperationException("no shore");
    }

    private IEnumerable<(Vector2, float, Buttons)> Rower()
    {
        var (wet, dry, middle) = Shore();
        foreach (var s in Wait(30)) yield return s;
        session.Teleport(wet.X, wet.Z);
        foreach (var s in Wait(40)) yield return s;
        foreach (var s in Wait(10, Toward(middle))) yield return s;
        session.MakeCart(ObjectKind.Boat);
        foreach (var s in Until(() => The(ObjectKind.Boat) is { Resting: true }, "a boat floats", 5)) yield return s;
        if (The(ObjectKind.Boat) is not { } boat)
            yield break;
        float surface = Land.WaterAt(boat.Latest.Position.X, boat.Latest.Position.Z, out _);
        Check(boat.Latest.Position.Y > surface - boat.Form.Hull.Draft - 0.05f, $"the boat lies at {boat.Latest.Position.Y}, but the water is at {surface}");
        // A log from the shore
        session.Teleport(dry.X, dry.Z);
        foreach (var s in Wait(30)) yield return s;
        session.DropLog(Me + new NVector3(0f, 0.6f, 1f));
        foreach (var s in Until(() => The(ObjectKind.Log) is { Resting: true }, "the log lies still", 8)) yield return s;
        foreach (var s in Walk(() => The(ObjectKind.Log)!.Latest.Position, 1.2f, 10)) yield return s;
        foreach (var s in Until(() => On == Burden.Shoulder, "they carry the log", 5, () => session.Lift(The(ObjectKind.Log)!.Id))) yield return s;
        foreach (var s in Walk(() => boat.Latest.Position, 1.7f, 20)) yield return s;
        foreach (var s in Until(() => boat.Cargo.Sum(c => c.Count) == 1, "the log is in the boat", 5, () => session.LoadCart(boat.Id), Toward(middle))) yield return s;
        Shoot("boat");
        foreach (var s in Until(() => On == Burden.Boat, "they are in the boat", 5, () => session.Mount(boat.Id), Toward(middle))) yield return s;
        foreach (var s in Until(() => session.Entities.Values.Any(e => e.Rides?.Driver == session.LocalId), "someone gets in", 40, null, Toward(middle))) yield return s;
        foreach (var s in Wait(20)) yield return s;
        (_riding, _slip) = (true, 0f);
        var from = Me;
        for (int i = 0; i < 240; i++)
        {
            if (i == 150)
                Shoot("rowing");
            yield return (new Vector2(0, 1), Toward(middle) + MathF.Sin(i / 40f) * 0.6f, Buttons.None);
        }
        _riding = false;
        Check(NVector3.Distance(from, Me) > 15f, $"only rowed {NVector3.Distance(from, Me):0.0} m");
        Check(_slip < 0.16f, $"slipped {_slip:0.00} m while rowing");
        _notes.Add($"rowed {NVector3.Distance(from, Me):0} m, slip {_slip:0.000}");
        session.PutDown();
        foreach (var s in Until(() => On == Burden.None && session.Predicted.Swimming, "they swim", 5)) yield return s;
        foreach (var s in Wait(60)) yield return s;

        var start = Land.Starts[0];
        session.Teleport(start.X, start.Z);
        foreach (var s in Wait(30)) yield return s;
        foreach (var s in Horse()) yield return s;
    }

    private IEnumerable<(Vector2, float, Buttons)> Horse()
    {
        session.GiveItem(session.Data.Find("berries")!.Index, 8);
        foreach (var s in Wait(20)) yield return s;
        session.Hold(session.Pack.Slots.ToList().FindIndex(s => !s.Empty && session.Data.Items[s.Item].Id == "berries"));
        foreach (var s in Wait(10)) yield return s;
        session.Summon(CreatureKind.Horse);
        foreach (var s in Until(() => session.Creatures.Values.Any(c => c.Kind == CreatureKind.Horse), "a wild horse comes", 5)) yield return s;
        if (session.Creatures.Values.FirstOrDefault(c => c.Kind == CreatureKind.Horse) is not { } wild)
            yield break;
        NVector3 There() => wild.PositionAt(_tick, session.Terrain!);
        for (int i = 0; i < 45 * 30 && session.Creatures.ContainsKey(wild.Id); i++)
        {
            if (i % 15 == 0)
                session.Feed(wild.Id);
            if (_meals == 2)
                Shoot("feeding");
            yield return (new Vector2(0, NVector3.Distance(There(), Me) > 3f ? 1 : 0), Toward(There()), Buttons.None);
        }
        Check(_meals == 4, $"it ate {_meals} times");
        foreach (var s in Until(() => The(ObjectKind.Horse) is { Resting: true }, "the horse is tame", 5)) yield return s;
        if (The(ObjectKind.Horse) is not { } horse)
            yield break;
        foreach (var s in Walk(() => horse.Latest.Position, 1.6f, 10)) yield return s;
        Shoot("tame");
        foreach (var s in Until(() => On == Burden.Horse, "they are on the horse", 5, () => session.Mount(horse.Id))) yield return s;
        foreach (var s in Wait(20)) yield return s;
        (_riding, _slip) = (true, 0f);
        var from = Me;
        float top = 0f;
        // Over open land first, in wide bends
        for (int i = 0; i < 300; i++)
        {
            if (i == 120)
                Shoot("gallop");
            top = MathF.Max(top, new Vector2(session.Predicted.Velocity.X, session.Predicted.Velocity.Z).Length());
            yield return (new Vector2(0, 1), i / 300f * MathF.Tau, Buttons.Sprint | (i % 100 == 60 ? Buttons.Jump : 0));
        }
        Check(top > Locomotion.GallopSpeed - 1.5f, $"no faster than {top:0.0} m/s");
        _notes.Add($"galloped at {top:0.0} m/s, slip {_slip:0.000}");
        Check(_slip < 0.3f, $"slipped {_slip:0.00} m while galloping");
        _slip = 0f;

        // To the nearest road, and along it
        if (NearestRoad() is { } road)
        {
            foreach (var s in Walk(() => road, 3f, 40, Buttons.Sprint)) yield return s;
            top = 0f;
            float heading = Toward(road);
            for (int i = 0; i < 240; i++)
            {
                heading = Along(heading);
                top = MathF.Max(top, new Vector2(session.Predicted.Velocity.X, session.Predicted.Velocity.Z).Length());
                if (i == 100)
                    Shoot("road");
                yield return (new Vector2(0, 1), heading, Buttons.Sprint);
            }
            _notes.Add($"on the road {top:0.0} m/s, slip {_slip:0.000}");
            Check(top > Locomotion.GallopSpeed * 1.05f, $"no faster than {top:0.0} m/s on the road");
            Check(_slip < 0.3f, $"slipped {_slip:0.00} m on the road");
            _slip = 0f;
        }
        foreach (var s in Wait(30)) yield return s;
        session.MakeCart();
        foreach (var s in Until(() => The(ObjectKind.Cart) is { Resting: true }, "a cart stands there", 5)) yield return s;
        foreach (var s in Until(() => On == Burden.Team, "the horse pulls the cart", 5, () => session.Pull(The(ObjectKind.Cart)!.Id))) yield return s;
        foreach (var s in Wait(20)) yield return s;
        _slip = 0f;
        from = Me;
        float way = session.Predicted.Facing;
        for (int i = 0; i < 200; i++)
        {
            if (i == 120)
                Shoot("cart");
            yield return (new Vector2(0, 1), way = Along(way), Buttons.None);
        }
        _riding = false;
        _notes.Add($"pulled a cart {NVector3.Distance(from, Me):0} m, slip {_slip:0.000}");
        Check(On == Burden.Team && NVector3.Distance(from, Me) > 20f, $"pulled the cart {NVector3.Distance(from, Me):0.0} m ({On})");
        Check(_slip < 0.3f, $"slipped {_slip:0.00} m with the cart");
        // Leaves the game while still on the horse. Someone else looks for it here later.
        foreach (var s in Wait(60)) yield return s;
        GD.Print($"[ride] LEFT {(int)Me.X},{(int)Me.Z}");
    }

    private NVector3? NearestRoad()
    {
        for (int r = 2; r < 220; r += 2)
            for (int i = 0; i < r * 3; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / (r * 3));
                if (Land.IsRoad((int)(Me.X + r * cos), (int)(Me.Z + r * sin)))
                    return new NVector3(Me.X + r * cos, 0f, Me.Z + r * sin);
            }
        _notes.Add("no road nearby");
        return null;
    }

    /// <summary>The way along the road that turns the least.</summary>
    private float Along(float heading)
    {
        for (float turn = 0f; turn < 1.5f; turn += 0.08f)
            foreach (float side in new[] { heading - turn, heading + turn })
            {
                (float sin, float cos) = MathF.SinCos(side);
                if (Land.IsRoad((int)MathF.Round(Me.X - sin * 7f), (int)MathF.Round(Me.Z - cos * 7f)))
                    return side;
            }
        return heading;
    }

    private IEnumerable<(Vector2, float, Buttons)> Passenger()
    {
        var (wet, _, middle) = Shore();
        foreach (var s in Wait(30)) yield return s;
        session.Teleport(wet.X, wet.Z + 1f);
        RemoteEntity? Rower() => session.Entities.Values.FirstOrDefault(e => e.Rides is { Form.Kind: ObjectKind.Boat, Driver: 0 });
        foreach (var s in Until(() => Rower() != null, "someone sits in a boat", 70)) yield return s;
        if (Rower() is not { } rower)
            yield break;
        foreach (var s in Walk(() => rower.Sample(_tick).Position, 1.8f, 15)) yield return s;
        foreach (var s in Until(() => On == Burden.Seat, "they sit in the boat", 5, () => session.Board(rower.Id))) yield return s;
        Check(rower.Rides?.Cargo == 1, $"they see {rower.Rides?.Cargo} things in the boat");
        for (int i = 0; i < 30 * 25 && On == Burden.Seat; i++)
        {
            if (i == 200)
            {
                Shoot("seat");
                float apart = NVector3.Distance(rower.Sample(_tick).Position, Me);
                // Whoever rows is shown a moment late, which brings the two closer here than they are drawn.
                Check(apart is > 0.05f and < 2.5f, $"they sit {apart:0.0} m from who rows");
            }
            yield return (Vector2.Zero, Toward(middle), Buttons.None);
        }
        Check(On == Burden.Boat, $"got the oars, but {On}");
        var from = Me;
        for (int i = 0; i < 90; i++)
            yield return (new Vector2(0, 1), Toward(wet), Buttons.None);
        Check(NVector3.Distance(from, Me) > 4f, "did not row on");
        session.PutDown();
        foreach (var s in Until(() => On == Burden.None && The(ObjectKind.Boat) != null, "they are out of the boat", 5)) yield return s;
        // Watches the rider
        var start = Land.Starts[0];
        session.Teleport(start.X + 6f, start.Z);
        for (int i = 0, alone = 0; i < 120 * 30 && (_frames < 200 || alone < 90); i++)
        {
            var rider = session.Entities.Values.FirstOrDefault(e => e.Rides?.Form.Kind == ObjectKind.Horse);
            if (rider != null)
                Shoot("rider");
            _way = rider?.Sample(_tick).Position ?? _way;
            alone = rider == null ? alone + 1 : 0;
            yield return (Vector2.Zero, _way is { } w ? Toward(w) : 0f, Buttons.None);
        }
        Check(_frames > 200 && _jerks < _frames * 0.01f, $"the rider jerked in {_jerks} of {_frames} pictures");
    }

    private IEnumerable<(Vector2, float, Buttons)> Stabler()
    {
        var args = OS.GetCmdlineUserArgs().ToList();
        var left = args[args.IndexOf("--left") + 1].Split(',').Select(float.Parse).ToArray();
        foreach (var s in Wait(30)) yield return s;
        session.Teleport(left[0], left[1]);
        foreach (var s in Wait(90)) yield return s;
        Check(session.Objects.Values.Count(o => o.Kind == ObjectKind.Horse) == 1 && session.Objects.Values.Count(o => o.Kind == ObjectKind.Cart) == 1, "the horse or the cart is not there");
        if (The(ObjectKind.Horse) is { } horse)
        {
            Check(MathF.Abs(horse.Latest.Position.Y - session.Terrain!.StandingHeightAt(horse.Latest.Position.X, horse.Latest.Position.Z)) < 0.6f, $"the horse stands at {horse.Latest.Position}");
            foreach (var s in Until(() => On == Burden.Horse, "they ride it again", 5, () => session.Mount(horse.Id))) yield return s;
        }
        session.PutDown();
        foreach (var s in Wait(20)) yield return s;
        var (wet, _, _) = Shore();
        session.Teleport(wet.X, wet.Z);
        foreach (var s in Wait(90)) yield return s;
        Check(session.Objects.Values.Count(o => o.Kind == ObjectKind.Boat) == 1 && The(ObjectKind.Boat)!.Cargo.Sum(c => c.Count) == 1, "the boat with its log is not there");
    }

    private double _tick;

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        _tick = tick - SimConfig.InterpolationTicks;
        if (role == "passenger" && session.Entities.Values.FirstOrDefault(e => e.Rides?.Form.Kind == ObjectKind.Horse) is { } rider)
        {
            var at = rider.Sample(_tick).Position;
            if (_seen is { } last && _tick - last.Tick is > 0.2 and < 6)
            {
                float speed = new Vector2(at.X - last.At.X, at.Z - last.At.Z).Length() / (float)((_tick - last.Tick) * SimConfig.TickDelta);
                _frames++;
                // No horse is that fast.
                _jerks += speed > 17f ? 1 : 0;
                _worst = MathF.Max(_worst, speed);
            }
            if (_seen is not { } before || _tick - before.Tick > 0.2)
                _seen = (_tick, at);
        }
        return _done;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[ride] {role} PROBLEM: {p}");
        GD.Print($"[ride] RESULT role={role} problems={_problems.Count} corrections={session.Corrections} jerks={_jerks} of {_frames} (fastest {_worst:0.0} m/s) {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
