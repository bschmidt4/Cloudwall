using System;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Everything around the ground itself: cliffs, water, grass, trees, and islands drifting in the distance.
/// The far islands are only for show, well beyond where real ones come and go.
/// </summary>
public partial class LandScenery : Node3D
{

    private readonly PoisonAir _haze = null!;
    private readonly PropField _props = null!;

    /// <summary>Shows what a tool just did to a tree or boulder.</summary>
    public void Cut(PropId id) => _props.Cut(id);

    /// <param name="swell">How many times as wide as usual poison air lies.</param>
    public void Haze(float swell) => _haze.Swell = swell;

    public LandScenery() { }

    /// <param name="builds">What is built, and what is planted. Grass keeps off both.</param>
    /// <param name="cuts">What tools did to trees and boulders.</param>
    public LandScenery(TerrainMap map, BuildingMap? builds = null, CropMap? crops = null, Cuts? cuts = null)
    {
        var land = map.Land;
        LandColors.Use(land);
        AddChild(new Cliffs(land));
        AddChild(new Water(land));
        AddChild(new Ripples(land));
        AddChild(new GrassField(map));
        if (Sward.Can)
            AddChild(new LandSward(map, builds, crops));
        AddChild(_props = new PropField(map, cuts));
        AddChild(new Glows(map));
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
    }
}
