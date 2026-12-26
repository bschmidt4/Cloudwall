using System;
using Cloudwall.Shared.World;

namespace Cloudwall.Game.World;

/// <summary>The lands that ship with the game. Made by tools/Cloudwall.WorldGen.</summary>
public static class Mainland
{
    private static readonly Lazy<LandMap> Full = new(() => Load("mainland")), Test = new(() => Load("testland"));

    private static LandMap Load(string name)
    {
        byte[] file = Godot.FileAccess.GetFileAsBytes($"res://world/{name}.cwmap");
        return file.Length > 0 ? LandMap.Load(file)
            : throw new InvalidOperationException($"world/{name}.cwmap is missing. Make it with tools/Cloudwall.WorldGen, or run: git lfs pull");
    }

    private static readonly Lazy<RoadMap> Roads = new(() => RoadMap.Read(Godot.FileAccess.GetFileAsString("res://world/mainland.cwroads")));

    /// <summary>The old roads of a land, or null if it has none.</summary>
    public static RoadMap? RoadsOf(LandMap land) => land.Id == Map.Id ? Roads.Value : null;

    /// <summary>The mainland of 8 km.</summary>
    public static LandMap Map => Full.Value;
    /// <summary>The first land, of 2 km. Worlds from before the large one still open with it, and the automatic checks use it.</summary>
    public static LandMap TestLand => Test.Value;

    /// <summary>The land with this fingerprint, or null if this version of the game doesn't have it.</summary>
    public static LandMap? Find(ulong id) => Map.Id == id ? Map : TestLand.Id == id ? TestLand : null;
}
