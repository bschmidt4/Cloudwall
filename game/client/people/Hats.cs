using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>
/// Makes room for hats. How far away the inside of a hat is gets measured once, in every direction from the middle of the skull. Hair and scalp that would
/// come through are pulled in, and less so the further they are from its rim. So no hat needs to know what kinds of hair there are.
/// </summary>
public static class Hats
{
    private const int Around = 96, Up = 48;
    /// <summary>Hair stays close to the rim for this many radians, or it would come through the hat on its way out. After that it hangs as it likes.</summary>
    private const float Close = 0.35f;
    /// <summary>How many meters further out something may be for every radian that it is away from the rim.</summary>
    private const float CloseSlope = 0.05f, HairSlope = 0.6f, SkinSlope = 2.5f;
    /// <summary>Between the hat and what is under it.</summary>
    private const float Gap = 0.004f;

    private sealed record Room(float[] ForHair, float[] ForSkin);

    private static readonly Dictionary<(Mesh, Figure), Room> Rooms = [];
    /// <summary>What is pressed is forgotten along with whoever it was made for.</summary>
    private static readonly ConditionalWeakTable<Mesh, Dictionary<Mesh, ArrayMesh>> Pressed = [];

    /// <summary>A head, hair or beard with a hat on it.</summary>
    /// <param name="layer">A mesh of a <see cref="Likeness"/>.</param>
    /// <param name="at">Where the middle of the hat is on the model at rest.</param>
    public static Mesh Under(Mesh layer, bool hair, Mesh hat, Vector3 at, Vector3 size, Figure figure)
    {
        var made = Pressed.GetOrCreateValue(layer);
        if (made.TryGetValue(hat, out var known))
            return known;
        var body = BaseBody.Of(figure);
        // Hats are where people stand, who look the other way than the plain body.
        var up = body.Stand * body.Up;
        var middle = (body.Stand * body.Seat(HeadShape.Skull) - at) / size;
        if (!Rooms.TryGetValue((hat, figure), out var room))
            Rooms[(hat, figure)] = room = Measure(hat, middle);
        var far = hair ? room.ForHair : room.ForSkin;
        // Hair is pressed together, so that its layers stay in order. Skin only gives way where it must.
        float free = hair ? 0.85f : 0.94f;
        var arrays = ((ArrayMesh)layer).SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var down = up.AffineInverse();
        for (int i = 0; i < points.Length; i++)
        {
            var way = (up * points[i] - at) / size - middle;
            float r = way.Length(), most = r < 1e-4f ? float.MaxValue : far[Bin(way / r)], first = most * free;
            if (r <= first)
                continue;
            float left = most - first;
            points[i] = down * ((middle + way / r * (first + left * (1f - MathF.Exp(-(r - first) / left)))) * size + at);
        }
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: Likeness.Format);
        return made[hat] = mesh;
    }

    private static int Bin(Vector3 way) =>
        Math.Clamp((int)(MathF.Acos(Math.Clamp(way.Y, -1f, 1f)) / MathF.PI * Up), 0, Up - 1) * Around + Math.Clamp((int)((MathF.Atan2(way.X, way.Z) / MathF.Tau + 0.5f) * Around), 0, Around - 1);

    private static Room Measure(Mesh hat, Vector3 middle)
    {
        var far = new float[Around * Up];
        Array.Fill(far, float.MaxValue);
        for (int surface = 0; surface < hat.GetSurfaceCount(); surface++)
        {
            var arrays = hat.SurfaceGetArrays(surface);
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var corners = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            for (int i = 0; i + 2 < corners.Length; i += 3)
            {
                Vector3 a = points[corners[i]] - middle, b = points[corners[i + 1]] - middle, c = points[corners[i + 2]] - middle;
                // Close enough together that no direction is left out
                int steps = Math.Clamp((int)(MathF.Max(a.DistanceTo(b), MathF.Max(b.DistanceTo(c), c.DistanceTo(a))) / 0.006f) + 1, 1, 60);
                for (int u = 0; u <= steps; u++)
                    for (int v = 0; v <= steps - u; v++)
                    {
                        var p = a + (b - a) * (u / (float)steps) + (c - a) * (v / (float)steps);
                        float r = p.Length();
                        if (r < 0.02f)
                            continue;
                        ref float known = ref far[Bin(p / r)];
                        known = MathF.Min(known, r - Gap);
                    }
            }
        }
        return new(Spread(far, a => CloseSlope * a + HairSlope * MathF.Max(0f, a - Close)), Spread(far, a => SkinSlope * a));
    }

    /// <summary>Beside the hat, what counts is the nearest part of it, and how far away that is.</summary>
    /// <param name="more">How many meters further out something may be, this many radians away.</param>
    private static float[] Spread(float[] from, Func<float, float> more)
    {
        var least = (float[])from.Clone();
        var away = new float[from.Length];
        for (int i = 0; i < away.Length; i++)
            away[i] = from[i] < float.MaxValue ? 0f : float.MaxValue;
        const float step = MathF.PI / Up;
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int y = 0; y < Up; y++)
            {
                float side = MathF.Tau / Around * MathF.Sin((y + 0.5f) * step);
                for (int x = 0; x < Around; x++)
                {
                    Near(y * Around + (x + 1) % Around, side);
                    Near(y * Around + (x + Around - 1) % Around, side);
                    // Over the top it goes on on the other side.
                    Near(y > 0 ? (y - 1) * Around + x : (x + Around / 2) % Around, step);
                    if (y < Up - 1)
                        Near((y + 1) * Around + x, step);

                    void Near(int other, float turn)
                    {
                        int own = y * Around + x;
                        if (away[other] < float.MaxValue && away[other] + turn < away[own] - 1e-4f)
                            (away[own], least[own], changed) = (away[other] + turn, least[other], true);
                    }
                }
            }
        }
        for (int i = 0; i < least.Length; i++)
            least[i] = least[i] < float.MaxValue ? least[i] + more(away[i]) : float.MaxValue;
        return least;
    }
}
