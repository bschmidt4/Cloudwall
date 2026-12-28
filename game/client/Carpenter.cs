using System;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Nails wooden pieces together out of single planks and beams, each with its own color, width and grain. What they look like is up to wood.gdshader.</summary>
/// <param name="seed">The same one always gives the same planks.</param>
internal sealed class Carpenter(SurfaceTool tool, uint seed)
{
    public enum Wood : byte { Board, Dark, Beam, Pale, Behind }

    private const float Thick = PieceForm.Thick, Grid = PieceForm.Grid, Half = Grid / 2f;
    private const float Post = 0.2f, Rail = 0.15f;

    /// <summary>Old wood goes grey, some of it stays brown or red, and a few planks are newer. How often there is each.</summary>
    private static readonly (Color Color, int Often)[] Boards =
    [
        (new(0.55f, 0.485f, 0.42f), 26), (new(0.485f, 0.425f, 0.37f), 22), (new(0.595f, 0.535f, 0.46f), 16), (new(0.52f, 0.475f, 0.425f), 14),
        (new(0.61f, 0.53f, 0.425f), 13), (new(0.52f, 0.415f, 0.35f), 9),
    ];
    private Dice _dice = new(seed);

    private float Between(float least, float most) => _dice.Between(least, most);

    private Color Hue(Wood wood)
    {
        Color color;
        if (wood == Wood.Board)
        {
            int at = _dice.Next(100), i = 0;
            while (at >= Boards[i].Often)
                at -= Boards[i++].Often;
            color = Boards[i].Color;
        }
        else
            color = wood switch { Wood.Beam => new(0.59f, 0.52f, 0.445f), Wood.Pale => new(0.68f, 0.605f, 0.51f), Wood.Dark => new(0.385f, 0.33f, 0.285f), _ => new(0.16f, 0.13f, 0.11f) };
        color *= Between(0.96f, 1.08f);
        return color.SrgbToLinear();
    }

    /// <summary>A box of wood, whose grain runs along its longest side.</summary>
    /// <param name="slant">How much higher its upper side gets for each meter toward +X.</param>
    public void Plank(Vector3 center, Vector3 size, Wood wood = Wood.Board, Basis? turn = null, float slant = 0f)
    {
        var basis = turn ?? Basis.Identity;
        int along = (int)size.MaxAxisIndex();
        float shift = Between(0f, 1f);
        var color = Hue(wood);
        for (int axis = 0; axis < 3; axis++)
        {
            int grain = axis == along ? (axis + 1) % 3 : along, across = 3 - axis - grain;
            // The ends, where it was sawn off, are darker.
            var shown = axis == along ? color * 0.7f : color;
            shown.A = Mathf.Min(size[grain] / 8f, 1f);
            tool.SetColor(shown);
            tool.SetUV2(new Vector2(size[across] / 2f, Mathf.PosMod(shift + axis * 0.31f, 1f)));
            foreach (float sign in new[] { -1f, 1f })
            {
                Vector3 normal = Vector3.Zero, u = Vector3.Zero, v = Vector3.Zero;
                normal[axis] = sign;
                u[(axis + 1) % 3] = size[(axis + 1) % 3] / 2f;
                v[(axis + 2) % 3] = size[(axis + 2) % 3] / 2f * sign;
                var faces = axis == 1 && sign > 0f ? new Vector3(-slant, 1f, 0f).Normalized() : normal;
                foreach (var corner in new[] { -u - v, u + v, u - v, -u - v, -u + v, u + v })
                {
                    var at = normal * size / 2f + corner;
                    if (at.Y > 0f)
                        at.Y += slant * at.X;
                    tool.SetNormal(basis * faces);
                    tool.SetUV(new Vector2(corner[across], corner[grain]));
                    tool.AddVertex(center + basis * at);
                }
            }
        }
    }

    /// <summary>A flat or bent side made of a few planks next to each other, seen from where its normals point.</summary>
    /// <param name="lengthwise">Whether they run from a to b, or from a to d.</param>
    public void Side(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 first, Vector3 second, bool lengthwise = false, int parts = 1, Wood wood = Wood.Board)
    {
        for (int i = 0; i < parts; i++)
        {
            float from = (float)i / parts, to = (i + 1f) / parts;
            Vector3 p, q, r, s, m, n;
            if (lengthwise)
                (p, q, r, s, m, n) = (a.Lerp(d, from), b.Lerp(c, from), b.Lerp(c, to), a.Lerp(d, to), first, second);
            else
                (p, q, r, s, m, n) = (a.Lerp(b, from), a.Lerp(b, to), d.Lerp(c, to), d.Lerp(c, from), first.Lerp(second, from), first.Lerp(second, to));
            float wide = (lengthwise ? (p.DistanceTo(s) + q.DistanceTo(r)) / 2f : (p.DistanceTo(q) + s.DistanceTo(r)) / 2f) / 2f, tall = (lengthwise ? (p.DistanceTo(q) + s.DistanceTo(r)) / 2f : (p.DistanceTo(s) + q.DistanceTo(r)) / 2f) / 2f;
            var color = Hue(wood);
            color.A = Mathf.Min(tall / 4f, 1f);
            tool.SetColor(color);
            tool.SetUV2(new Vector2(wide, Between(0f, 1f)));
            Vector2 On(float x, float y) => lengthwise ? new Vector2(y * wide, x * tall) : new Vector2(x * wide, y * tall);
            (Vector3 At, Vector3 Normal, Vector2 On)[] all = [(p, m, On(-1f, -1f)), (q, n, On(1f, -1f)), (r, n, On(1f, 1f)), (p, m, On(-1f, -1f)), (r, n, On(1f, 1f)), (s, m, On(-1f, 1f))];
            // Godot shows the side from which the corners go around clockwise.
            if ((q - p).Cross(r - p).Dot(m + n) > 0f)
                Array.Reverse(all);
            foreach (var (at, normal, on) in all)
            {
                tool.SetNormal(normal.Normalized());
                tool.SetUV(on);
                tool.AddVertex(at);
            }
        }
    }

    /// <summary>How wide the planks are that fill something together: none is a sliver.</summary>
    private float[] Widths(float room, float narrow, float wide)
    {
        int count = Math.Max(1, (int)MathF.Round(room / ((narrow + wide) / 2f)));
        var all = new float[count];
        float sum = 0f;
        for (int i = 0; i < count; i++)
            sum += all[i] = Between(narrow, wide);
        for (int i = 0; i < count; i++)
            all[i] *= room / sum;
        return all;
    }

    /// <summary>Fills a part of a wall with planks that reach through it, which stand out a little more or less. Behind the gaps it is dark.</summary>
    private void Fill(float x0, float x1, float y0, float y1, bool across, float gap = 0.006f, float thick = Thick)
    {
        Plank(new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, 0f), new Vector3(x1 - x0 - 0.01f, y1 - y0 - 0.01f, thick - 0.09f), Wood.Behind);
        float at = across ? y0 : x0;
        foreach (float wide in Widths(across ? y1 - y0 : x1 - x0, 0.2f, 0.34f))
        {
            float deep = thick + Between(-0.03f, 0.012f), middle = at + wide / 2f;
            var lean = new Basis(Vector3.Back, Between(-0.004f, 0.004f));
            if (across)
                Plank(new Vector3((x0 + x1) / 2f, middle, 0f), new Vector3(x1 - x0, wide - gap, deep), turn: lean);
            else
                Plank(new Vector3(middle, (y0 + y1) / 2f, 0f), new Vector3(wide - gap, y1 - y0, deep), turn: lean);
            at += wide;
        }
    }

    /// <summary>Posts at both ends of a wall, which close its corners. Those of two walls in a row are not flush, so that neither shines through the other.</summary>
    private void Posts(float tall, int look)
    {
        foreach (float side in new[] { -1f, 1f })
            Plank(new Vector3(side * (Half - Post / 2f + 0.06f), tall / 2f, 0f), new Vector3(Post + 0.12f, tall, Thick + 0.055f + (side > 0f ? 0.009f : 0f) + look * 0.003f), Wood.Beam);
    }

    private void Rails(float tall, bool below = true)
    {
        foreach (float y in below ? new[] { Rail / 2f, tall - Rail / 2f } : [tall - Rail / 2f])
            Plank(new Vector3(0f, y, 0f), new Vector3(Grid - 2f * Post, Rail, Thick + 0.04f), Wood.Beam);
    }

    /// <summary>Planks for all walls, floors, roofs and whatever else is made for houses. False for everything else.</summary>
    public bool Build(PieceShape shape, bool open, bool shallow, int look)
    {
        const float inside = Half - Post;
        switch (shape)
        {
            case PieceShape.Wall:
                bool across = look >= 4;
                if (across)
                    // Boards across, held by upright ones in front of them
                    foreach (float x in new[] { -0.75f, 0.75f })
                        if (look == 4 || x < 0f)
                            Plank(new Vector3(x, Half, 0f), new Vector3(Between(0.16f, 0.22f), Grid - 2f * Rail, Thick + 0.045f), Wood.Board);
                Fill(-inside, inside, 0f, Grid, across);
                Posts(Grid, look);
                Rails(Grid);
                break;
            case PieceShape.HalfWall or PieceShape.QuarterWall:
                float tall = PieceForm.WallHeight(shape);
                Fill(-inside, inside, 0f, tall - 0.08f, true, 0.014f);
                Posts(tall, look);
                Plank(new Vector3(0f, tall - 0.04f, 0f), new Vector3(Grid - 2f * Post, 0.08f, Thick + 0.07f), Wood.Pale);
                break;
            case PieceShape.Window:
                Fill(-inside, inside, 0f, 1f, look == 1);
                Fill(-inside, -0.5f, 1f, 2.2f, false);
                Fill(0.5f, inside, 1f, 2.2f, false);
                Fill(-inside, inside, 2.2f, Grid, look == 1);
                Posts(Grid, look);
                Rails(Grid);
                foreach (float side in new[] { -1f, 1f })
                {
                    Plank(new Vector3(side * 0.53f, 1.6f, 0f), new Vector3(0.09f, 1.3f, Thick + 0.07f), Wood.Pale);
                    Plank(new Vector3(0f, 1.6f + side * 0.62f, 0f), new Vector3(1.18f, 0.09f, Thick + (side < 0f ? 0.13f : 0.08f)), Wood.Pale);
                }
                // Thin bars. They stop nobody's arrows.
                foreach (float x in new[] { -0.25f, 0f, 0.25f })
                    Plank(new Vector3(x, 1.6f, 0f), new Vector3(0.032f, 1.2f, 0.032f), Wood.Pale);
                Plank(new Vector3(0f, 1.6f, 0f), new Vector3(1f, 0.032f, 0.04f), Wood.Pale);
                break;
            case PieceShape.Doorway:
                const float door = PieceForm.DoorWidth / 2f, high = PieceForm.DoorHeight;
                Fill(-inside, -door, 0f, Grid, false);
                Fill(door, inside, 0f, Grid, false);
                Fill(-door, door, high, Grid, true);
                Posts(Grid, look);
                Rails(Grid, below: false);
                foreach (float side in new[] { -1f, 1f })
                    Plank(new Vector3(side * (door + 0.05f), high / 2f, 0f), new Vector3(0.1f, high, Thick + 0.07f), Wood.Pale);
                Plank(new Vector3(0f, high + 0.06f, 0f), new Vector3(2f * door + 0.3f, 0.12f, Thick + 0.09f), Wood.Pale);
                break;
            case PieceShape.Door:
                // Upright boards on two others, and a handle. It opens toward +Z around its -X side.
                var swing = open ? new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2f), new Vector3(-PieceForm.DoorWidth / 2f + 0.05f, 0f, PieceForm.DoorWidth / 2f + 0.05f)) : Transform3D.Identity;
                void Part(Vector3 at, Vector3 size, Wood wood) => Plank(swing * at, size, wood, swing.Basis);
                float x0 = -PieceForm.DoorWidth / 2f;
                foreach (float wide in Widths(PieceForm.DoorWidth, 0.2f, 0.3f))
                {
                    Part(new Vector3(x0 + wide / 2f, PieceForm.DoorHeight / 2f, 0f), new Vector3(wide - 0.005f, PieceForm.DoorHeight - 0.02f, 0.09f + Between(-0.012f, 0.01f)), Wood.Pale);
                    x0 += wide;
                }
                foreach (float y in new[] { 0.42f, 1.86f })
                    Part(new Vector3(0f, y, 0f), new Vector3(PieceForm.DoorWidth - 0.08f, 0.15f, 0.15f), Wood.Board);
                Part(new Vector3(0.45f, 1.12f, 0f), new Vector3(0.05f, 0.2f, 0.24f), Wood.Dark);
                break;
            case PieceShape.Floor:
                Deck(Thick);
                // Joists, as seen from below
                foreach (float z in new[] { -1.1f, 0f, 1.1f })
                    Plank(new Vector3(0f, -Thick - 0.04f, z), new Vector3(Grid, 0.12f, 0.16f), Wood.Beam);
                break;
            case PieceShape.Foundation:
                float deep = shallow ? PieceForm.ShallowDepth : PieceForm.FoundationDepth;
                Plank(new Vector3(0f, -deep / 2f - 0.03f, 0f), new Vector3(Grid - 0.14f, deep - 0.06f, Grid - 0.14f), Wood.Behind);
                Deck(0.06f);
                foreach (var (way, side) in new[] { (Vector3.Right, 1f), (Vector3.Right, -1f), (Vector3.Back, 1f), (Vector3.Back, -1f) })
                {
                    // Boards around it, with gaps between them
                    var turn = way == Vector3.Right ? Basis.Identity : new Basis(Vector3.Up, -Mathf.Pi / 2f);
                    float y = -0.06f;
                    foreach (float wide in Widths(deep - 0.06f, 0.22f, 0.32f))
                    {
                        Plank(turn * new Vector3(0f, y - wide / 2f, side * (Half - 0.045f)), new Vector3(Grid - 0.02f, wide - 0.022f, 0.09f + Between(-0.03f, 0f)), turn: turn);
                        y -= wide;
                    }
                }
                foreach (float x in new[] { -1f, 1f })
                    foreach (float z in new[] { -1f, 1f })
                        Plank(new Vector3(x * (Half - 0.07f), -deep / 2f - 0.005f, z * (Half - 0.07f)), new Vector3(0.2f, deep, 0.2f), Wood.Beam);
                break;
            case PieceShape.Roof:
                Roof(open);
                break;
            case PieceShape.Gable:
                // It is highest at +X.
                Plank(new Vector3(0f, 0.03f, 0f), new Vector3(Grid - 0.06f, 0.05f, Thick - 0.09f), Wood.Behind);
                float left = -Half;
                foreach (float wide in Widths(Grid, 0.2f, 0.34f))
                {
                    float middle = left + wide / 2f, up = MathF.Max(0.06f, middle + Half - 0.05f);
                    Plank(new Vector3(middle, up / 2f, 0f), new Vector3(wide - 0.006f, up, Thick + Between(-0.03f, 0.012f)), slant: up > 0.1f ? 1f : 0f);
                    left += wide;
                }
                Plank(new Vector3(0.06f, Half - 0.08f, 0f), new Vector3(Grid * 1.37f, 0.17f, Thick + 0.06f), Wood.Beam, new Basis(Vector3.Back, Mathf.Pi / 4f));
                Plank(new Vector3(0.1f, Rail / 2f, 0f), new Vector3(Grid - 0.2f, Rail, Thick + 0.045f), Wood.Beam);
                Plank(new Vector3(Half - 0.08f, Half - 0.08f, 0f), new Vector3(0.18f, Grid - 0.2f, Thick + 0.075f), Wood.Beam);
                break;
            case PieceShape.Pillar:
                Plank(new Vector3(0f, Half, 0f), new Vector3(2f * Thick, Grid, 2f * Thick), Wood.Beam);
                break;
            case PieceShape.Stairs:
                // The slope that people walk on runs through the middle of each step.
                const int steps = 10;
                const float step = Grid / steps;
                for (int i = 0; i < steps; i++)
                {
                    float z = Half - (i + 0.5f) * step, top = (i + 1f) * step - 0.1f;
                    Plank(new Vector3(0f, top - 0.03f, z + 0.02f), new Vector3(Grid - 0.1f, 0.06f, step + 0.08f), Wood.Pale);
                    Plank(new Vector3(0f, top - 0.06f - (step - 0.06f) / 2f, z + step / 2f - 0.03f), new Vector3(Grid - 0.2f, step - 0.06f, 0.05f));
                }
                foreach (float side in new[] { -1f, 0f, 1f })
                    Plank(new Vector3(side * (Half - 0.13f), Half - 0.27f, 0.08f), new Vector3(0.1f, 0.3f, Grid * 1.36f), Wood.Beam, new Basis(Vector3.Right, Mathf.Pi / 4f));
                break;
            default:
                return false;
        }
        return true;
    }

    /// <summary>What people walk on. No plank is higher than what is solid.</summary>
    public void Deck(float thick)
    {
        if (thick > 0.1f)
            Plank(new Vector3(0f, -thick / 2f, 0f), new Vector3(Grid - 0.02f, thick - 0.08f, Grid - 0.02f), Wood.Behind);
        float at = -Half;
        foreach (float wide in Widths(Grid, 0.24f, 0.36f))
        {
            float low = Between(0f, 0.01f);
            Plank(new Vector3(0f, -low - (thick - low) / 2f, at + wide / 2f), new Vector3(Grid - 0.004f, thick - low, wide - 0.007f));
            at += wide;
        }
    }

    /// <param name="eave">Whether nothing goes on below, where its boards stick out all to a different length.</param>
    private void Roof(bool eave)
    {
        var box = PieceForm.Boxes(PieceShape.Roof)[0];
        var tilt = new Basis(new Quaternion(box.Turn.X, box.Turn.Y, box.Turn.Z, box.Turn.W));
        Vector3 middle = box.Center.ToGodot(), size = box.Size.ToGodot();
        Plank(middle, new Vector3(Grid - 0.02f, Thick - 0.09f, size.Z - 0.02f), Wood.Behind, tilt);
        float at = -Half;
        foreach (float wide in Widths(Grid, 0.2f, 0.34f))
        {
            float thick = Thick + Between(-0.03f, 0.015f);
            Plank(middle + tilt * new Vector3(at + wide / 2f, 0f, 0f), new Vector3(wide - 0.006f, thick, size.Z), turn: tilt * new Basis(Vector3.Up, Between(-0.004f, 0.004f)));
            at += wide;
        }
        // Thin boards that lie on the roof and on top of the wall, less steep, and reach over it
        const float up = 0.5f, back = 0.5f, over = 0.17f;
        float lies = MathF.Atan2(up, back + over);
        var flat = new Basis(Vector3.Right, lies);
        at = -Half;
        if (eave)
            foreach (float wide in Widths(Grid, 0.16f, 0.3f))
            {
                float far = (back + over) / MathF.Cos(lies) + Between(0.16f, 0.42f);
                Plank(new Vector3(at + wide / 2f, up + 0.035f, Half - back) + flat * new Vector3(0f, Between(0.012f, 0.034f), far / 2f), new Vector3(wide - 0.012f, 0.045f, far), turn: flat * new Basis(Vector3.Up, Between(-0.02f, 0.02f)));
                at += wide;
            }
        // A few short boards hold them down, and beams carry them.
        for (int i = 0; i < 2; i++)
            Plank(middle + tilt * new Vector3(Between(-0.8f, 0.8f), Thick / 2f + 0.02f, Between(-0.4f, 0.4f) + (i == 0 ? -1f : 1f)), new Vector3(Between(0.7f, 1.3f), 0.045f, 0.12f), Wood.Dark, tilt * new Basis(Vector3.Up, Between(-0.04f, 0.04f)));
        foreach (float z in new[] { -1.25f, 0.15f, 1.5f })
            Plank(middle + tilt * new Vector3(0f, -Thick / 2f - 0.05f, z), new Vector3(Grid, 0.12f, 0.15f), Wood.Beam, tilt);
    }
}
