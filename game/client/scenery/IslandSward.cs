using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Blades of grass on an island. They drift along with it, and so do the paths that people leave in them.</summary>
public partial class IslandSward(IslandShape shape) : Sward
{
    private Vector3 _was;
    private bool _known;

    public IslandSward() : this(null!) { }

    public override void _Process(double delta)
    {
        if (_known && GlobalPosition != _was)
            Wake.Carry(_was, shape.Radius * 1.3f, GlobalPosition - _was);
        (_was, _known) = (GlobalPosition, true);
        if (GetViewport().GetCamera3D() is { } camera)
            Lay(camera.GlobalPosition - GlobalPosition);
    }

    protected override bool Has((int X, int Z) key)
    {
        // The corner that is nearest to the middle
        float x = MathF.Max(MathF.Max(key.X * Soil.Size, -(key.X + 1) * Soil.Size), 0f), z = MathF.Max(MathF.Max(key.Z * Soil.Size, -(key.Z + 1) * Soil.Size), 0f);
        return x * x + z * z < shape.Radius * shape.Radius * 1.7f;
    }

    protected override void Fill(Soil soil, (int X, int Z) key)
    {
        soil.Begin(key, (x, z) => shape.GroundAt(x, z));
        var (tint, blades, snowy) = LandColors.GrassOf(shape.Biome);
        if (shape.Nature is { } nature)
            (tint, blades) = (new Color(nature.Grass.X, nature.Grass.Y, nature.Grass.Z), new LandColors.Blades(nature.Blades.Grows, nature.Blades.Tall, nature.Blades.Dry));
        for (int z = 0; z < Soil.Row; z++)
            for (int x = 0; x < Soil.Row; x++)
            {
                if (!float.IsFinite(soil.Height(x, z)))
                    continue;
                if (shape.ByCove(new System.Numerics.Vector2(key.X * Soil.Size + x, key.Z * Soil.Size + z), -0.4f))
                    continue;
                var slope = soil.Slope(x, z);
                float level = 1f / MathF.Sqrt(1f + slope.X * slope.X + slope.Z * slope.Z);
                int wx = key.X * Soil.Size + x, wz = key.Z * Soil.Size + z;
                float tall = blades.Tall * (0.86f + 0.55f * MathF.Max(0f, MathF.Sin(wx * 0.11f) * MathF.Sin(wz * 0.13f + 1f)));
                // Islands in the mountains lie under snow.
                soil.Sow(x, z, blades.Grows * (1f - 0.95f * snowy) * (1f - Mathf.SmoothStep(0.13f, 0.24f, 1f - level)), tall, blades.Dry, tint);
            }
        // Around buildings all of their plot is trodden down.
        foreach (var plot in (shape.Town ?? shape.Relic)?.Plots ?? [])
            soil.Clear(new Vector2(plot.At.X, plot.At.Y), new Vector2(plot.Half.X, plot.Half.Y), plot.Yaw);
        foreach (var wall in shape.Town != null ? [] : shape.Walls)
        {
            if (wall.Center.Y - wall.Size.Y / 2f is var foot && shape.GroundAt(wall.Center.X, wall.Center.Z) is var ground && foot > ground + 0.5f)
                continue;
            var along = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, wall.Turn);
            soil.Clear(new Vector2(wall.Center.X, wall.Center.Z), new Vector2(wall.Size.X / 2f + 0.3f, wall.Size.Z / 2f + 0.3f), MathF.Atan2(-along.Z, along.X));
        }
        foreach (var step in shape.Stream)
            soil.Clear(new Vector2(step.At.X, step.At.Y), step.Half + 0.1f);
        foreach (var square in shape.Embers?.Squares.Keys ?? [])
            soil.Clear(Shared.Sim.Wildfire.MiddleOf(square) is var burnt ? new Vector2(burnt.X, burnt.Y) : default, 1.35f);
        foreach (var p in shape.Rooted)
            soil.Clear(new Vector2(p.Position.X, p.Position.Z), p.Radius);
    }
}
