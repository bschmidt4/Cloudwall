using System;
using System.Collections.Generic;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Blades of grass on the mainland. They keep off roads, bare rock, snow, water, crops, and whatever is built.</summary>
public partial class LandSward : Sward
{
    private readonly TerrainMap _map = null!;
    private readonly BuildingMap? _builds;
    private readonly CropMap? _crops;

    public LandSward() { }

    public LandSward(TerrainMap map, BuildingMap? builds, CropMap? crops) => (_map, _builds, _crops) = (map, builds, crops);

    private void Dug(GroundRect r) => Renew(r.MinX - 2, r.MinZ - 2, r.MaxX + 2, r.MaxZ + 2);

    private void Built(Building building, Piece piece)
    {
        foreach (var box in building.BoxesOf(piece))
            Renew(box.Center.X - box.Size.Length() / 2f, box.Center.Z - box.Size.Length() / 2f, box.Center.X + box.Size.Length() / 2f, box.Center.Z + box.Size.Length() / 2f);
    }

    private void Planted((int X, int Z) tile) => Renew(tile.X * TerrainMap.TileSize, tile.Z * TerrainMap.TileSize, (tile.X + 1) * TerrainMap.TileSize - 1, (tile.Z + 1) * TerrainMap.TileSize - 1);

    public override void _EnterTree()
    {
        base._EnterTree();
        Wake.Begin();
        _map.Changed += Dug;
        if (_builds != null)
        {
            _builds.Added += Built;
            _builds.Removed += Built;
        }
        if (_crops != null)
            _crops.Changed += Planted;
    }

    public override void _ExitTree()
    {
        base._ExitTree();
        _map.Changed -= Dug;
        if (_builds != null)
        {
            _builds.Added -= Built;
            _builds.Removed -= Built;
        }
        if (_crops != null)
            _crops.Changed -= Planted;
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        Wake.Flow((float)delta, camera.GlobalPosition);
        Lay(camera.GlobalPosition);
    }

    protected override bool Has((int X, int Z) key)
    {
        float x = (key.X + 0.5f) * Soil.Size, z = (key.Z + 0.5f) * Soil.Size;
        return MathF.Sqrt(x * x + z * z) < _map.Land.Radius * 1.12f + Soil.Size;
    }

    /// <summary>How much of the ground around each point of a square is road, softened as in <see cref="GroundView"/>.</summary>
    private readonly int[] _roads = new int[(Soil.Row + 5) * (Soil.Row + 5)];

    protected override void Fill(Soil soil, (int X, int Z) key)
    {
        const int size = Soil.Size, row = Soil.Row, wide = row + 5;
        int ox = key.X * size, oz = key.Z * size;
        soil.Begin(key, _map.HeightAt);
        var land = _map.Land;
        // Each says how many there are to the left of it and above.
        for (int z = 1; z < wide; z++)
            for (int x = 1, along = 0; x < wide; x++)
            {
                along += land.IsRoad(ox + x - 3, oz + z - 3) ? 1 : 0;
                _roads[z * wide + x] = _roads[(z - 1) * wide + x] + along;
            }
        bool roads = _roads[^1] > 0;
        for (int z = 0; z < row; z++)
            for (int x = 0; x < row; x++)
            {
                float height = soil.Height(x, z), grows = 0f;
                int wx = ox + x, wz = oz + z;
                if (!float.IsFinite(height))
                    continue;
                var (tint, blades, snowy) = LandColors.GrassAt(wx, wz);
                if (blades.Grows > 0.01f)
                {
                    var slope = soil.Slope(x, z);
                    float level = 1f / MathF.Sqrt(1f + slope.X * slope.X + slope.Z * slope.Z);
                    grows = blades.Grows * (1f - Mathf.SmoothStep(0.13f, 0.24f, 1f - level));
                    if (roads)
                    {
                        int right = x + 5, bottom = z + 5;
                        grows *= 1f - Mathf.SmoothStep(0.05f, 0.5f, (_roads[bottom * wide + right] - _roads[z * wide + right] - _roads[bottom * wide + x] + _roads[z * wide + x]) / 25f);
                    }
                    if (snowy > 0f)
                        grows *= 1f - snowy * Mathf.SmoothStep(52f, 66f, height);
                    // Thinner toward the shore, and none under water
                    if (land.WaterAt(wx, wz) is var water && water > height - 0.6f)
                        grows *= Mathf.Clamp((height - water) / 0.6f, 0f, 1f);
                }
                // Drifts of long grass among the short
                float tall = blades.Tall * (0.86f + 0.55f * MathF.Max(0f, MathF.Sin(wx * 0.11f) * MathF.Sin(wz * 0.13f + 1f)));
                soil.Sow(x, z, grows, tall, blades.Dry, tint);
            }
        Clear(soil, ox, oz);
    }

    /// <summary>Makes room for what stands on the ground, and for what someone may want to find there.</summary>
    private void Clear(Soil soil, int ox, int oz)
    {
        const int size = Soil.Size;
        foreach (var c in _map.Cellars)
            if (c.X - 1 < ox + size && c.X + c.Width + 1 > ox && c.Z - 1 < oz + size && c.Z + 6 > oz)
                soil.Clear(new Vector2(c.X + c.Width / 2f, c.Z + 2.5f), new Vector2(c.Width / 2f + 1f, 3.5f));
        var tile = TerrainMap.TileOf(ox, oz);
        foreach (var small in _map.Flora.FindsIn(tile))
            soil.Clear(new Vector2(small.Position.X, small.Position.Z), 0.55f);
        foreach (var plant in _map.Flora.PlantsIn(tile))
            soil.Clear(new Vector2(plant.Position.X, plant.Position.Z), 0.45f);
        if (_crops != null)
            foreach (var (x, z) in _crops.In(tile))
                soil.Clear(new Vector2(x + 0.5f, z + 0.5f), new Vector2(0.75f, 0.75f));
        if (_builds == null)
            return;
        var middle = new System.Numerics.Vector3(ox + size / 2f, 0f, oz + size / 2f);
        foreach (var building in _builds.Near(middle, size * 0.75f))
            foreach (var piece in building.Pieces)
                foreach (var box in building.BoxesOf(piece))
                {
                    var (at, half) = (box.Center, box.Size / 2f);
                    // What leans is taken for as wide as it is long.
                    var up = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, box.Turn);
                    float tall = up.Y > 0.99f ? half.Y : half.Length();
                    if (_map.HeightAt(at.X, at.Z) is var ground && (at.Y - tall > ground + 0.5f || at.Y + tall < ground - 0.3f))
                        continue;
                    var along = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, box.Turn);
                    soil.Clear(new Vector2(at.X, at.Z), new Vector2(half.X + 0.2f, half.Z + 0.2f), MathF.Atan2(-along.Z, along.X));
                }
    }
}
