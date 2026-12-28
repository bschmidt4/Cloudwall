using System;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Every kind of sail: its poles and ropes, and its cloth where nothing moves that. The mast is at 0, 0, and ahead is -Z. <see cref="SailCut"/> says how the cloth is cut.</summary>
/// <param name="cloth">What the cloth is added to.</param>
/// <param name="box">Adds a box of some tone: its middle, size and turn.</param>
public sealed class SailMesh(SurfaceTool cloth, Action<int, Vector3, Vector3, Basis> box, int wood, int linen, int cord)
{
    /// <param name="furled">Whether it is rolled up on its pole.</param>
    /// <param name="bare">Whether to leave out the cloth, because it moves by itself.</param>
    public void Build(PieceShape shape, bool furled, bool bare)
    {
        var (low, high) = PieceForm.YardOf(shape);
        Vector3 from = low.ToGodot(), to = high.ToGodot();
        var cut = SailCut.Of(shape);
        float thick = 0.3f;
        switch (shape)
        {
            case PieceShape.Sail:
                box(1, new Vector3(0, 1.5f, 0), new Vector3(0.2f, 3f, 0.2f), Basis.Identity);
                foreach (float y in new[] { 0.75f, 2.8f })
                    Pole(wood, new Vector3(-1.4f, y, -0.13f), new Vector3(1.4f, y, -0.13f), 0.1f);
                thick = 0.24f;
                break;
            case PieceShape.MastSail:
                Across(PieceForm.SailWidth - 0.3f, PieceForm.SailWidth - 0.3f);
                break;
            case PieceShape.TopSail:
                Across(2.3f, 3.8f);
                break;
            case PieceShape.GreatSail:
                const float top = SailCut.GreatTop;
                Pole(wood, new Vector3(-top / 2f - 0.25f, 2.8f, -0.3f), new Vector3(top / 2f + 0.25f, 2.8f, -0.3f), 0.17f);
                box(linen, new Vector3(0, 2.8f, -0.12f), new Vector3(0.55f, 0.24f, 0.55f), Basis.Identity);
                foreach (float side in new[] { -1f, 1f })
                {
                    Pole(cord, new Vector3(side * top / 2f, 2.85f, -0.3f), new Vector3(0f, 3f, 0f), 0.035f);
                    if (!furled)
                        Pole(cord, cut.At(side / 2f + 0.5f, 0f).ToGodot(), new Vector3(0f, -2.9f, 0.1f), 0.035f);
                }
                thick = 0.5f;
                break;
            case PieceShape.LateenSail:
                // One long slanted pole beside the mast, and a triangle below it
                Pole(wood, from, to, 0.13f);
                Pole(linen, new Vector3(-0.34f, 2.72f, 0f), new Vector3(0.24f, 2.72f, 0f), 0.24f);
                if (!furled)
                    Pole(cord, SailCut.LateenClew.ToGodot(), new Vector3(0f, 0.12f, 0.14f), 0.035f);
                break;
            case PieceShape.GaffSail:
                // Behind the mast, between a pole that rises and one that lies
                Pole(wood, SailCut.GaffTack.ToGodot() + new Vector3(0f, -0.05f, -0.1f), SailCut.GaffClew.ToGodot() + new Vector3(0f, -0.05f, 0.1f), 0.13f);
                Pole(wood, from, to, 0.12f);
                Pole(cord, to, new Vector3(0f, 2.95f, 0.1f), 0.03f);
                break;
            case PieceShape.BattenSail:
                // Ribs all the way across, each a little steeper than the one below
                for (int i = 0; i <= SailCut.Ribs; i++)
                {
                    var (a, b) = furled ? (SailCut.RibTack + i * 0.1f * System.Numerics.Vector3.UnitY, SailCut.RibClew + i * 0.1f * System.Numerics.Vector3.UnitY) : SailCut.Rib((float)i / SailCut.Ribs);
                    Pole(wood, a.ToGodot(), b.ToGodot(), i is 0 or SailCut.Ribs ? 0.12f : 0.07f);
                }
                Pole(linen, new Vector3(-0.38f, 2.55f, 0f), new Vector3(0.24f, 2.55f, 0f), 0.2f);
                thick = 0.4f;
                break;
            case PieceShape.JibSail:
                // A triangle ahead of the mast, on a rope from its top
                Vector3 head = SailCut.JibHead.ToGodot(), tack = SailCut.JibTack.ToGodot();
                Pole(wood, new Vector3(0f, 2.8f, 0.2f), head + new Vector3(0f, 0f, -0.1f), 0.14f);
                Pole(cord, head, tack, 0.04f);
                Pole(cord, tack, new Vector3(0f, 0.05f, -0.2f), 0.035f);
                if (!furled)
                    Pole(cord, SailCut.JibClew.ToGodot(), new Vector3(0f, 0.4f, 0f), 0.035f);
                thick = 0.2f;
                break;
            case PieceShape.TallSail:
                // A high triangle behind the mast, on a pole at its foot
                Vector3 clew = SailCut.TallClew.ToGodot();
                Pole(wood, SailCut.TallTack.ToGodot() + new Vector3(0f, -0.06f, -0.1f), clew + new Vector3(0f, -0.06f, 0.12f), 0.14f);
                Pole(wood, new Vector3(0f, 2.8f, 0.1f), new Vector3(0f, 2.8f, 0.6f), 0.14f);
                foreach (float y in new[] { -1.4f, 0.2f, 1.7f })
                    box(linen, new Vector3(0f, y, 0.04f), new Vector3(0.46f, 0.1f, 0.5f), Basis.Identity);
                Pole(cord, clew, new Vector3(0f, -2.95f, 2.4f), 0.035f);
                thick = 0.36f;
                break;
        }
        if (furled)
            Roll(cut.From.ToGodot(), cut.To.ToGodot(), thick);
        else if (!bare)
            Cloth(new SailCloth(shape, 0));
    }

    /// <summary>Two poles across the front of the mast.</summary>
    private void Across(float top, float foot)
    {
        foreach (var (y, wide) in new[] { (0.3f, foot), (2.8f, top) })
        {
            Pole(wood, new Vector3(-wide / 2f - 0.15f, y, -0.3f), new Vector3(wide / 2f + 0.15f, y, -0.3f), 0.13f);
            box(linen, new Vector3(0, y, -0.12f), new Vector3(0.5f, 0.2f, 0.5f), Basis.Identity);
        }
    }

    /// <summary>Rolled cloth, tied up in several places, between which it hangs a little.</summary>
    private void Roll(Vector3 a, Vector3 b, float thick)
    {
        const int parts = 6;
        var turn = Along(b - a);
        for (int i = 0; i < parts; i++)
            for (int k = 0; k < 2; k++)
                BuildingField.AddBox(cloth, a.Lerp(b, (i + 0.5f) / parts), new Vector3(thick, thick, (b - a).Length() / parts - 0.05f) * new Vector3(i is 2 or 3 ? 0.92f : 0.8f, i is 2 or 3 ? 0.92f : 0.8f, 1f), turn * new Basis(Vector3.Back, k * Mathf.Pi / 4f));
    }

    private static Basis Along(Vector3 way) => Basis.LookingAt(way, MathF.Abs(way.Normalized().Y) > 0.95f ? Vector3.Right : Vector3.Up);

    private void Pole(int tone, Vector3 a, Vector3 b, float thick) => box(tone, (a + b) / 2f, new Vector3(thick, thick, (b - a).Length()), Along(b - a));

    /// <summary>Its material shows both sides.</summary>
    private void Cloth(SailCloth sheet)
    {
        const int side = SailCloth.Side;
        var points = new Vector3[SailCloth.Count];
        for (int i = 0; i < points.Length; i++)
            points[i] = sheet.Points[i].ToGodot();
        Vector3 At(int i, int j) => points[Math.Clamp(j, 0, side - 1) * side + Math.Clamp(i, 0, side - 1)];
        for (int j = 0; j + 1 < side; j++)
            for (int i = 0; i + 1 < side; i++)
                foreach (var (x, y) in new[] { (0, 0), (1, 1), (1, 0), (0, 0), (0, 1), (1, 1) })
                {
                    int a = i + x, b = j + y;
                    var normal = (At(a + 1, b) - At(a - 1, b)).Cross(At(a, b + 1) - At(a, b - 1));
                    cloth.SetNormal(normal.LengthSquared() > 1e-10f ? normal.Normalized() : Vector3.Left);
                    cloth.AddVertex(At(a, b));
                }
    }
}
