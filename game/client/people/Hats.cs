using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>
/// Fits hats to heads as real ones are: each has a band, which goes around the measured skull, and a crown that the top of the skull goes into. Whatever stands
/// out from the band, such as a brim, only moves with it and keeps its size. Hair is hidden by what encloses a head, and pressed in by everything else.
/// </summary>
public static class Hats
{
    /// <param name="Band">How high the band is in the model, how far it is from the middle to its inside at the side and in front, and where that middle lies. Hats look along -Z.</param>
    /// <param name="Top">How high the inside of the crown is.</param>
    /// <param name="Sits">Where the band lies on the plain head. See <see cref="HeadShape"/>.</param>
    /// <param name="Hair">Whether hair can be seen under it, and beards.</param>
    public sealed record Kind(float Band, float Wide, float Deep, float Middle, float Top, float Sits, bool Hair, bool Beard = true, bool Mask = false);

    public static Kind Of(ItemKind hat, in Find find) => find.Made ? Headgear.Fits(find) : Of(hat.Id);

    private static Kind Of(string id) => id switch
    {
        "straw_hat" => new(0.022f, 0.098f, 0.099f, 0f, 0.119f, 0.225f, true),
        "hide_cap" => new(0.165f, 0.107f, 0.137f, 0.062f, 0.296f, 0.225f, true),
        "scale_cap" => new(0.140f, 0.093f, 0.102f, 0.002f, 0.268f, 0.20f, false),
        "sky_cap" => new(0.150f, 0.094f, 0.110f, 0.003f, 0.262f, 0.20f, false),
        "reed_mask" => new(0f, 0.1f, 0.1f, 0f, 0.1f, 0.2f, true, false, true),
        _ => new(0.125f, 0.105f, 0.136f, -0.002f, 0.274f, 0.20f, false),
    };

    /// <summary>How a hat has to be stretched for someone, and where it goes.</summary>
    private readonly record struct Fit(Kind Kind, Vector3 Size, Vector3 At)
    {
        /// <summary>From the model of the hat to where it is on the model of a person at rest.</summary>
        public Vector3 Put(Vector3 p)
        {
            var (edge, _) = Edge(p.X, p.Z - Kind.Middle);
            return At + new Vector3(edge.X * Size.X + p.X - edge.X, (p.Y - Kind.Band) * Size.Y, edge.Y * Size.Z + p.Z - Kind.Middle - edge.Y);
        }

        public Vector3 Back(Vector3 p)
        {
            p -= At;
            // The band lies in the same direction from its middle once both are measured in bands.
            var way = new Vector2(p.X / (Kind.Wide * Size.X), p.Z / (Kind.Deep * Size.Z));
            float out_ = way.Length(), y = p.Y / Size.Y + Kind.Band;
            if (out_ <= 1f)
                return new Vector3(p.X / Size.X, y, p.Z / Size.Z + Kind.Middle);
            var edge = new Vector2(way.X / out_ * Kind.Wide, way.Y / out_ * Kind.Deep);
            return new Vector3(p.X - edge.X * Size.X + edge.X, y, p.Z - edge.Y * Size.Z + edge.Y + Kind.Middle);
        }

        /// <summary>The place itself if it is inside of the band, or else the band on the way to it.</summary>
        private (Vector2 At, float Out) Edge(float x, float z)
        {
            var way = new Vector2(x / Kind.Wide, z / Kind.Deep);
            float far = way.Length();
            return far <= 1f ? (new(x, z), far) : (new(way.X / far * Kind.Wide, way.Y / far * Kind.Deep), far);
        }
    }

    private const int Around = 96, Up = 48;
    /// <summary>Hair stays close to the rim for this many radians, or it would come through the hat on its way out. After that it hangs as it likes.</summary>
    private const float Close = 0.35f;
    /// <summary>How many meters further out something may be for every radian that it is away from the rim.</summary>
    private const float CloseSlope = 0.05f, HairSlope = 0.6f, SkinSlope = 2.5f;
    /// <summary>Between the hat and what is under it.</summary>
    private const float Gap = 0.004f;

    private sealed record Room(float[] ForHair, float[] ForSkin);

    private static readonly ConditionalWeakTable<Mesh, Room> Rooms = [];

    private sealed class Made
    {
        public readonly Dictionary<Mesh, (Fit Fit, ArrayMesh Hat)> Hats = [];
        public readonly Dictionary<Mesh, ArrayMesh> Under = [];
    }

    /// <summary>What is made for someone is forgotten along with them.</summary>
    private static readonly ConditionalWeakTable<Mesh, Made> Known = [];

    private static Transform3D UpOf(Figure figure) => BaseBody.Of(figure).Stand * BaseBody.Of(figure).Up;

    /// <summary>A hat for this head, already where it belongs on the model at rest.</summary>
    public static ArrayMesh For(Likeness who, Kind kind, Mesh hat)
    {
        var made = Known.GetOrCreateValue(who.Head);
        if (made.Hats.TryGetValue(hat, out var known))
            return known.Hat;
        var fit = Measure(who, kind);
        // There is no end to what can be found.
        if (made.Hats.Count >= 8)
            made.Hats.Clear();
        if (kind.Mask)
        {
            var mask = MaskFor(who);
            made.Hats[hat] = (fit, mask);
            return mask;
        }
        var mesh = new ArrayMesh();
        for (int surface = 0; surface < hat.GetSurfaceCount(); surface++)
        {
            var arrays = hat.SurfaceGetArrays(surface);
            arrays[(int)Mesh.ArrayType.Vertex] = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Select(p => fit.Put(p)).ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(surface, hat.SurfaceGetMaterial(surface));
        }
        made.Hats[hat] = (fit, mesh);
        return mesh;
    }

    /// <summary>Laid over the face of someone.</summary>
    public static ArrayMesh MaskFor(Likeness who)
    {
        var up = UpOf(who.Guise.Figure);
        var arrays = who.Head.SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Select(p => up * p).ToArray();
        var plain = arrays[(int)Mesh.ArrayType.Custom0].AsFloat32Array();
        return FaceMask.Lay([.. arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Select(i => points[i])], y => HeightOf(points, plain, y));
    }

    /// <summary>How high a height of the plain head is in the face of someone.</summary>
    private static float HeightOf(Vector3[] points, float[] plain, float at)
    {
        float sum = 0f, all = 0f;
        for (int i = 0; i < points.Length; i++)
            if (plain[i * 3 + 2] > 0.05f && MathF.Abs(plain[i * 3 + 1] - at) < 0.03f)
            {
                float counts = 0.031f - MathF.Abs(plain[i * 3 + 1] - at);
                (sum, all) = (sum + (points[i].Y - 0.325f * (plain[i * 3 + 1] - at)) * counts, all + counts);
            }
        return all > 0f ? sum / all : points.Max(p => p.Y);
    }

    /// <summary>Takes the measure of a head as a hatter would, around it and over the top.</summary>
    private static Fit Measure(Likeness who, Kind kind)
    {
        var up = UpOf(who.Guise.Figure);
        var arrays = who.Head.SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var plain = arrays[(int)Mesh.ArrayType.Custom0].AsFloat32Array();
        var skull = new List<Vector3>();
        float high = 0f;
        int near = 0;
        for (int i = 0; i < points.Length; i++)
        {
            float y = plain[i * 3 + 1];
            if (MathF.Abs(y - kind.Sits) < 0.02f && plain[i * 3 + 2] > 0.05f)
                (high, near) = (high + (up * points[i]).Y, near + 1);
            // Without the ears
            if (y > MathF.Max(kind.Sits, 0.17f) - 0.01f)
                skull.Add(up * points[i]);
        }
        high /= Math.Max(1, near);
        float wide = skull.Max(p => MathF.Abs(p.X)), front = skull.Min(p => p.Z), back = skull.Max(p => p.Z), top = skull.Max(p => p.Y), middle = (front + back) / 2f, deep = (back - front) / 2f;
        // A head is not quite an oval.
        float corner = Math.Clamp(skull.Max(p => new Vector2(p.X / wide, (p.Z - middle) / deep).Length()), 1f, 1.12f);
        float pad = !kind.Hair || who.Hair == null || HairCut.IsFlat(who.Guise.Hair) ? 0.006f : 0.011f;
        float x = (wide * corner + pad) / kind.Wide, z = (deep * corner + pad) / kind.Deep;
        // The crown is as high as it was made in proportion, or higher if the skull needs it.
        float y2 = MathF.Max((x + z) / 2f * 0.92f, (top + pad - high) / (kind.Top - kind.Band));
        return new(kind, new Vector3(x, y2, z), new Vector3(0f, high, middle));
    }

    /// <summary>A head, hair or beard with a hat on it, or null if nothing of it can be seen.</summary>
    /// <param name="layer">One of the meshes of this likeness.</param>
    public static Mesh? Under(Likeness who, Mesh layer, Kind kind, Mesh hat)
    {
        bool hair = layer != who.Head;
        if (layer == who.Hair && !kind.Hair || layer == who.Beard && !kind.Beard)
            return null;
        // A mask only covers what lies under it.
        if (kind.Mask)
            return layer;
        For(who, kind, hat);
        var fit = Known.GetOrCreateValue(who.Head).Hats[hat].Fit;
        var made = Known.GetOrCreateValue(layer);
        if (made.Under.TryGetValue(hat, out var known))
            return known;
        if (made.Under.Count >= 8)
            made.Under.Clear();
        // The middle of the skull
        var middle = new Vector3(0f, kind.Band - 0.02f, kind.Middle);
        if (!Rooms.TryGetValue(hat, out var room))
            Rooms.Add(hat, room = Inside(hat, middle, kind));
        var far = hair ? room.ForHair : room.ForSkin;
        // Hair is pressed together, so that its layers stay in order. Skin only gives way where it must.
        float free = hair ? 0.85f : 0.94f;
        var arrays = ((ArrayMesh)layer).SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var up = UpOf(who.Guise.Figure);
        var down = up.AffineInverse();
        for (int i = 0; i < points.Length; i++)
        {
            var way = fit.Back(up * points[i]) - middle;
            float r = way.Length(), most = r < 1e-4f ? float.MaxValue : far[Bin(way / r)], first = most * free;
            if (r <= first || !hair && kind.Hair && way.Y + middle.Y < kind.Band - 0.01f)
                continue;
            float left = most - first;
            points[i] = down * fit.Put(middle + way / r * (first + left * (1f - MathF.Exp(-(r - first) / left))));
        }
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: Likeness.Format);
        return made.Under[hat] = mesh;
    }

    private static int Bin(Vector3 way) =>
        Math.Clamp((int)(MathF.Acos(Math.Clamp(way.Y, -1f, 1f)) / MathF.PI * Up), 0, Up - 1) * Around + Math.Clamp((int)((MathF.Atan2(way.X, way.Z) / MathF.Tau + 0.5f) * Around), 0, Around - 1);

    /// <summary>How far away the inside of a hat is in every direction. Only done once for each.</summary>
    private static Room Inside(Mesh hat, Vector3 middle, Kind kind)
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
                // What hangs down beside an open face, such as flaps for the ears, only covers it.
                if (kind.Hair && MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + middle.Y < kind.Band && MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) < 0f)
                    continue;
                // Close enough together that no direction is left out
                int steps = Math.Clamp((int)(MathF.Max(a.DistanceTo(b), MathF.Max(b.DistanceTo(c), c.DistanceTo(a))) / 0.006f) + 1, 1, 60);
                for (int u = 0; u <= steps; u++)
                    for (int v = 0; v <= steps - u; v++)
                    {
                        var p = a + (b - a) * (u / (float)steps) + (c - a) * (v / (float)steps);
                        float r = p.Length();
                        // Some are closed below, where the head goes in.
                        if (r < 0.02f || p.Y + middle.Y < kind.Band + 0.02f && new Vector2(p.X / kind.Wide, p.Z / kind.Deep).Length() < 0.8f)
                            continue;
                        ref float known = ref far[Bin(p / r)];
                        known = MathF.Min(known, r - Gap);
                    }
            }
        }
        return new(Spread([.. far.Select(f => f < float.MaxValue ? f - Gap : f)], a => CloseSlope * a + HairSlope * MathF.Max(0f, a - Close)), Spread(far, a => SkinSlope * a));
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
