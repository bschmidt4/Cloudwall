using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World.Towns;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// The models from art/kit, as plain numbers. A town copies them into its own few meshes instead of drawing each on its own, so a thousand
/// windows cost no more than a thousand boxes.
/// </summary>
public static class KitModels
{
    /// <summary>What has one stuff and one color within a model.</summary>
    public sealed record Piece(Stuff Stuff, Paint Paint, Vector3[] Points, Vector3[] Normals, Vector2[] At, Color[] Colors, int[] Corners);

    private static readonly Lazy<Dictionary<Kit, Piece[]>> Known = new(Read);

    /// <summary>Reads all of them, which only works on the main thread. Has to come before the first town.</summary>
    public static void Prepare() => _ = Known.Value;

    public static Piece[] Of(Kit kit) => Known.Value.GetValueOrDefault(kit) ?? [];

    private static Dictionary<Kit, Piece[]> Read()
    {
        // No mesh can have more than 256 surfaces, so there are several.
        static string File(int i) => $"res://assets/models/kit{(i > 1 ? $"-{i}" : "")}.res";
        var pieces = new List<(Kit Kit, Piece Piece)>();
        var there = new HashSet<Kit>();
        for (int i = 1; ResourceLoader.Exists(File(i)); i++)
            Read(ResourceLoader.Load<ArrayMesh>(File(i)), File(i), pieces, there);
        var missing = Enum.GetValues<Kit>().Where(k => k != Kit.None && !there.Contains(k)).ToList();
        if (missing.Count > 0)
            GD.PushError($"No model of {string.Join(", ", missing)}. tools/bake-kit.sh makes them.");
        return pieces.GroupBy(p => p.Kit, p => p.Piece).ToDictionary(g => g.Key, g => g.ToArray());
    }

    private static void Read(ArrayMesh mesh, string path, List<(Kit Kit, Piece Piece)> pieces, HashSet<Kit> there)
    {
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            // Such as Barrel/Planks.Wood
            string[] name = mesh.SurfaceGetName(s).Split('/', '.');
            if (name.Length < 3 || !Enum.TryParse(name[0], out Kit kit) || !Enum.TryParse(name[1], out Stuff stuff) || !Enum.TryParse(name[2], out Paint paint))
            {
                GD.PushError($"{path}: nothing is called {mesh.SurfaceGetName(s)}");
                continue;
            }
            there.Add(kit);
            var arrays = mesh.SurfaceGetArrays(s);
            // Without a graphics card nothing is kept.
            if (arrays.Count == 0)
                continue;
            pieces.Add((kit, new Piece(stuff, paint, arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(), arrays[(int)Mesh.ArrayType.Normal].AsVector3Array(), arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array(),
                arrays[(int)Mesh.ArrayType.Color].AsColorArray(), arrays[(int)Mesh.ArrayType.Index].AsInt32Array())));
        }
    }
}
