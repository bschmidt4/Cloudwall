using System;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Someone runs, jumps and climbs over a ledge the way players do, once as fast as in the game and once slowly, to look at how they move. Film it with:
/// --write-movie film.avi --fixed-fps 60 -- --move-film man
/// </summary>
public partial class MoveFilm(string model) : Node3D
{
    private const float Ledge = 7.5f, Face = -12f;
    private readonly Atmosphere _air = new();
    private readonly Camera3D _camera = new() { Fov = 42f };
    private CharacterView _person = null!;
    private GodotCollision _collision = null!;
    private MoveState _state, _before;
    private readonly FrameTable _frames = new();
    private uint _tick;
    private int _round, _still;
    private bool _jumped;

    public MoveFilm() : this("man") { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.35f);
        Block(new Vector3(0, -0.5f, -10f), new Vector3(30f, 1f, 60f), new Color("7fc45c"));
        Block(new Vector3(-7.4f, Ledge / 2f - 0.15f, Face - 10f), new Vector3(16f, Ledge - 0.3f, 20f), new Color("c9a27a"));
        Block(new Vector3(-7.4f, Ledge - 0.15f, Face - 10f), new Vector3(16f, 0.3f, 20f), new Color("8ed468"));
        _collision = new GodotCollision(GetWorld3D().Space);
        CharacterView.Solid = (from, to) => _collision.Ray(from.ToShared(), to.ToShared(), out var at) ? at.ToGodot() : null;
        CharacterView.LedgeOver = (feet, facing) => Locomotion.LedgeOver(feet.ToShared(), facing, 2.05f, _collision);
        AddChild(_person = new CharacterView(model, ""));
        AddChild(_camera);
        _camera.MakeCurrent();
        Again();
    }

    private void Block(Vector3 middle, Vector3 size, Color color)
    {
        var body = new StaticBody3D { Position = middle };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 1f } });
        AddChild(body);
    }

    private void Again()
    {
        _before = _state = new MoveState { Position = new(0f, 0.01f, 0f), Stamina = Locomotion.MaxStamina };
        (_jumped, _still) = (false, 0);
    }

    public override void _PhysicsProcess(double delta)
    {
        _before = _state;
        float z = _state.Position.Z;
        var buttons = Buttons.None;
        // Once over nothing, and once at the wall
        if (_tick > 20 && _state.Grounded && _state.Position.Y < 1f && (!_jumped && z < -4f || z < Face + 1.1f && z > Face))
            (buttons, _jumped) = (Buttons.Jump, true);
        bool there = z < Face - 3f;
        Locomotion.Step(ref _state, PlayerInput.Create(_tick, 0f, there || _tick < 20 ? 0f : 1f, 0f, buttons), _collision, _frames, _tick);
        _tick++;
        if (!there || ++_still < 25)
            return;
        if (++_round == 2)
        {
            GetTree().Quit();
            return;
        }
        // Slower steps as well, or only what the body does would be slow.
        (Engine.TimeScale, Engine.PhysicsTicksPerSecond) = (1.0 / 3, 10);
        Again();
    }

    public override void _Process(double delta)
    {
        float share = (float)Engine.GetPhysicsInterpolationFraction();
        var at = _before.Position.ToGodot().Lerp(_state.Position.ToGodot(), share);
        _person.Position = at;
        _person.Tread(at, _state.Facing, 0, (float)delta);
        _person.Pose(_state.Facing, _state.Flags, swings: false);
        var look = at + new Vector3(0f, 1.1f, 0f);
        _camera.LookAtFromPosition(look + new Vector3(5.2f, 0.7f, 1f), look);
    }
}
