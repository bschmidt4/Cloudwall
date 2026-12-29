using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// What the two legendary powers look and sound like: dust, clods and a deep rumble where the land rises, and glowing chains that hang from an island
/// for as long as someone holds it in its place.
/// </summary>
public partial class LegendField(ClientSession session, ChargeField effects, IslandField islands, Action<string, float> say) : Node3D
{
    private const int ChainsEach = 6, Links = 30;
    private const float LinkLength = 3.4f;
    private const double PuffEvery = 0.12, RumbleEvery = 0.7;
    private static readonly StandardMaterial3D Dust = new()
    {
        AlbedoColor = new Color(0.62f, 0.53f, 0.42f, 0.42f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
        AlbedoTexture = Soft(), VertexColorUseAsAlbedo = true,
    };
    private static readonly QuadMesh Puff = new() { Size = new Vector2(3.2f, 3.2f), Material = Dust };
    private static readonly BoxMesh Clod = new() { Size = new Vector3(0.3f, 0.22f, 0.26f), Material = new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.24f, 0.16f), Roughness = 1f } };
    private static readonly TorusMesh Link = new()
    {
        InnerRadius = 0.55f, OuterRadius = 1.1f, Rings = 8, RingSegments = 6,
        Material = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.62f, 0.62f), Metallic = 0.6f, Roughness = 0.35f, EmissionEnabled = true, Emission = new Color(0.48f, 0.85f, 0.78f), EmissionEnergyMultiplier = 1.1f },
    };

    private readonly Dictionary<ushort, (IslandView On, Node3D Chains)> _chains = [];
    private readonly Random _random = new();
    private double _puffs, _rumbles;

    public LegendField() : this(null!, null!, null!, null!) { }

    /// <summary>How many islands have chains now, and how many puffs of dust there were. For tests.</summary>
    public int Chained => _chains.Count;
    public int Puffs { get; private set; }
    /// <summary>How much the ground shakes under the camera, from 0 to 1.</summary>
    public float Shakes { get; private set; }

    public override void _Ready() => session.LegendSaid += OnSaid;
    public override void _ExitTree() => session.LegendSaid -= OnSaid;

    private static GradientTexture2D Soft() => new()
    {
        Width = 32, Height = 32, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
        Gradient = new Gradient { Offsets = [0f, 0.45f, 1f], Colors = [Colors.White, new Color(1f, 1f, 1f, 0.6f), new Color(1f, 1f, 1f, 0f)] },
    };

    private void OnSaid(LegendNote note) => say(note switch
    {
        LegendNote.TooFar => "Look at the ground closer to you.",
        LegendNote.Busy => "The land is already rising close by.",
        LegendNote.NoIsland => "Look at a cloud island, or stand on one.",
        LegendNote.Falling => "This island is falling. Nothing can hold it now.",
        LegendNote.HeldAlready => "This island is held already.",
        _ => "The island stands still.",
    }, 4f);

    /// <summary>For how long something rests, in words.</summary>
    public static string Rest(int seconds) => seconds >= 3600 ? $"{seconds / 3600} h{(seconds % 3600 >= 60 ? $" {seconds % 3600 / 60} min" : "")}" : seconds >= 60 ? $"{seconds / 60} min" : $"{seconds} s";

    /// <param name="tick">The server's tick for which islands are drawn.</param>
    /// <param name="eye">Where the camera is.</param>
    public void Draw(double tick, Vector3 eye, double delta)
    {
        Raise(eye, delta);
        foreach (var (id, (on, chains)) in _chains.ToList())
        {
            bool gone = !IsInstanceValid(on) || islands.Of(id) != on;
            if (!gone && session.Frames.Get(id)?.IsHeld(tick) == true)
            {
                // They shoot down when it stops.
                chains.Scale = new Vector3(1f, MathF.Min(1f, chains.Scale.Y + (float)delta * 0.7f), 1f);
                continue;
            }
            if (!gone)
                chains.QueueFree();
            _chains.Remove(id);
        }
        foreach (var frame in session.Frames.All)
            if (frame.IsHeld(tick) && !_chains.ContainsKey(frame.Id) && islands.Of(frame.Id) is { Shape: { } shape } view)
            {
                var chains = Chains(shape);
                view.AddChild(chains);
                _chains[frame.Id] = (view, chains);
                Sounds.At("ward-rises", view.GlobalPosition, 14f, 0.5f);
            }
    }

    private void Raise(Vector3 eye, double delta)
    {
        float shakes = 0f;
        (_puffs, _rumbles) = (_puffs - delta, _rumbles - delta);
        foreach (var rise in session.Rises)
        {
            if (rise.At == default || session.Terrain is not { } land)
                continue;
            var at = new Vector3(rise.At.X, land.StandingHeightAt(rise.At.X, rise.At.Y), rise.At.Y);
            if (!float.IsFinite(at.Y))
                at.Y = eye.Y;
            float far = at.DistanceTo(eye);
            shakes = MathF.Max(shakes, Mathf.Clamp(1.2f - far / 90f, 0f, 1f));
            if (_rumbles <= 0)
            {
                Sounds.At("spell-quake", at, 6f, 0.42f + _random.NextSingle() * 0.12f);
                Sounds.At("rock-breaks", at, 3f, 0.4f + _random.NextSingle() * 0.2f);
            }
            if (_puffs > 0 || far > 350f)
                continue;
            // Around the foot, where it breaks out of the old ground
            for (int i = 0; i < 4; i++)
            {
                float turn = _random.NextSingle() * Mathf.Tau, reach = Landrise.Narrow;
                while (reach < Landrise.Broad && rise.RisenAt(at.X + MathF.Cos(turn) * reach, at.Z + MathF.Sin(turn) * reach) > 0.4f)
                    reach += 1.5f;
                float x = at.X + MathF.Cos(turn) * reach, z = at.Z + MathF.Sin(turn) * reach, y = land.StandingHeightAt(x, z);
                if (!float.IsFinite(y))
                    continue;
                var foot = new Vector3(x, y + 0.4f, z);
                effects.Burst(foot, 5, 1.9, 0.6f, 2.4f, 0.5f, Puff, Vector3.Up, 70f, fades: true);
                effects.Burst(foot, 5, 1.0, 2.5f, 6.5f, -14f, Clod, Vector3.Up, 50f);
                Puffs++;
            }
        }
        if (_puffs <= 0)
            _puffs = PuffEvery;
        if (_rumbles <= 0)
            _rumbles = RumbleEvery;
        Shakes = Mathf.MoveToward(Shakes, shakes, (float)delta * 2f);
    }

    /// <summary>Chains from all around the underside of an island down into the clouds, thinner and thinner until nobody can see where they are made fast.</summary>
    private static Node3D Chains(IslandShape shape)
    {
        float size = Mathf.Clamp(shape.Radius / 22f, 1.6f, 5f);
        var many = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Link, InstanceCount = ChainsEach * Links };
        for (int c = 0; c < ChainsEach; c++)
        {
            float turn = (c + 0.5f) * Mathf.Tau / ChainsEach;
            var out_ = new Vector3(MathF.Cos(turn), 0f, MathF.Sin(turn));
            // Just inside its edge, in the rock
            float reach = shape.Radius;
            while (reach > 4f && float.IsNaN(shape.GroundAt(out_.X * (reach + 2f), out_.Z * (reach + 2f))))
                reach -= 1f;
            var from = out_ * reach + new Vector3(0f, (float.IsNaN(shape.GroundAt(out_.X * reach, out_.Z * reach)) ? 0f : shape.GroundAt(out_.X * reach, out_.Z * reach)) - 1.5f, 0f);
            var way = (Vector3.Down + out_ * 0.42f).Normalized();
            var side = way.Cross(out_).Normalized();
            for (int i = 0; i < Links; i++)
            {
                // Each link stands across the one before it, and is longer than it is wide.
                var across = i % 2 == 0 ? side : way.Cross(side).Normalized();
                float thin = size * (i > Links - 9 ? (Links - i) / 9f : 1f);
                var basis = new Basis(across * thin * 0.8f, across.Cross(way).Normalized() * thin * 1.2f, way * thin * 1.9f);
                many.SetInstanceTransform(c * Links + i, new Transform3D(basis, from + way * (i * LinkLength * 0.92f * size)));
            }
        }
        var node = new Node3D { Scale = new Vector3(1f, 0.02f, 1f) };
        node.AddChild(new MultiMeshInstance3D { Multimesh = many, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return node;
    }
}
