using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Pale green haze over the hollows in the swamp, so that everyone can see where the air is poison.</summary>
public partial class PoisonAir : Node3D
{
    private const float Range = 260f;
    private const int Puffs = 16;

    private static readonly Mesh Puff = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 20, Rings = 10 };
    private readonly BadAir _air = null!;
    private static readonly Lazy<Material> Haze = new(() => Look.Material("poison_air"));
    private readonly Dictionary<(int X, int Z), Node3D> _hollows = [];

    public PoisonAir() { }

    public PoisonAir(BadAir air) => _air = air;

    /// <summary>How many times as wide as usual it lies. Fog makes it swell.</summary>
    public float Swell { get; set; } = 1f;

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        Vector3 eye = camera.GlobalPosition;
        var near = _air.Near(eye.X, eye.Z, Range).ToDictionary(h => h.Cell, h => h.Hollow);
        foreach (var gone in _hollows.Keys.Where(k => !near.ContainsKey(k)).ToList())
        {
            _hollows.Remove(gone, out var node);
            node!.QueueFree();
        }
        foreach (var (cell, hollow) in near)
            if (!_hollows.ContainsKey(cell))
                AddChild(_hollows[cell] = Build(cell, hollow));
        foreach (var node in _hollows.Values)
            node.Scale = new Vector3(Swell, 1f, Swell);
    }

    /// <summary>The haze over one of them.</summary>
    public static Node3D Build((int X, int Z) cell, in BadAir.Hollow hollow)
    {
        var random = new Random(cell.X * 7919 + cell.Z);
        var node = new Node3D { Position = hollow.At.ToGodot() };
        for (int i = 0; i < Puffs; i++)
        {
            // Spread evenly over a disk. It ends where the harm does.
            float away = hollow.Radius * MathF.Sqrt((i + 0.5f) / Puffs), turn = i * 2.39996f + random.NextSingle() * 0.4f, size = hollow.Radius * 0.36f;
            away = MathF.Min(away, hollow.Radius - size * 0.8f);
            node.AddChild(new MeshInstance3D
            {
                Mesh = Puff, MaterialOverride = Haze.Value, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(MathF.Cos(turn) * away, 0.5f + random.NextSingle() * 0.7f, MathF.Sin(turn) * away),
                Scale = new Vector3(size, BadAir.Depth * 0.6f, size),
            });
        }
        return node;
    }
}
