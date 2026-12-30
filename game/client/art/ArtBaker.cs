using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Cloudwall.Game.Client.Scenery;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Turns the raw pictures and models in art/raw into the small ones that the game shows, as art/bake.json says: low resolution, few colors,
/// the right size, standing on their origin, and looking along -Z. Run with: -- --bake path/to/art [--only id,id]
/// </summary>
public partial class ArtBaker(string art, string only) : Node
{
    /// <summary>How to bake one thing. Sizes are in meters.</summary>
    /// <param name="Kind">ground, card, icons, stack, prop, person, head, moves, beast, or kit for all models from Blender at once.</param>
    /// <param name="Size">How many pixels wide the picture is.</param>
    /// <param name="Tall">How tall it gets, or how long, or how wide. Only one of these.</param>
    /// <param name="Turn">Degrees around X, then around Y and then around Z, before it is measured.</param>
    /// <param name="Grip">For what is held in a hand: how far from its end at +Z the hand is, from 0 to 1.</param>
    /// <param name="Pivot">Where its origin is, from 0 to 1 across its box. The middle of its bottom if not given.</param>
    /// <param name="Stretch">How much more to scale it along each axis.</param>
    /// <param name="Names">What the pictures of a sheet of icons are called, in order, or what each clip that is wanted is called there and here.</param>
    /// <param name="For">Whose skeletons the clips are made for as well.</param>
    /// <param name="Palms">How many degrees the palms of each of those turn inward to rest like those of the one who moves.</param>
    /// <param name="Fill">Whether to close the holes inside of a picture. For a stack: whether it is made of cut-outs.</param>
    /// <param name="Erase">Two corners of a box, from 0 to 1 across its own, in which nothing is kept.</param>
    /// <param name="Rests">Whether to add a clip of standing still.</param>
    /// <param name="Fits">Whether the clips were made for the very bones that they are for.</param>
    /// <param name="Cut">Which part of its height to keep, from and to.</param>
    /// <param name="Slim">How much of its width to keep, from the middle.</param>
    /// <param name="Tint">Multiplies the picture.</param>
    /// <param name="Skin">Whether its skin can have any color. Its picture then only keeps what is lighter or darker than the rest of it.</param>
    public sealed record Entry(string Id, string Kind, int Size = 128, float? Tall = null, float? Long = null, float? Wide = null, float[]? Turn = null, float[]? Pivot = null, float[]? Stretch = null,
        string[]? Names = null, string[]? For = null, string? From = null, float[]? Cut = null, float[]? Tint = null, float Gray = 0f, float Contrast = 1f, string[]? Loops = null, float? Grip = null, float? Slim = null, float[]? Erase = null, bool Rests = false, bool Fits = false, bool Fill = false, float[]? Palms = null, bool Skin = false, bool Coats = false, bool Hides = false);

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private const string Textures = "res://assets/textures/", Models = "res://assets/models/";

    public ArtBaker() : this("", "") { }

    public override void _Ready()
    {
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Textures));
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Models));
        var wanted = only.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        int failed = 0;
        foreach (var e in JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(Path.Combine(art, "bake.json")), Options)!)
        {
            if (wanted.Count > 0 && !wanted.Contains(e.Id))
                continue;
            if (e.Kind is not ("kit" or "figures" or "shape") && (e.Kind == "stack" ? e.Names! : (e.From ?? e.Id).Split(',')).Concat(e.For ?? []).Any(id => !File.Exists(Path.Combine(art, "raw", id + ".png")) && !File.Exists(Path.Combine(art, "raw", id + ".glb"))))
            {
                GD.Print($"[bake] {e.Id}: not there yet");
                continue;
            }
            try
            {
                switch (e.Kind)
                {
                    case "ground": SaveTexture(e.Id, Ground(e)); break;
                    case "card": SaveTexture(e.Id, Card(e)); break;
                    case "stack": Stack(e); break;
                    case "icons": Icons(e); break;
                    case "prop": Prop(e); break;
                    case "kit": Kit(e); break;
                    case "shape": Shape(e); break;
                    case "figures": Figures(e); break;
                    case "person" or "beast": Rigged(e); break;
                    case "head": Head(e); break;
                    case "moves": Moves(e); break;
                    default: throw new InvalidDataException($"unknown kind {e.Kind}");
                }
            }
            catch (Exception problem)
            {
                failed++;
                GD.PrintErr($"[bake] {e.Id}: {problem}");
            }
        }
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    private string Raw(Entry e, string ending) => Path.Combine(art, "raw", (e.From ?? e.Id) + ending);

    // --- Pictures ------------------------------------------------------------------------------

    private static Image Load(string path)
    {
        var image = Image.LoadFromFile(path) ?? throw new FileNotFoundException(path);
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    private static readonly int[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    /// <summary>Leaves 32 steps of each color, scattered so that it still looks smooth from further away.</summary>
    private static void Reduce(Image image, Entry e, bool cut)
    {
        byte[] d = image.GetData();
        int w = image.GetWidth(), h = image.GetHeight();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int at = (y * w + x) * 4;
                float gray = d[at] * 0.3f + d[at + 1] * 0.59f + d[at + 2] * 0.11f, off = (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f - 0.5f;
                for (int c = 0; c < 3; c++)
                {
                    float v = Mathf.Lerp(d[at + c], gray, e.Gray) * (e.Tint?[c] ?? 1f);
                    v = (v - 128f) * e.Contrast + 128f;
                    d[at + c] = (byte)Math.Clamp(MathF.Round(v / 255f * 31f + off * 0.9f) / 31f * 255f, 0f, 255f);
                }
                if (cut)
                    d[at + 3] = (byte)(d[at + 3] >= 110 ? 255 : 0);
            }
        image.SetData(w, h, false, Image.Format.Rgba8, d);
    }

    private Image Ground(Entry e)
    {
        var image = Load(Raw(e, ".png"));
        image.Resize(e.Size, e.Size, Image.Interpolation.Lanczos);
        Seamless(image);
        Reduce(image, e, cut: false);
        image.Convert(Image.Format.Rgb8);
        image.GenerateMipmaps();
        return image;
    }

    /// <summary>Fades a narrow strip along two sides into what lies beyond the opposite ones, so that no edge shows where it repeats.</summary>
    private static void Seamless(Image image)
    {
        int size = image.GetWidth(), strip = size / 10;
        for (int turn = 0; turn < 2; turn++)
            for (int k = 0; k < size; k++)
                for (int i = 0; i < strip; i++)
                {
                    // Mirrored around the seam, which is close enough for a strip this narrow
                    float t = 0.5f * (1f - i / (float)strip);
                    var (x, y) = turn == 0 ? (i, k) : (k, i);
                    var (ox, oy) = turn == 0 ? (size - 1 - i, k) : (k, size - 1 - i);
                    Color a = image.GetPixel(x, y), b = image.GetPixel(ox, oy);
                    image.SetPixel(x, y, a.Lerp(b, t));
                    image.SetPixel(ox, oy, b.Lerp(a, t));
                }
    }

    private Image Card(Entry e)
    {
        var image = Load(Raw(e, ".png"));
        if (e.Fill && e.Kind == "card")
            Fill(image);
        Clean(image);
        var used = image.GetUsedRect();
        image = image.GetRegion(used);
        int longer = Math.Max(used.Size.X, used.Size.Y);
        // Colors must reach beyond the edges before it shrinks, or those would turn dark.
        image.FixAlphaEdges();
        image.Resize(Math.Max(8, used.Size.X * e.Size / longer), Math.Max(8, used.Size.Y * e.Size / longer), Image.Interpolation.Cubic);
        Reduce(image, e, cut: true);
        image.FixAlphaEdges();
        return WithMipmaps(image);
    }

    /// <summary>Several pictures of one size that a shader picks from by number. Cut-outs stand on the lower edge.</summary>
    private void Stack(Entry e)
    {
        var all = new Godot.Collections.Array<Image>();
        foreach (string name in e.Names!)
        {
            var one = e with { Id = name, From = null };
            if (!e.Fill)
            {
                all.Add(Ground(one));
                continue;
            }
            var card = Card(one);
            card.ClearMipmaps();
            var square = Image.CreateEmpty(e.Size, e.Size, false, Image.Format.Rgba8);
            square.BlitRect(card, new Rect2I(Vector2I.Zero, card.GetSize()), new Vector2I((e.Size - card.GetWidth()) / 2, e.Size - card.GetHeight()));
            square.FixAlphaEdges();
            all.Add(WithMipmaps(square));
        }
        // A texture of this kind doesn't keep its pictures without a graphics card. See Arts.Stack.
        var stack = new Resource();
        stack.SetMeta("pictures", all);
        Save(stack, Textures + e.Id + ".res");
        GD.Print($"[bake] {e.Id}: {all.Count} of {e.Size}");
    }

    /// <summary>Anything less solid than this is a hole.</summary>
    private const int Clear = 40;

    /// <summary>
    /// Makes everything solid that can't be reached from the outside. Cut-outs of gray things have holes in them, and cracks that lead there. Only what
    /// is wider than those counts as open. Specks beside the picture are dropped.
    /// </summary>
    private static void Fill(Image image)
    {
        byte[] d = image.GetData();
        int w = image.GetWidth(), h = image.GetHeight(), crack = Math.Max(2, Math.Max(w, h) / 150);
        KeepLargest(d, w, h);
        // How many solid ones are up and to the left of each, to count those in any square at once
        var sums = new int[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                sums[(y + 1) * (w + 1) + x + 1] = sums[y * (w + 1) + x + 1] + sums[(y + 1) * (w + 1) + x] - sums[y * (w + 1) + x] + (d[(y * w + x) * 4 + 3] > Clear ? 1 : 0);
        int Solid(int x, int y)
        {
            int x0 = Math.Max(0, x - crack), y0 = Math.Max(0, y - crack), x1 = Math.Min(w, x + crack + 1), y1 = Math.Min(h, y + crack + 1);
            return sums[y1 * (w + 1) + x1] - sums[y0 * (w + 1) + x1] - sums[y1 * (w + 1) + x0] + sums[y0 * (w + 1) + x0];
        }
        var outside = new bool[w * h];
        var next = new Stack<int>();
        void Visit(int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || outside[y * w + x] || Solid(x, y) > 0)
                return;
            outside[y * w + x] = true;
            next.Push(y * w + x);
        }
        for (int i = 0; i < Math.Max(w, h); i++)
        {
            Visit(i, 0); Visit(i, h - 1); Visit(0, i); Visit(w - 1, i);
        }
        while (next.TryPop(out int at))
        {
            Visit(at % w - 1, at / w); Visit(at % w + 1, at / w); Visit(at % w, at / w - 1); Visit(at % w, at / w + 1);
        }
        // From there back to the edges of what is solid
        var open = (bool[])outside.Clone();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (open[y * w + x])
                    for (int v = Math.Max(0, y - crack); v <= Math.Min(h - 1, y + crack); v++)
                        for (int u = Math.Max(0, x - crack); u <= Math.Min(w - 1, x + crack); u++)
                            outside[v * w + u] |= d[(v * w + u) * 4 + 3] <= Clear;
        for (int i = 0; i < w * h; i++)
        {
            if (outside[i])
                continue;
            float a = d[i * 4 + 3] / 255f;
            for (int c = 0; c < 3; c++)
                d[i * 4 + c] = (byte)Mathf.Lerp(150f, d[i * 4 + c], a);
            d[i * 4 + 3] = 255;
        }
        image.SetData(w, h, false, Image.Format.Rgba8, d);
    }

    /// <summary>Makes everything transparent that doesn't hang together with the largest part.</summary>
    private static void KeepLargest(byte[] d, int w, int h)
    {
        var part = new int[w * h];
        var next = new Stack<int>();
        int parts = 0, best = 0, most = 0;
        for (int from = 0; from < w * h; from++)
        {
            if (part[from] != 0 || d[from * 4 + 3] <= Clear)
                continue;
            int count = 0;
            part[from] = ++parts;
            next.Push(from);
            while (next.TryPop(out int at))
            {
                count++;
                for (int y = Math.Max(0, at / w - 1); y <= Math.Min(h - 1, at / w + 1); y++)
                    for (int x = Math.Max(0, at % w - 1); x <= Math.Min(w - 1, at % w + 1); x++)
                        if (part[y * w + x] == 0 && d[(y * w + x) * 4 + 3] > Clear)
                        {
                            part[y * w + x] = parts;
                            next.Push(y * w + x);
                        }
            }
            if (count > most)
                (best, most) = (parts, count);
        }
        for (int i = 0; i < w * h; i++)
            if (part[i] != best)
                d[i * 4 + 3] = 0;
    }

    /// <summary>Drops what is nearly transparent, such as the halo of a cut-out.</summary>
    private static void Clean(Image image)
    {
        byte[] d = image.GetData();
        for (int i = 3; i < d.Length; i += 4)
            if (d[i] < 40)
                d[i] = 0;
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, d);
    }

    /// <summary>Smaller copies in which as much stays solid as in the first, or leaves would vanish in the distance.</summary>
    private static Image WithMipmaps(Image image)
    {
        int w = image.GetWidth(), h = image.GetHeight();
        var data = new List<byte>(image.GetData());
        float solid = Share(image.GetData(), 1f);
        for (int mw = w, mh = h; mw > 1 || mh > 1;)
        {
            mw = Math.Max(1, mw / 2);
            mh = Math.Max(1, mh / 2);
            var small = (Image)image.Duplicate();
            small.Resize(mw, mh, Image.Interpolation.Trilinear);
            byte[] d = small.GetData();
            float low = 0.5f, high = 6f;
            for (int i = 0; i < 12; i++)
                if (Share(d, (low + high) / 2f) < solid) low = (low + high) / 2f; else high = (low + high) / 2f;
            for (int i = 3; i < d.Length; i += 4)
                d[i] = (byte)Math.Min(255f, d[i] * high);
            data.AddRange(d);
        }
        return Image.CreateFromData(w, h, true, Image.Format.Rgba8, [.. data]);

        static float Share(byte[] d, float by)
        {
            int n = 0;
            for (int i = 3; i < d.Length; i += 4)
                n += d[i] * by >= 127f ? 1 : 0;
            return n / (d.Length / 4f);
        }
    }

    private void Icons(Entry e)
    {
        var sheet = Load(Raw(e, ".png"));
        Clean(sheet);
        int w = sheet.GetWidth() / 4, h = sheet.GetHeight() / 4;
        for (int i = 0; i < e.Names!.Length; i++)
        {
            var one = sheet.GetRegion(new Rect2I(i % 4 * w, i / 4 * h, w, h));
            var used = one.GetUsedRect();
            if (used.Size.X < 8)
            {
                GD.PrintErr($"[bake] {e.Id}: nothing at {i + 1}");
                continue;
            }
            one = one.GetRegion(used);
            one.FixAlphaEdges();
            int longer = Math.Max(used.Size.X, used.Size.Y), inner = e.Size - 4;
            one.Resize(Math.Max(4, used.Size.X * inner / longer), Math.Max(4, used.Size.Y * inner / longer), Image.Interpolation.Cubic);
            Reduce(one, e, cut: true);
            var square = Image.CreateEmpty(e.Size, e.Size, false, Image.Format.Rgba8);
            square.BlitRect(one, new Rect2I(Vector2I.Zero, one.GetSize()), (new Vector2I(e.Size, e.Size) - one.GetSize()) / 2);
            square.FixAlphaEdges();
            SaveTexture("icon-" + e.Names[i], WithMipmaps(square));
        }
    }

    /// <summary>Keeps a picture of an item that was taken from its model: small, in few colors, and with a dark line around it.</summary>
    public static void SaveIcon(string id, Image image)
    {
        image.Resize(64, 64, Image.Interpolation.Lanczos);
        Reduce(image, new Entry(id, "icon", Contrast: 1.12f), cut: true);
        byte[] d = image.GetData(), from = (byte[])d.Clone();
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                bool Solid(int dx, int dy) => x + dx is >= 0 and < 64 && y + dy is >= 0 and < 64 && from[((y + dy) * 64 + x + dx) * 4 + 3] > 0;
                if (Solid(0, 0) || !(Solid(1, 0) || Solid(-1, 0) || Solid(0, 1) || Solid(0, -1)))
                    continue;
                int at = (y * 64 + x) * 4;
                (d[at], d[at + 1], d[at + 2], d[at + 3]) = (24, 22, 34, 255);
            }
        image.SetData(64, 64, false, Image.Format.Rgba8, d);
        SaveTexture("icon-" + id, WithMipmaps(image));
    }

    private static void SaveTexture(string id, Image image)
    {
        Save(ImageTexture.CreateFromImage(image), Textures + id + ".res");
        GD.Print($"[bake] {id}: {image.GetWidth()}x{image.GetHeight()}");
    }

    private static void Save(Resource what, string path)
    {
        var said = ResourceSaver.Save(what, path, ResourceSaver.SaverFlags.Compress);
        if (said != Error.Ok)
            throw new IOException($"{path}: {said}");
    }

    // --- Models --------------------------------------------------------------------------------

    private static Node3D Open(string path)
    {
        var document = new GltfDocument();
        var state = new GltfState();
        var said = document.AppendFromFile(path, state);
        return said == Error.Ok ? (Node3D)document.GenerateScene(state) : throw new IOException($"{path}: {said}");
    }

    private static IEnumerable<T> All<T>(Node node) where T : Node => node.GetChildren().SelectMany(All<T>).Concat(node is T it ? [it] : []);

    private static Transform3D Under(Node3D node, Node3D top) => node == top ? Transform3D.Identity : Under((Node3D)node.GetParent(), top) * node.Transform;

    private Material Painted(Material? was, Entry e)
    {
        var image = (was as BaseMaterial3D)?.AlbedoTexture?.GetImage() ?? throw new InvalidDataException("it has no picture");
        if (image.IsCompressed())
            image.Decompress();
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        image.Resize(e.Size, e.Size, Image.Interpolation.Lanczos);
        if (e.Skin)
            return Look.Material("body", ("picture", ImageTexture.CreateFromImage(WithMipmaps(Bare(image)))));
        Reduce(image, e, cut: false);
        image.Convert(Image.Format.Rgb8);
        image.GenerateMipmaps();
        return Look.Material("model", ("picture", ImageTexture.CreateFromImage(image)));
    }

    /// <summary>All of art/kit in as few meshes as possible: kit.res, kit-2.res and so on, because none can have more than 256 surfaces. What each surface is called says which model it belongs to, what it is made of and which color it gets.</summary>
    private void Kit(Entry e)
    {
        var scene = Open(Path.Combine(art, "kit", "kit.glb"));
        const int most = 256;
        var all = new ArrayMesh();
        int files = 1, surfaces = 0;
        string Next() => Models + e.Id + (files > 1 ? $"-{files}" : "") + ".res";
        foreach (var part in All<MeshInstance3D>(scene).OrderBy(p => (string)p.Name, StringComparer.Ordinal))
            for (int s = 0; s < part.Mesh.GetSurfaceCount(); s++)
            {
                if (all.GetSurfaceCount() == most)
                {
                    Save(all, Next());
                    all = new ArrayMesh();
                    files++;
                }
                surfaces++;
                var was = part.Mesh.SurfaceGetArrays(s);
                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                foreach (var kind in new[] { Mesh.ArrayType.Vertex, Mesh.ArrayType.Normal, Mesh.ArrayType.TexUV, Mesh.ArrayType.Color, Mesh.ArrayType.Index })
                    arrays[(int)kind] = was[(int)kind];
                all.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                all.SurfaceSetName(all.GetSurfaceCount() - 1, $"{part.Name}/{part.Mesh.SurfaceGetMaterial(s).ResourceName}");
            }
        Save(all, Next());
        GD.Print($"[bake] {e.Id}: {surfaces} surfaces in {files} files");
        scene.Free();
    }

    /// <summary>A small thing from art/props. Its surfaces are called what they are made of, and Handmade says how that looks.</summary>
    private void Shape(Entry e)
    {
        var scene = Open(Path.Combine(art, "props", e.Id + ".glb"));
        var part = All<MeshInstance3D>(scene).Single();
        var all = new ArrayMesh();
        for (int s = 0; s < part.Mesh.GetSurfaceCount(); s++)
        {
            var was = part.Mesh.SurfaceGetArrays(s);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            foreach (var kind in new[] { Mesh.ArrayType.Vertex, Mesh.ArrayType.Normal, Mesh.ArrayType.TexUV, Mesh.ArrayType.Color, Mesh.ArrayType.Index })
                arrays[(int)kind] = was[(int)kind];
            all.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            all.SurfaceSetName(s, part.Mesh.SurfaceGetMaterial(s).ResourceName);
        }
        Save(all, Models + e.Id + ".res");
        scene.Free();
    }

    /// <summary>All of art/figures in one mesh, whose surfaces are called as in "Serpent-Skin", with a picture of the fine shape and a painted emblem for each creature. The
    /// color of a corner is which way it looks, as the pictures were made for that.</summary>
    private void Figures(Entry e)
    {
        var scenes = Directory.GetFiles(Path.Combine(art, "figures"), "*.glb").Select(Open).ToArray();
        var all = new ArrayMesh();
        foreach (var part in scenes.SelectMany(All<MeshInstance3D>).OrderBy(p => (string)p.Name, StringComparer.Ordinal))
        {
            var was = part.Mesh.SurfaceGetArrays(0);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            foreach (var kind in new[] { Mesh.ArrayType.Vertex, Mesh.ArrayType.Normal, Mesh.ArrayType.TexUV, Mesh.ArrayType.Index })
                arrays[(int)kind] = was[(int)kind];
            arrays[(int)Mesh.ArrayType.Color] = was[(int)Mesh.ArrayType.Normal].AsVector3Array().Select(n => new Color(n.X * 0.5f + 0.5f, n.Y * 0.5f + 0.5f, n.Z * 0.5f + 0.5f)).ToArray();
            all.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            all.SurfaceSetName(all.GetSurfaceCount() - 1, part.Name);
        }
        Save(all, Models + e.Id + ".res");
        foreach (var path in Directory.GetFiles(Path.Combine(art, "figures"), "*.png"))
        {
            var image = Load(path);
            image.GenerateMipmaps();
            image.Compress(Image.CompressMode.Bptc, Image.CompressSource.Generic);
            SaveTexture(Path.GetFileNameWithoutExtension(path), image);
        }
        GD.Print($"[bake] {e.Id}: {all.GetSurfaceCount()} surfaces");
        foreach (var scene in scenes)
            scene.Free();
    }

    private void Prop(Entry e)
    {
        var scene = Open(Raw(e, ".glb"));
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        Material? was = null;
        var turn = e.Turn is { } t ? new Basis(Vector3.Back, Mathf.DegToRad(t[2])) * new Basis(Vector3.Up, Mathf.DegToRad(t[1])) * new Basis(Vector3.Right, Mathf.DegToRad(t[0])) : Basis.Identity;
        foreach (var part in All<MeshInstance3D>(scene))
            for (int s = 0; s < part.Mesh.GetSurfaceCount(); s++)
            {
                was ??= part.GetActiveMaterial(s);
                tool.AppendFrom(part.Mesh, s, new Transform3D(turn, Vector3.Zero) * Under(part, scene));
            }
        var arrays = tool.CommitToArrays();
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        if (e.Slim is { } slim)
        {
            var all = BoxOf(points, arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
            float middle = all.GetCenter().X, half = all.Size.X / 2f * slim;
            arrays[(int)Mesh.ArrayType.Index] = arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Chunk(3).Where(t => Mathf.Abs((points[t[0]] + points[t[1]] + points[t[2]]).X / 3f - middle) < half).SelectMany(t => t).ToArray();
        }
        if (e.Erase is { } erase)
        {
            var all = BoxOf(points, arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
            var gone = new Aabb(all.Position + all.Size * new Vector3(erase[0], erase[1], erase[2]), all.Size * new Vector3(erase[3] - erase[0], erase[4] - erase[1], erase[5] - erase[2]));
            arrays[(int)Mesh.ArrayType.Index] = arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Chunk(3).Where(t => !gone.HasPoint((points[t[0]] + points[t[1]] + points[t[2]]) / 3f)).SelectMany(t => t).ToArray();
        }
        if (e.Slim != null || e.Erase != null)
            arrays[(int)Mesh.ArrayType.Index] = Largest(arrays[(int)Mesh.ArrayType.Index].AsInt32Array(), points);
        // Without the corners that nothing uses any more, or it would seem larger than it is
        arrays = Slice(arrays, e.Cut ?? [0f, 1f]);
        points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var box = BoxOf(points, arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
        float scale = e.Tall is { } tall ? tall / box.Size.Y : e.Long is { } length ? length / box.Size.Z : e.Wide is { } wide ? wide / box.Size.X : 1f;
        var by = Vector3.One * scale * (e.Stretch is { } s3 ? new Vector3(s3[0], s3[1], s3[2]) : Vector3.One);
        var pivot = box.Position + box.Size * (e.Pivot is { } p ? new Vector3(p[0], p[1], p[2]) : new Vector3(0.5f, 0f, 0.5f));
        if (e.Grip is { } grip)
        {
            // Wherever its handle is: a tool isn't the same on both sides.
            float back = box.End.Z, along = box.Size.Z;
            var handle = points.Where(at => at.Z > back - along * 0.35f).ToList();
            var hull = new Aabb(handle[0], Vector3.Zero);
            foreach (var at in handle)
                hull = hull.Expand(at);
            pivot = hull.GetCenter() with { Z = back - along * grip };
        }
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = (points[i] - pivot) * by;
            normals[i] = (normals[i] / by).Normalized();
        }
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Tangent] = default;
        arrays[(int)Mesh.ArrayType.Color] = default;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, Painted(was, e));
        Save(mesh, Models + e.Id + ".res");
        GD.Print($"[bake] {e.Id}: {arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Length / 3} triangles, {box.Size * by}");
        scene.Free();
    }

    /// <summary>Drops the crumbs that are left after something was cut off.</summary>
    private static int[] Largest(int[] indices, Vector3[] points)
    {
        var same = new Dictionary<Vector3I, int>();
        int[] of = [.. points.Select((p, i) => same.TryGetValue((Vector3I)(p * 4000f).Round(), out int first) ? first : same[(Vector3I)(p * 4000f).Round()] = i)];
        int[] next = [.. Enumerable.Range(0, points.Length)];
        int Root(int i)
        {
            while (next[i] != i)
                i = next[i] = next[next[i]];
            return i;
        }
        foreach (int[] t in indices.Chunk(3))
        {
            next[Root(of[t[0]])] = Root(of[t[1]]);
            next[Root(of[t[1]])] = Root(of[t[2]]);
        }
        var groups = indices.Chunk(3).GroupBy(t => Root(of[t[0]])).ToList();
        int most = groups.Max(g => g.Count());
        return [.. groups.Where(g => g.Count() > most / 12).SelectMany(g => g).SelectMany(t => t)];
    }

    /// <summary>Keeps what is between two heights, and cuts through triangles that reach further.</summary>
    private static Godot.Collections.Array Slice(Godot.Collections.Array arrays, float[] cut)
    {
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var uvs = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
        int[] indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        var box = BoxOf(points, indices);
        float low = box.Position.Y + box.Size.Y * cut[0] - 1e-4f, high = box.Position.Y + box.Size.Y * cut[1] + 1e-4f;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (int[] t in indices.Chunk(3))
        {
            List<(Vector3 P, Vector3 N, Vector2 U)> shape = [.. t.Select(i => (points[i], normals[i], uvs[i]))];
            shape = Half(Half(shape, p => p.Y - low), p => high - p.Y);
            for (int i = 2; i < shape.Count; i++)
                foreach (var (p, n, u) in new[] { shape[0], shape[i - 1], shape[i] })
                {
                    tool.SetNormal(n);
                    tool.SetUV(u);
                    tool.AddVertex(p);
                }
        }
        tool.Index();
        return tool.CommitToArrays();

        static List<(Vector3 P, Vector3 N, Vector2 U)> Half(List<(Vector3 P, Vector3 N, Vector2 U)> shape, Func<Vector3, float> inside)
        {
            var left = new List<(Vector3, Vector3, Vector2)>();
            for (int i = 0; i < shape.Count; i++)
            {
                var (a, b) = (shape[i], shape[(i + 1) % shape.Count]);
                float da = inside(a.P), db = inside(b.P), k = da / (da - db);
                if (da >= 0f)
                    left.Add(a);
                if (da >= 0f != db >= 0f)
                    left.Add((a.P.Lerp(b.P, k), a.N.Lerp(b.N, k).Normalized(), a.U.Lerp(b.U, k)));
            }
            return left;
        }
    }

    private static Aabb BoxOf(Vector3[] points, int[] indices)
    {
        var box = new Aabb(points[indices[0]], Vector3.Zero);
        foreach (int i in indices)
            box = box.Expand(points[i]);
        return box;
    }

    /// <summary>Takes the color out of skin and leaves 0.5 where it is as light as most of it. Alpha is 1 there, and 0 on cloth, which has little color to begin with.</summary>
    private static Image Bare(Image image)
    {
        byte[] d = image.GetData();
        static float Skin(byte r, byte b) => Math.Clamp(((r - b) / Math.Max(1f, r) - 0.20f) / 0.12f, 0f, 1f);
        Span<double> sum = stackalloc double[4];
        for (int i = 0; i < d.Length; i += 4)
            if (Skin(d[i], d[i + 2]) is var s && d[i] > 60)
            {
                for (int c = 0; c < 3; c++)
                    sum[c] += d[i + c] * s;
                sum[3] += s;
            }
        for (int i = 0; i < d.Length; i += 4)
        {
            float skin = Skin(d[i], d[i + 2]);
            for (int c = 0; c < 3; c++)
                d[i + c] = (byte)Math.Clamp(Mathf.Lerp(d[i + c], d[i + c] / (sum[c] / sum[3]) * 128.0, skin), 0.0, 255.0);
            d[i + 3] = (byte)(skin * 255f);
        }
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, d);
        return image;
    }

    /// <summary>The plain head that all others are made of. It stays as it is, because HeadShape knows where everything on it lies.</summary>
    private void Head(Entry e)
    {
        var scene = Open(Raw(e, ".glb"));
        var skin = All<MeshInstance3D>(scene).First();
        var image = ((BaseMaterial3D)skin.GetActiveMaterial(0)).AlbedoTexture.GetImage();
        if (image.IsCompressed())
            image.Decompress();
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        image.Resize(e.Size, e.Size, Image.Interpolation.Lanczos);
        int w = image.GetWidth(), h = image.GetHeight();
        byte[] d = image.GetData();
        // Only the eyes are white.
        var eyes = new float[w * h];
        var light = new float[w * h];
        double sum = 0, count = 0;
        for (int i = 0; i < eyes.Length; i++)
        {
            float r = d[i * 4], g = d[i * 4 + 1], b = d[i * 4 + 2];
            eyes[i] = Math.Clamp((0.24f - (r - b) / Math.Max(1f, r)) / 0.10f, 0f, 1f) * Math.Clamp((r - 120f) / 40f, 0f, 1f);
            light[i] = r * 0.3f + g * 0.59f + b * 0.11f;
            if (eyes[i] < 0.01f && r > 60f)
                (sum, count) = (sum + light[i], count + 1);
        }
        // What lies this close to an eye gets its lashes.
        int wide = Math.Max(1, e.Size / 128);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float near = 0f;
                for (int v = -wide; v <= wide; v++)
                    for (int u = -wide; u <= wide; u++)
                        if (x + u >= 0 && x + u < w && y + v >= 0 && y + v < h)
                            near = MathF.Max(near, eyes[(y + v) * w + x + u] * Math.Clamp(1.2f - MathF.Sqrt(u * u + v * v) / wide, 0f, 1f));
                d[i * 4] = (byte)Math.Clamp(light[i] / (sum / count) * 128.0, 0.0, 255.0);
                d[i * 4 + 1] = (byte)(eyes[i] * 255f);
                d[i * 4 + 2] = (byte)(near * 255f);
                d[i * 4 + 3] = 255;
            }
        image.SetData(w, h, false, Image.Format.Rgba8, d);
        image.Convert(Image.Format.Rgb8);
        image.GenerateMipmaps();
        SaveTexture(e.Id, image);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, skin.Mesh.SurfaceGetArrays(0));
        Save(mesh, Models + e.Id + ".res");
        GD.Print($"[bake] {e.Id}: {mesh.GetAabb()}");
    }

    /// <summary>A model with a skeleton. Its scene keeps the names that Meshy gives the bones.</summary>
    private void Rigged(Entry e)
    {
        var scene = Open(Raw(e, ".glb"));
        foreach (var player in All<AnimationPlayer>(scene).ToList())
        {
            player.GetParent().RemoveChild(player);
            player.Free();
        }
        var skeleton = All<Skeleton3D>(scene).First();
        skeleton.Name = "Skeleton3D";
        var skins = All<MeshInstance3D>(scene).ToList();
        foreach (var skin in skins)
        {
            if (e.Coats)
            {
                Coated(skin, e);
                continue;
            }
            if (e.Hides)
            {
                Hidden(skin, e);
                continue;
            }
            var mesh = (ArrayMesh)skin.Mesh;
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                mesh.SurfaceSetMaterial(s, Painted(skin.GetActiveMaterial(s), e));
        }
        var box = skins.Select(s => Under(s, scene) * s.Mesh.GetAabb()).Aggregate((a, b) => a.Merge(b));
        GD.Print($"[bake] {e.Id}: {box.Size}, skeleton at {Under(skeleton, scene)}");
        if (only.Contains(e.Id))
            for (int i = 0; i < skeleton.GetBoneCount(); i++)
                GD.Print($"   {i} {skeleton.GetBoneName(i)} < {skeleton.GetBoneParent(i)} at {skeleton.GetBoneGlobalRest(i).Origin}");
        float scale = e.Tall is { } tall ? tall / box.Size.Y : e.Long is { } length ? length / box.Size.Z : 1f;
        // People stand on their origin already, but animals are around it.
        var root = new Node3D
        {
            Name = "Model", Basis = new Basis(Vector3.Up, Mathf.Pi + Mathf.DegToRad(e.Turn?[1] ?? 0f)).Scaled(Vector3.One * scale), Position = new Vector3(0, -box.Position.Y * scale, 0),
        };
        root.AddChild(scene);
        foreach (var child in All<Node>(scene))
            child.Owner = root;
        if (Fingers.People.Contains(e.Id))
            Fingers.Grow(root, e.Id);
        var packed = new PackedScene();
        packed.Pack(root);
        Save(packed, Models + e.Id + ".scn");
        root.Free();
    }

    /// <summary>One of the pictures that belong to a model</summary>
    private ImageTexture Map(Entry e, string name, int size)
    {
        var image = Image.LoadFromFile(Path.Combine(art, "raw", $"{e.Id}-{name}.png")) ?? throw new InvalidDataException($"there is no {name}");
        image.Resize(size, size, Image.Interpolation.Lanczos);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>A mesh of which each corner knows where it is while the animal stands at rest</summary>
    private static ArrayMesh Remembering(Godot.Collections.Array arrays, Func<Vector3, Vector3> where, Material look)
    {
        arrays[(int)Mesh.ArrayType.Custom0] = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Select(where).SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray();
        var made = new ArrayMesh();
        made.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        made.SurfaceSetMaterial(0, look);
        return made;
    }

    /// <summary>For animals that come in several colors, but keep what was painted on them. See art/moves/hides.py.</summary>
    private void Hidden(MeshInstance3D skin, Entry e)
    {
        var mesh = (ArrayMesh)skin.Mesh;
        if (mesh.GetSurfaceCount() != 1)
            throw new InvalidDataException($"{e.Id} is made of {mesh.GetSurfaceCount()} pieces");
        var picture = ((ShaderMaterial)Painted(skin.GetActiveMaterial(0), e)).GetShaderParameter("picture");
        // It goes by the box around its corners, as hides.py does.
        var arrays = mesh.SurfaceGetArrays(0);
        var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        Vector3 low = at.Aggregate((a, b) => a.Min(b)), size = at.Aggregate((a, b) => a.Max(b)) - low;
        skin.Mesh = Remembering(arrays, v => new Vector3(v.X / size.Z, (v.Y - low.Y) / size.Y, (v.Z - low.Z) / size.Z), Look.Material("hide", ("picture", picture), ("parts", Map(e, "hide", 512))));
    }

    /// <summary>For animals of which each has a coat of its own. That goes by where on the body something is, so each corner remembers where it is at rest.
    /// Their hair comes in several pieces, of which some are shown.</summary>
    private void Coated(MeshInstance3D skin, Entry e)
    {
        var was = (ArrayMesh)skin.Mesh;
        var look = Look.Material("coat", ("paint", Map(e, "paint", e.Size)), ("parts", Map(e, "parts", e.Size)));
        for (int s = 0; s < was.GetSurfaceCount(); s++)
        {
            var arrays = was.SurfaceGetArrays(s);
            var made = Remembering(arrays, v => v, look);
            string name = skin.GetActiveMaterial(s).ResourceName;
            if (name == "painted")
                skin.SetMeta("body", made);
            else
                skin.GetParent().AddChild(new MeshInstance3D { Name = name, Mesh = made, Skin = skin.Skin, Skeleton = skin.Skeleton, Transform = skin.Transform });
        }
        skin.Mesh = (ArrayMesh)skin.GetMeta("body");
        skin.RemoveMeta("body");
    }

    /// <summary>Collects the clips of one body, and turns them to fit the bones of others.</summary>
    private void Moves(Entry e)
    {
        var clips = new List<(string Name, Godot.Animation Clip, Skeleton3D From, Transform3D Above)>();
        foreach (string file in e.From!.Split(','))
        {
            var scene = Open(Path.Combine(art, "raw", file + ".glb"));
            var bones = All<Skeleton3D>(scene).First();
            foreach (var player in All<AnimationPlayer>(scene))
                foreach (string name in player.GetAnimationList())
                    // "Regular_Jump=jump"
                    if (e.Names == null && name != "RESET")
                        clips.Add((name, player.GetAnimation(name), bones, Under(bones, scene)));
                    else if (e.Names?.FirstOrDefault(m => m.Split('=')[0] == name) is { } match)
                        clips.Add((match.Split('=')[1], player.GetAnimation(name), bones, Under(bones, scene)));
        }
        for (int r = 0; r < e.For!.Length; r++)
        {
            string rig = e.For[r];
            var scene = Open(Path.Combine(art, "raw", rig + ".glb"));
            var to = All<Skeleton3D>(scene).First();
            var library = new AnimationLibrary();
            // Those of animals come from art/moves, where they were made for these very bones.
            foreach (var (name, clip, _, _) in clips.Where(_ => e.Fits))
                library.AddAnimation(name, AsIs(clip, to, e.Loops?.Contains(name) == true));
            foreach (var (name, clip, from, above) in clips.Where(_ => !e.Fits))
                library.AddAnimation(name, Fitted(clip, from, above, to, Under(to, scene), e.Loops?.Contains(name) == true, e.Palms?[r] ?? 0f));
            if (e.Rests)
                library.AddAnimation("idle", Resting(to));
            Save(library, Models + rig + "-moves.res");
            GD.Print($"[bake] {rig}: {string.Join(", ", clips.Select(c => $"{c.Name} {c.Clip.Length:0.0} s"))}");
        }
    }

    private static Godot.Animation AsIs(Godot.Animation clip, Skeleton3D bones, bool loops)
    {
        var made = (Godot.Animation)clip.Duplicate(true);
        made.LoopMode = loops ? Godot.Animation.LoopModeEnum.Linear : Godot.Animation.LoopModeEnum.None;
        for (int t = made.GetTrackCount() - 1; t >= 0; t--)
        {
            string bone = made.TrackGetPath(t).GetConcatenatedSubNames();
            if (bones.FindBone(bone) < 0)
                made.RemoveTrack(t);
            else
                made.TrackSetPath(t, "Skeleton3D:" + bone);
        }
        made.Optimize(0.002f, 0.002f, 3);
        return made;
    }

    /// <summary>Standing still and breathing, for those that nobody made such a clip for.</summary>
    private static Godot.Animation Resting(Skeleton3D bones)
    {
        const float seconds = 3f;
        var made = new Godot.Animation { Length = seconds, LoopMode = Godot.Animation.LoopModeEnum.Linear };
        for (int i = 0; i < bones.GetBoneCount(); i++)
        {
            string name = bones.GetBoneName(i);
            var rest = bones.GetBoneRest(i);
            int track = made.AddTrack(Godot.Animation.TrackType.Rotation3D);
            made.TrackSetPath(track, "Skeleton3D:" + name);
            float moves = name == "neck1" ? 0.05f : name == "head" ? -0.03f : name.StartsWith("tail") ? 0.12f : 0f;
            for (int k = 0; k <= 8; k++)
            {
                float wave = Mathf.Sin(k / 8f * Mathf.Tau) * moves;
                // Tails swing to the sides, and everything else up and down.
                made.RotationTrackInsertKey(track, k / 8f * seconds, Around(name.StartsWith("tail") ? Vector3.Up : Vector3.Right, wave) * rest.Basis.GetRotationQuaternion());
                if (moves == 0f)
                    break;
            }
            Quaternion Around(Vector3 axis, float by)
            {
                var parent = bones.GetBoneParent(i) is >= 0 and var p ? bones.GetBoneGlobalRest(p).Basis.GetRotationQuaternion() : Quaternion.Identity;
                return parent.Inverse() * new Quaternion(axis, by) * parent;
            }
            if (bones.GetBoneParent(i) >= 0)
                continue;
            track = made.AddTrack(Godot.Animation.TrackType.Position3D);
            made.TrackSetPath(track, "Skeleton3D:" + name);
            made.PositionTrackInsertKey(track, 0, rest.Origin);
        }
        return made;
    }

    /// <summary>Every bone turns as far away from how it rests as the same one of the other body does, seen from outside. Arms do not all rest at the same angle,
    /// so they are first put where the other body has them.</summary>
    private static Godot.Animation Fitted(Godot.Animation clip, Skeleton3D from, Transform3D aboveFrom, Skeleton3D to, Transform3D aboveTo, bool loops, float palms)
    {
        var made = new Godot.Animation { Length = clip.Length, LoopMode = loops ? Godot.Animation.LoopModeEnum.Linear : Godot.Animation.LoopModeEnum.None };
        static Quaternion RestOf(Skeleton3D bones, Transform3D above, int bone) => (bone < 0 ? above : above * bones.GetBoneGlobalRest(bone)).Basis.GetRotationQuaternion();
        static Vector3 Along(Skeleton3D bones, Transform3D above, int bone, int next) => (above * bones.GetBoneGlobalRest(next).Origin - above * bones.GetBoneGlobalRest(bone).Origin).Normalized();
        Quaternion Rested(int bone)
        {
            var rest = RestOf(to, aboveTo, bone);
            string name = bone < 0 ? "" : to.GetBoneName(bone);
            var (end, share) = name.Split('_')[^1] switch
            {
                "LeftArm" or "RightArm" => ("ForeArm", 0.2f), "LeftForeArm" or "RightForeArm" => ("Hand", 0.7f), "LeftHand" or "RightHand" => ("HandMiddle4", 1f), _ => ("", 0f),
            };
            if (end == "")
                return rest;
            bool left = name.Contains("Left");
            end = name[..(name.IndexOf('_') + 1)] + (left ? "Left" : "Right") + end;
            int mine = to.FindBone(end), its = from.FindBone(end), other = from.FindBone(name);
            if (mine < 0 || its < 0 || other < 0)
                return rest;
            var way = Along(from, aboveFrom, other, its);
            return new Quaternion(way, Mathf.DegToRad(palms) * share * (left ? -1f : 1f)) * new Quaternion(Along(to, aboveTo, bone, mine), way) * rest;
        }
        for (int t = 0; t < clip.GetTrackCount(); t++)
        {
            string bone = clip.TrackGetPath(t).GetConcatenatedSubNames();
            int a = from.FindBone(bone), b = to.FindBone(bone);
            var kind = clip.TrackGetType(t);
            if (a < 0 || b < 0 || kind == Godot.Animation.TrackType.Scale3D || kind == Godot.Animation.TrackType.Position3D && from.GetBoneParent(a) >= 0)
                continue;
            int track = made.AddTrack(kind);
            made.TrackSetPath(track, "Skeleton3D:" + bone);
            Quaternion before = Rested(to.GetBoneParent(b)).Inverse() * RestOf(from, aboveFrom, from.GetBoneParent(a)), after = RestOf(from, aboveFrom, a).Inverse() * Rested(b);
            Vector3 stood = aboveFrom * from.GetBoneGlobalRest(a).Origin, stands = aboveTo * to.GetBoneGlobalRest(b).Origin;
            for (int k = 0; k < clip.TrackGetKeyCount(t); k++)
            {
                double at = clip.TrackGetKeyTime(t, k);
                if (kind == Godot.Animation.TrackType.Position3D)
                {
                    var moved = (aboveFrom * clip.TrackGetKeyValue(t, k).AsVector3() - stood) * (stands.Y == 0f || stood.Y == 0f ? 1f : Mathf.Abs(stands.Y / stood.Y));
                    // It moves over the ground by itself in some clips, but the game does that.
                    made.PositionTrackInsertKey(track, at, aboveTo.AffineInverse() * (stands + new Vector3(0, moved.Y, 0)));
                }
                else
                    made.RotationTrackInsertKey(track, at, (before * clip.TrackGetKeyValue(t, k).AsQuaternion() * after).Normalized());
            }
        }
        made.Optimize();
        return made;
    }
}
