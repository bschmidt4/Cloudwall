using System;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Every sail that hangs on a mast: its poles, and white cloth in one smooth piece that the wind has blown out. The mast is at 0, 0, and ahead is -Z.</summary>
/// <param name="cloth">What the cloth is added to.</param>
/// <param name="box">Adds a box of some tone: its middle, size and turn.</param>
public sealed class SailMesh(SurfaceTool cloth, Action<int, Vector3, Vector3, Basis> box, int wood, int linen, int cord)
{
    /// <param name="furled">Whether it is rolled up on its pole.</param>
    public void Build(PieceShape shape, bool furled)
    {
        var (low, high) = PieceForm.YardOf(shape);
        Vector3 from = low.ToGodot(), to = high.ToGodot();
        switch (shape)
        {
            case PieceShape.MastSail:
                Square(PieceForm.SailWidth - 0.3f, PieceForm.SailWidth - 0.3f, 0.6f, 6, furled);
                break;
            case PieceShape.TopSail:
                Square(2.3f, 3.8f, 0.45f, 4, furled);
                break;
            case PieceShape.GreatSail:
                Great(furled);
                break;
            case PieceShape.LateenSail:
            {
                // One long slanted pole beside the mast, and a triangle below it
                Vector3 clew = new(-0.28f, 0.5f, 2.5f);
                Pole(wood, from, to, 0.13f);
                Pole(linen, new Vector3(-0.14f, 2.72f, 0f) + Vector3.Left * 0.2f, new Vector3(0.24f, 2.72f, 0f), 0.24f);
                if (furled)
                    Roll(from.Lerp(to, 0.06f), from.Lerp(to, 0.94f), 0.26f);
                else
                {
                    Cloth(12, 12, 1f, (u, v) => from.Lerp(to, 0.02f + u * 0.96f).Lerp(clew, v) + Vector3.Left * (0.08f + (0.55f * Mathf.Sin(v * Mathf.Pi) + 0.1f * v) * Mathf.Sin(u * Mathf.Pi) + Seams(u, 5) * (1f - v)));
                    Pole(cord, clew, new Vector3(0f, 0.12f, 0.14f), 0.035f);
                }
                break;
            }
            case PieceShape.GaffSail:
            {
                // Behind the mast, between a pole that rises and one that lies
                Vector3 tack = new(0f, 0.5f, 0.2f), clew = new(0f, 0.5f, 2.85f);
                Pole(wood, tack + new Vector3(0f, -0.05f, -0.1f), clew + new Vector3(0f, -0.05f, 0.1f), 0.13f);
                Pole(wood, from, to, 0.12f);
                Pole(cord, to, new Vector3(0f, 2.95f, 0.1f), 0.03f);
                if (furled)
                    Roll(tack + new Vector3(0f, 0.14f, 0.15f), clew + new Vector3(0f, 0.14f, -0.15f), 0.3f);
                else
                    Cloth(12, 12, 1f, (u, v) => tack.Lerp(clew, u).Lerp(from.Lerp(to, u), v) + Vector3.Left * (0.5f * Mathf.Sin(u * Mathf.Pi) * Mathf.Sin((0.1f + v * 0.9f) * Mathf.Pi) + Seams(u, 4)));
                break;
            }
            case PieceShape.BattenSail:
            {
                // Ribs all the way across, each a little steeper than the one below
                const int ribs = 5;
                Vector3 tack = new(-0.28f, 0.45f, -0.9f), clew = new(-0.28f, 0.45f, 2.6f);
                (Vector3 A, Vector3 B) Rib(float v) => (tack.Lerp(from, v), clew.Lerp(to, v) + new Vector3(0f, 0f, 0.35f * Mathf.Sin(v * Mathf.Pi)));
                for (int i = 0; i <= ribs; i++)
                {
                    var (a, b) = furled ? (tack + Vector3.Up * i * 0.1f, clew + Vector3.Up * i * 0.1f) : Rib((float)i / ribs);
                    Pole(wood, a, b, i is 0 or ribs ? 0.12f : 0.07f);
                }
                Pole(linen, new Vector3(-0.38f, 2.55f, 0f), new Vector3(0.24f, 2.55f, 0f), 0.2f);
                if (furled)
                    Roll(tack + new Vector3(0f, 0.25f, 0.1f), clew + new Vector3(0f, 0.25f, -0.1f), 0.4f);
                else
                    Cloth(10, ribs * 4, 1f, (u, v) => Rib(v) is var (a, b) ? a.Lerp(b, u) + Vector3.Left * (0.16f * MathF.Abs(Mathf.Sin(v * ribs * Mathf.Pi)) * Mathf.Sin(u * Mathf.Pi)) : default);
                break;
            }
            case PieceShape.TallSail:
            {
                // A high triangle behind the mast, on a pole at its foot
                Vector3 head = new(0f, 2.85f, 0.24f), tack = new(0f, -2.45f, 0.24f), clew = new(0f, -2.35f, 3.9f);
                Pole(wood, tack + new Vector3(0f, -0.06f, -0.1f), clew + new Vector3(0f, -0.06f, 0.12f), 0.14f);
                Pole(wood, new Vector3(0f, 2.8f, 0.1f), new Vector3(0f, 2.8f, 0.6f), 0.14f);
                foreach (float y in new[] { -1.4f, 0.2f, 1.7f })
                    box(linen, new Vector3(0f, y, 0.04f), new Vector3(0.46f, 0.1f, 0.5f), Basis.Identity);
                if (furled)
                    Roll(tack + new Vector3(0f, 0.16f, 0.15f), clew + new Vector3(0f, 0.16f, -0.15f), 0.36f);
                else
                {
                    // Its edge behind is curved a little.
                    Cloth(12, 20, 1f, (u, v) => tack.Lerp(clew, u).Lerp(head, v * 0.97f) + new Vector3(-0.75f * Mathf.Sin(u * Mathf.Pi) * Mathf.Sin((0.12f + v * 0.88f) * Mathf.Pi) - Seams(v, 7), 0f, u * 0.35f * Mathf.Sin(v * Mathf.Pi)));
                    Pole(cord, clew, new Vector3(0f, -2.95f, 2.4f), 0.035f);
                }
                break;
            }
            case PieceShape.JibSail:
            {
                // A triangle ahead of the mast, on a rope from its top
                Vector3 head = new(0f, 2.8f, -0.45f), tack = new(0f, 0.2f, -2.95f), clew = new(0f, 0.55f, -0.35f);
                Pole(wood, new Vector3(0f, 2.8f, 0.2f), head + new Vector3(0f, 0f, -0.1f), 0.14f);
                Pole(cord, head, tack, 0.04f);
                Pole(cord, tack, new Vector3(0f, 0.05f, -0.2f), 0.035f);
                if (furled)
                    Roll(tack.Lerp(head, 0.08f), tack.Lerp(head, 0.94f), 0.2f);
                else
                {
                    Cloth(12, 12, 1f, (u, v) => tack.Lerp(head, 0.04f + u * 0.93f).Lerp(clew, v) + Vector3.Left * (0.42f * Mathf.Sin(v * Mathf.Pi) * Mathf.Sin(u * Mathf.Pi) + Seams(u, 4) * (1f - v)));
                    Pole(cord, clew, new Vector3(0f, 0.4f, 0f), 0.035f);
                }
                break;
            }
        }
    }

    /// <summary>Two poles across the front of the mast, and cloth between them.</summary>
    private void Square(float top, float foot, float deep, int panels, bool furled)
    {
        foreach (var (y, wide) in new[] { (0.3f, foot), (2.8f, top) })
        {
            Pole(wood, new Vector3(-wide / 2f - 0.15f, y, -0.3f), new Vector3(wide / 2f + 0.15f, y, -0.3f), 0.13f);
            box(linen, new Vector3(0, y, -0.12f), new Vector3(0.5f, 0.2f, 0.5f), Basis.Identity);
        }
        if (furled)
            Roll(new Vector3(-top / 2f, 2.6f, -0.36f), new Vector3(top / 2f, 2.6f, -0.36f), 0.3f);
        else
            Cloth(panels * 4, 10, 1f, (u, v) => new Vector3((u - 0.5f) * Mathf.Lerp(foot, top, v), 0.34f + v * 2.42f, -0.38f - deep * Mathf.Sin(v * Mathf.Pi) * (0.7f + 0.3f * Mathf.Sin(u * Mathf.Pi)) - Seams(u, panels)));
    }

    /// <summary>Nearly square, and as high as two pillars. It bellies out far, and only ropes hold its lower corners.</summary>
    private void Great(bool furled)
    {
        const float top = 5.6f, foot = 6.5f, low = -2.75f, tall = 5.45f;
        Pole(wood, new Vector3(-top / 2f - 0.25f, 2.8f, -0.3f), new Vector3(top / 2f + 0.25f, 2.8f, -0.3f), 0.17f);
        box(linen, new Vector3(0, 2.8f, -0.12f), new Vector3(0.55f, 0.24f, 0.55f), Basis.Identity);
        foreach (float side in new[] { -1f, 1f })
            Pole(cord, new Vector3(side * top / 2f, 2.85f, -0.3f), new Vector3(0f, 3f, 0f), 0.035f);
        if (furled)
        {
            // Tied up at every panel, and hanging a little in between
            for (int i = 0; i < 6; i++)
                Roll(new Vector3((i / 6f - 0.5f) * top + 0.03f, 2.52f, -0.36f), new Vector3(((i + 1) / 6f - 0.5f) * top - 0.03f, 2.52f, -0.36f), i is 2 or 3 ? 0.56f : 0.46f);
            return;
        }
        Vector3 At(float u, float v) => new((u - 0.5f) * Mathf.Lerp(foot, top, v), low + v * tall + (1f - v) * (1f - v) * 0.8f * Mathf.Sin(u * Mathf.Pi),
            -0.4f - 1.5f * Mathf.Sin(Mathf.Pow(0.1f + v * 0.9f, 0.85f) * Mathf.Pi) * (0.45f + 0.55f * Mathf.Sin(u * Mathf.Pi)) - Seams(u, 6));
        Cloth(24, 18, 1f, At);
        foreach (int side in new[] { 0, 1 })
            Pole(cord, At(side, 0f), new Vector3(0f, -2.9f, 0.1f), 0.035f);
    }

    /// <summary>Sewn from strips, which bulge a little between the seams.</summary>
    private static float Seams(float u, int panels) => 0.045f * MathF.Abs(Mathf.Sin(u * panels * Mathf.Pi));

    private void Roll(Vector3 a, Vector3 b, float thick) => Pole(-1, a, b, thick);

    private void Pole(int tone, Vector3 a, Vector3 b, float thick)
    {
        var way = b - a;
        var turn = Basis.LookingAt(way, MathF.Abs(way.Normalized().Y) > 0.95f ? Vector3.Right : Vector3.Up);
        for (int i = 0; i < (tone < 0 ? 2 : 1); i++)
        {
            // Rolled cloth is rounder.
            var size = new Vector3(thick, thick, way.Length());
            if (tone < 0)
                BuildingField.AddBox(cloth, (a + b) / 2f, size with { X = thick * 0.85f, Y = thick * 0.85f }, turn * new Basis(Vector3.Back, i * Mathf.Pi / 4f));
            else
                // Boards run along their longest side, whichever that is.
                box(tone, (a + b) / 2f, size, turn);
        }
    }

    /// <summary>Cloth that is seen from both sides. Both numbers go from 0 to 1.</summary>
    private void Cloth(int across, int up, float side, Func<float, float, Vector3> at)
    {
        Vector3 Normal(float u, float v)
        {
            const float step = 0.01f;
            float a = Mathf.Clamp(u, step, 1f - step), b = Mathf.Clamp(v, step, 1f - step);
            return (at(a + step, b) - at(a - step, b)).Cross(at(a, b + step) - at(a, b - step)).Normalized();
        }
        for (int i = 0; i < across; i++)
            for (int j = 0; j < up; j++)
                foreach (float face in new[] { -side, side })
                    foreach (var tri in new[] { new[] { (0, 0), (1, 0), (1, 1) }, [(0, 0), (1, 1), (0, 1)] })
                        for (int k = 0; k < 3; k++)
                        {
                            // The side that is seen is the one its corners go around clockwise.
                            var (x, y) = tri[face > 0f ? 2 - k : k];
                            float u = (float)(i + x) / across, v = (float)(j + y) / up;
                            var normal = Normal(u, v) * face;
                            cloth.SetNormal(normal);
                            cloth.AddVertex(at(u, v) + normal * 0.012f);
                        }
    }
}
