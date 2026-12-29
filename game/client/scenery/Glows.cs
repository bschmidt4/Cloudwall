using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// What shines throws light on what is around it. Such lights cast no shadows and go out in the distance, so there can be many of them.
/// This part follows the viewer and puts lights over the lava nearby. Further away the ground only looks lit, see ground.gdshader.
/// </summary>
public partial class Glows(TerrainMap map) : Node3D
{
    private const float Cell = 9f, Range = 72f;
    private static readonly Color LavaLight = new(1f, 0.36f, 0.09f);
    public static readonly Color LotusLight = new(0.95f, 0.5f, 0.95f);

    private readonly Dictionary<(int X, int Z), OmniLight3D?> _lava = [];
    private float _clock, _wait;

    public Glows() : this(null!) { }

    /// <param name="range">How many meters it reaches.</param>
    /// <param name="far">From how far away it can be seen.</param>
    public static OmniLight3D Light(Color color, float range, float energy, float far = 45f) => new()
    {
        LightColor = color, OmniRange = range, LightEnergy = energy, OmniAttenuation = 1.2f, LightSpecular = 0f,
        DistanceFadeEnabled = true, DistanceFadeBegin = far, DistanceFadeLength = far * 0.3f,
    };

    /// <summary>The light of an item that shines, or null for most.</summary>
    public static OmniLight3D? Of(ItemKind kind) => kind switch
    {
        { Fruit: true } => Light(Art.Blades.ColorOf(kind.Color), 3f, 0.6f),
        // Small things, held close to the body
        { Family: FindSort.Luck, Find: { Made: true } luck } => luck.Of.Glow > 0f ? Light(Art.Blades.ColorOf(luck.Of.Color), 2.5f, 0.3f * luck.Of.Glow) : null,
        { Find: { Made: true } find } => find.Of.Glow > 0f ? Light(Art.Blades.ColorOf(find.Of.Color), 3f + 4f * find.Of.Glow, 0.4f + 1.1f * find.Of.Glow) : null,
        { Grants: not null } => Light(new Color(kind.Color << 8 | 0xFF), 4.5f, 1.3f),
        { Id: "staff_fire" } => Light(new Color(1f, 0.5f, 0.25f), 6f, 1.3f),
        { Id: "staff_wind" } => Light(new Color(0.5f, 1f, 0.8f), 5f, 1f),
        { Id: "staff_ward" } => Light(new Color(0.5f, 0.65f, 1f), 5f, 1f),
        { Id: "staff_leap" } => Light(new Color(1f, 0.85f, 0.4f), 5f, 1f),
        { Id: "sky_sword" or "sky_iron" } => Light(new Color(0.55f, 0.85f, 1f), 4f, 0.8f),
        { Id: "moonfin" or "cloud_silk" } => Light(new Color(0.6f, 0.85f, 1f), 3f, 0.5f),
        { Id: "ember_hide" or "ember_vest" } => Light(new Color(1f, 0.4f, 0.15f), 3f, 0.6f),
        { Id: "lotus" } => Light(LotusLight, 3f, 0.6f),
        _ => null,
    };

    // --- Lava ----------------------------------------------------------------------------------

    // The same as hash21 and vnoise in common.gdshaderinc, so that the lights are where the shader draws lava.
    private static float Fract(float v) => v - MathF.Floor(v);

    private static float Hash(float x, float y)
    {
        float a = Fract(x * 0.1031f), b = Fract(y * 0.1031f), c = a;
        float d = a * (b + 33.33f) + b * (c + 33.33f) + c * (a + 33.33f);
        return Fract((a + d + b + d) * (c + d));
    }

    private static float Noise(float x, float y)
    {
        float ix = MathF.Floor(x), iy = MathF.Floor(y), fx = x - ix, fy = y - iy;
        (fx, fy) = (fx * fx * (3f - 2f * fx), fy * fy * (3f - 2f * fy));
        return Mathf.Lerp(Mathf.Lerp(Hash(ix, iy), Hash(ix + 1f, iy), fx), Mathf.Lerp(Hash(ix, iy + 1f), Hash(ix + 1f, iy + 1f), fx), fy);
    }

    /// <summary>Whether the ground there is drawn as lava. Whatever is steep is bare rock.</summary>
    public static bool Hot(TerrainMap map, float x, float z)
    {
        if (map.Land.BiomeAt((int)MathF.Floor(x), (int)MathF.Floor(z)) != Biome.Volcanic || Noise(x * 0.021f + 3f, z * 0.021f + 3f) + (Noise(x * 0.35f, z * 0.35f) - 0.5f) * 0.12f < 0.73f)
            return false;
        float high = map.HeightAt(x, z);
        return new Vector2(map.HeightAt(x + 1f, z) - high, map.HeightAt(x, z + 1f) - high).Length() < 0.9f;
    }

    public override void _Process(double delta)
    {
        _clock += (float)delta;
        foreach (var ((x, z), light) in _lava)
            if (light != null)
                // As slowly as the lava itself
                light.LightEnergy = 3f + 0.6f * MathF.Sin(_clock * 0.8f + x * 0.9f + z * 1.2f);
        _wait -= (float)delta;
        if (_wait > 0f || GetViewport().GetCamera3D() is not { } camera)
            return;
        _wait = 0.4f;
        Vector3 eye = camera.GlobalPosition;
        float Away((int X, int Z) c) => new Vector2((c.X + 0.5f) * Cell - eye.X, (c.Z + 0.5f) * Cell - eye.Z).Length();
        foreach (var cell in _lava.Keys.Where(c => Away(c) > Range + Cell).ToList())
        {
            _lava.Remove(cell, out var old);
            old?.QueueFree();
        }
        const int reach = (int)(Range / Cell) + 1;
        int cx = (int)MathF.Floor(eye.X / Cell), cz = (int)MathF.Floor(eye.Z / Cell);
        var due = from x in Enumerable.Range(cx - reach, reach * 2 + 1) from z in Enumerable.Range(cz - reach, reach * 2 + 1)
                  where !_lava.ContainsKey((x, z)) && Away((x, z)) < Range orderby Away((x, z)) select (x, z);
        foreach (var cell in due.ToList())
        {
            float x = (cell.x + 0.5f) * Cell, z = (cell.z + 0.5f) * Cell;
            if (!Hot(map, x, z))
            {
                _lava[cell] = null;
                continue;
            }
            var light = _lava[cell] = Light(LavaLight, 16f, 3f, 55f);
            light.Position = new Vector3(x, map.HeightAt(x, z) + 1.6f, z);
            AddChild(light);
        }
    }
}
