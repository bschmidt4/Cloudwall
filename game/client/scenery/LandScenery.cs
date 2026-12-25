using System;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;
using Noise = Cloudwall.Shared.World.Noise;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Everything around the ground itself: cliffs, grass, trees, and islands drifting in the distance.
/// The trees, boulders and far islands are only for show until later milestones make them real.
/// </summary>
public partial class LandScenery : Node3D
{
    private readonly (IslandView View, float Speed)[] _far = [];

    public LandScenery() { }

    public LandScenery(TerrainMap map)
    {
        var land = map.Land;
        AddChild(new Cliffs(land));
        AddChild(new GrassField(map));

        var random = new Random((int)land.Seed);
        var groves = new Noise(land.Seed + 9);
        for (int i = 0; i < 900; i++)
        {
            float a = random.NextSingle() * MathF.Tau, r = MathF.Sqrt(random.NextSingle()) * land.Radius;
            float x = MathF.Cos(a) * r, z = MathF.Sin(a) * r;
            // Keep clear of the spawn area and the very edge
            if (r < 26f || !land.IsLand(x * 1.03f, z * 1.03f))
                continue;
            float grove = groves.Fractal(x * 0.014f, z * 0.014f, 2);
            Node3D? prop = grove > 0.16f && random.Next(3) == 0 ? Props.Tree(random)
                : random.Next(14) == 0 ? Props.Boulder(random, 0.5f + random.NextSingle() * random.NextSingle() * 2.6f) : null;
            if (prop == null)
                continue;
            prop.Position = new Vector3(x, land.SurfaceAt(x, z), z);
            AddChild(prop);
        }

        // Banks of cloud standing up out of the sea give it depth.
        for (int i = 0; i < 46; i++)
        {
            float a = i * 2.39996f, distance = land.Radius * 1.15f + 40f + i * i * 0.75f;
            var bank = Props.CloudBank(random, 45f + random.NextSingle() * 55f + i);
            bank.Position = new Vector3(MathF.Cos(a) * distance, -62f - random.NextSingle() * 22f, MathF.Sin(a) * distance);
            AddChild(bank);
        }

        _far = new (IslandView, float)[11];
        for (int i = 0; i < _far.Length; i++)
        {
            float a = i * 2.39996f + 0.35f, distance = land.Radius + 190f + i * 85f;
            var island = new IslandView((uint)(i + 20), 38f + random.NextSingle() * 60f)
            {
                Position = new Vector3(MathF.Cos(a) * distance, -8f + random.NextSingle() * 95f, MathF.Sin(a) * distance),
            };
            AddChild(island);
            _far[i] = (island, 0.7f + random.NextSingle() * 0.8f);
        }
    }

    public override void _Process(double delta)
    {
        foreach (var (view, speed) in _far)
        {
            // Drift slowly around the land.
            var tangent = new Vector3(-view.Position.Z, 0, view.Position.X).Normalized();
            view.Position += tangent * speed * (float)delta;
        }
    }
}
