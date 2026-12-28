using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>Finds baked pictures and models. See <see cref="ArtBaker"/>.</summary>
public static class Arts
{
    private static readonly Dictionary<string, Mesh> Meshes = [];
    private static readonly Dictionary<string, Texture2D?> Pictures = [];
    private static readonly Dictionary<(string, string), Material> Materials = [];

    public static Mesh Mesh(string id) => Meshes.TryGetValue(id, out var mesh) ? mesh : Meshes[id] = Handmade.Find(id) ?? GD.Load<Mesh>($"res://assets/models/{id}.res");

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
        : Materials[(picture, shader)] = Look.Material(shader, ("picture", Picture(picture)));

    private static readonly Dictionary<(string, Color, float, bool), Material> Stuffs = [];

    /// <summary>What things built in code out of simple shapes are made of: a picture that repeats, laid onto every side.</summary>
    /// <param name="meters">How much it covers before it repeats.</param>
    public static Material Stuff(string picture, Color? tint = null, float meters = 1.5f, bool turned = false)
    {
        var color = tint ?? Colors.White;
        return Stuffs.TryGetValue((picture, color, meters, turned), out var known) ? known
            : Stuffs[(picture, color, meters, turned)] = Look.Material("stuff", ("picture", Picture(picture)), ("color", color), ("often", 1f / meters), ("turned", turned), ("deep", DepthOf(picture) * meters / 1.5f));
    }

    /// <summary>What wooden buildings are made of. Each board in a mesh says with its color what it looks like. See stuff.gdshader.</summary>
    public static Material Boards(string picture, Color tint, float meters = 3f, bool loose = false) => Look.Material("stuff", ("picture", Picture(picture)), ("color", tint), ("often", 1f / meters), ("mixed", true), ("loose", loose), ("deep", DepthOf(picture)));

    /// <summary>How deep the dark parts of a picture lie when it covers a meter and a half.</summary>
    private static float DepthOf(string picture) => picture switch { "blocks" or "ruin" => 0.05f, "rock-grey" => 0.06f, "cobbles" => 0.03f, "beam" => 0.015f, "roof-tiles" => 0.03f, "boards" or "boards-floor" => 0.014f, "timber" or "plank" => 0.01f, "planks" or "shingles" => 0.012f, _ => 0f };

    /// <summary>What whole buildings are made of, whose corners say themselves where the picture goes.</summary>
    /// <param name="fine">Whether it is only for small things, which rays pass by.</param>
    public static Material Built(string picture, float meters, float glow, bool fine) =>
        Look.Material("built", ("picture", Picture(picture)), ("often", 1f / meters), ("glow", glow), ("deep", DepthOf(picture) * meters / 1.5f), ("fine", fine));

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
