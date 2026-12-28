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
        const string path = "res://assets/models/kit.res";
        if (!ResourceLoader.Exists(path) || ResourceLoader.Load<ArrayMesh>(path) is not { } mesh)
        {
            GD.PushError($"{path} is missing. tools/bake-kit.sh makes it.");
            return [];
        }
        var pieces = new List<(Kit Kit, Piece Piece)>();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            // Such as Barrel/Planks.Wood
            string[] name = mesh.SurfaceGetName(s).Split('/', '.');
            if (name.Length < 3 || !Enum.TryParse(name[0], out Kit kit) || !Enum.TryParse(name[1], out Stuff stuff) || !Enum.TryParse(name[2], out Paint paint))
            {
                GD.PushError($"{path}: nothing is called {mesh.SurfaceGetName(s)}");
                continue;
            }
            var arrays = mesh.SurfaceGetArrays(s);
            // Without a graphics card nothing is kept.
            if (arrays.Count == 0)
                continue;
            pieces.Add((kit, new Piece(stuff, paint, arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(), arrays[(int)Mesh.ArrayType.Normal].AsVector3Array(), arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array(),
                arrays[(int)Mesh.ArrayType.Color].AsColorArray(), arrays[(int)Mesh.ArrayType.Index].AsInt32Array())));
        }
        return pieces.GroupBy(p => p.Kit, p => p.Piece).ToDictionary(g => g.Key, g => g.ToArray());
    }
}
