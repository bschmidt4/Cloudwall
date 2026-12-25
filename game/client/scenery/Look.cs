using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Materials used in more than one place.</summary>
public static class Look
{
    public static ShaderMaterial Material(string shader, params (string Name, Variant Value)[] parameters)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{shader}.gdshader") };
        foreach (var (name, value) in parameters)
            m.SetShaderParameter(name, value);
        return m;
    }
}
