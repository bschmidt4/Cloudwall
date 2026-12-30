using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Shows what flocks of little birds do, one scene after the other, and checks that none of them jumps from one place to another, that they come down
/// together, fly up when somebody comes, and find what is dead. With a folder it keeps 30 pictures a second. Run with: -- --flocks [folder]
/// </summary>
public partial class FlockShow(string folder) : Node3D
{
    private sealed record Scene(string Says, BirdKind Kind, int Count, float Seconds, Vector3 From, Vector3 Way, Vector3 Eye, Vector3 To, float Fov = 40f);
    private const float Rate = 30f;
    private static readonly Scene[] Scenes =
    [
        new("sparrows come down, look for food, and someone walks up", BirdKind.Sparrow, 26, 17f, new(-26f, 9f, -14f), new(1f, 0f, 0.5f), new(0f, 1.3f, 6.5f), new(0f, 0.8f, 0f), 45f),
        new("doves", BirdKind.Dove, 16, 13f, new(-26f, 9f, -14f), new(1f, 0f, 0.5f), new(0f, 1.3f, 6.5f), new(0f, 0.8f, 0f), 45f),
        new("a swarm of starlings", BirdKind.Starling, 64, 10f, new(-20f, 14f, -30f), new(1f, 0.1f, 0.2f), new(0f, 1.6f, 14f), new(0f, 13f, -20f), 60f),
        new("geese in a V", BirdKind.Goose, 15, 9f, new(-55f, 26f, -30f), new(1f, 0f, 0.1f), new(0f, 1.6f, 14f), new(0f, 24f, -26f), 60f),
        new("crows find something dead", BirdKind.Crow, 8, 32f, new(-40f, 20f, -40f), new(1f, 0f, 1f), new(0f, 2f, 12f), new(0f, 5.5f, 0f), 62f),
        new("parrots", BirdKind.Parrot, 12, 10f, new(-26f, 9f, -10f), new(1f, 0f, 0.4f), new(0f, 1.3f, 6.5f), new(0f, 0.8f, 0f), 45f),
        new("gulls", BirdKind.Gull, 8, 10f, new(-22f, 9f, -22f), new(1f, 0f, 0.6f), new(0f, 1.6f, 14f), new(0f, 9f, -10f), 60f),
        new("egrets", BirdKind.Egret, 6, 11f, new(-26f, 9f, -10f), new(1f, 0f, 0.4f), new(0f, 1.3f, 7.5f), new(0f, 0.9f, 0f), 45f),
    ];

    private readonly Atmosphere _air = new();
    private readonly Camera3D _eye = new();
    private readonly Label _says = new() { Position = new Vector2(16, 10) };
    private readonly List<string> _problems = [];
    private readonly List<(Vector3 At, float Reach)> _dangers = [];
    private Vector3[] _were = [];
    private FlockView? _view;
    private CharacterView? _person;
    private Node3D? _body;
    private int _scene = -1, _frame, _rose, _sat;
    private float _since, _quickest;

    public FlockShow() : this("") { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.3f);
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = Vector2.One * 600f }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.27f, 0.36f, 0.16f), Roughness = 1f } });
        AddChild(_eye);
        AddChild(_says);
        _eye.MakeCurrent();
        if (folder != "")
            Directory.CreateDirectory(folder);
    }

    private void Next()
    {
        if (_scene >= 0)
            Judge();
        _view?.QueueFree();
        _person?.QueueFree();
        _body?.QueueFree();
        (_view, _person, _body) = (null, null, null);
        if (++_scene >= Scenes.Length)
        {
            foreach (string problem in _problems)
                GD.Print($"[flocks] PROBLEM: {problem}");
            GD.Print($"[flocks] RESULT problems={_problems.Count} scenes={Scenes.Length}");
            GetTree().Quit(_problems.Count == 0 ? 0 : 1);
            return;
        }
        var scene = Scenes[_scene];
        (_since, _rose, _sat, _quickest) = (0f, 0, 0, 0f);
        var flock = new Flock(scene.Kind, scene.Count, scene.From, scene.Way, scene.Kind.Wedge ? Flock.Aim.Passes : Flock.Aim.Roams, 7)
        {
            Ground = at => new Roost(at with { Y = 0f }, false, false), Home = scene.Seconds > 11f || scene.Kind == BirdKind.Parrot || scene.Kind == BirdKind.Egret ? null : (new Vector3(0f, 0f, -16f), 17f),
        };
        flock.Rose += (_, _) => _rose++;
        AddChild(_view = new FlockView(flock));
        if (Lands(scene) && !flock.Land(Vector3.Zero))
            _problems.Add($"{scene.Kind.Name}: no room to come down");
        if (scene.Kind == BirdKind.Crow)
        {
            var deer = new BeastModel(Shared.Sim.CreatureKind.Boar);
            AddChild(_body = deer);
            flock.Circle(Vector3.Zero);
        }
        _were = [.. flock.Each.Select(b => b.At)];
        (_eye.Position, _eye.Fov) = (scene.Eye, scene.Fov);
        _eye.LookAt(scene.To);
        _says.Text = scene.Says;
    }

    private static bool Lands(Scene s) => s.Kind == BirdKind.Sparrow || s.Kind == BirdKind.Dove || s.Kind == BirdKind.Parrot || s.Kind == BirdKind.Egret;

    private void Judge()
    {
        var scene = Scenes[_scene];
        GD.Print($"[flocks] {scene.Kind.Name}: {_sat} of {scene.Count} sat at once, flew up {_rose} times, the quickest went {_quickest:0.0} m/s");
        if (Lands(scene) && _sat < scene.Count * 0.6f)
            _problems.Add($"only {_sat} of {scene.Count} {scene.Kind.Name}s came down");
        if (scene.Kind == BirdKind.Sparrow && _rose == 0)
            _problems.Add("sparrows were not afraid of anyone");
        if (scene.Kind == BirdKind.Crow && _sat < 2)
            _problems.Add("crows ate nothing");
        if (_quickest > scene.Kind.Speed * 2.4f)
            _problems.Add($"a {scene.Kind.Name} jumped, at {_quickest:0} m/s");
    }

    public override void _Process(double _)
    {
        if (++_frame <= 8)
            return;
        const float delta = 1f / Rate;
        if (_scene < 0 || _since >= Scenes[_scene].Seconds)
        {
            Next();
            if (_view == null)
                return;
        }
        var scene = Scenes[_scene];
        _since += delta;
        _dangers.Clear();
        // Someone walks right through the middle of them.
        if (scene.Kind == BirdKind.Sparrow && _since > 11f)
        {
            if (_person == null)
                AddChild(_person = new CharacterView("woman", ""));
            var at = new Vector3(6.5f - (_since - 11f) * 1.7f, 0f, 0.4f);
            (_person.Position, _person.Rotation) = (at, new Vector3(0f, MathF.PI / 2f, 0f));
            _person.Tread(at, MathF.PI / 2f, 0, delta);
            _person.Pose(MathF.PI / 2f, Shared.Sim.MoveFlags.Grounded, swings: false);
            _dangers.Add((at, 4f));
        }
        if (_body is BeastModel dead)
            dead.Perish(delta);
        _view!.Flock.Step(delta, _dangers);
        _view.Position = _view.Flock.Middle;
        _view.Draw();
        int i = 0;
        foreach (var (at, _) in _view.Flock.Each)
        {
            _quickest = MathF.Max(_quickest, at.DistanceTo(_were[i]) / delta);
            _were[i++] = at;
        }
        _sat = Math.Max(_sat, _view.Flock.Sitting);
        if (scene.Kind.Wedge)
            _eye.LookAt(_eye.Position + (_view.Flock.Middle - _eye.Position).Normalized().Lerp((scene.To - _eye.Position).Normalized(), 0.3f));
        if (folder != "" && DisplayServer.GetName() != "headless")
            GetViewport().GetTexture().GetImage().SaveJpg(Path.Combine(folder, $"{_frame - 9:00000}.jpg"), 0.9f);
    }
}
