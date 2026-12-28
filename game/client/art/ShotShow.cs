using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Building;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Saves pictures of a cannonball on its way to a wall, always at the same moments. Run with Godot's own --fixed-fps 60 and:
/// -- --shots folder [--from behind] [--far 60]
/// </summary>
public partial class ShotShow(string folder, bool behind, float far) : Node3D
{
    private readonly ChargeField _effects = new();
    private readonly CannonShots.Trail _trail = new();
    private readonly CannonModel _cannon = new();
    private readonly Node3D _ball = CannonShots.Ball();
    private readonly Atmosphere _air = new();
    private int _frame;
    private const int Begin = 30;

    public ShotShow() : this("", false, 60f) { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.3f);
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(500f, 500f) }, MaterialOverride = Arts.Stuff("dirt", new Color(0.25f, 0.4f, 0.2f), 4f) });
        for (int i = -2; i < 3; i++)
            AddChild(new MeshInstance3D { Mesh = BuildingField.MeshOf(PieceShape.Wall, PieceMaterial.Wood), Position = new Vector3(i * 3f, 0f, far) });
        AddChild(_cannon);
        AddChild(_effects);
        AddChild(_trail);
        AddChild(_ball);
        _ball.Visible = false;
        var camera = new Camera3D { Fov = 65f };
        AddChild(camera);
        if (behind)
            camera.LookAtFromPosition(new Vector3(-1f, 2.1f, -4.6f), new Vector3(0f, 1.4f, far));
        else
            camera.LookAtFromPosition(new Vector3(far * 0.62f, 5f, far * 0.5f), new Vector3(0f, 2f, far * 0.5f));
    }

    public override void _Process(double delta)
    {
        const float speed = 80f;
        float age = (++_frame - Begin) / 60f, ends = far / speed;
        Vector3 At(float t) => new(0f, 1f + 2.5f * t - 4.9f * t * t, 1.75f + speed * t);
        Vector3 At0 = At(0f), way = new Vector3(0f, 2.5f, speed).Normalized();
        if (_frame == Begin)
        {
            _trail.Add(At0);
            CannonShots.Fire(_effects, At0, way);
            _cannon.Fired(way);
        }
        _ball.Visible = age > 0f && age < ends;
        Vector3 eye = GetViewport().GetCamera3D().GlobalPosition;
        if (_ball.Visible)
        {
            _ball.Position = At(age);
            CannonShots.Size(_ball, eye);
            _trail.Add(_ball.Position);
        }
        else if (!_trail.Ended && age >= ends)
        {
            _trail.Ended = true;
            CannonShots.Hit(_effects, At(ends), way, eye.DistanceTo(At(ends)), wood: true);
        }
        if (age >= 0f && (_frame - Begin) % 6 == 2)
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{(behind ? "behind" : "side")}-{_frame - Begin:000}.png");
        if (age > ends + 1.2f)
            GetTree().Quit();
    }
}
