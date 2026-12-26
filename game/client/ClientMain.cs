using System;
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
/// <param name="left">Called with a reason when the connection ends.</param>
public partial class ClientMain(LaunchArgs args, string playerName, string host, Action<string> left) : Node3D
{
    private const float MouseSensitivity = 0.0025f;
    private const float NearestCamera = 2f, FurthestCamera = 9f;
    /// <summary>Names of people we have met show up to this far away, but never through walls.</summary>
    private const float NameRange = 40f;
    private const float PickUpReach = 3f;

    private ClientSession _session = null!;
    private GodotCollision _collision = null!;
    private IPilot? _autopilot;
    private readonly Camera3D _camera = new() { Fov = 65, Far = 4000 };
    private readonly Hud _hud = new();
    private readonly CharacterView _self = new(new Color(0.25f, 0.55f, 0.9f), "") { Visible = false };
    private readonly Dictionary<uint, CharacterView> _others = [];
    private readonly Dictionary<ushort, IslandView> _islands = [];
    private ObjectField? _objects;
    private PackView _pack = null!;
    /// <summary>The dropped thing that E would pick up.</summary>
    private RemoteObject? _target;
    private readonly List<uint> _gone = [];

    private MoveState _previous;
    private NVector3 _previousOffset;
    private double _clock;
    private readonly PhysicsShapeQueryParameters3D _cameraQuery = new()
    {
        Shape = new SphereShape3D { Radius = 0.2f }, CollisionMask = GodotCollision.WorldLayer,
    };
    private int _digWait;
    private float _zoom = 5f;
    private uint _greeter;
    private double _greetedAt;
    /// <summary>How far behind the head the camera really is, after walls push it in.</summary>
    private float _cameraDistance;
    /// <summary>The click that takes hold of the mouse shouldn't also attack or dig.</summary>
    private bool _ignoreClick;
    /// <summary>The server forgets an offer after 20 seconds.</summary>
    private const double GreetSeconds = 19;
    private bool _over, _welcomed;
    private float _yaw, _pitch = -0.25f;

    public ClientMain() : this(new LaunchArgs([]), "", "", _ => { }) { }

    public override void _Ready()
    {
        AddChild(_camera);
        AddChild(_self);
        AddChild(_hud);
        AddChild(new Atmosphere());

        _collision = new GodotCollision(GetWorld3D().Space);
        var net = LiteNetTransport.Connect(host, args.Get("port", SimConfig.DefaultPort));
        _session = new ClientSession(net, playerName, _collision, Mainland.Map);
        AddChild(_pack = new PackView(_session));
        _session.Died += _hud.ShowDeath;
        _session.Greeted += id =>
        {
            _greeter = id;
            _greetedAt = _clock;
            _hud.Say("Someone nearby offers to exchange names. Press E facing them to accept.", 10f);
        };
        _session.Met += (id, name) =>
        {
            _greeter = id == _greeter ? 0 : _greeter;
            _others.GetValueOrDefault(id)?.ShowAs(name);
            _hud.Say($"You have met {name}.");
        };
        _session.HitReceived += (_, target) =>
            (target == _session.LocalId ? _self : _others.GetValueOrDefault(target))?.Flash();
        if (args.Has("autopilot"))
        {
            Engine.MaxFps = 120;
            _autopilot = args.Get("role", "") is { Length: > 0 } role
                ? role is "roam" or "return" ? new WorldPilot(_session, role)
                    : role == "porter" ? new ItemPilot(_session)
                    : role == "rafter" ? new RaftPilot(_session)
                    : role is "feller" or "watcher" ? new LogPilot(_session, role) : new DigPilot(_session, role)
                : new Autopilot(_session, args.Get("seconds", 60));
        }
    }

    private bool Controlling => Input.MouseMode == Input.MouseModeEnum.Captured;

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
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            _zoom = Mathf.Clamp(_zoom + (wheel.ButtonIndex == MouseButton.WheelUp ? -0.5f : 0.5f), NearestCamera, FurthestCamera);
        }
        else if (e is InputEventKey { Pressed: true, Echo: false } key && _autopilot == null)
        {
            OnKey(key.PhysicalKeycode);
        }
        else if (e is InputEventMouseButton { Pressed: true } && _autopilot == null && !Controlling && _session.Joined)
        {
            _ignoreClick = true;
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
    }

    private void Leave(string reason)
    {
        _over = true;
        left(reason);
    }

    private void OnKey(Key key)
    {
        if (_pack.Visible && (key is Key.Escape or Key.Tab))
        {
            _pack.Toggle();
            // A button still held from dragging must not attack or dig.
            _ignoreClick = true;
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
        else if (key == Key.Escape)
        {
            // Once frees the mouse. Again, or while still connecting, goes back to the menu.
            if (Controlling)
                Input.MouseMode = Input.MouseModeEnum.Visible;
            else if (!_over)
                Leave("");
        }
        else if (!_session.Joined || !Controlling)
        {
            return;
        }
        else if (key == Key.Tab)
        {
            _pack.Toggle();
            Input.MouseMode = Input.MouseModeEnum.Visible;
        }
        else if (key == Key.E && _target != null)
        {
            PickUp(_target);
        }
        else if (key == Key.C && AimPoint() is { } aim)
            _session.PlaceCellar(aim);
        else if (key == Key.E && Facing() is { } id)
        {
            _session.Greet(id);
            if (_session.Entities[id].Name == "" && (id != _greeter || _clock - _greetedAt > GreetSeconds))
                _hud.Say("You offer to exchange names.");
        }
        else if (key == Key.G && _session.ShortcutsAllowed)
        {
            foreach (var item in _session.Data.Items)
                _session.GiveItem(item.Index, (item.Stack + 1) / 2);
        }
        else if (key == Key.L && _session.ShortcutsAllowed)
        {
            Vector3 at = _self.Position + new Vector3(0, 0.3f, -2f).Rotated(Vector3.Up, _yaw);
            if (_session.Terrain?.HeightAt(at.X, at.Z) is { } ground && ground > at.Y)
                at.Y = ground;
            _session.DropLog(at.ToShared());
        }
        else if (_session.ShortcutsAllowed && _session.Terrain?.Land is { } land)
        {
            var places = land.Starts.Concat(land.Places).ToList();
            int n = key is >= Key.Key1 and <= Key.Key9 ? (int)(key - Key.Key1) : key == Key.Key0 ? 9 : key == Key.Minus ? 10 : -1;
            if (n >= 0 && n < places.Count)
            {
                _session.Teleport(places[n].X, places[n].Z);
                _hud.Say(places[n].Name);
            }
        }
    }

    private void PickUp(RemoteObject item)
    {
        // A bag's contents aren't known, so just try.
        if (!item.Items.Empty && _session.Pack.RoomFor(item.Items) == 0)
            _hud.Say(_session.Pack.Grams + _session.Data.Items[item.Items.Item].Grams > _session.Data.Pack.MaxGrams
                ? "That is too heavy to carry as well." : "Your pack is full.", 2f);
        else
            _session.PickUp(item.Id);
    }

    /// <summary>The dropped thing closest to where the camera points, within reach.</summary>
    private RemoteObject? FindTarget(NVector3 feet)
    {
        NVector3 look = (-_camera.Basis.Z).ToShared(), eye = _camera.Position.ToShared(), chest = feet + new NVector3(0, 0.9f, 0);
        RemoteObject? best = null;
        float bestDot = 0.8f;
        foreach (var item in _session.Objects.Values)
        {
            if (item.Kind != ObjectKind.Drop || NVector3.DistanceSquared(item.Latest.Position, chest) > PickUpReach * PickUpReach)
                continue;
            float dot = NVector3.Dot(NVector3.Normalize(item.Latest.Position - eye), look);
            if (dot > bestDot)
                (best, bestDot) = (item, dot);
        }
        return best;
    }

    private string Prompt()
    {
        if (_target == null)
            return "";
        var items = _target.Items;
        return items.Empty ? "E: take what is in the bag" : $"E: pick up {(items.Count > 1 ? items.Count + " " : "")}{_session.Data.Items[items.Item].Name}";
    }

    /// <summary>The person closest to where the camera points, within talking distance.</summary>
    private uint? Facing()
    {
        Vector3 look = -_camera.Basis.Z with { Y = 0 };
        uint? best = null;
        float bestDot = 0.5f;
        foreach (var (id, view) in _others)
        {
            Vector3 to = view.Position - _self.Position;
            if (to.Length() < 5f && (to with { Y = 0 }).Normalized().Dot(look.Normalized()) is var dot && dot > bestDot)
                (best, bestDot) = (id, dot);
        }
        return best;
    }

    /// <summary>How far back the camera can sit without going into the ground or a wall.</summary>
    private float RoomBehind(Vector3 head, Vector3 back)
    {
        _collision.Ground?.Prepare((head + back * _zoom).ToShared());
        _cameraQuery.Transform = new Transform3D(Basis.Identity, head);
        _cameraQuery.Motion = back * _zoom;
        float[] clear = GetWorld3D().DirectSpaceState.CastMotion(_cameraQuery);
        return _cameraDistance = _zoom * clear[0];
    }

    private NVector3? AimPoint()
    {
        // Step along the view until it goes under the ground.
        if (_session.Terrain is not { } ground)
            return null;
        NVector3 from = _camera.Position.ToShared(), dir = (-_camera.Basis.Z).ToShared();
        for (float d = _cameraDistance; d < _cameraDistance + 9f; d += 0.1f)
            if (from + dir * d is var p && ground.HeightAt(p.X, p.Z) is var h && p.Y <= h)
                return p with { Y = h };
        return null;
    }

    public override void _PhysicsProcess(double delta)
    {
        _clock += delta;
        _session.Poll(_clock);
        if (_session.DisconnectReason is { } reason && !_over)
        {
            _over = true;
            if (_autopilot != null)
            {
                GD.Print($"[client] disconnected: {reason}");
                GetTree().Quit(2);
            }
            else
            {
                Leave(reason);
            }
        }
        if (!_session.Joined || _over)
            return;
        if (_session.Terrain != null && _collision.Ground == null)
        {
            _collision.Ground = new GroundCollision(_session.Terrain, GetWorld3D().Space);
            AddChild(new GroundView(_session.Terrain));
            AddChild(new LandScenery(_session.Terrain));
            AddChild(_objects = new ObjectField(_session));
        }
        _previous = _session.Predicted;
        _previousOffset = _session.VisualOffset;
        var (move, yaw, buttons) = _autopilot?.Decide(_clock) ?? ReadControls();
        _yaw = yaw;
        if (_autopilot == null && Input.MouseMode == Input.MouseModeEnum.Visible && !_welcomed)
            Input.MouseMode = Input.MouseModeEnum.Captured;
        _welcomed = true;
        _session.Tick(move.X, move.Y, yaw, buttons, _clock);
        if (_autopilot == null && Controlling && !_ignoreClick && AimPoint() is { } aim)
        {
            if (Input.IsMouseButtonPressed(MouseButton.Right) || Input.IsPhysicalKeyPressed(Key.F))
            {
                if (_digWait-- <= 0)
                {
                    _session.Dig(aim, raise: Input.IsPhysicalKeyPressed(Key.F));
                    _digWait = 6;
                }
            }
            else
            {
                _digWait = 0;
            }
        }
    }

    private (Vector2 Move, float Yaw, Buttons Buttons) ReadControls()
    {
        if (!Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right))
            _ignoreClick = false;
        if (!Controlling && !_pack.Visible)
            return (Vector2.Zero, _yaw, Buttons.None);
        static float Axis(Key plus, Key minus) =>
            (Input.IsPhysicalKeyPressed(plus) ? 1f : 0f) - (Input.IsPhysicalKeyPressed(minus) ? 1f : 0f);
        var buttons = Buttons.None;
        if (Input.IsPhysicalKeyPressed(Key.Space)) buttons |= Buttons.Jump;
        if (Input.IsPhysicalKeyPressed(Key.Ctrl)) buttons |= Buttons.Drop;
        if (Input.IsPhysicalKeyPressed(Key.Shift)) buttons |= Buttons.Sprint;
        if (Input.IsMouseButtonPressed(MouseButton.Left) && !_ignoreClick && Controlling) buttons |= Buttons.Attack;
        return (new Vector2(Axis(Key.D, Key.A), Axis(Key.W, Key.S)), _yaw, buttons);
    }

    public override void _Process(double delta)
    {
        if (!_session.Joined)
        {
            _hud.Status.Text = "Connecting... (Esc to cancel)";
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
        NVector3 local = _previous.Frame == state.Frame && NVector3.DistanceSquared(_previous.Position, state.Position) < 25f
            ? NVector3.Lerp(_previous.Position + _previousOffset, state.Position + _session.VisualOffset, blend)
            : state.Position;
        _self.Visible = true;
        _self.Position = (_session.Frames.PositionAt(state.Frame, now) + local).ToGodot();
        _self.Pose(state.Facing, state.Flags);

        double view = _session.ViewTick(renderClock);
        _objects?.Draw(view);
        foreach (var (id, entity) in _session.Entities)
        {
            var pose = entity.Sample(view);
            if (!_others.TryGetValue(id, out var other))
                AddChild(_others[id] = other = new CharacterView(new Color(0.9f, 0.6f, 0.3f), entity.Name));
            // Drawn where they stood on the island then, but on the island where it is now.
            other.Position = (_session.Frames.PositionAt(pose.Frame, now) + pose.Position).ToGodot();
            other.Pose(pose.Facing, (MoveFlags)pose.Flags);
            other.ShowName(other.Position.DistanceSquaredTo(_camera.Position) < NameRange * NameRange);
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
        _target = _pack.Visible ? null : FindTarget(state.Position);
        _hud.Prompt.Text = Prompt();
        _hud.Show(state, _self.Position.Y, (float)delta);
        _hud.Status.Text = $"{Engine.GetFramesPerSecond()} fps   {_session.RoundTripMs} ms   players nearby: {_session.Entities.Count}\n" +
                       $"things nearby: {_session.Objects.Count}   corrections: {_session.Corrections}   largest: {_session.LargestCorrection:0.00} m\n" +
                       "WASD move, Shift sprint, Space jump, Ctrl let go, left click attack, right click dig, F raise, C cellar, E pick up or exchange names, Tab pack, wheel zoom, Esc free mouse, twice to leave" +
                       (_session.ShortcutsAllowed ? "\nTest shortcuts: 1-5 regions, 6 8 0 lakes, 7 9 - river mouths, L drop a log, G get items" : "");

        if (_autopilot?.Observe(now, local, state.Frame) == true)
        {
            if (args.Get("snapshot", "") is { Length: > 0 } picture)
                GetViewport().GetTexture().GetImage().SavePng(picture);
            GetTree().Quit(_autopilot.Report());
        }
    }
}
