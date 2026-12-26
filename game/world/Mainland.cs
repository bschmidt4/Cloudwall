using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.World;

/// <summary>The mainland that ships with the game. Made by tools/Cloudwall.WorldGen.</summary>
public static class Mainland
{
    private static readonly Lazy<LandMap> Loaded = new(() =>
    {
        byte[] file = Godot.FileAccess.GetFileAsBytes("res://world/mainland.cwmap");
        return file.Length > 0 ? LandMap.Load(file)
            : throw new InvalidOperationException("world/mainland.cwmap is missing. Make it with tools/Cloudwall.WorldGen, or run: git lfs pull");
    });

    public static LandMap Map => Loaded.Value;
}
