using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Everything around the ground itself: cliffs, water, grass, trees, and islands drifting in the distance.
/// The far islands are only for show, well beyond where real ones come and go.
/// </summary>
public partial class LandScenery : Node3D
{
    private readonly (IslandView View, float Speed)[] _far = [];

    private readonly PoisonAir _haze = null!;

    /// <param name="swell">How many times as wide as usual poison air lies.</param>
    public void Haze(float swell) => _haze.Swell = swell;

    public LandScenery() { }

    public LandScenery(TerrainMap map)
    {
        var land = map.Land;
        LandColors.Use(land);
        AddChild(new Cliffs(land));
        AddChild(new Water(land));
        AddChild(new GrassField(map));
        AddChild(new PropField(map));
        AddChild(_haze = new PoisonAir(map.Flora.Air));

        var random = new Random(4);
        // Banks of cloud standing up out of the sea give it depth.
        for (int i = 0; i < (land.Radius > 2000f ? 220 : 90); i++)
        {
            float a = i * 2.39996f, distance = land.Radius * 1.05f + 60f + i % 90 * (i % 90) * 0.2f;
            var bank = Props.CloudBank(random, 45f + random.NextSingle() * 55f + i);
            bank.Position = new Vector3(MathF.Cos(a) * distance, -62f - random.NextSingle() * 22f, MathF.Sin(a) * distance);
            AddChild(bank);
        }

        _far = new (IslandView, float)[land.Radius > 2000f ? 20 : 11];
        for (int i = 0; i < _far.Length; i++)
        {
            float a = i * 2.39996f + 0.35f, distance = land.Radius + 560f + i % 11 * 85f;
            var island = new IslandView((uint)(i + 20), 55f + random.NextSingle() * 80f, 0f)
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
