using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// Works out the ground of an island. This is done on the side, so nothing in this class may load anything: that has to wait for the main
/// thread, and if that is waiting for this class, neither ever goes on.
/// </summary>
internal static class IslandShell
{
    /// <summary>What one side of the ground is made of.</summary>
    internal sealed record Shell(Vector3[] Points, Vector3[] Normals, int[] Corners);

    private static readonly ConditionalWeakTable<IslandShape, Tuple<Shell, Shell>> Shells = new();

    /// <summary>The ground of an island from above and from below. Takes a while, so it is best worked out on the side.</summary>
    internal static Tuple<Shell, Shell> SidesOf(IslandShape shape) => Shells.GetValue(shape, static s =>
        Tuple.Create(ShellOf(s, 0, s.TopIndexCount), ShellOf(s, s.TopIndexCount, s.Indices.Length - s.TopIndexCount)));

    private static Shell ShellOf(IslandShape shape, int first, int count)
    {
        // Rounded over every edge, as if all corners at the same place were one
        var (points, sums, corners, seen) = (new List<Vector3>(), new List<Vector3>(), new int[count], new Dictionary<Vector3, int>());
        for (int i = 0; i < count; i++)
        {
            var at = shape.Vertices[shape.Indices[first + i]].ToGodot();
            if (!seen.TryGetValue(at, out corners[i]))
            {
                seen[at] = corners[i] = points.Count;
                points.Add(at);
                sums.Add(Vector3.Zero);
            }
        }
        for (int i = 0; i + 2 < count; i += 3)
        {
            Vector3 a = points[corners[i]], b = points[corners[i + 1]], c = points[corners[i + 2]];
            var facing = (a - c).Cross(a - b).Normalized();
            for (int k = 0; k < 3; k++)
                sums[corners[i + k]] += facing;
        }
        return new Shell([.. points], [.. sums.Select(n => n.Normalized())], corners);
    }
}
