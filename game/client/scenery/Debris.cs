using System.Collections.Generic;
using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Pieces of wood and rock that were knocked off. They fly away, shrink on the way, and are gone as soon as they lie on the ground.</summary>
/// <param name="map">The ground they fall on.</param>
public partial class Debris(TerrainMap map) : Node3D
{
    private const int Most = 40;
    private const float Lasts = 1.6f, Shrinks = 0.25f, Gravity = 14f;
    /// <summary>None is drawn larger than this. A whole slab that comes flying looks as if the rock grew.</summary>
    private const float Largest = 0.17f;

    private sealed class Flying
    {
        public required MeshInstance3D Node;
        /// <summary>How the thing it comes from stands. It keeps its place in there, so that it looks the same.</summary>
        public required Basis Stood;
        public required Vector3 Middle, At, Speed, Spin;
        public required float Size;
        public float? Floor;
        public Basis Turned = Basis.Identity;
        public float Age, Share;
    }

    private readonly List<Flying> _all = [];
    private readonly RandomNumberGenerator _random = new();

    public Debris() : this(null!) { }

    /// <summary>Lets a piece fly.</summary>
    /// <param name="stood">Where the thing it comes from is.</param>
    /// <param name="away">Which way it flies, and how fast.</param>
    /// <param name="floor">How high the floor is if it isn't the open ground.</param>
    public void Throw(Chunk chunk, Transform3D stood, Vector3 away, float? floor = null)
    {
        if (_all.Count >= Most)
            Remove(0);
        var node = new MeshInstance3D { Mesh = chunk.Mesh, Transform = stood, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(node);
        float Some() => _random.RandfRange(-1f, 1f);
        _all.Add(new Flying
        {
            Node = node, Stood = stood.Basis, Middle = chunk.Middle, At = stood * chunk.Middle, Size = MathF.Min(chunk.Size, Largest), Share = MathF.Min(1f, Largest / MathF.Max(chunk.Size, 0.01f)), Floor = floor,
            Speed = away + new Vector3(Some(), Some(), Some()) * 0.5f, Spin = new Vector3(Some(), Some(), Some()) * 9f,
        });
    }

    private void Remove(int i)
    {
        _all[i].Node.QueueFree();
        _all.RemoveAt(i);
    }

    public override void _Process(double delta)
    {
        float dt = Mathf.Min((float)delta, 0.05f);
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            var one = _all[i];
            one.Age += dt;
            if (one.Age > Lasts)
            {
                Remove(i);
                continue;
            }
            one.Speed += Vector3.Down * Gravity * dt;
            one.At += one.Speed * dt;
            float floor = (one.Floor ?? map.StandingHeightAt(one.At.X, one.At.Z)) + one.Size * 0.3f;
            if (one.At.Y < floor)
            {
                one.At = one.At with { Y = floor };
                // Hops a little, and is gone.
                one.Age = MathF.Max(one.Age, Lasts - Shrinks);
                one.Speed = one.Speed.Y < -2f ? new Vector3(one.Speed.X * 0.5f, -one.Speed.Y * 0.3f, one.Speed.Z * 0.5f) : Vector3.Zero;
                one.Spin *= one.Speed == Vector3.Zero ? 0f : 0.5f;
            }
            if (one.Spin.LengthSquared() > 0.01f)
                one.Turned = (new Basis(one.Spin.Normalized(), one.Spin.Length() * dt) * one.Turned).Orthonormalized();
            var basis = (one.Turned * one.Stood).ScaledLocal(Vector3.One * one.Share * Mathf.Clamp((Lasts - one.Age) / Shrinks, 0.01f, 1f));
            one.Node.Transform = new Transform3D(basis, one.At - basis * one.Middle);
        }
    }
}
