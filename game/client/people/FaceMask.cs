using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>A woven mask over nose and mouth, with a bundle of reeds to breathe through. It is laid over the face of whoever wears it, so it fits everyone.</summary>
public static class FaceMask
{
    private const int Across = 18, Rows = 9, Behind = 14;
    /// <summary>How far around the head it goes to each side, and how thick it is.</summary>
    private const float Side = 1.35f, Thick = 0.007f;

    /// <param name="corners">Of the head, three for each triangle, on the model of a person at rest, who looks along -Z.</param>
    /// <param name="heightOf">Where a height of the plain head is on this one.</param>
    public static ArrayMesh Lay(Vector3[] corners, Func<float, float> heightOf)
    {
        float eyes = heightOf(0.085f), chin = heightOf(-0.25f);
        var near = corners.Chunk(3).Where(t => t.Any(p => p.Y > chin - 0.03f) && t.Any(p => p.Y < heightOf(0.24f))).ToArray();
        float middle = (near.SelectMany(t => t).Where(p => p.Y > eyes).Min(p => p.Z) + near.SelectMany(t => t).Where(p => p.Y > eyes).Max(p => p.Z)) / 2f;

        // How far the head reaches at some height, to some side
        float Far(float angle, float y)
        {
            Vector3 from = new(0f, y, middle), way = new(MathF.Sin(angle), 0f, -MathF.Cos(angle));
            float far = 0f;
            foreach (var t in near)
                if (PlainHead.Hit(from, way, t[0], t[1], t[2]) is { } hit && hit > far)
                    far = hit;
            return far;
        }

        var reach = new float[Across + 1, Rows + 1];
        var height = new float[Across + 1, Rows + 1];
        float Angle(int x) => (x / (float)Across * 2f - 1f) * Side;
        for (int x = 0; x <= Across; x++)
        {
            float off = MathF.Abs(Angle(x) / Side);
            // Below the eyes, over the nose, and around the chin
            float top = heightOf(0.035f - 0.075f * MathF.Sin(MathF.Min(1f, off * 1.3f) * MathF.PI / 2f)), low = heightOf(-0.245f + 0.13f * off * off);
            for (int y = 0; y <= Rows; y++)
            {
                height[x, y] = Mathf.Lerp(top, low, y / (float)Rows);
                reach[x, y] = Far(Angle(x), height[x, y]);
            }
        }
        // Stretched from the nose to the cheeks and the chin, rather than going into every hollow
        for (int round = 0; round < 12; round++)
        {
            var last = (float[,])reach.Clone();
            for (int x = 1; x < Across; x++)
                for (int y = 0; y <= Rows; y++)
                {
                    float beside = (last[x - 1, y] + last[x + 1, y]) / 2f, along = y is > 0 and < Rows ? (last[x, y - 1] + last[x, y + 1]) / 2f : 0f;
                    reach[x, y] = MathF.Max(last[x, y], MathF.Max(beside, along) - 0.0006f);
                }
        }
        Vector3 At(float angle, float y, float far) => new(MathF.Sin(angle) * far, y, middle - MathF.Cos(angle) * far);

        var kit = new Handmade.Kit();
        Material reed = Arts.Stuff("canvas", new Color(1.02f, 0.92f, 0.5f), 0.16f), edge = Arts.Stuff("canvas", new Color(0.55f, 0.36f, 0.2f), 0.2f), stalk = Arts.Stuff("bark-palm", new Color(1.0f, 1.05f, 0.5f), 0.3f);
        var shell = new List<Vector3>();
        for (int x = 0; x < Across; x++)
            for (int y = 0; y < Rows; y++)
                foreach (float gap in new[] { Thick, 0.001f })
                {
                    Vector3 P(int i, int j) => At(Angle(i), height[i, j], reach[i, j] + gap);
                    var (a, b, c, d) = (P(x, y), P(x + 1, y), P(x, y + 1), P(x + 1, y + 1));
                    shell.AddRange(gap > 0.005f ? [a, b, c, b, d, c] : [a, c, b, b, c, d]);
                }
        kit.Add(Sheet(shell), reed);

        // A seam along the edge, all the way around
        var seam = new List<Vector3>();
        for (int x = 0; x <= Across; x++)
            seam.Add(At(Angle(x), height[x, 0], reach[x, 0] + Thick * 0.5f));
        for (int y = 1; y <= Rows; y++)
            seam.Add(At(Angle(Across), height[Across, y], reach[Across, y] + Thick * 0.5f));
        for (int x = Across - 1; x >= 0; x--)
            seam.Add(At(Angle(x), height[x, Rows], reach[x, Rows] + Thick * 0.5f));
        for (int y = Rows - 1; y >= 0; y--)
            seam.Add(At(Angle(0), height[0, y], reach[0, y] + Thick * 0.5f));
        Rope(seam, 0.0045f);

        // Two cords that are tied behind the head
        foreach (float up in new[] { 0.12f, -0.09f })
        {
            int row = up > 0f ? 1 : Rows - 1;
            var cord = new List<Vector3>();
            for (int i = 0; i <= Behind; i++)
            {
                float share = i / (float)Behind, angle = Side + share * (MathF.Tau - 2f * Side), lift = MathF.Sin(share * MathF.PI);
                float y = Mathf.Lerp(height[Across, row], heightOf(up), MathF.Min(1f, lift * 1.4f));
                cord.Add(At(angle, y, Far(angle, y) + 0.004f));
            }
            Rope(cord, 0.004f);
        }

        // What one breathes through
        int mouth = Rows * 6 / 10;
        var front = At(0f, height[Across / 2, mouth], reach[Across / 2, mouth] + Thick);
        kit.Add(Handmade.Rod(0.03f, 0.014f, 0.027f, 10), edge, front + new Vector3(0, 0, -0.003f), new Vector3(-90f, 0f, 0f));
        for (int i = 0; i < 7; i++)
        {
            float turn = i * MathF.Tau / 6f, out_ = i == 6 ? 0f : 0.0145f;
            kit.Add(Handmade.Rod(0.0068f, 0.03f + 0.006f * (i % 3), sides: 6), stalk, front + new Vector3(MathF.Cos(turn) * out_, MathF.Sin(turn) * out_, -0.016f), new Vector3(-90f, 0f, 0f));
        }
        return kit.Done();

        void Rope(List<Vector3> along, float thick)
        {
            for (int i = 0; i + 1 < along.Count; i++)
            {
                var way = along[i + 1] - along[i];
                if (way.LengthSquared() < 1e-8f)
                    continue;
                var side = way.Normalized().Cross(MathF.Abs(way.Normalized().Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
                kit.Add(Handmade.Rod(thick, way.Length() + thick * 0.8f, sides: 5), edge, new Transform3D(new Basis(side, way.Normalized(), side.Cross(way.Normalized())), (along[i] + along[i + 1]) / 2f));
            }
        }
    }

    private static ArrayMesh Sheet(List<Vector3> corners)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetSmoothGroup(0);
        foreach (var p in corners)
        {
            tool.SetUV(new Vector2(p.X, p.Y));
            tool.AddVertex(p);
        }
        tool.GenerateNormals();
        return tool.Commit();
    }
}
