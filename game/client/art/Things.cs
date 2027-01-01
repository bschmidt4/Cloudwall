using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;
using static Cloudwall.Game.Client.Art.Handmade;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Everything as it lies on the ground: a real thing with its sides and its underside, as it falls and turns over. Each lies flat around the origin,
/// long things along Z. How large they are is also in items.json ("lies"), as the server moves a body of that size: after changing a model here,
/// run -- --measure and copy what it says.
/// </summary>
public static class Things
{
    private static readonly Dictionary<string, Mesh?> Made = [];
    /// <summary>Where the middle of each model is, as it takes a while to find out.</summary>
    private static readonly Dictionary<(string, Find), Vector3> Middles = [];

    /// <summary>What lies there for one bag or pile. More than a few are shown as a few.</summary>
    public static Node3D Pile(ItemStack items, GameData data, uint id)
    {
        var all = new Node3D();
        if (items.Empty || items.Item >= data.Items.Count)
        {
            all.AddChild(Arts.Model("sack", new Vector3(0, -Lying.Sack.Y / 2f, 0)));
            return all;
        }
        var kind = data.KindOf(items);
        var places = Lying.Places(kind, items.Count);
        var dice = new Shared.World.Dice(id);
        foreach (var place in places)
        {
            var one = Of(kind, data);
            one.Position = place.ToGodot();
            // Nobody stacks them neatly.
            if (places.Length > 1)
                one.Rotation = new Vector3(0, dice.Between(-0.22f, 0.22f), 0);
            if (kind.Rolls)
                one.Basis = Basis.FromEuler(new Vector3(dice.Between(0f, 6f), dice.Between(0f, 6f), 0));
            all.AddChild(one);
        }
        return all;
    }

    /// <summary>One of something, with its middle at the origin.</summary>
    public static Node3D Of(ItemKind kind, GameData data)
    {
        var all = new Node3D();
        var what = Built(kind, data);
        all.AddChild(what);
        // Models have their origin anywhere.
        if (!Middles.TryGetValue((kind.Id, kind.Find), out var middle))
        {
            if (Middles.Count > 2000)
                Middles.Clear();
            Middles[(kind.Id, kind.Find)] = middle = RoomOf(what, what.Transform).GetCenter();
        }
        what.Position -= middle;
        return all;
    }

    /// <summary>How much room it takes up.</summary>
    public static Aabb RoomOf(Node3D what) => RoomOf(what, what.Transform);

    private static Aabb RoomOf(Node node, Transform3D at)
    {
        var all = new Aabb();
        bool any = false;
        void Look(Node node, Transform3D at)
        {
            if (node is MeshInstance3D { Mesh: { } mesh })
            {
                // Every corner, as the box of something that lies at an angle is larger than it is.
                foreach (int s in Enumerable.Range(0, mesh.GetSurfaceCount()))
                    foreach (var corner in (Vector3[])mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex])
                    {
                        all = any ? all.Expand(at * corner) : new Aabb(at * corner, Vector3.Zero);
                        any = true;
                    }
            }
            foreach (var child in node.GetChildren())
                Look(child, child is Node3D placed ? at * placed.Transform : at);
        }
        Look(node, at);
        return all;
    }

    private static Node3D Built(ItemKind kind, GameData data)
    {
        if (CharacterView.OnBody(kind) is { } worn)
            // Shields on their backs, hats and caps as they are worn
            return Arts.Model(worn, degrees: kind.Worn == WornOn.Arm ? new Vector3(90, 0, 0) : default);
        if (kind.Find.ShipPart)
            // Wheels lie flat, and rolled-up sails along Z.
            return new MeshInstance3D { Mesh = Fittings.Of(kind.Find, Pose.Loose), RotationDegrees = kind.Family switch { FindSort.Helm => new Vector3(90, 0, 0), FindSort.Sail => new Vector3(0, 90, 0), _ => default } };
        // Clothes lie flat, with their front up.
        if (kind.Find is { Made: true, Clothes: true } && kind.Family is not (FindSort.Hat or FindSort.Boots))
            return new MeshInstance3D { Mesh = Blades.Of(kind.Find), RotationDegrees = new Vector3(90, 0, 0), Scale = new Vector3(1f, 1f, 0.6f) };
        if (kind.Find.Made && kind.Family is FindSort.Fruit or FindSort.Orb or FindSort.Metal or FindSort.Engine or FindSort.Luck or FindSort.Hat or FindSort.Boots && CharacterView.InHand(kind) is { } small)
        {
            if (kind.Fruit)
                small.Scale = Vector3.One * 2.3f;
            return small;
        }
        if (kind.Find.Made && kind.Family is FindSort.Shield or FindSort.Charm && CharacterView.InHand(kind) is { } flat)
        {
            flat.RotationDegrees = new Vector3(90, 0, 0);
            if (kind.Family == FindSort.Charm)
                flat.Scale = Vector3.One * 1.5f;
            return flat;
        }
        if (CharacterView.InHand(kind) is { } tool)
        {
            // Tools have their edge down, so they lie on their side. Guns point up, and shovels are flat already.
            tool.RotationDegrees = kind.Loads != null || kind.Bow is { Gun: true } ? new Vector3(0, 90, 90) : kind.Tool == ToolKind.Shovel ? default : new Vector3(0, 0, 90);
            return tool;
        }
        if (kind.Large || kind.Stands != null || data.PieceOf(kind) != null)
            return Large(kind, data);
        if (Model(kind) is { } known)
            return known;
        if (!Made.TryGetValue(kind.Id, out var mesh))
            Made[kind.Id] = mesh = Make(kind);
        return new MeshInstance3D { Mesh = mesh };
    }

    /// <summary>A model that is there already, as long as this.</summary>
    private static Node3D Long(string id, float length, Color? tint = null, Vector3 degrees = default, float glow = 0f)
    {
        var size = Arts.Mesh(id).GetAabb().Size;
        var model = Arts.Model(id, degrees: degrees, scale: length / Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)));
        model.SetInstanceShaderParameter("tint", tint ?? Colors.White);
        model.SetInstanceShaderParameter("glow", glow);
        return model;
    }

    private static Node3D? Model(ItemKind kind) => kind.Id switch
    {
        "stone" or "branch" => Arts.Model(kind.Id), "powder_charge" => Arts.Model("keg", scale: 0.85f),
        "pot" or "pan" => Arts.Model(kind.Id),
        "mushroom" => Long("mushroom", 0.24f), "lotus" => Long("lotus", 0.3f, glow: 0.4f),
        "trout" => Fish(0.42f, Colors.White), "carp" => Fish(0.48f, new Color(1.25f, 1.02f, 0.6f)), "moonfin" => Fish(0.4f, new Color(0.7f, 1.25f, 1.5f), 0.5f),
        "arrow" => Arts.Model("arrow"), "harpoon" => Harpoons.Bolt(),
        // Folded up, or it would cover everything else
        "glider" or "silk_glider" or "wing_glider" or "feather_glider" or "streamer_glider" => new MeshInstance3D { Mesh = Scenery.GliderModel.Bundle(Scenery.GliderModel.Of(kind.Id)) },
        _ => null,
    };

    /// <summary>On its side, along Z.</summary>
    private static Node3D Fish(float length, Color tint, float glow = 0f)
    {
        var size = Arts.Mesh("fish").GetAabb().Size;
        // Its thinnest side up, then its longest along Z
        var up = size.X <= size.Y && size.X <= size.Z ? new Vector3(0, 0, 90) : size.Z <= size.Y ? new Vector3(90, 0, 0) : default;
        var laid = Basis.FromEuler(up * Mathf.Pi / 180f);
        var turned = (laid * size).Abs();
        var all = new Node3D { RotationDegrees = new Vector3(0, turned.X > turned.Z ? 90 : 0, 0) };
        all.AddChild(Long("fish", length, tint, up, glow));
        return all;
    }

    private static Material Tinted(string picture, ItemKind kind, float bright = 1.3f, float meters = 0.5f)
    {
        var c = Blades.ColorOf(kind.Color);
        return Arts.Stuff(picture, new Color(c.R * bright, c.G * bright, c.B * bright), meters);
    }

    private static Material Shiny(ItemKind kind, float glow = 0f) => Blades.Metal(kind.Color, glow);

    private static Mesh Make(ItemKind kind)
    {
        var kit = new Kit();
        var dice = new Shared.World.Dice(kind.Color);
        Material own = Tinted("canvas", kind), green = Arts.Stuff("canvas", new Color(0.4f, 0.75f, 0.3f), 0.3f), cord = Arts.Stuff("canvas", new Color(0.8f, 0.62f, 0.4f), 0.4f),
            stalk = Arts.Stuff("bark-palm", new Color(0.8f, 0.7f, 0.5f), 0.4f), dark = Arts.Stuff("iron", new Color(0.35f, 0.33f, 0.35f), 0.5f);
        // Along Z instead of upright
        var laid = new Vector3(90, 0, 0);
        void Heap(int count, float wide, float size, Material of, int sides = 6)
        {
            for (int i = 0; i < count; i++)
            {
                float turn = i * 2.4f, off = wide * Mathf.Sqrt((i + 0.4f) / count), s = size * dice.Between(0.75f, 1.2f);
                kit.Add(Ball(s, sides: sides), of, new Vector3(Mathf.Cos(turn) * off, s * 0.8f + (1f - off / wide) * size * 1.3f, Mathf.Sin(turn) * off), new Vector3(dice.Between(0, 180), dice.Between(0, 180), 0));
            }
        }
        // A bottle that has fallen over, with a cork
        void Bottle(float thick, float length, Material glass, Material cork)
        {
            kit.Add(Rod(thick, length * 0.6f, thick, 10), glass, new Vector3(0, 0, length * 0.2f), -laid);
            kit.Add(Rod(thick, length * 0.16f, thick * 0.42f, 10), glass, new Vector3(0, 0, -length * 0.18f), -laid);
            kit.Add(Rod(thick * 0.42f, length * 0.14f, sides: 8), glass, new Vector3(0, 0, -length * 0.33f), -laid);
            kit.Add(Rod(thick * 0.36f, length * 0.1f, sides: 6), cork, new Vector3(0, 0, -length * 0.44f), -laid);
        }
        // Rolled up and tied
        void Roll(Material skin, float thick, float length)
        {
            kit.Add(Rod(thick, length, sides: 12), skin, default, laid);
            kit.Add(Rod(thick * 0.72f, length * 1.05f, sides: 10), skin, default, laid);
            kit.Add(Box(thick * 1.5f, thick * 0.22f, length * 0.98f), skin, new Vector3(thick * 0.75f, -thick * 0.88f, 0));
            foreach (float z in new[] { -0.28f, 0.28f })
                kit.Add(Rod(thick * 1.05f, 0.025f, sides: 12), cord, new Vector3(0, 0, z * length), laid);
        }
        // Folded a few times
        void Folded(Material cloth, float wide, float length, float thick, int layers)
        {
            for (int i = 0; i < layers; i++)
            {
                float k = 1f - i * 0.05f, y = (i + 0.5f) * thick;
                kit.Add(Box(wide * k, thick * 0.94f, length * k), cloth, new Vector3(dice.Between(-0.012f, 0.012f), y, dice.Between(-0.012f, 0.012f)), new Vector3(0, dice.Between(-4f, 4f), 0));
                kit.Add(Rod(thick * 0.47f, wide * k, sides: 8), cloth, new Vector3(0, y, (i % 2 == 0 ? 0.5f : -0.5f) * length * k), new Vector3(0, 0, 90));
            }
        }
        void Lump(Material of, float size, int parts)
        {
            for (int i = 0; i < parts; i++)
            {
                float turn = i * Mathf.Tau / Math.Max(1, parts - 1), off = i == 0 ? 0f : size * 0.6f;
                kit.Add(new SphereMesh { Radius = size * (i == 0 ? 1f : 0.62f), Height = size * (i == 0 ? 1.5f : 1.1f), RadialSegments = 6, Rings = 2 }, of,
                    new Vector3(Mathf.Cos(turn) * off, i == 0 ? 0f : -size * 0.15f, Mathf.Sin(turn) * off), new Vector3(dice.Between(-25, 25), dice.Between(0, 180), dice.Between(-25, 25)));
            }
        }
        void Shaft(Material head, float point)
        {
            var feather = Arts.Stuff("canvas", new Color(0.9f, 0.3f, 0.22f));
            kit.Add(Rod(0.012f, 0.76f, sides: 4), stalk, default, laid).Add(Rod(point, 0.12f, 0f, 4), head, new Vector3(0, 0, -0.42f), -laid)
                .Add(Box(0.004f, 0.09f, 0.16f), feather, new Vector3(0, 0, 0.29f)).Add(Box(0.09f, 0.004f, 0.16f), feather, new Vector3(0, 0, 0.29f));
        }
        void Clothes(string cloth, bool cloak)
        {
            var skin = Arts.Stuff(cloth, new Color(1.15f, 1.15f, 1.15f), 0.7f);
            Folded(skin, cloak ? 0.46f : 0.4f, cloak ? 0.5f : 0.44f, cloak ? 0.075f : 0.06f, 3);
            // The collar, and a strap around it
            float high = 3f * (cloak ? 0.075f : 0.06f);
            kit.Add(new TorusMesh { InnerRadius = 0.07f, OuterRadius = 0.115f, Rings = 12, RingSegments = 6 }, skin, new Vector3(0, high + 0.01f, -0.06f), scale: new Vector3(1.2f, 1f, 0.9f));
            kit.Add(Box(0.05f, high + 0.02f, cloak ? 0.58f : 0.51f), cord, new Vector3(cloak ? 0.15f : 0.13f, high / 2f, 0));
        }

        switch (kind.Id)
        {
            case "coin":
                kit.Add(Rod(0.075f, 0.022f, sides: 14), Shiny(kind)).Add(Rod(0.052f, 0.03f, sides: 8), Blades.Metal(0xc98a1e, 0f));
                break;
            case "plank":
                kit.Add(Box(0.22f, 0.05f, 1.2f), Arts.Stuff("planks", new Color(1.15f, 1f, 0.85f), 0.9f));
                break;
            case "berries":
                Heap(9, 0.075f, 0.042f, own, 8);
                kit.Add(Box(0.09f, 0.006f, 0.06f), green, new Vector3(0.05f, 0.105f, 0.02f), new Vector3(15, 30, 20)).Add(Box(0.08f, 0.006f, 0.05f), green, new Vector3(-0.05f, 0.1f, -0.03f), new Vector3(-20, 80, -10));
                break;
            case "root":
                kit.Add(Rod(0.055f, 0.16f, 0.045f, 8), own, new Vector3(0, 0, 0.06f), -laid).Add(Rod(0.045f, 0.2f, 0.006f, 8), own, new Vector3(0, 0, 0.24f), laid);
                foreach (int i in Enumerable.Range(0, 5))
                    kit.Add(Rod(0.008f, 0.16f, 0.018f, 4), green, new Vector3((i - 2) * 0.022f, 0.01f * (i % 2), -0.09f), new Vector3(-90, (i - 2) * 14f, 0));
                break;
            case "herb":
                foreach (int i in Enumerable.Range(0, 9))
                {
                    float side = (i - 4) * 0.02f;
                    kit.Add(Rod(0.004f, 0.3f, 0.006f, 4), green, new Vector3(side, 0.012f * (i % 3), 0), new Vector3(-90, (i - 4) * 5f, 0));
                    kit.Add(new SphereMesh { Radius = 0.035f, Height = 0.02f, RadialSegments = 6, Rings = 3 }, own, new Vector3(side * 2f, 0.012f * (i % 3) + 0.008f, -0.13f + 0.03f * (i % 4)), new Vector3(dice.Between(-20, 20), i * 40f, 0), new Vector3(0.6f, 1f, 1.3f));
                }
                kit.Add(Rod(0.03f, 0.03f, sides: 8), cord, new Vector3(0, 0.01f, 0.08f), laid);
                break;
            case "grain":
                foreach (int i in Enumerable.Range(0, 9))
                {
                    float aside = (i - 4) * 6f;
                    var way = new Vector3(-Mathf.Sin(Mathf.DegToRad(aside)), 0, -Mathf.Cos(Mathf.DegToRad(aside)));
                    kit.Add(Rod(0.005f, 0.5f, sides: 4), own, way * 0.05f + new Vector3(0, 0.014f * (i % 3), 0), new Vector3(-90, aside, 0));
                    kit.Add(new SphereMesh { Radius = 0.02f, Height = 0.13f, RadialSegments = 6, Rings = 4 }, own, way * 0.34f + new Vector3(0, 0.014f * (i % 3), 0), new Vector3(-90, aside, 0));
                }
                kit.Add(Rod(0.035f, 0.04f, sides: 8), cord, new Vector3(0, 0.014f, 0.08f), laid);
                break;
            case "reed":
                foreach (int i in Enumerable.Range(0, 7))
                    kit.Add(Rod(0.016f, 0.9f - 0.05f * (i % 3), 0.011f, 5), own, new Vector3(Mathf.Cos(i * 1.05f) * (i == 0 ? 0f : 0.03f), Mathf.Sin(i * 1.05f) * (i == 0 ? 0f : 0.03f), 0.02f * (i % 3)), -laid);
                foreach (float z in new[] { -0.2f, 0.22f })
                    kit.Add(Rod(0.05f, 0.03f, sides: 8), cord, new Vector3(0, 0, z), laid);
                break;
            case "acorn":
                kit.Add(new SphereMesh { Radius = 0.055f, Height = 0.15f, RadialSegments = 10, Rings = 6 }, own, default, laid).Add(new SphereMesh { Radius = 0.064f, Height = 0.075f, RadialSegments = 10, Rings = 5 }, Arts.Stuff("bark-oak", new Color(0.9f, 0.7f, 0.5f), 0.2f), new Vector3(0, 0, -0.045f), laid)
                    .Add(Rod(0.007f, 0.05f, sides: 4), stalk, new Vector3(0, 0, -0.1f), laid);
                break;
            case "pine_cone":
                for (int i = 0; i < 7; i++)
                    kit.Add(Rod(0.075f * Mathf.Sin(0.55f + i * 0.36f), 0.035f, 0.03f * Mathf.Sin(0.55f + i * 0.36f), 9), Tinted("bark-oak", kind, 2f, 0.2f), new Vector3(0, 0, 0.09f - i * 0.028f), new Vector3(-90, 0, i * 25f));
                break;
            case "raw_meat":
                kit.Add(new SphereMesh { Radius = 0.12f, Height = 0.15f, RadialSegments = 10, Rings = 6 }, own, default, scale: new Vector3(0.95f, 0.62f, 1.25f))
                    .Add(new SphereMesh { Radius = 0.12f, Height = 0.15f, RadialSegments = 10, Rings = 6 }, Arts.Stuff("canvas", new Color(1.25f, 1.05f, 0.95f), 0.4f), new Vector3(0.012f, -0.004f, 0), scale: new Vector3(1f, 0.5f, 1.27f))
                    .Add(Rod(0.017f, 0.16f, sides: 6), Arts.Stuff("canvas", new Color(1.35f, 1.28f, 1.1f), 0.3f), new Vector3(0, 0.005f, 0.2f), laid).Add(Ball(0.028f, sides: 6), Arts.Stuff("canvas", new Color(1.35f, 1.28f, 1.1f), 0.3f), new Vector3(0.014f, 0.005f, 0.28f)).Add(Ball(0.028f, sides: 6), Arts.Stuff("canvas", new Color(1.35f, 1.28f, 1.1f), 0.3f), new Vector3(-0.014f, 0.005f, 0.28f));
                break;
            case "fruit":
                kit.Add(Ball(0.095f, 0.18f, 12), own).Add(Rod(0.008f, 0.05f, 0.012f, 5), stalk, new Vector3(0, 0.1f, 0)).Add(Box(0.09f, 0.006f, 0.045f), green, new Vector3(0.04f, 0.1f, 0), new Vector3(0, 20, 20));
                break;
            case "hide": Roll(Arts.Stuff("wear-hide", new Color(1.2f, 1.1f, 1f), 0.6f), 0.085f, 0.5f); break;
            case "thick_hide": Roll(Arts.Stuff("wear-hide", new Color(0.75f, 0.65f, 0.6f), 0.6f), 0.115f, 0.56f); break;
            case "bear_fur": Roll(Arts.Stuff("wear-bear", new Color(1.2f, 1.2f, 1.2f), 0.6f), 0.13f, 0.6f); break;
            case "spotted_hide": Roll(Arts.Stuff("wear-spotted", new Color(1.2f, 1.2f, 1.2f), 0.6f), 0.1f, 0.52f); break;
            case "toad_skin": Roll(Arts.Stuff("wear-toad", new Color(1.2f, 1.2f, 1.2f), 0.6f), 0.09f, 0.48f); break;
            case "ember_hide": Roll(Arts.Shining("wear-ember", new Color(1.2f, 1.2f, 1.2f), 0.35f, 0.6f), 0.11f, 0.54f); break;
            case "cloud_silk": Folded(Arts.Shining("canvas", new Color(0.95f, 1.12f, 1.25f), 0.12f, 0.4f), 0.26f, 0.34f, 0.035f, 4); break;
            case "fang":
                for (int i = 0; i < 5; i++)
                    kit.Add(Rod(0.034f * (1f - i * 0.19f), 0.062f, 0.034f * (1f - (i + 1) * 0.195f), 8), own, new Vector3(0.012f * i * i * 0.5f, 0, 0.1f - i * 0.052f), new Vector3(-90, -i * 9f, 0));
                break;
            case "shell":
                for (int i = 0; i < 4; i++)
                    kit.Add(new SphereMesh { Radius = 0.17f - i * 0.022f, Height = 0.17f - i * 0.022f, IsHemisphere = true, RadialSegments = 12, Rings = 4 }, Tinted("wear-scale", kind, 1.9f, 0.4f), new Vector3(0, 0, i * 0.085f), new Vector3(-10, 0, 0), new Vector3(1f, 0.75f, 0.75f));
                break;
            case "stone_scale":
                kit.Add(Rod(0.17f, 0.035f, 0.14f, 6), Tinted("rock-grey", kind, 2.2f, 0.5f), scale: new Vector3(0.85f, 1f, 1.15f)).Add(Rod(0.12f, 0.03f, 0.05f, 6), Tinted("rock-grey", kind, 2.6f, 0.5f), new Vector3(0, 0.03f, 0), scale: new Vector3(0.85f, 1f, 1.15f));
                break;
            case "venom": Bottle(0.05f, 0.24f, Shiny(kind, 0.35f), stalk); break;
            case "water_flask":
                kit.Add(new SphereMesh { Radius = 0.13f, Height = 0.26f, RadialSegments = 12, Rings = 7 }, Tinted("wear-hide", kind, 1.9f, 0.5f), default, scale: new Vector3(1f, 0.5f, 1.15f)).Add(Rod(0.035f, 0.08f, 0.03f, 8), Tinted("wear-hide", kind, 1.9f, 0.5f), new Vector3(0, 0, -0.17f), -laid)
                    .Add(Rod(0.028f, 0.045f, sides: 8), stalk, new Vector3(0, 0, -0.225f), laid).Add(new TorusMesh { InnerRadius = 0.12f, OuterRadius = 0.14f, Rings = 16, RingSegments = 4 }, cord, default, scale: new Vector3(1f, 1f, 1.15f));
                break;
            case var id when id.StartsWith("essence"):
                // Something that shines in a frame of gold
                kit.Add(Ball(0.075f, sides: 12), Shiny(kind, 0.9f));
                foreach (float turn in new[] { 0f, 60f, 120f })
                    kit.Add(new TorusMesh { InnerRadius = 0.08f, OuterRadius = 0.094f, Rings = 16, RingSegments = 4 }, Blades.Metal(0xf0c040, 0f), default, new Vector3(90, turn, 0));
                break;
            case "black_glass":
                kit.Add(Rod(0.07f, 0.26f, 0.003f, 5), Shiny(kind, 0.05f), new Vector3(0, 0, -0.06f), new Vector3(-90, 12, 0), new Vector3(1f, 1f, 0.55f)).Add(Rod(0.055f, 0.17f, 0.003f, 4), Shiny(kind, 0.05f), new Vector3(0.05f, 0, 0.06f), new Vector3(-90, -30, 0), new Vector3(1f, 1f, 0.6f))
                    .Add(Rod(0.05f, 0.14f, 0.003f, 5), Shiny(kind, 0.05f), new Vector3(-0.04f, 0, 0.08f), new Vector3(90, 25, 0), new Vector3(1f, 1f, 0.6f));
                break;
            case "sky_iron": Lump(Shiny(kind, 0.3f), 0.1f, 5); break;
            case "iron_ore":
                Lump(Arts.Stuff("rock-grey", new Color(1.1f, 0.95f, 0.9f), 0.5f), 0.12f, 5);
                for (int i = 0; i < 7; i++)
                    kit.Add(Ball(0.03f, sides: 5), Tinted("iron", kind, 2.4f, 0.3f), new Vector3(Mathf.Cos(i * 2.4f) * 0.085f, 0.045f + 0.03f * (i % 2), Mathf.Sin(i * 2.4f) * 0.085f));
                break;
            case "iron":
                // A bar, narrower on top
                return Bar(Arts.Stuff("iron", new Color(1.5f, 1.5f, 1.6f), 0.5f));
            case "saltpeter" or "sulfur":
                Heap(7, 0.08f, 0.045f, Tinted("rock-grey", kind, 2.1f, 0.3f), 5);
                break;
            case "charcoal":
                for (int i = 0; i < 4; i++)
                    kit.Add(Rod(0.035f, 0.22f - 0.03f * i, 0.03f, 6), Tinted("bark-oak", kind, 1.5f, 0.3f), new Vector3((i % 3 - 1) * 0.062f, i == 3 ? 0.055f : 0f, 0.01f * i), new Vector3(90, (i - 1.5f) * 12f, 0));
                break;
            case "fire_powder":
                // A pouch, with some of it spilt
                kit.Add(Ball(0.085f, 0.14f, 9), Arts.Stuff("wear-hide", new Color(1.1f, 0.9f, 0.75f), 0.4f)).Add(Rod(0.05f, 0.05f, 0.02f, 8), Arts.Stuff("wear-hide", new Color(1.1f, 0.9f, 0.75f), 0.4f), new Vector3(0, 0.07f, 0))
                    .Add(Rod(0.024f, 0.018f, sides: 8), Arts.Stuff("canvas", new Color(0.95f, 0.25f, 0.18f)), new Vector3(0, 0.09f, 0)).Add(Rod(0.02f, 0.045f, 0.05f, 8), Arts.Stuff("wear-hide", new Color(1.1f, 0.9f, 0.75f), 0.4f), new Vector3(0, 0.115f, 0));
                break;
            case "feather":
                kit.Add(Rod(0.005f, 0.34f, 0.002f, 4), Arts.Stuff("canvas", new Color(1.3f, 1.25f, 1.1f), 0.3f), default, -laid);
                for (int i = 0; i < 8; i++)
                    foreach (float side in new[] { -1f, 1f })
                        kit.Add(Box(0.05f * Mathf.Sin(0.7f + i * 0.28f), 0.006f, 0.034f), own, new Vector3(side * 0.022f * Mathf.Sin(0.7f + i * 0.28f), 0.002f, 0.07f - i * 0.03f), new Vector3(0, side * 32f, side * 8f));
                break;
            case "meal":
                kit.Add(Rod(0.07f, 0.08f, 0.135f, 12), Arts.Stuff("planks", new Color(1.1f, 0.85f, 0.65f), 0.5f), new Vector3(0, 0.04f, 0)).Add(new TorusMesh { InnerRadius = 0.12f, OuterRadius = 0.145f, Rings = 14, RingSegments = 5 }, Arts.Stuff("planks", new Color(0.95f, 0.72f, 0.55f), 0.5f), new Vector3(0, 0.08f, 0));
                foreach (int i in Enumerable.Range(0, 7))
                    kit.Add(Ball(0.036f, sides: 6), (i % 3) switch { 0 => own, 1 => Arts.Stuff("canvas", new Color(1f, 0.55f, 0.25f), 0.3f), _ => green }, new Vector3(Mathf.Cos(i * 2.4f) * 0.065f, 0.088f, Mathf.Sin(i * 2.4f) * 0.065f));
                break;
            case "stone_shot":
                kit.Add(Ball(0.06f, sides: 10), Arts.Stuff("rock-grey", new Color(1.2f, 1.2f, 1.25f), 0.5f));
                break;
            case "cannonball":
                kit.Add(Ball(0.13f, sides: 14), Arts.Stuff("rock-grey", new Color(0.75f, 0.75f, 0.82f), 0.6f));
                break;
            case "venom_arrow": Shaft(Shiny(kind, 0.4f), 0.03f); break;
            case "glass_arrow": Shaft(Shiny(kind, 0.05f), 0.036f); break;
            case "fishing_rod":
                kit.Add(Rod(0.022f, 2.2f, 0.007f, 6), Arts.Stuff("bark-palm", new Color(1.1f, 0.95f, 0.75f), 0.5f), default, -laid).Add(Rod(0.03f, 0.3f, sides: 8), cord, new Vector3(0, 0, 0.92f), laid)
                    .Add(Rod(0.045f, 0.03f, sides: 10), dark, new Vector3(0.04f, 0, 0.7f), new Vector3(0, 0, 90)).Add(Ball(0.028f, sides: 8), Arts.Stuff("canvas", new Color(1.1f, 0.25f, 0.2f), 0.3f), new Vector3(0.04f, 0, -0.7f)).Add(Rod(0.0025f, 1.4f, sides: 3), Arts.Stuff("canvas", new Color(1.3f, 1.3f, 1.3f)), new Vector3(0.04f, 0, 0f), new Vector3(90, 0, 0));
                break;
            case "fur_cloak": Clothes("wear-fur", true); break;
            case "bear_cloak": Clothes("wear-bear", true); break;
            case "toad_cloak": Clothes("wear-toad", true); break;
            case "spotted_cloak": Clothes("wear-spotted", true); break;
            case "ember_vest": Clothes("wear-ember", false); break;
            case "iron_vest": Clothes("wear-iron", false); break;
            case "sky_vest": Clothes("wear-sky", false); break;
            case "boar_vest": Clothes("wear-bear", false); break;
            case "scale_vest": Clothes("wear-scale", false); break;
            case "hide_vest": Clothes("wear-hide", false); break;
            default:
                // Something new that nobody has built yet: a tied parcel in its color
                kit.Add(Box(0.24f, 0.16f, 0.24f), own).Add(Box(0.03f, 0.17f, 0.25f), cord).Add(Box(0.25f, 0.17f, 0.03f), cord);
                break;
        }
        return kit.Done();
    }

    /// <summary>A bar of metal as it comes out of a mold.</summary>
    private static ArrayMesh Bar(Material of)
    {
        const float low = 0.07f, high = 0.05f, tall = 0.075f, end = 0.17f, top = 0.145f;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 At(int x, int y, int z) => new(x * (y > 0 ? high : low), y * tall / 2f, z * (y > 0 ? top : end));
        void Side(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var normal = (c - a).Cross(b - a).Normalized();
            foreach (var p in normal.Dot(a + c) < 0f ? new[] { a, c, b, a, d, c } : [a, b, c, a, c, d])
            {
                tool.SetNormal(normal.Dot(a + c) < 0f ? -normal : normal);
                tool.AddVertex(p);
            }
        }
        Side(At(-1, 1, -1), At(1, 1, -1), At(1, 1, 1), At(-1, 1, 1));
        Side(At(-1, -1, -1), At(1, -1, -1), At(1, -1, 1), At(-1, -1, 1));
        foreach (int s in new[] { -1, 1 })
        {
            Side(At(s, -1, -1), At(s, -1, 1), At(s, 1, 1), At(s, 1, -1));
            Side(At(-1, -1, s), At(1, -1, s), At(1, 1, s), At(-1, 1, s));
        }
        var mesh = tool.Commit();
        mesh.SurfaceSetMaterial(0, of);
        return mesh;
    }

    /// <summary>What is too large to carry in a pack: itself, but no larger than two people could lift. What stands is still in parts, so it is smaller than it will be.</summary>
    private static Node3D Large(ItemKind kind, GameData data)
    {
        const float most = 1.4f, bulky = 0.7f;
        Node3D Fitted(Node3D what, float longest = most, Vector3 degrees = default)
        {
            var size = RoomOf(what, what.Transform).Size;
            var all = new Node3D { Scale = Vector3.One * Mathf.Min(1f, Mathf.Min(longest / Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)), bulky / Mathf.Pow(size.X * size.Y * size.Z, 1f / 3f))), RotationDegrees = degrees };
            all.AddChild(what);
            var holder = new Node3D();
            holder.AddChild(all);
            return holder;
        }
        if (data.PieceOf(kind) is { } piece)
        {
            var mesh = kind.Id == "hatch" ? IconShot.Hatch() : new MeshInstance3D { Mesh = BuildingField.MeshOf(piece, shallow: Prow.Is(piece.Shape)) };
            var size = RoomOf(mesh, mesh.Transform).Size;
            // Walls and doors lie flat, and posts along the ground.
            var laid = size.Y > size.Z * 1.6f && size.X >= size.Z ? new Vector3(90, 0, 0) : size.Y > size.X * 1.6f ? new Vector3(0, 0, 90) : default;
            return Fitted(mesh, degrees: piece.Shape is PieceShape.Balloon or PieceShape.Helm or PieceShape.Engine or PieceShape.Cannon or PieceShape.Ballista ? default : laid);
        }
        return kind.Id switch
        {
            "cart" => Fitted(new CartModel()), "cannon" => Fitted(new CannonModel()), "campfire" => Fitted(Arts.Model("campfire"), 0.8f), "hatch" => Fitted(IconShot.Hatch()),
            _ => CartModel.Large(kind, data),
        };
    }
}
