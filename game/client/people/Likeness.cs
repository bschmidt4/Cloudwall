using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>What a guise looks like: the skin of a body, a head, and hair, ready to be hung on a skeleton. Two people of the same guise share one.</summary>
public sealed class Likeness
{
    /// <summary>One mesh before the graphics card has it.</summary>
    private sealed record Layer(Vector3[] Points, Vector3[] Normals, Vector2[] Uv, Color[]? Colors, float[] Plain, int[] Bones, float[] Weights, int[] Corners);

    /// <summary>All that takes long to work out. It can be done beside the game.</summary>
    public sealed class Draft
    {
        internal BaseBody Base = null!;
        internal Guise Guise = null!;
        public Figure For => Guise.Figure;
        internal Vector3[] Face = [], Points = [];
        internal readonly List<object?> Layers = [];
    }

    public readonly Guise Guise;
    public readonly ArrayMesh Body, Head;
    public readonly ArrayMesh? Hair, Beard;
    public readonly ShaderMaterial BodyLook, HeadLook;
    public readonly ShaderMaterial? HairLook, BeardLook;

    private Likeness(Draft draft)
    {
        (Guise, _face) = (draft.Guise, draft.Face);
        (Frame, _skin) = (new Tailor.Body(draft.Base, draft.Points), (Layer)draft.Layers[0]!);
        Body = Make((Layer)draft.Layers[0]!)!;
        Head = Make((Layer)draft.Layers[1]!)!;
        Hair = Make((Layer?)draft.Layers[2]);
        Beard = Make((Layer?)draft.Layers[3]);
        (BodyLook, HeadLook) = (Look.Material("body", ("picture", BodyPicture(Guise.Figure)), ("seam", draft.Base.Neck.Y - 0.005f)), Look.Material("face", ("picture", Art.Arts.Picture("head"))));
        HairLook = Hair == null ? null : Look.Material("hair");
        BeardLook = Beard == null ? null : Look.Material("hair");
        Paint(Guise, BodyLook, HeadLook, HairLook, BeardLook);
    }

    // --- Keeping them --------------------------------------------------------------------------

    private static readonly Dictionary<Guise, Likeness> Known = [];
    private static readonly List<Guise> Order = [];
    private const int Most = 80;

    /// <summary>Works it out at once, or finds it.</summary>
    public static Likeness Of(Guise guise) => Find(guise) ?? Keep(Work(BaseBody.Of(guise.Figure), guise));

    public static Likeness? Find(Guise guise) => Known.GetValueOrDefault(guise);

    /// <summary>Works it out beside the game, so that nobody notices when a crowd comes into view. Give what comes out to <see cref="Keep"/>.</summary>
    public static Task<Draft> Begin(Guise guise)
    {
        var body = BaseBody.Of(guise.Figure);
        return Task.Run(() => Work(body, guise));
    }

    /// <summary>Call this from the main thread.</summary>
    public static Likeness Keep(Draft draft)
    {
        if (Known.TryGetValue(draft.Guise, out var known))
            return known;
        // Whoever wears an old one still keeps it.
        if (Order.Count >= Most)
        {
            Known.Remove(Order[0]);
            Order.RemoveAt(0);
        }
        Order.Add(draft.Guise);
        return Known[draft.Guise] = new Likeness(draft);
    }

    /// <summary>One that nobody else will ever want, for someone who is still choosing.</summary>
    public static Likeness Passing(Draft draft) => new(draft);

    private readonly Vector3[] _face;

    /// <summary>Which place of the plain head a line meets, or null.</summary>
    /// <param name="from">As the skeleton has it at rest.</param>
    public Vector3? Touch(Vector3 from, Vector3 way)
    {
        var plain = BaseBody.Plain;
        float nearest = float.MaxValue;
        Vector3? found = null;
        for (int i = 0; i < plain.Corners.Length; i += 3)
        {
            var (a, b, c) = (plain.Corners[i], plain.Corners[i + 1], plain.Corners[i + 2]);
            if (PlainHead.Hit(from, way, _face[a], _face[b], _face[c]) is not { } far || far >= nearest)
                continue;
            nearest = far;
            // Where that is in the same triangle of the plain head
            var p = from + way * far;
            float wa = 1f / MathF.Max(1e-6f, p.DistanceTo(_face[a])), wb = 1f / MathF.Max(1e-6f, p.DistanceTo(_face[b])), wc = 1f / MathF.Max(1e-6f, p.DistanceTo(_face[c]));
            found = (plain.Points[a] * wa + plain.Points[b] * wb + plain.Points[c] * wc) / (wa + wb + wc);
        }
        return found;
    }

    /// <summary>Lights up a part of the head or the body, or neither.</summary>
    public void Light(Handle? part, float side)
    {
        var at = part == null ? default : new Vector4(part.At.X * side, part.At.Y, part.At.Z, part.Reach);
        HeadLook.SetShaderParameter("touched", part?.Bone == "" ? at : default);
        BodyLook.SetShaderParameter("touched", part is { Bone: not "" } ? at : default);
    }

    // --- Clothes -------------------------------------------------------------------------------

    /// <summary>What clothes are cut from.</summary>
    public readonly Tailor.Body Frame;
    private readonly Layer _skin;

    /// <summary>What someone wears, and what is left of their body under it. Call this from the main thread.</summary>
    /// <param name="Blows">Whether some of it can be blown about.</param>
    /// <param name="Binds">Whether the legs can not swing freely in it.</param>
    public sealed record Clad(ArrayMesh Clothes, ArrayMesh? Body, bool Blows, bool Binds);

    /// <summary>All that is sewn together for someone. Any of it may be missing.</summary>
    public readonly record struct Set(Shared.Items.Find Top, Shared.Items.Find Legs, Shared.Items.Find Feet, Shared.Items.Find Hands, Shared.Items.Find Back);

    private readonly Dictionary<Set, Clad> _outfits = [];

    public Clad? Wears(in Set what) => _outfits.GetValueOrDefault(what);

    /// <summary>Keeps what was sewn for them.</summary>
    public Clad Keep(in Set what, Tailor.Outfit sewn)
    {
        // Whoever tries on a lot of things does not need all of them later.
        if (_outfits.Count >= 6)
            _outfits.Clear();
        return _outfits[what] = new(Sewn(sewn, Frame.Base.Up.AffineInverse()), sewn.Bare.Length == 0 ? null : Make(_skin with { Corners = sewn.Bare }), sewn.Blows, sewn.Binds);
    }

    /// <param name="down">From where it was sewn to the space of the mesh.</param>
    internal static ArrayMesh Sewn(Tailor.Outfit sewn, Transform3D down, bool bones = true)
    {
        int count = sewn.Points.Count;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Turn(down, [.. sewn.Points]);
        arrays[(int)Mesh.ArrayType.Normal] = TurnNormals(down, [.. sewn.Normals]);
        arrays[(int)Mesh.ArrayType.TexUV] = sewn.Uv.ToArray();
        var colors = new Color[count];
        var others = new float[count * 3];
        var made = new float[count * 4];
        for (int i = 0; i < count; i++)
        {
            var paint = sewn.Paints[i];
            // The last part of the color says how far it can be blown about.
            colors[i] = new Color(paint.Color, 1f - sewn.Sways[i]);
            (others[i * 3], others[i * 3 + 1], others[i * 3 + 2]) = (paint.Other.R, paint.Other.G, paint.Other.B);
            (made[i * 4], made[i * 4 + 1], made[i * 4 + 2], made[i * 4 + 3]) = (paint.Cloth, paint.Pattern, paint.Shine, paint.Glow);
        }
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Custom0] = others;
        arrays[(int)Mesh.ArrayType.Custom1] = made;
        if (bones)
        {
            arrays[(int)Mesh.ArrayType.Bones] = sewn.Bones.ToArray();
            arrays[(int)Mesh.ArrayType.Weights] = sewn.Weights.ToArray();
        }
        arrays[(int)Mesh.ArrayType.Index] = sewn.Corners.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift | (long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift));
        mesh.SurfaceSetMaterial(0, Cloth.Look);
        return mesh;
    }

    // --- Shapes --------------------------------------------------------------------------------

    private static Draft Work(BaseBody body, Guise g)
    {
        var draft = new Draft { Base = body, Guise = g };
        var down = body.Up.AffineInverse();
        bool woman = g.Figure == Figure.Woman;

        // The body
        var points = new Vector3[body.Points.Length];
        for (int i = 0; i < points.Length; i++)
            points[i] = BodyShape.Move(body.Points[i], body.Parts[i], body.Left, body.Right, body.Neck, woman, g);
        draft.Points = points;
        var normals = PlainHead.NormalsOf(points, body.Corners, body.Same);
        for (int i = 0; i < normals.Length; i++)
            normals[i] = body.Even(body.Points[i], normals[i]);
        draft.Layers.Add(new Layer(Turn(down, points), TurnNormals(down, normals), body.Uv, null, Flat(body.Points), body.Bones, body.Weights, body.Corners));

        // The head
        var plain = BaseBody.Plain;
        float grows = BodyShape.NeckGrows(g);
        points = new Vector3[plain.Points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            var raw = plain.Points[i];
            points[i] = Grown(body.Seat(HeadShape.Move(raw, g)).Lerp(body.Joint[i], body.Joined[i]), MathF.Max(body.Joined[i], HeadShape.OnNeck(raw)));
        }
        Vector3 Grown(Vector3 p, float share) => p + new Vector3(p.X - body.Neck.X, 0f, p.Z - body.Neck.Z) * share * grows;
        draft.Face = points;
        normals = PlainHead.NormalsOf(points, plain.Corners, plain.Same);
        var hollow = Hollows(points, normals, plain.Corners, plain.Same);
        for (int i = 0; i < normals.Length; i++)
            if (HeadShape.OnNeck(plain.Points[i]) > 0f)
                normals[i] = normals[i].Lerp(body.Even(body.Seat(plain.Points[i]), normals[i]), HeadShape.Step(0f, 0.4f, HeadShape.OnNeck(plain.Points[i])));
        var colors = new Color[points.Length];
        for (int i = 0; i < points.Length; i++)
            // Where hair and beards grow is kept as 0.5 at their edge.
            colors[i] = new Color(Math.Clamp(0.5f + HairCut.Grows(plain.Points[i], g.Hair, g[Shape.HairLine]) * 4f, 0f, 1f), Math.Clamp(0.5f + HeadShape.Beard(plain.Points[i]) * 8f, 0f, 1f), hollow[i], body.Joined[i]);
        draft.Layers.Add(new Layer(Turn(down, points), TurnNormals(down, normals), plain.Uv, colors, Flat(plain.Points), body.HeadBones, body.HeadWeights, plain.Corners));

        draft.Layers.Add(Hang(HairCut.Hair(g, plain)));
        draft.Layers.Add(Hang(HairCut.Beard(g, plain)));
        return draft;

        Layer? Hang(HairCut? cut)
        {
            if (cut == null || cut.Points.Count == 0)
                return null;
            var hung = new Vector3[cut.Points.Count];
            var bones = new int[hung.Length * 4];
            var weights = new float[hung.Length * 4];
            for (int i = 0; i < hung.Length; i++)
            {
                hung[i] = body.Seat(HeadShape.Move(cut.Points[i], g));
                // Clear of a broad back
                hung[i].Z -= HeadShape.Step(-0.25f, -0.75f, cut.Points[i].Y) * HeadShape.Step(0.05f, -0.15f, cut.Points[i].Z) * (0.028f * MathF.Max(0f, g[Shape.Muscle]) + 0.035f * MathF.Max(0f, g[Shape.Fat]));
                // What hangs down far follows the back a little.
                float back = 0.75f * HeadShape.Step(-0.35f, -0.95f, cut.Points[i].Y);
                (bones[i * 4], bones[i * 4 + 1], weights[i * 4], weights[i * 4 + 1]) = (body.HeadBind, body.BackBind, 1f - back, back);
            }
            int[] corners = [.. cut.Corners];
            return new Layer(Turn(down, hung), TurnNormals(down, PlainHead.NormalsOf(hung, corners, null)), [.. cut.At], [.. cut.Shades], Flat(cut.Points), bones, weights, corners);
        }
    }

    /// <summary>1 in the middle, less in hollows such as those of the eyes, and more on ridges. That is painted on, as light alone would leave a face flat.</summary>
    private static float[] Hollows(Vector3[] points, Vector3[] normals, int[] corners, int[] same)
    {
        var sum = new Vector3[points.Length];
        var count = new int[points.Length];
        for (int i = 0; i < corners.Length; i += 3)
            for (int k = 0; k < 3; k++)
            {
                int a = same[corners[i + k]], b = corners[i + (k + 1) % 3], c = corners[i + (k + 2) % 3];
                sum[a] += points[b] + points[c];
                count[a] += 2;
            }
        var bent = new float[points.Length];
        for (int i = 0; i < points.Length; i++)
            bent[i] = same[i] == i && count[i] > 0 ? Math.Clamp((points[i] - sum[i] / count[i]).Dot(normals[i]) * 420f, -1f, 1f) : 0f;
        // Softened a few times over
        for (int round = 0; round < 3; round++)
        {
            var next = new float[points.Length];
            for (int i = 0; i < corners.Length; i += 3)
                for (int k = 0; k < 3; k++)
                    next[same[corners[i + k]]] += bent[same[corners[i + (k + 1) % 3]]] + bent[same[corners[i + (k + 2) % 3]]];
            for (int i = 0; i < points.Length; i++)
                if (same[i] == i && count[i] > 0)
                    bent[i] = bent[i] * 0.4f + next[i] / count[i] * 0.6f;
        }
        return [.. Enumerable.Range(0, points.Length).Select(i => Math.Clamp(0.5f + bent[same[i]] * 0.5f, 0f, 1f))];
    }

    private static Vector3[] Turn(Transform3D by, Vector3[] points) => [.. points.Select(p => by * p)];
    private static Vector3[] TurnNormals(Transform3D by, Vector3[] normals) => [.. normals.Select(n => (by.Basis * n).Normalized())];

    private static float[] Flat(IReadOnlyList<Vector3> points)
    {
        var flat = new float[points.Count * 3];
        for (int i = 0; i < points.Count; i++)
            (flat[i * 3], flat[i * 3 + 1], flat[i * 3 + 2]) = (points[i].X, points[i].Y, points[i].Z);
        return flat;
    }

    /// <summary>Each point also knows where it is on the plain head or body.</summary>
    internal const Mesh.ArrayFormat Format = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);

    private static ArrayMesh? Make(Layer? layer)
    {
        if (layer == null)
            return null;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = layer.Points;
        arrays[(int)Mesh.ArrayType.Normal] = layer.Normals;
        arrays[(int)Mesh.ArrayType.TexUV] = layer.Uv;
        if (layer.Colors != null)
            arrays[(int)Mesh.ArrayType.Color] = layer.Colors;
        arrays[(int)Mesh.ArrayType.Custom0] = layer.Plain;
        arrays[(int)Mesh.ArrayType.Bones] = layer.Bones;
        arrays[(int)Mesh.ArrayType.Weights] = layer.Weights;
        arrays[(int)Mesh.ArrayType.Index] = layer.Corners;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: Format);
        return mesh;
    }

    // --- Colors --------------------------------------------------------------------------------

    private static readonly Dictionary<Figure, Texture2D> Pictures = [];

    private static Texture2D BodyPicture(Figure figure)
    {
        if (Pictures.TryGetValue(figure, out var known))
            return known;
        var root = GD.Load<PackedScene>($"res://assets/models/{(figure == Figure.Woman ? "woman" : "man")}.scn").Instantiate();
        var skin = root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().First();
        Pictures[figure] = ((ShaderMaterial)skin.Mesh.SurfaceGetMaterial(0)).GetShaderParameter("picture").As<Texture2D>();
        root.Free();
        return Pictures[figure];
    }

    private static readonly Color[] Tones = [new(0.98f, 0.83f, 0.74f), new(0.93f, 0.73f, 0.60f), new(0.82f, 0.61f, 0.48f), new(0.65f, 0.455f, 0.345f), new(0.45f, 0.305f, 0.23f), new(0.265f, 0.18f, 0.14f)];

    /// <summary>The color of skin.</summary>
    /// <param name="skin">From light at 0 to dark at 100.</param>
    /// <param name="warmth">From rosy at 0 to golden at 100.</param>
    public static Color SkinColor(int skin, int warmth)
    {
        float at = Math.Clamp(skin / 100f, 0f, 1f) * (Tones.Length - 1), warm = (warmth - 50) / 50f;
        int i = Math.Min((int)at, Tones.Length - 2);
        var c = Tones[i].Lerp(Tones[i + 1], at - i);
        return new Color(c.R * (1f - 0.02f * warm), c.G * (1f + 0.05f * warm), c.B * (1f - 0.13f * warm));
    }

    public static Color Rgb(uint color) => new(color << 8 | 0xFF);

    private static void Paint(Guise g, ShaderMaterial body, ShaderMaterial head, ShaderMaterial? hair, ShaderMaterial? beard)
    {
        var skin = SkinColor(g.Skin, g.Warmth);
        foreach (var m in new[] { body, head })
        {
            m.SetShaderParameter("skin", skin);
            m.SetShaderParameter("dirt", g[Mark.Dirt]);
        }
        var hairs = Rgb(g.HairColor);
        head.SetShaderParameter("hair_color", hairs);
        head.SetShaderParameter("beard_color", Rgb(g.BeardColor));
        head.SetShaderParameter("eye_color", Rgb(g.EyeColor));
        head.SetShaderParameter("right_eye_color", Rgb(g.RightEyeColor));
        head.SetShaderParameter("lip_color", Rgb(g.LipColor));
        // Eyes keep round pupils, however far they are open.
        float open = g[Shape.EyeOpen] * (g[Shape.EyeOpen] < 0f ? 0.45f : 0.55f), size = 0.28f * g[Shape.EyeSize], iris = 0.0215f * (1f + 0.3f * g[Shape.Pupils]);
        head.SetShaderParameter("iris", new Vector2(iris * (1f + size * 0.5f) / (1f + size + 0.26f * g[Shape.EyeWidth]), iris * (1f + size * 0.5f) / (1f + size + open)));
        head.SetShaderParameter("lids", 0.012f + 0.42f * g[Shape.Lids]);
        head.SetShaderParameter("brow", new Vector4(g[Shape.BrowSpacing] * 0.016f, g[Shape.BrowTilt] * 0.30f, 1f + 0.65f * g[Shape.BrowThickness], g[Shape.BrowArch]));
        // What is shaved off or lies below hair can still be seen on the skin.
        head.SetShaderParameter("scalp", g.Hair switch { HairStyle.Bald => 0.06f, HairStyle.Shaved => 0.55f, HairStyle.Buzz => 0.93f, HairStyle.Cornrows => 0.45f, _ when HairCut.Shaves(g.Hair) => 0.68f, HairStyle.Quiff or HairStyle.Bowl => 0.8f, _ => 0.95f });
        head.SetShaderParameter("stubble", MathF.Max(g[Mark.Stubble], g.Beard is BeardStyle.Short or BeardStyle.Full or BeardStyle.Long or BeardStyle.Braided ? 0.75f : 0f));
        head.SetShaderParameter("freckles", g[Mark.Freckles]);
        head.SetShaderParameter("age", g[Mark.Age]);
        head.SetShaderParameter("lips", g[Mark.LipColor]);
        head.SetShaderParameter("shadow", g[Mark.EyeShadow]);
        head.SetShaderParameter("blush", g[Mark.Blush]);
        head.SetShaderParameter("scar", (int)g.Scar);
        hair?.SetShaderParameter("color", hairs);
        hair?.SetShaderParameter("tips", Rgb(g.TipColor));
        beard?.SetShaderParameter("color", Rgb(g.BeardColor));
        beard?.SetShaderParameter("tips", Rgb(g.BeardColor));
    }
}
