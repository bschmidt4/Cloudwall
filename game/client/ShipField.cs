using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws ships: what they are built of, wherever they are now.</summary>
public partial class ShipField(ClientSession session) : Node3D
{
    private sealed class Drawn(ShipFrame frame)
    {
        public readonly ShipFrame Frame = frame;
        public readonly Node3D Root = new();
        public BuildingField? Hull;
        public BalloonField? Balloons;
        public SailField? Sails;
        public readonly Scars Scars = new();
        /// <summary>What moves on it, for as long as this many pieces are there.</summary>
        public readonly Node3D Moving = new();
        public int Pieces = -1;
        public MeshInstance3D? Wheel;
        public readonly List<CpuParticles3D> Smoke = [];
        public readonly Dictionary<uint, (MeshInstance3D Barrel, Transform3D Straight, Piece Piece)> Cannons = [];
        public float Turned;
    }

    private static readonly QuadMesh Puff = Fading(ChargeField.Smoke(0.22f));
    /// <summary>Nobody at the helm could see where they fly if it filled the view.</summary>
    private static QuadMesh Fading(QuadMesh smoke)
    {
        var look = (StandardMaterial3D)smoke.Material;
        (look.DistanceFadeMode, look.DistanceFadeMinDistance, look.DistanceFadeMaxDistance) = (BaseMaterial3D.DistanceFadeModeEnum.PixelAlpha, 5f, 14f);
        return smoke;
    }

    private readonly Dictionary<ushort, Drawn> _drawn = [];
    /// <summary>The wheel of the ship that the player steers, so that it needn't wait for the server.</summary>
    private ShipWheel _wheel;
    private int _leftAlone;

    /// <summary>What the player at the helm presses in this tick. Once they have let go for a while, the server knows better.</summary>
    public void TurnWheel(int press)
    {
        _wheel.Turn(press);
        _leftAlone = press == 0 ? _leftAlone + 1 : 0;
        if (_leftAlone > SimConfig.TickRate)
            _wheel.At = session.StateOf(session.Predicted.Frame).Rudder;
    }

    public ShipField() : this(null!) { }

    /// <summary>For checks: how far a ship ever was, in a drawn picture, from where it should have got to since the last one.</summary>
    public float LargestJump { get; set; }
    private readonly Dictionary<ushort, Placed> _last = [];
    private double _lastClock;

    /// <summary>Puts the wheel and the smoke where the hull has them now.</summary>
    private static void Rig(Drawn its, BuildingMap hull)
    {
        int pieces = hull.Buildings.Values.Sum(b => b.Pieces.Count);
        if (its.Pieces == pieces)
            return;
        its.Pieces = pieces;
        foreach (var old in its.Moving.GetChildren())
            old.QueueFree();
        its.Smoke.Clear();
        its.Cannons.Clear();
        its.Wheel = null;
        foreach (var building in hull.Buildings.Values)
            // Always in the same order, as only some of them may burn.
            foreach (var piece in building.Pieces.OrderBy(p => p.Id))
            {
                var at = BuildingCollision.PoseOf(building, piece);
                if (piece.Shape == PieceShape.Helm)
                    its.Moving.AddChild(its.Wheel = new MeshInstance3D { Mesh = piece.Kind.Find.Made ? Art.Fittings.Of(piece.Kind.Find, Art.Pose.Moving) : BuildingField.Wheel, Transform = at.TranslatedLocal(BuildingField.Hub).RotatedLocal(Vector3.Back, -its.Turned) });
                else if (PieceForm.IsGun(piece.Shape))
                {
                    var barrel = new MeshInstance3D { Mesh = piece.Kind.Find.Made ? Art.Fittings.Of(piece.Kind.Find, Art.Pose.Moving) : piece.Shape == PieceShape.Cannon ? BuildingField.Barrel : BuildingField.Arm(piece.Open), Transform = at.TranslatedLocal(ShipCannon.Pivot(piece.Shape).ToGodot()) };
                    its.Moving.AddChild(barrel);
                    if (piece.Shape == PieceShape.Ballista)
                    {
                        var bolt = Harpoons.Bolt();
                        bolt.Position = new Vector3(0f, 0.03f, 0.7f - ShipRope.Bolt);
                        barrel.AddChild(bolt);
                    }
                    its.Cannons[piece.Id] = (barrel, barrel.Transform, piece);
                }
                else if (piece.Shape == PieceShape.Engine)
                {
                    var smoke = new CpuParticles3D
                    {
                        Transform = at.TranslatedLocal(new Vector3(0f, 2.45f, -0.4f)), Emitting = false, Amount = 28, Lifetime = 2.6, Direction = Vector3.Up, Spread = 12f, InitialVelocityMin = 1f, InitialVelocityMax = 1.8f,
                        // It stays behind in the air while the ship flies on.
                        LocalCoords = false, Gravity = new Vector3(0f, 0.3f, 0f), ScaleAmountMin = 0.7f, ScaleAmountMax = 1.5f, Mesh = Puff,
                    };
                    smoke.AddChild(Glows.Light(new Color(1f, 0.55f, 0.22f), 6f, 1.6f));
                    its.Moving.AddChild(smoke);
                    its.Smoke.Add(smoke);
                }
            }
    }

    /// <summary>What a mooring post says about someone's ships.</summary>
    public static string Tell(IReadOnlyList<ShipSpot> spots, System.Func<System.Numerics.Vector2, string> where) => string.Join("\n", spots.Select(s =>
        $"Your ship{(spots.Count > 1 ? $" {spots.ToList().IndexOf(s) + 1}" : "")}: {where(new(s.At.X, s.At.Z))}, {(s.Moored ? "moored" : s.Tied ? "tied up" : s.Sinks ? "sinking" : "not tied up")}{(s.Manned ? ", someone is aboard" : "")}"));

    /// <summary>Turns the barrel of the cannon that someone aims, and all others back to straight ahead.</summary>
    /// <param name="aimed">Its number, and which way it points as seen from its deck.</param>
    public void Aim((uint Id, System.Numerics.Vector3 Way)? aimed)
    {
        ulong now = Time.GetTicksMsec();
        _held.Clear();
        foreach (var rope in session.Ropes)
            if (rope.Holds && session.Data.Ballista is { } rules && session.Frames.Ship(rope.From) is { Hull: { } hull } from && hull.Buildings.Values.FirstOrDefault() is { } home && hull.Find(rope.Ballista)?.Piece is { } gun
                && rope.Ends(session.Frames, session.FrameNow) is var (_, end))
            {
                var (yaw, pitch) = rules.Aims.Towards(ShipCannon.Middle(home, gun), from.PlacedAt(session.FrameNow, session.Frames).ToLocal(end));
                (yaw, pitch) = rules.Aims.Aim(ShipCannon.Straight(gun), yaw, pitch);
                _held[rope.Ballista] = CannonRules.Way(yaw, pitch).ToGodot();
            }
        foreach (var its in _drawn.Values)
            foreach (var (id, (barrel, straight, piece)) in its.Cannons)
            {
                if (piece.Shape == PieceShape.Ballista)
                {
                    barrel.Mesh = BuildingField.Arm(piece.Open);
                    barrel.GetChild<Node3D>(0).Visible = piece.Open;
                    // One that holds another ship points at that.
                    if (_held.TryGetValue(id, out var held))
                    {
                        barrel.Transform = straight with { Basis = Basis.LookingAt(held, Vector3.Up) };
                        continue;
                    }
                }
                float since = _shots.TryGetValue(id, out var shot) ? (now - shot.At) / 1000f : 10f;
                barrel.Basis = since < Kick.Holds ? Basis.LookingAt(shot.Way, Vector3.Up) : aimed is var (which, way) && which == id ? Basis.LookingAt(way.ToGodot(), Vector3.Up) : straight.Basis;
                barrel.Position = straight.Origin + barrel.Basis.Z * Kick.Back(since);
            }
    }

    /// <summary>Which way ballistas point that hold another ship.</summary>
    private readonly Dictionary<uint, Vector3> _held = [];
    /// <summary>When and which way cannons were fired, as seen from their decks.</summary>
    private readonly Dictionary<uint, (Vector3 Way, ulong At)> _shots = [];

    /// <summary>Turns the barrel that a ball just came out of to where that went, and kicks it back.</summary>
    public void Fired(Vector3 mouth, Vector3 way)
    {
        (Drawn Its, uint Id)? nearest = null;
        float best = ShipCannon.Muzzle + 1.5f;
        foreach (var its in _drawn.Values)
            foreach (var (id, (barrel, _, _)) in its.Cannons)
                if (barrel.GlobalPosition.DistanceTo(mouth) is var far && far < best)
                    (nearest, best) = ((its, id), far);
        if (nearest is var (on, which))
            _shots[which] = (on.Root.Basis.Inverse() * way, Time.GetTicksMsec());
    }

    public override void _Ready() => session.ConditionTold += OnTold;
    public override void _ExitTree() => session.ConditionTold -= OnTold;

    private void OnTold(uint piece, float worn, bool mine)
    {
        if (worn < 0.01f)
            foreach (var its in _drawn.Values)
                its.Scars.Mended(piece);
    }

    /// <summary>What a ship is drawn as, or null if it is out of sight.</summary>
    public Node3D? Of(ushort ship) => _drawn.GetValueOrDefault(ship)?.Root;

    /// <summary>For checks: how many holes can be seen.</summary>
    public int Holes => _drawn.Values.Sum(d => d.Scars.Count);

    /// <summary>A cannonball leaves a hole in whatever is still there where it hit.</summary>
    public void Scar(Vector3 at, Vector3 way, ShotLook look)
    {
        if (look != ShotLook.Cannonball)
            return;
        foreach (var its in _drawn.Values)
        {
            var place = (its.Root.Transform.AffineInverse() * at).ToShared();
            if (its.Frame.Hull?.PiecesNear(place, 1.6f).Where(p => p.Piece.Shape != PieceShape.Balloon && !PieceForm.IsSail(p.Piece.Shape)).OrderBy(p => p.Distance).FirstOrDefault() is not { Piece: { } piece } hit)
                continue;
            var surface = hit.Building.BoxesOf(piece).Select(b => b.Nearest(place)).MinBy(p => System.Numerics.Vector3.DistanceSquared(p, place));
            its.Scars.Add(piece.Id, surface.ToGodot(), its.Root.Basis.Inverse() * way);
            return;
        }
    }

    public void Rock(Rocking rocking)
    {
        foreach (var (id, its) in _drawn)
            rocking.Tilt(its.Root, id);
    }

    /// <summary>Lets a balloon swing that was hit.</summary>
    /// <param name="from">Where whoever hit it is.</param>
    public void Hit(uint piece, Vector3? from)
    {
        if (session.FindPiece(piece) is not { Piece.Shape: PieceShape.Balloon, Ship: { } ship } it || _drawn.GetValueOrDefault(ship.Id)?.Balloons is not { } balloons)
            return;
        var away = ship.PlacedAt(session.FrameNow, session.Frames).ToWorld(it.Building.MiddleOf(it.Piece)).ToGodot() - (from ?? Vector3.Zero);
        balloons.Hit(piece, away.Normalized() * 6f);
    }

    /// <summary>For checks: how far any balloon swings now.</summary>
    public float Sways => _drawn.Values.Max(d => d.Balloons?.Farthest) ?? 0f;

    /// <param name="tick">The moment that islands and ships are shown at.</param>
    /// <param name="clock">The time that really passes, in seconds.</param>
    /// <param name="people">Where they stand who may push balloons aside.</param>
    public void Draw(double tick, double clock, IReadOnlyList<System.Numerics.Vector3> people, float blows, Vector3 eye)
    {
        foreach (var ship in session.Frames.Ships)
        {
            var now = ship.PlacedAt(tick, session.Frames);
            if (_last.TryGetValue(ship.Id, out var was))
                LargestJump = Mathf.Max(LargestJump, System.Numerics.Vector3.Distance(now.Middle, was.Middle + (was.Speed + now.Speed) / 2f * (float)(clock - _lastClock)));
            _last[ship.Id] = now;
        }
        float passed = (float)Mathf.Clamp(clock - _lastClock, 0.0, 0.25);
        _lastClock = clock;
        foreach (ushort gone in _drawn.Where(d => session.Frames.Ship(d.Key) != d.Value.Frame).Select(d => d.Key).ToList())
        {
            _drawn.Remove(gone, out var old);
            old!.Root.QueueFree();
        }
        foreach (var ship in session.Frames.Ships)
        {
            if (!_drawn.TryGetValue(ship.Id, out var its))
            {
                _drawn[ship.Id] = its = new Drawn(ship);
                its.Root.AddToGroup(RayScene.Carries);
                AddChild(its.Root);
                if (ship.Hull != null)
                {
                    its.Root.AddChild(its.Hull = new BuildingField(ship.Hull, ship: true));
                    its.Root.AddChild(its.Moving);
                    its.Root.AddChild(its.Scars);
                    its.Root.AddChild(its.Balloons = new BalloonField(ship.Hull));
                    its.Root.AddChild(its.Sails = new SailField(ship.Hull));
                }
            }
            var at = ship.PlacedAt(tick, session.Frames);
            its.Root.Transform = new Transform3D(new Basis(Vector3.Up, at.Yaw), at.Middle.ToGodot());
            if (ship.Hull == null)
                continue;
            int pieces = its.Pieces;
            Rig(its, ship.Hull);
            if (pieces != its.Pieces)
                its.Scars.Keep(p => ship.Hull.Find(p) != null);
            its.Balloons!.Draw(at, passed, people, clock);
            var state = session.StateOf(ship.Id);
            its.Hull!.Furled = state.Throttle <= 0;
            its.Sails!.Draw(at, passed, blows, its.Hull.Furled, eye);
            for (int i = 0; i < its.Smoke.Count; i++)
                its.Smoke[i].GetChild<Light3D>(0).Visible = its.Smoke[i].Emitting = i < state.Burning;
            if (its.Wheel is not { } wheel)
                continue;
            bool mine = session.Predicted is { Burden: Burden.Helm } me && me.Frame == ship.Id;
            float turned = Mathf.MoveToward(its.Turned, (float)(mine ? _wheel.At : state.Rudder) / ShipWheel.Most * 2.4f, passed * 4f);
            // To the right as seen from behind it
            wheel.RotateObjectLocal(Vector3.Back, its.Turned - turned);
            its.Turned = turned;
        }
        SailField.Finish();
    }
}
