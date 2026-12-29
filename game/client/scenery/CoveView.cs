using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Still water in a hollow of an island.</summary>
public partial class CoveView : Node3D
{
    public CoveView() { }

    public CoveView(IslandShape shape)
    {
        if (shape.Cove is not { } cove)
            return;
        const int sides = 72, rings = 12;
        float level = shape.CoveLevel, far = MathF.Max(cove.Half.X, cove.Half.Y) * 1.35f;
        var town = shape.Site(SiteKind.Town).At;
        var (points, colors, corners) = (new List<Vector3>(), new List<Color>(), new List<int>());
        void Point(float x, float z)
        {
            float ground = shape.GroundAt(x, z);
            points.Add(new Vector3(x, level, z));
            // It hardly moves, and is lighter where it is shallow.
            colors.Add(new Color(0.5f, 0.52f, Mathf.Clamp((level - ground) / 4f, 0f, 1f)));
        }
        Vector2 middle = new(town.X + cove.At.X, town.Z + cove.At.Y);
        Point(middle.X, middle.Y);
        for (int ring = 1; ring <= rings; ring++)
            for (int i = 0; i < sides; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / sides);
                // As far as the shore, and a little into it
                float shore = 1f;
                while (shore < far && cove.Outside(cove.At + new System.Numerics.Vector2(sin, cos) * shore) < 1f)
                    shore += 0.4f;
                Point(middle.X + sin * shore * ring / rings, middle.Y + cos * shore * ring / rings);
            }
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            corners.AddRange([0, 1 + next, 1 + i]);
            for (int ring = 0; ring < rings - 1; ring++)
            {
                int a = 1 + ring * sides, b = a + sides;
                corners.AddRange([a + i, a + next, b + next, a + i, b + next, b + i]);
            }
        }
        AddChild(new MeshInstance3D
        {
            Mesh = Look.Mesh(points, Enumerable.Repeat(Vector3.Up, points.Count), corners, colors), MaterialOverride = Look.Material("water", ("picture", Art.Arts.Picture("water")), ("rides", true)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }
}
