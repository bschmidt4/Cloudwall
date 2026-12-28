using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Draws the balloons of one ship, each on its rope. A child of what carries the ship.</summary>
public partial class BalloonField(BuildingMap hull, bool pirates) : Node3D
{
    /// <summary>In meters per second, where it blows as hard as over the void.</summary>
    private const float Wind = 2.2f;
    private static readonly CylinderMesh Link = new() { TopRadius = 0.035f, BottomRadius = 0.035f, Height = 1f, RadialSegments = 6, Rings = 1, Material = Art.Arts.Stuff("bark-palm", new Color(1.2f, 1.05f, 0.8f), 0.2f) };

    private readonly SwayingBalloons _sway = new();
    private readonly List<MeshInstance3D> _balls = [];
    private readonly MultiMeshInstance3D _ropes = new() { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Link } };
    private bool _changed = true;

    public BalloonField() : this(null!, false) { }

    /// <summary>For checks: how far any of them is from where it would rest, at most.</summary>
    public float Farthest { get; private set; }

    public override void _Ready()
    {
        AddChild(_ropes);
        hull.Added += Note;
        hull.Removed += Note;
    }

    public override void _ExitTree()
    {
        hull.Added -= Note;
        hull.Removed -= Note;
    }

    private void Note(Building building, Piece piece) => _changed = true;

    public void Hit(uint piece, Vector3 push) => _sway.Hit(piece, push.ToShared());

    /// <param name="on">Where the ship is drawn.</param>
    /// <param name="passed">Seconds since the last time.</param>
    public void Draw(in Placed on, float passed, IReadOnlyList<NVector3> people, double clock)
    {
        if (_changed)
        {
            _changed = false;
            if (hull.Buildings.Values.FirstOrDefault() is { } home)
                _sway.Rig(home);
            while (_balls.Count < _sway.Count)
            {
                var ball = new MeshInstance3D();
                AddChild(ball);
                _balls.Add(ball);
            }
            for (int i = 0; i < _balls.Count; i++)
                if (_balls[i].Visible = i < _sway.Count)
                    BuildingField.Dress(_balls[i], _sway.Ids[i], pirates);
            _ropes.Multimesh.InstanceCount = _sway.Count * (SwayingBalloons.Points - 1);
        }
        if (_sway.Count == 0)
            return;
        var wind = new NVector3(SkyState.WindWay.X, 0f, SkyState.WindWay.Y) * Wind;
        _sway.Move(on, passed, wind, people, clock);
        Farthest = 0f;
        var rest = hull.Buildings.Values.First().Floating;
        for (int i = 0; i < _sway.Count; i++)
        {
            var rope = _sway.Ropes[i];
            NVector3 middle = on.ToLocal(_sway.Balls[i]);
            Vector3 up = on.In(SwayingBalloons.UpOf(rope[0], _sway.Balls[i])).ToGodot();
            _balls[i].Transform = new Transform3D(new Basis(new Quaternion(Vector3.Up, up)), middle.ToGodot());
            Farthest = Mathf.Max(Farthest, NVector3.Distance(middle, rest[_sway.Ids[i]].Middle));
            for (int k = 1; k < rope.Length; k++)
            {
                Vector3 from = on.ToLocal(rope[k - 1]).ToGodot(), way = on.ToLocal(rope[k]).ToGodot() - from;
                float far = Mathf.Max(way.Length(), 0.001f);
                var turn = way.Y / far < -0.999f ? new Basis(Vector3.Right, Mathf.Pi) : new Basis(new Quaternion(Vector3.Up, way / far));
                _ropes.Multimesh.SetInstanceTransform(i * (rope.Length - 1) + k - 1, new Transform3D(turn.ScaledLocal(new Vector3(1f, far * 1.05f, 1f)), from + way / 2f));
            }
        }
    }
}
