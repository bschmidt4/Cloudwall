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

    public static ArrayMesh Mesh(IEnumerable<Vector3> vertices, IEnumerable<Vector3> normals, IEnumerable<int> indices, IEnumerable<Color>? colors = null)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = indices.ToArray();
        if (colors != null)
            arrays[(int)Godot.Mesh.ArrayType.Color] = colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
