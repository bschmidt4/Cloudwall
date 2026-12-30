using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Trees, plants, boulders and cloud banks. Leaves and small plants are pictures on crossed cards.</summary>
public static partial class Props
{
    private enum Style { Oak, JungleTree, Palm, Willow, Pine, Dead }

    /// <summary>What a tree of a region looks like. The same tree looks the same to everyone.</summary>
    private static Style StyleOf(PropKind kind, int variant, Biome region) => kind switch
    {
        PropKind.Pine => Style.Pine,
        PropKind.DeadTree => Style.Dead,
        _ => region switch { Biome.Jungle => variant == 2 ? Style.JungleTree : Style.Palm, Biome.Swamp => Style.Willow, _ => Style.Oak },
    };

    /// <summary>Flat cards, all with one picture.</summary>
    private sealed class Cards
    {
        private readonly List<Vector3> _at = [], _normals = [];
        private readonly List<Vector2> _uvs = [];
        private readonly List<Color> _colors = [];
        private readonly List<int> _indices = [];

        /// <summary>Which way a corner counts as facing, as part of a round whole.</summary>
        public Func<Vector3, Vector3> Facing = _ => Vector3.Up;
        /// <summary>How bright a corner is, how far the wind moves it, and how much snow lies there.</summary>
        public Func<Vector3, Color> Shade = _ => new Color(1f, 0f, 0f);

        /// <param name="low">The middle of its lower edge.</param>
        /// <param name="side">From there to its right corner.</param>
        /// <param name="up">From the lower to the upper edge.</param>
        public void Add(Vector3 low, Vector3 side, Vector3 up, float left = 0f, float right = 1f, float bottom = 1f, float top = 0f)
        {
            int first = _at.Count;
            foreach (var (at, uv) in new[] { (low - side, new Vector2(left, bottom)), (low + side, new Vector2(right, bottom)), (low + side + up, new Vector2(right, top)), (low - side + up, new Vector2(left, top)) })
            {
                _at.Add(at);
                _uvs.Add(uv);
                _normals.Add(Facing(at));
                _colors.Add(Shade(at));
            }
            _indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        /// <summary>Part of a long leaf whose picture lies on its side.</summary>
        public void AddLeaf(Vector3 from, Vector3 part, Vector3 side, float start, float end)
        {
            int first = _at.Count;
            foreach (var (at, uv) in new[] { (from - side, new Vector2(start, 1f)), (from + part - side, new Vector2(end, 1f)), (from + part + side, new Vector2(end, 0f)), (from + side, new Vector2(start, 0f)) })
            {
                _at.Add(at);
                _uvs.Add(uv);
                _normals.Add(Facing(at));
                _colors.Add(Shade(at));
            }
            _indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        public void AddTo(ArrayMesh mesh, Material material)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _at.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = _uvs.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();
            Look.Keep(mesh, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
    }

    private static readonly Dictionary<(string, Color, float), Material> Painted = [];

    private static Material Leaves(string card, Color? color = null, float region = 0.4f) => Painted.TryGetValue((card, color ?? Colors.White, region), out var known) ? known
        : Painted[(card, color ?? Colors.White, region)] = Look.Material("leaves", ("picture", Arts.Picture("card-" + card)), ("color", color ?? Colors.White), ("region", region));

    /// <summary>How much wider than tall a picture is.</summary>
    private static float Wide(string card) => Arts.Picture("card-" + card).GetSize() is var size ? size.X / size.Y : 1f;

    private static readonly Dictionary<(PropKind, Style, int, bool), Mesh> Known = [];

    /// <summary>One of a few looks of a kind, for up close.</summary>
    /// <param name="region">Where it grows.</param>
    public static Mesh Detailed(PropKind kind, int variant, Biome region = Biome.Meadow) => Find(kind, variant, region, false);

    /// <summary>The same with far fewer and larger cards.</summary>
    public static Mesh Simple(PropKind kind, int variant, Biome region = Biome.Meadow) => Find(kind, variant, region, true);

    private static Mesh Find(PropKind kind, int variant, Biome region, bool far)
    {
        bool tree = kind is PropKind.Broadleaf or PropKind.Pine or PropKind.DeadTree;
        var key = (kind, tree ? StyleOf(kind, variant, region) : default, tree || kind == PropKind.Rock ? variant % 3 : 0, far && tree);
        return Known.TryGetValue(key, out var known) ? known : Known[key] = tree ? Tree(key.Item2, key.Item3, far) : kind == PropKind.Rock ? Boulder(key.Item3) : Plant(kind);
    }

    // --- Trees ---------------------------------------------------------------------------------

    private const float Trunk = Prop.TrunkHeight;

    private static Vector3 Around(float turn, float away = 1f, float y = 0f) => new(MathF.Cos(turn) * away, y, MathF.Sin(turn) * away);

    /// <summary>A round stem through the given points, with bark wrapped around it.</summary>
    private static void Stem(SurfaceTool tool, int sides, float wraps, float meters, params (Vector3 At, float Radius)[] points)
    {
        float along = 0f;
        // The same all the way, or there would be cracks where it bends.
        var whole = (points[^1].At - points[0].At).Normalized();
        var side = whole.Cross(MathF.Abs(whole.X) > 0.9f ? Vector3.Forward : Vector3.Right).Normalized();
        var other = side.Cross(whole);
        for (int i = 0; i + 1 < points.Length; i++)
        {
            var (from, to) = (points[i], points[i + 1]);
            float next = along + (to.At - from.At).Length() / meters;
            (Vector3 At, Vector3 Normal, Vector2 Uv) Corner(int k, bool end)
            {
                float a = MathF.Tau * k / sides;
                var out1 = side * MathF.Cos(a) + other * MathF.Sin(a);
                return ((end ? to.At : from.At) + out1 * (end ? to.Radius : from.Radius), out1, new Vector2(wraps * k / sides, end ? -next : -along));
            }
            for (int k = 0; k < sides; k++)
                foreach (var (at, normal, uv) in new[] { Corner(k, false), Corner(k + 1, false), Corner(k + 1, true), Corner(k, false), Corner(k + 1, true), Corner(k, true) })
                {
                    tool.SetNormal(normal);
                    tool.SetUV(uv);
                    tool.AddVertex(at);
                }
            along = next;
        }
    }

    private static ArrayMesh Tree(Style style, int variant, bool far)
    {
        var random = new Random(31 + (int)style * 7 + variant);
        float Some(float from, float to) => from + random.NextSingle() * (to - from);
        var mesh = new ArrayMesh();
        var bark = new SurfaceTool();
        bark.Begin(Mesh.PrimitiveType.Triangles);
        int sides = far ? 4 : 7;
        const float foot = Prop.TrunkRadius;
        // Nobody can walk through the first meters, so those look just as they are.
        void Root(float top) => Stem(bark, sides, 2f, 1.6f, (new Vector3(0, -0.5f, 0), foot * 1.45f), (new Vector3(0, 0.35f, 0), foot * 1.02f), (new Vector3(0, Trunk, 0), top));
        void Finish(string picture, Color tint)
        {
            Look.Commit(bark, mesh);
            mesh.SurfaceSetMaterial(0, Look.Material("trunk", ("picture", Arts.Picture(picture)), ("color", tint), ("deep", 0.045f)));
        }

        // Cards all around a ball, each about facing outward
        void Crown(Cards cards, Vector3 middle, Vector3 radii, int count, float half)
        {
            for (int i = 0; i < count; i++)
            {
                float y = 1f - 2f * (i + 0.5f) / count, ring = MathF.Sqrt(1f - y * y);
                var way = Around(i * 2.39996f + variant, ring, y);
                var facing = (way + new Vector3(Some(-1, 1), Some(-0.5f, 1), Some(-1, 1)) * 0.45f).Normalized();
                var side = facing.Cross(MathF.Abs(facing.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
                side = side.Rotated(facing, Some(0f, MathF.Tau));
                var up = side.Cross(facing);
                float size = half * Some(0.85f, 1.15f);
                cards.Add(middle + way * radii - up * size, side * size, up * size * 2f);
            }
        }
        // Branches with everything on them on one card, from the stem outward and down
        void Boughs(Cards cards, Vector3 from, int count, float length, float width, float drop, float turn)
        {
            for (int i = 0; i < count; i++)
            {
                var way = Around(turn + MathF.Tau * i / count);
                var down = (way * MathF.Cos(drop) + Vector3.Down * MathF.Sin(drop)) * length * Some(0.9f, 1.1f);
                cards.Add(from + down, new Vector3(-way.Z, 0, way.X) * width, -down);
            }
        }
        Color ShadeOf(Vector3 at, float low, float high, float inner) => new(
            Mathf.Lerp(0.5f, 1.12f, Mathf.Clamp((at.Y - low) / (high - low), 0f, 1f)) * Mathf.Lerp(0.75f, 1f, Mathf.Clamp(new Vector2(at.X, at.Z).Length() / inner, 0f, 1f)),
            Mathf.Clamp((at.Y - 2f) / 4f, 0f, 1f), Mathf.Clamp((at.Y - low) / (high - low), 0f, 1f));

        switch (style)
        {
            case Style.Oak or Style.JungleTree:
            {
                bool jungle = style == Style.JungleTree;
                float rise = jungle ? 1.9f : 1.15f;
                var middle = new Vector3(0, Trunk + rise, 0);
                var radii = jungle ? new Vector3(2.5f, 1.05f, 2.5f) : new Vector3(2f, 1.3f, 2f) * (0.92f + variant * 0.08f);
                Root(foot * 0.72f);
                for (int i = 0; i < (far ? 0 : 4); i++)
                    Stem(bark, 5, 1f, 1.6f, (new Vector3(0, Trunk - 0.35f, 0), foot * 0.6f), (middle + Around(i * 1.57f + variant, radii.X * 0.7f, -0.1f), 0.06f));
                Finish("bark-oak", jungle ? new Color(1.25f, 1.15f, 0.95f) : new Color(1.5f, 1.3f, 1.1f));
                var cards = new Cards { Facing = at => ((at - middle) / radii + new Vector3(0, 0.25f, 0)).Normalized(), Shade = at => ShadeOf(at, middle.Y - 1.6f, middle.Y + 1.9f, 1.8f) };
                Crown(cards, middle, radii * (far ? 0.75f : 1f), far ? 11 : jungle ? 36 : 38, far ? 1.8f : 1.2f);
                cards.AddTo(mesh, Leaves("oak-leaves", jungle ? new Color(0.75f, 1f, 0.6f) : variant switch { 0 => new Color(1f, 1.05f, 0.85f), 1 => new Color(1.1f, 1.02f, 0.75f), _ => new Color(0.86f, 0.98f, 0.82f) }));
                if (jungle && !far)
                {
                    var vines = new Cards { Facing = at => new Vector3(at.X, 1f, at.Z).Normalized(), Shade = at => new Color(1f, Mathf.Clamp((Trunk + 1f - at.Y) / 3f, 0f, 1f), 0f) };
                    for (int i = 0; i < 5; i++)
                        vines.Add(Around(i * 1.257f + 0.4f, 1.9f, Trunk - 1.4f), Around(i * 1.257f + 1.9f, 0.55f), new Vector3(0, 2.6f, 0));
                    vines.AddTo(mesh, Leaves("roots"));
                }
                break;
            }
            case Style.Palm:
            {
                var top = new Vector3(0.25f + variant * 0.15f, Trunk + 1.4f + variant * 0.5f, 0.1f);
                Stem(bark, sides, 1f, 1.1f, (new Vector3(0, -0.5f, 0), foot * 1.35f), (new Vector3(0, 0.5f, 0), foot * 0.95f), (new Vector3(0, Trunk, 0), foot * 0.66f), (top, foot * 0.55f));
                Finish("bark-palm", new Color(1.1f, 1.05f, 0.95f));
                var cards = new Cards { Facing = at => (at - top + new Vector3(0, 1.6f, 0)).Normalized(), Shade = at => new Color(Mathf.Clamp(1.15f + (at.Y - top.Y) * 0.22f, 0.6f, 1.15f), new Vector2(at.X - top.X, at.Z - top.Z).Length() * 0.4f, 0f) };
                int count = far ? 7 : 12, bends = far ? 2 : 4;
                for (int i = 0; i < count; i++)
                {
                    float turn = MathF.Tau * i / count + variant, length = Some(2.7f, 3.3f), lift = i % 2 == 0 ? 0.75f : 0.25f, half = length / Wide("palm") * 0.5f;
                    var way = Around(turn);
                    var side = new Vector3(-way.Z, 0, way.X) * half;
                    // The stem of the picture is at its left, so each part of a leaf stands on its side.
                    var from = top;
                    for (int b = 0; b < bends; b++)
                    {
                        float slope = lift - (b + 0.5f) / bends * 1.7f;
                        var part = (way * MathF.Cos(slope) + Vector3.Up * MathF.Sin(slope)) * length / bends;
                        cards.AddLeaf(from, part, side, b / (float)bends, (b + 1f) / bends);
                        from += part;
                    }
                }
                cards.AddTo(mesh, Leaves("palm", new Color(0.85f, 0.95f, 0.8f), 0.2f));
                break;
            }
            case Style.Willow:
            {
                Root(foot * 0.8f);
                var top = new Vector3(0, Trunk + 2.3f, 0);
                for (int i = 0; i < (far ? 0 : 4); i++)
                    Stem(bark, 5, 1f, 1.6f, (new Vector3(0, Trunk - 0.4f, 0), foot * 0.7f), (Around(i * 1.57f + variant * 0.5f, 1.5f, Trunk + 1.3f), 0.07f));
                Finish("bark-oak", new Color(1.2f, 1.15f, 0.95f));
                var cards = new Cards { Facing = at => new Vector3(at.X, MathF.Max(0.3f, at.Y - Trunk), at.Z).Normalized(), Shade = at => ShadeOf(at, 1.5f, top.Y, 2.2f) with { G = Mathf.Clamp((top.Y - at.Y) / 3f, 0f, 1.2f) } };
                Boughs(cards, top, far ? 4 : 7, 2.6f, far ? 1.9f : 1.35f, 0.5f, variant);
                foreach (var (count, away, high, tall, half) in far ? new[] { (5, 1.9f, 1.4f, 3.6f, 1.6f) } : [(6, 1.35f, 1.9f, 3.3f, 0.95f), (9, 2.35f, 1.15f, 3.7f, 1.05f)])
                    for (int i = 0; i < count; i++)
                    {
                        float turn = MathF.Tau * i / count + away, long1 = tall * Some(0.85f, 1.1f);
                        cards.Add(Around(turn, away + 0.25f, Trunk + high - long1), Around(turn + MathF.PI / 2f, half), Around(turn, -0.25f, long1));
                    }
                cards.AddTo(mesh, Leaves("willow", new Color(1.15f, 1.2f, 0.9f)));
                break;
            }
            case Style.Pine:
            {
                float height = 8.3f + variant * 0.5f;
                Stem(bark, sides, 2f, 1.6f, (new Vector3(0, -0.5f, 0), foot * 1.35f), (new Vector3(0, 0.35f, 0), foot), (new Vector3(0, Trunk, 0), foot * 0.7f), (new Vector3(0, height, 0), 0.03f));
                Finish("bark-oak", new Color(1.75f, 1.35f, 1.05f));
                var cards = new Cards { Facing = at => new Vector3(at.X, 0.9f, at.Z).Normalized(), Shade = at => ShadeOf(at, 1.5f, height, 1.6f) with { B = 0.75f } };
                int tiers = far ? 6 : 8;
                for (int i = 0; i < tiers; i++)
                {
                    float up = i / (tiers - 1f), length = Mathf.Lerp(far ? 2.9f : 2.5f, far ? 1.7f : 0.95f, up);
                    Boughs(cards, new Vector3(0, Mathf.Lerp(2.9f, height + 0.25f, up), 0), far ? 4 : up > 0.8f ? 4 : 6, length, length * Wide("pine") * (far ? 0.55f : 0.42f), Mathf.Lerp(0.45f, 1.05f, up), i * 0.7f + variant);
                }
                cards.AddTo(mesh, Leaves("pine", new Color(1.35f, 1.5f, 1.05f), 0.25f));
                break;
            }
            default:
            {
                Root(foot * 0.55f);
                var ends = Enumerable.Range(0, 4).Select(i => Around(i * 1.7f + variant, 0.95f, Trunk + (i % 2 == 0 ? 0.35f : -0.7f))).ToArray();
                for (int i = 0; i < (far ? 0 : ends.Length); i++)
                    Stem(bark, 5, 1f, 1.6f, (new Vector3(0, ends[i].Y - 1.1f, 0), foot * 0.45f), (ends[i], 0.05f));
                Finish("bark-oak", new Color(1.7f, 1.6f, 1.5f));
                var cards = new Cards { Facing = at => new Vector3(at.X, 1f, at.Z).Normalized(), Shade = at => new Color(1f, 0.15f, 0.5f) };
                const float tall = 2.5f;
                float half = tall * Wide("twigs") / 2f;
                for (int i = 0; i < (far ? 2 : 3); i++)
                    cards.Add(new Vector3(0, Trunk - 0.5f, 0), Around(i * (far ? 1.57f : 1.05f) + variant, half), new Vector3(0, tall, 0));
                foreach (var end in far ? [] : ends)
                {
                    var way = new Vector3(end.X, 0.9f, end.Z).Normalized();
                    cards.Add(end - way * 0.5f, new Vector3(-end.Z, 0, end.X).Normalized() * half * 0.6f, way * tall * 0.65f);
                }
                cards.AddTo(mesh, Leaves("twigs", new Color(1f, 0.95f, 0.9f), 0f));
                break;
            }
        }
        return mesh;
    }

    // --- Plants --------------------------------------------------------------------------------

    /// <summary>One picture on a few cards that cross each other.</summary>
    private static ArrayMesh Crossed(string card, float tall, int count = 3, float sway = 0.5f, float lean = 0f)
    {
        var mesh = new ArrayMesh();
        var cards = new Cards { Facing = at => new Vector3(at.X, tall * 0.8f, at.Z).Normalized(), Shade = at => new Color(Mathf.Lerp(0.72f, 1.1f, Mathf.Clamp(at.Y / tall, 0f, 1f)), at.Y / tall * sway, 0f) };
        for (int i = 0; i < count; i++)
        {
            float turn = MathF.PI * i / count + 0.3f;
            cards.Add(Around(turn + MathF.PI / 2f, -lean * 0.5f, -0.04f), Around(turn, tall * Wide(card) / 2f), Around(turn + MathF.PI / 2f, lean, tall));
        }
        cards.AddTo(mesh, Leaves(card, region: 0f));
        return mesh;
    }

    private static Mesh Plant(PropKind kind)
    {
        switch (kind)
        {
            case PropKind.Branch: return Arts.Mesh("branch");
            case PropKind.Stone: return Arts.Mesh("stone");
            case PropKind.Berries: return Crossed("berries", 0.95f, sway: 0.15f);
            case PropKind.Root: return Crossed("root", 0.7f);
            case PropKind.Herb: return Crossed("herb", 0.8f);
            case PropKind.Grain: return Crossed("grain", 1.05f, lean: 0.12f);
            case PropKind.Reed: return Crossed("reed", 1.9f, lean: 0.15f);
            case PropKind.Fruit: return Crossed("fruit", 1.7f, sway: 0.25f);
        }
        // Three mushrooms of different sizes, or one flower
        var mesh = new ArrayMesh();
        var model = Arts.Mesh(kind == PropKind.Mushroom ? "mushroom" : "lotus");
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (at, scale) in kind == PropKind.Mushroom ? new[] { (Vector3.Zero, 1.4f), (new Vector3(0.34f, 0, 0.14f), 1f), (new Vector3(-0.17f, 0, 0.32f), 0.75f) } : [(Vector3.Zero, 1f)])
            tool.AppendFrom(model, 0, new Transform3D(new Basis(Vector3.Up, scale * 9f).Scaled(Vector3.One * scale), at));
        Look.Commit(tool, mesh);
        mesh.SurfaceSetMaterial(0, model.SurfaceGetMaterial(0));
        return mesh;
    }

    // --- Rocks and clouds ----------------------------------------------------------------------

    private static readonly Dictionary<(string, bool), Material> Rocks = [];

    private static Material RockOf(string id, bool open) => Rocks.TryGetValue((id, open), out var known) ? known
        : Rocks[(id, open)] = Look.Material("boulder", ("picture", ((ShaderMaterial)Arts.Mesh(id).SurfaceGetMaterial(0)).GetShaderParameter("picture")), ("open", open ? 1f : 0f));

    private static readonly Dictionary<(int, bool), ArrayMesh> Boulders = [];

    /// <summary>A boulder one meter in radius.</summary>
    /// <param name="open">Whether snow can fall on it.</param>
    public static ArrayMesh Boulder(int variant, bool open = true) => Boulders.TryGetValue((variant, open), out var known) ? known : Boulders[(variant, open)] = NewBoulder(variant, open);

    private static ArrayMesh NewBoulder(int variant, bool open)
    {
        string id = variant % 2 == 0 ? "boulder" : "boulder-2";
        var model = Arts.Mesh(id);
        // As round as it is to whoever climbs it
        var box = model.GetAabb();
        var fits = Basis.FromScale(new Vector3(2.12f, 2.12f, 2.12f) / box.Size);
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.AppendFrom(model, 0, new Transform3D(new Basis(Vector3.Up, variant * 1.3f) * fits, -(new Basis(Vector3.Up, variant * 1.3f) * fits * box.GetCenter())));
        var mesh = Look.Commit(tool);
        mesh.SurfaceSetMaterial(0, RockOf(id, open));
        return mesh;
    }

    private static readonly Mesh PuffMesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 16, Rings = 9 };
    private static readonly Material Puff = Look.Material("cloud_puff", ("picture", Arts.Picture("sky-billow")));

    /// <summary>Puffs of cloud around the waist of an island, so it looks like it rests on them.</summary>
    /// <summary>A single round cloud.</summary>
    public static MeshInstance3D Cloudlet() => new() { Mesh = PuffMesh, MaterialOverride = Puff, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };

    public static Node3D CloudBank(Random random, float radius, Vector2? open = null, float lower = 0f)
    {
        var bank = new Node3D();
        int count = 16;
        for (int i = 0; i < count; i++)
        {
            float a = MathF.Tau * i / count + random.NextSingle() * 0.4f, r = radius * (0.55f + random.NextSingle() * 0.45f);
            float size = radius * (0.24f + random.NextSingle() * 0.2f);
            float up = -radius * (0.38f + lower + random.NextSingle() * 0.3f);
            // A river that falls off there is worth seeing.
            if (open is { } way && new Vector2(MathF.Cos(a), MathF.Sin(a)).Dot(way) > 0.8f)
                continue;
            bank.AddChild(new MeshInstance3D
            {
                Mesh = PuffMesh, MaterialOverride = Puff,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(MathF.Cos(a) * r, up, MathF.Sin(a) * r),
                Scale = new Vector3(size * 1.35f, size * 0.75f, size * 1.1f),
            });
        }
        return bank;
    }
}
