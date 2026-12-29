using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Materials and mesh building used in more than one place.</summary>
public static class Look
{
    public static ShaderMaterial Material(string shader, params (string Name, Variant Value)[] parameters)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{shader}.gdshader") };
        if (shader is "ground" or "rock")
            m.SetShaderParameter("pictures", Art.Arts.Stack("grounds"));
        foreach (var (name, value) in parameters)
            m.SetShaderParameter(name, value);
        return m;
    }

    // --- What meshes are made of ------------------------------------------------------------------

    private static readonly Dictionary<(ulong Mesh, int Surface), Godot.Collections.Array> Kept = [];

    /// <summary>Makes a mesh of what a tool holds, or adds it to one, and remembers what it is made of. Only for meshes that are made once and used again and again.</summary>
    public static ArrayMesh Commit(SurfaceTool tool, ArrayMesh? onto = null)
    {
        onto ??= new ArrayMesh();
        var arrays = tool.CommitToArrays();
        if (arrays[(int)Godot.Mesh.ArrayType.Vertex].VariantType == Variant.Type.Nil)
            return onto;
        Keep(onto, arrays);
        return onto;
    }

    /// <summary>Adds a surface to a mesh, and remembers it. See above.</summary>
    public static void Keep(ArrayMesh mesh, Godot.Collections.Array arrays)
    {
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        Kept[(mesh.GetInstanceId(), mesh.GetSurfaceCount() - 1)] = arrays;
    }

    /// <summary>Lets go of what one is made of, once it is not used any more.</summary>
    public static void Forget(Mesh mesh)
    {
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            Kept.Remove((mesh.GetInstanceId(), i));
    }

    /// <summary>What a surface is made of. The graphics card has to stop and wait whenever something is read back from it, so nothing that stays is asked for twice.</summary>
    /// <param name="stays">Whether the mesh is one of those that are used again and again. Those that come from files are.</param>
    public static Godot.Collections.Array ArraysOf(Mesh mesh, int surface, bool stays = false)
    {
        var key = (mesh.GetInstanceId(), surface);
        if (Kept.TryGetValue(key, out var known))
            return known;
        var arrays = mesh.SurfaceGetArrays(surface);
        if (stays || mesh.ResourcePath != "")
            Kept[key] = arrays;
        return arrays;
    }

    public static ArrayMesh Mesh(IEnumerable<Vector3> vertices, IEnumerable<Vector3> normals, IEnumerable<int> indices, IEnumerable<Color>? colors = null)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        Vector3[] points = [.. vertices];
        int[] corners = [.. indices];
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = points;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = corners;
        if (colors != null)
            arrays[(int)Godot.Mesh.ArrayType.Color] = colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        RayScene.Remember(mesh, points, corners);
        return mesh;
    }
}
