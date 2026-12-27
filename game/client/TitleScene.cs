using System;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What is behind the first menu: whoever is about to play, on the edge of a cloud island in the late sun, with others drifting by.</summary>
public partial class TitleScene : Node3D
{
    private readonly Camera3D _camera = new() { Fov = 50, Far = 5000 };
    private readonly Atmosphere _air = new();
    private readonly Node3D _stand = new();
    private readonly Node3D[] _far = new Node3D[2];
    private CharacterView? _person;
    private float _clock;
    /// <summary>Half towards the camera</summary>
    private const float Facing = 1.0f;

    public override void _Ready()
    {
        AddChild(_air);
        AddChild(new Retro());
        AddChild(_camera);
        const float radius = 45f;
        uint seed = 11;
        while (IslandShape.Of(seed, radius).Biome != Biome.Meadow)
            seed++;
        var shape = IslandShape.Of(seed, radius);
        AddChild(new IslandView(seed, radius, 0f));
        // As far out as there is even ground, with the sun ahead
        Vector3 best = default;
        float bestSlope = float.MaxValue;
        for (float x = -14f; x <= 14f; x += 2f)
            for (float z = 18f; z <= 36f; z += 2f)
            {
                // With room for the camera too
                var spot = new System.Numerics.Vector2(x, z - 2f);
                if (shape.Walls.Any(w => System.Numerics.Vector2.Distance(spot, new(w.Center.X, w.Center.Z)) < 9f) || shape.Rooted.Any(p => System.Numerics.Vector2.Distance(spot, new(p.Position.X, p.Position.Z)) < 5f))
                    continue;
                float y = shape.GroundAt(x, z), slope = 0f;
                foreach (var (dx, dz) in new[] { (2f, 0f), (-2f, 0f), (0f, 2f), (0f, -2f) })
                    slope = MathF.Max(slope, MathF.Abs(shape.GroundAt(x + dx, z + dz) - y));
                if (!float.IsFinite(slope) || slope - z * 0.02f >= bestSlope)
                    continue;
                (best, bestSlope) = (new Vector3(x, y, z), slope - z * 0.02f);
            }
        _stand.Position = best;
        AddChild(_stand);
        for (int i = 0; i < _far.Length; i++)
        {
            AddChild(_far[i] = new IslandView((uint)(13 + i), 90f, 40f));
            _far[i].Position = i == 0 ? new Vector3(-230f, 25f, 420f) : new Vector3(330f, 70f, 900f);
        }
        Show(JoinMenu.Chosen);
        _Process(0);
    }

    public void Show(Figure figure)
    {
        _person?.QueueFree();
        _stand.AddChild(_person = new CharacterView(figure, ""));
        _person.ShowName(false);
    }

    public override void _Process(double delta)
    {
        _clock += (float)delta;
        _air.SetTime(0.68f);
        _person?.Tread(default, Facing, 0, (float)delta);
        _person?.Pose(Facing, MoveFlags.Grounded, swings: false);
        // The camera looks out to sea past them, and sways a little.
        var from = _stand.Position + new Vector3(-0.9f + MathF.Sin(_clock * 0.13f) * 0.25f, 1.45f + MathF.Sin(_clock * 0.09f) * 0.08f, -4.2f);
        _camera.LookAtFromPosition(from, _stand.Position + new Vector3(1.0f, 1.25f, 0f));
        for (int i = 0; i < _far.Length; i++)
            _far[i].Position += new Vector3((float)delta * (i == 0 ? 1.2f : -0.8f), 0, 0);
    }
}
