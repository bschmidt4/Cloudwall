using System;
using System.Linq;
using Cloudwall.Game.Client.People;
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
    private readonly OmniLight3D _lamp = new() { OmniRange = 9f, LightEnergy = 0f, LightColor = new Color(1f, 0.95f, 0.88f), OmniAttenuation = 0.6f };
    private float _clock, _day = 0.68f;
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
        AddChild(_lamp);
        for (int i = 0; i < _far.Length; i++)
        {
            AddChild(_far[i] = new IslandView((uint)(13 + i), 90f, 40f));
            _far[i].Position = i == 0 ? new Vector3(-230f, 25f, 420f) : new Vector3(330f, 70f, 900f);
        }
        Show(JoinMenu.Chosen);
        _Process(0);
    }

    public void Show(Guise guise)
    {
        _person?.QueueFree();
        _stand.AddChild(_person = new CharacterView(guise, ""));
        _person.ShowName(false);
    }

    public CharacterView? Person => _person;
    public Camera3D Camera => _camera;

    /// <summary>Set while someone chooses their looks: how far the person is turned, how close one looks at them from 0 for all of them to 1 for the face, and how much
    /// of the window is covered on the left.</summary>
    public (float Turn, float Close, float Covered)? Studio;
    private float _close, _turn;
    /// <summary>How far their face is turned aside by the way they stand, and where their head is above their feet, both without the swaying.</summary>
    private float _aside, _head;

    /// <summary>How many meters half of the picture is high.</summary>
    public static float Half(float close) => Mathf.Lerp(1.08f, 0.245f, close);

    /// <summary>Looks at them from the front, as closely as wanted.</summary>
    private void Look((float Turn, float Close, float Covered) at, float delta)
    {
        float soon = delta <= 0f ? 1f : 1f - Mathf.Exp(-9f * delta);
        (_close, _turn) = (Mathf.Lerp(_close, at.Close, soon), Mathf.Lerp(_turn, at.Turn, soon));
        float tall = _person!.Like?.Guise.Tall ?? 1.8f;
        _person.Still = true;
        // From close by it is the face that is turned, and not the feet.
        float turn = _turn - _aside * _close;
        _person.Tread(default, turn, 0, delta);
        _person.Pose(turn, MoveFlags.Grounded, swings: false);
        if (_person.Like != null)
        {
            var puppet = _person.Puppet;
            var body = BaseBody.Of(_person.Like.Guise.Figure);
            int bone = puppet.Bone("mixamorig_Head");
            var head = puppet.GlobalTransform * puppet.PoseOf(bone) * puppet.RestOf(bone).AffineInverse() * body.Stand;
            var way = _person.GlobalBasis.Orthonormalized().Inverse() * head.Basis.Z;
            float slowly = _head == 0f ? 1f : 1f - Mathf.Exp(-3f * delta);
            _aside = Mathf.Lerp(_aside, MathF.Atan2(-way.X, -way.Z), slowly);
            _head = Mathf.Lerp(_head, (head * body.Seat(new Vector3(0f, 0.07f, 0f))).Y - _stand.GlobalPosition.Y, slowly);
        }
        // A longer lens for the face, as noses look large from near.
        _camera.Fov = Mathf.Lerp(50f, 24f, _close);
        float half = Half(_close), far = half / Mathf.Tan(Mathf.DegToRad(_camera.Fov / 2f));
        var middle = _stand.Position + new Vector3(0, Mathf.Lerp(tall * 0.5f, _head > 0f ? _head : tall * 0.87f, _close), 0);
        // In the middle of what the window with the choices leaves free. The camera looks along +Z, so its right is -X.
        var size = GetViewport().GetVisibleRect().Size;
        float aside = half * size.X / size.Y * at.Covered;
        _camera.LookAtFromPosition(middle + new Vector3(aside, 0f, -far), middle + new Vector3(aside, 0f, 0f));
        (_lamp.Position, _lamp.LightEnergy) = (middle + new Vector3(1.1f, 0.7f, -1.9f), 0.08f);
    }

    public override void _Process(double delta)
    {
        _clock += (float)delta;
        // Colors are chosen in plain daylight.
        _day = Mathf.MoveToward(_day, Studio == null ? 0.68f : 0.56f, (float)delta * 0.2f);
        _air.Sun = Mathf.Remap(_day, 0.68f, 0.56f, 1f, 0.5f);
        _air.SetTime(_day);
        for (int i = 0; i < _far.Length; i++)
            _far[i].Position += new Vector3((float)delta * (i == 0 ? 1.2f : -0.8f), 0, 0);
        if (Studio is { } studio && _person != null)
        {
            Look(studio, (float)delta);
            return;
        }
        (_lamp.LightEnergy, _turn, _close, _camera.Fov) = (0f, 0f, 0f, 50f);
        if (_person != null)
            _person.Still = false;
        _person?.Tread(default, Facing, 0, (float)delta);
        _person?.Pose(Facing, MoveFlags.Grounded, swings: false);
        // The camera looks out to sea past them, and sways a little.
        var from = _stand.Position + new Vector3(-0.9f + MathF.Sin(_clock * 0.13f) * 0.25f, 1.45f + MathF.Sin(_clock * 0.09f) * 0.08f, -4.2f);
        _camera.LookAtFromPosition(from, _stand.Position + new Vector3(1.0f, 1.25f, 0f));
    }
}
