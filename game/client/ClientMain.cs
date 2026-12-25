using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>The playable client: sends input, predicts, and draws the world.</summary>
public partial class ClientMain(LaunchArgs args) : Node3D
{
    private const float MouseSensitivity = 0.0025f;
    private const float CameraDistance = 5f;

    private ClientSession _session = null!;
    private GodotCollision _collision = null!;
    private IPilot? _autopilot;
    private readonly Camera3D _camera = new() { Fov = 65, Far = 4000 };
    private readonly Label _status = new() { Position = new Vector2(16, 12) };
    private readonly CharacterView _self = new(new Color(0.25f, 0.55f, 0.9f), "") { Visible = false };
    private readonly Dictionary<uint, CharacterView> _others = [];
    private readonly Dictionary<ushort, IslandView> _islands = [];
    private readonly List<uint> _gone = [];

    private MoveState _previous;
    private NVector3 _previousOffset;
    private double _clock;
    private readonly PhysicsShapeQueryParameters3D _cameraQuery = new()
    {
        Shape = new SphereShape3D { Radius = 0.2f }, CollisionMask = GodotCollision.WorldLayer,
    };
    private int _digWait;
    private bool _cellarHeld;
    private float _yaw, _pitch = -0.25f;

    public ClientMain() : this(new LaunchArgs([])) { }

    public override void _Ready()
    {
        AddChild(_camera);
        AddChild(_self);
        var layer = new CanvasLayer();
        layer.AddChild(_status);
        AddChild(layer);
        AddChild(new Atmosphere());

        _collision = new GodotCollision(GetWorld3D().Space);
        var net = LiteNetTransport.Connect(args.Get("host", "127.0.0.1"), args.Get("port", SimConfig.DefaultPort));
        _session = new ClientSession(net, args.Get("name", "Wanderer"), _collision);
        _session.HitReceived += (_, target) =>
            (target == _session.LocalId ? _self : _others.GetValueOrDefault(target))?.Flash();
        if (args.Has("autopilot"))
        {
            Engine.MaxFps = 120;
            _autopilot = args.Get("role", "") is { Length: > 0 } role
                ? new DigPilot(_session, role)
                : new Autopilot(_session, args.Get("seconds", 60));
        }
        else
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
    }

    public override void _ExitTree()
    {
        _session?.Dispose();
        _collision?.Free();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            _yaw -= motion.Relative.X * MouseSensitivity;
            _pitch = Mathf.Clamp(_pitch - motion.Relative.Y * MouseSensitivity, -1.3f, 1.0f);
        }
        else if (e.IsActionPressed("ui_cancel"))
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
        }
        else if (e is InputEventMouseButton { Pressed: true } && _autopilot == null)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
    }

    /// <summary>How far back the camera can sit without going into the ground or a wall.</summary>
    private float RoomBehind(Vector3 head, Vector3 back)
    {
        _collision.Ground?.Prepare((head + back * CameraDistance).ToShared());
        _cameraQuery.Transform = new Transform3D(Basis.Identity, head);
        _cameraQuery.Motion = back * CameraDistance;
        float[] clear = GetWorld3D().DirectSpaceState.CastMotion(_cameraQuery);
        return CameraDistance * clear[0];
    }

    private NVector3? AimPoint()
    {
        // Step along the view until it goes under the ground.
        if (_session.Terrain is not { } ground)
            return null;
        NVector3 from = _camera.Position.ToShared(), dir = (-_camera.Basis.Z).ToShared();
        for (float d = CameraDistance; d < 14f; d += 0.1f)
            if (from + dir * d is var p && ground.HeightAt(p.X, p.Z) is var h && p.Y <= h)
                return p with { Y = h };
        return null;
    }

    public override void _PhysicsProcess(double delta)
    {
        _clock += delta;
        _session.Poll(_clock);
        if (!_session.Joined)
            return;
        if (_session.Terrain != null && _collision.Ground == null)
        {
            _collision.Ground = new GroundCollision(_session.Terrain, GetWorld3D().Space);
            AddChild(new GroundView(_session.Terrain));
            AddChild(new LandScenery(_session.Terrain));
        }
        _previous = _session.Predicted;
        _previousOffset = _session.VisualOffset;
        var (move, yaw, buttons) = _autopilot?.Decide(_clock) ?? ReadControls();
        _yaw = yaw;
        _session.Tick(move.X, move.Y, yaw, buttons, _clock);
        if (_autopilot == null && AimPoint() is { } aim)
        {
            if (Input.IsMouseButtonPressed(MouseButton.Right) || Input.IsPhysicalKeyPressed(Key.F))
            {
                if (_digWait-- <= 0)
                {
                    _session.Dig(aim, raise: Input.IsPhysicalKeyPressed(Key.F));
                    _digWait = 6;
                }
            }
            else if (Input.IsPhysicalKeyPressed(Key.C) && !_cellarHeld)
            {
                _session.PlaceCellar(aim);
            }
            _cellarHeld = Input.IsPhysicalKeyPressed(Key.C);
        }
    }

    private (Vector2 Move, float Yaw, Buttons Buttons) ReadControls()
    {
        static float Axis(Key plus, Key minus) =>
            (Input.IsPhysicalKeyPressed(plus) ? 1f : 0f) - (Input.IsPhysicalKeyPressed(minus) ? 1f : 0f);
        var buttons = Buttons.None;
        if (Input.IsPhysicalKeyPressed(Key.Space)) buttons |= Buttons.Jump;
        if (Input.IsPhysicalKeyPressed(Key.Shift)) buttons |= Buttons.Sprint;
        if (Input.IsMouseButtonPressed(MouseButton.Left)) buttons |= Buttons.Attack;
        return (new Vector2(Axis(Key.D, Key.A), Axis(Key.W, Key.S)), _yaw, buttons);
    }

    public override void _Process(double delta)
    {
        if (!_session.Joined)
        {
            _status.Text = _session.DisconnectReason is { } reason ? $"Disconnected: {reason}" : "Connecting...";
            return;
        }
        // The simulation runs at 30 steps per second. Drawing blends between the last two steps.
        float blend = (float)Engine.GetPhysicsInterpolationFraction();
        double renderClock = _clock + (blend - 1.0) * SimConfig.TickDelta;
        double now = _session.ServerTick(renderClock);

        foreach (var frame in _session.Frames.All)
        {
            if (!_islands.TryGetValue(frame.Id, out var island))
                AddChild(_islands[frame.Id] = island = new IslandView(frame.ShapeSeed, frame.Radius));
            island.Position = frame.PositionAt(now).ToGodot();
        }

        var state = _session.Predicted;
        NVector3 local = _previous.Frame == state.Frame
            ? NVector3.Lerp(_previous.Position + _previousOffset, state.Position + _session.VisualOffset, blend)
            : state.Position;
        _self.Visible = true;
        _self.Position = (_session.Frames.PositionAt(state.Frame, now) + local).ToGodot();
        _self.Rotation = new Vector3(0, state.Facing, 0);

        double view = _session.ViewTick(renderClock);
        foreach (var (id, entity) in _session.Entities)
        {
            var pose = entity.Sample(view);
            if (!_others.TryGetValue(id, out var other))
                AddChild(_others[id] = other = new CharacterView(new Color(0.9f, 0.6f, 0.3f), entity.Name));
            // Drawn where they stood on the island then, but on the island where it is now.
            other.Position = (_session.Frames.PositionAt(pose.Frame, now) + pose.Position).ToGodot();
            other.Rotation = new Vector3(0, pose.Facing, 0);
        }
        _gone.Clear();
        _gone.AddRange(_others.Keys.Where(id => !_session.Entities.ContainsKey(id)));
        foreach (uint id in _gone)
        {
            _others.Remove(id, out var view3D);
            view3D!.QueueFree();
        }

        _camera.Rotation = new Vector3(_pitch, _yaw, 0);
        Vector3 head = _self.Position + new Vector3(0, 1.6f, 0);
        _camera.Position = head + _camera.Basis.Z * RoomBehind(head, _camera.Basis.Z);
        _status.Text = $"{Engine.GetFramesPerSecond()} fps   {_session.RoundTripMs} ms   players nearby: {_session.Entities.Count}\n" +
                       $"corrections: {_session.Corrections}   largest: {_session.LargestCorrection:0.00} m\n" +
                       "WASD move, Shift sprint, Space jump, left click attack, right click dig, F raise, C cellar, Esc free mouse";

        if (_autopilot?.Observe(now, local, state.Frame) == true)
        {
            if (args.Get("snapshot", "") is { Length: > 0 } picture)
                GetViewport().GetTexture().GetImage().SavePng(picture);
            GetTree().Quit(_autopilot.Report());
        }
    }
}
