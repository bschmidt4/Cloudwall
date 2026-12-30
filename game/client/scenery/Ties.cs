using System;
using System.Collections.Generic;
using Godot;
using Type = Godot.RenderingDevice.UniformType;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>One thing that a program on the graphics card reads or writes, and at which place it expects it.</summary>
/// <param name="By">What a picture is read with, or nothing for everything else.</param>
public readonly record struct Tie(Type Type, int Place, Rid Id, Rid By = default);

/// <summary>
/// Hands things to programs on the graphics card. It is nearly always the same as for the picture before, so what was put together once is kept.
/// Making it anew each time left dozens of objects behind that take long to clean up. Only for the thread that draws.
/// </summary>
public static class Ties
{
    private static readonly Dictionary<Rid, List<(Tie[] Ties, Rid Set)>> Known = [];

    public static Rid Of(RenderingDevice device, Rid program, params ReadOnlySpan<Tie> ties)
    {
        if (!Known.TryGetValue(program, out var known))
            Known[program] = known = [];
        // When something in it goes away, such as a picture whose size has changed, it goes away as well.
        foreach (var (its, set) in known)
            if (ties.SequenceEqual(its) && device.UniformSetIsValid(set))
                return set;
        known.RemoveAll(k => !device.UniformSetIsValid(k.Set));
        var uniforms = new Godot.Collections.Array<RDUniform>();
        foreach (var tie in ties)
        {
            var uniform = new RDUniform { UniformType = tie.Type, Binding = tie.Place };
            if (tie.By.IsValid)
                uniform.AddId(tie.By);
            uniform.AddId(tie.Id);
            uniforms.Add(uniform);
        }
        var made = UniformSetCacheRD.GetCache(program, 0, uniforms);
        known.Add((ties.ToArray(), made));
        return made;
    }

    /// <summary>For when a program is given back.</summary>
    public static void Forget(Rid program) => Known.Remove(program);
}
