using System;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Server;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Server;

/// <summary>For load tests: covers the area around the first start point with houses, so many meters apart.</summary>
public static class HouseTest
{
    public static void Build(GameServer server, TerrainMap map, GameData data, int pieces, float apart, bool doors = true, string owner = "load test")
    {
        var plan = SampleHouse.Pieces().Where(p => doors || p.Item != "wood_door").Select(p => (data.PieceOf(data.Find(p.Item))!, p.At)).ToList();
        var middle = map.Land.Starts[0];
        const float grid = PieceForm.Grid;
        int side = (int)MathF.Ceiling(MathF.Sqrt((float)pieces / plan.Count)), houses = 0;
        for (int i = 0; server.Builds!.Count < pieces && i < side * side * 4; i++)
        {
            // Rings around the middle, but never on top of where people arrive
            float a = i * 2.4f, r = 20f + MathF.Sqrt(i) * apart * 0.6f, x = middle.X + MathF.Cos(a) * r, z = middle.Z + MathF.Sin(a) * r;
            float highest = float.NegativeInfinity;
            for (int dx = -1; dx <= 2; dx++)
                for (int dz = -2; dz <= 3; dz++)
                    highest = MathF.Max(highest, map.HeightAt(x + dx * grid, z + dz * grid));
            if (!float.IsFinite(highest) || map.Land.HasWater((int)x, (int)z))
                continue;
            server.AddBuilding(new NVector3(x, highest + 0.15f, z), 0f, plan, owner);
            houses++;
        }
        GD.Print($"[server] built {houses} houses with {server.Builds.Count} pieces");
    }
}
