using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>What a surface is like, apart from its picture. The numbers are those in finish.gdshaderinc.</summary>
public enum Finish
{
    Matte, Steel, Cast, Hammered, Folded, Polished, Bone, Glass, Ember, Pearl, Copper, Varnish, Timber, Leather, Scales, Cloth, Void, Amber, Enamel, Stone,
}

/// <summary>Finds baked pictures and models. See <see cref="ArtBaker"/>.</summary>
public static class Arts
{
    private static readonly Dictionary<string, Mesh> Meshes = [];
    private static readonly Dictionary<string, Texture2D?> Pictures = [];
    private static readonly Dictionary<(string, string), Material> Materials = [];

    public static Mesh Mesh(string id) => Meshes.TryGetValue(id, out var mesh) ? mesh : Meshes[id] = Art.Painted.Find(id) ?? Handmade.Find(id) ?? Shone(id, GD.Load<Mesh>($"res://assets/models/{id}.res"));

    /// <summary>What is painted gray on tools, armor and fittings is metal.</summary>
    private static Mesh Shone(string id, Mesh mesh)
    {
        if (Array.IndexOf(Art.Painted.Models, id) >= 0)
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                (mesh.SurfaceGetMaterial(i) as ShaderMaterial)?.SetShaderParameter("painted", true);
        else if (Array.Exists(WithMetal, id.Contains))
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                (mesh.SurfaceGetMaterial(i) as ShaderMaterial)?.SetShaderParameter("metal", 1f);
        return mesh;
    }

    private static readonly string[] WithMetal = ["iron", "cannon", "engine", "anvil", "-sky", "pot", "harpoon", "matchlock", "musket", "pan", "kettle", "ballista", "chest", "helm"];

    public static Texture2D Picture(string id) => Find(id)!;

    /// <summary>A picture, or null if there is none.</summary>
    public static Texture2D? Find(string id) => Pictures.TryGetValue(id, out var picture) ? picture
        : Pictures[id] = $"res://assets/textures/{id}.res" is var path && ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;

    private static readonly Dictionary<string, Texture2DArray> Stacks = [];

    /// <summary>Several pictures that a shader picks from by number.</summary>
    public static Texture2DArray Stack(string id)
    {
        if (Stacks.TryGetValue(id, out var known))
            return known;
        var stack = Stacks[id] = new Texture2DArray();
        stack.CreateFromImages(GD.Load<Resource>($"res://assets/textures/{id}.res").GetMeta("pictures").AsGodotArray<Image>());
        return stack;
    }

    /// <summary>What an item looks like in a list, or null if nobody has painted it.</summary>
    public static Texture2D? Icon(ItemKind kind) => Find("icon-" + (kind.Fruit ? "fruit" : kind.Found ? kind.Family switch { FindSort.Spear => "iron_spear", FindSort.Club => "iron_axe", FindSort.Bow => "bow", FindSort.Shield => "iron_shield", FindSort.Staff => "staff_ward", FindSort.Metal => "sky_iron", FindSort.Hat or FindSort.Boots or FindSort.Gloves => "hide_cap", FindSort.Top or FindSort.Bottom => "hide_vest", FindSort.Orb => "stone", FindSort.Blade => "iron_sword", _ => "iron" } : kind.Id));

    /// <summary>One material for each picture and shader.</summary>
    public static Material Painted(string picture, string shader = "model") => Materials.TryGetValue((picture, shader), out var known) ? known
        : Materials[(picture, shader)] = picture.StartsWith("wear-") && shader == "model" ? Look.Material(shader, ("picture", Picture(picture)), ("painted", true)) : Look.Material(shader, ("picture", Picture(picture)));

    private static readonly Dictionary<(string, Color, float, bool, Finish), Material> Stuffs = [];

    /// <summary>What things built in code out of simple shapes are made of: a picture that repeats, laid onto every side.</summary>
    /// <param name="meters">How much it covers before it repeats.</param>
    public static Material Stuff(string picture, Color? tint = null, float meters = 1.5f, bool turned = false, Finish? finish = null)
    {
        var like = finish ?? FinishOf(picture);
        var color = tint ?? Colors.White;
        return Stuffs.TryGetValue((picture, color, meters, turned, like), out var known) ? known
            : Stuffs[(picture, color, meters, turned, like)] = Look.Material("stuff", ("finish", (int)like), ("large", Mathf.Clamp(meters * 1.8f, 1f, 3f)), ("picture", Picture(picture)), ("color", color), ("often", 1f / meters), ("turned", turned), ("deep", DepthOf(picture) * meters / 1.5f));
    }

    private static readonly Dictionary<(Material, string), Material> Cuts = [];

    /// <summary>The same, for what was sculpted. See art/figures.</summary>
    public static Material Carved(Material like, string figure)
    {
        if (Cuts.TryGetValue((like, figure), out var known))
            return known;
        var cut = (ShaderMaterial)like.Duplicate();
        cut.SetShaderParameter("carving", Picture("figure-" + figure));
        cut.SetShaderParameter("carved", true);
        return Cuts[(like, figure)] = cut;
    }

    /// <summary>What is usually painted with a picture.</summary>
    private static Finish FinishOf(string picture) => picture switch
    {
        "iron" or "wear-iron" => Finish.Cast, "canvas" => Finish.Cloth, "wear-hide" or "wear-toad" => Finish.Leather, "wear-scale" => Finish.Scales, "beam" or "planks" or "ship-hull" => Finish.Timber,
        "blocks" or "ruin" or "slate" or "rock-grey" => Finish.Stone, _ => Finish.Matte,
    };

    /// <summary>What wooden buildings are made of. Each plank in a mesh says for itself what it looks like. See wood.gdshader.</summary>
    public static Material Wood => _wood ??= Look.Material("wood", ("picture", Picture("plank")));
    private static Material? _wood;

    /// <summary>How deep the dark parts of a picture lie when it covers a meter and a half.</summary>
    private static float DepthOf(string picture) => picture switch { "blocks" or "ruin" => 0.05f, "rock-grey" => 0.06f, "cobbles" => 0.03f, "beam" => 0.015f, "roof-tiles" => 0.03f, "planks" or "shingles" => 0.012f, _ => 0f };

    /// <summary>What whole buildings are made of, whose corners say themselves where the picture goes.</summary>
    /// <param name="fine">Whether it is only for small things, which rays pass by.</param>
    public static Material Built(string picture, float meters, float glow, bool fine) =>
        Look.Material("built", ("metal", picture == "iron" ? 1f : 0f), ("picture", Picture(picture)), ("often", 1f / meters), ("glow", glow), ("deep", DepthOf(picture) * meters / 1.5f), ("fine", fine));

    /// <summary>The same for all of wood, in the look of what players build.</summary>
    /// <param name="beam">Whether it is beams rather than planks.</param>
    public static Material Boarded(bool beam, float lit, bool fine) => Look.Material("boarded", ("picture", Picture("plank")), ("beam", beam), ("lit", lit), ("fine", fine));

    /// <summary>The same, but shining by itself.</summary>
    public static Material Shining(string picture, Color tint, float glow, float meters = 1.5f) => Look.Material("stuff", ("picture", Picture(picture)), ("color", tint), ("often", 1f / meters), ("glow", glow));

    /// <summary>A model stretched to exactly this size, standing on its origin.</summary>
    /// <param name="turn">In degrees, before it is stretched.</param>
    public static MeshInstance3D Fit(string id, Vector3 size, float turn = 0f)
    {
        var mesh = Mesh(id);
        var box = mesh.GetAabb();
        var turned = new Basis(Vector3.Up, Mathf.DegToRad(turn));
        var fits = Basis.FromScale(size / (turned * box.Size).Abs()) * turned;
        return new MeshInstance3D { Mesh = mesh, Transform = new Transform3D(fits, new Vector3(0, size.Y / 2f, 0) - fits * box.GetCenter()) };
    }

    public static MeshInstance3D Model(string id, Vector3 at = default, Vector3 degrees = default, float scale = 1f) =>
        new() { Mesh = Mesh(id), Position = at, RotationDegrees = degrees, Scale = Vector3.One * scale };
}
