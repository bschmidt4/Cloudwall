using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A chest that was put together: what stands still, and what moves when it opens. It stands on its origin with its front toward +Z.</summary>
public sealed class ChestParts
{
    /// <summary>One part that moves, and where it is when it is this far open: 0 shut, 1 open, and a little beyond as it swings.</summary>
    public readonly record struct Mover(Node3D Node, Func<float, Transform3D> Way);

    public required Node3D Body { get; init; }
    public required IReadOnlyList<Mover> Movers { get; init; }
    /// <summary>The middle of its opening, and how wide and deep that is.</summary>
    public required Vector3 Mouth { get; init; }
    public required Vector2 Room { get; init; }
    /// <summary>How far the opening looks toward the front, in radians. 0 is straight up.</summary>
    public required float Lean { get; init; }
    /// <summary>All of its size, for chains around it.</summary>
    public required Vector3 Size { get; init; }
    /// <summary>Where hands take hold of the first part that moves, or of the body if there is none, in its own space.</summary>
    public required (Vector3 Left, Vector3 Right) Grips { get; init; }

    public void Open(float share)
    {
        foreach (var (node, way) in Movers)
            node.Transform = way(share);
    }
}

/// <summary>
/// Builds chests from what is known about them. The place says what they are made of, the grade how much metal, color and stone is on them, and the seed
/// everything else, so that hardly two are alike.
/// </summary>
public sealed partial class ChestMaker
{
    /// <summary>How far lids swing back.</summary>
    private const float Back = 1.75f;

    private static readonly Dictionary<(uint, Vector3), (ArrayMesh Body, ArrayMesh[] Parts)> Known = [];

    private readonly ChestLook _look;
    private readonly int _grade;
    private Dice _dice;
    private readonly Joiner _body = new();
    private readonly List<(Joiner Made, Func<float, Transform3D> Way)> _parts = [];
    private Vector3 _mouth, _size, _left, _right;
    private Vector2 _room;
    private float _lean;

    private readonly Material _wood, _wood2, _wood3, _beam, _metal, _dark, _cloth, _cloth2, _stone, _stone2, _gem, _bone;
    private readonly Material[] _boards;
    /// <summary>Its two colors as the place has them.</summary>
    private readonly Color _hue, _hue2;

    /// <summary>What places use: three tones of wood, metal for plain things, two colors, and stone with its picture.</summary>
    private sealed record Palette(string Wood, uint Metal, uint[] Colors, string Picture, uint Stone, uint Gem);

    private static readonly Palette[] Palettes =
    [
        new("a77a4e 8f633d b98c5c", 0x6d6a66, [0x7d3b33, 0x3f5f6b, 0x6c7a3f, 0x8a6a34], "rock-grey", 0xb9b4aa, 0x63c4e8),
        new("b98455 9c6a42 c9986a", 0x77716a, [0x3e6f8f, 0xa8483e, 0x4d7f56, 0xd0a03e, 0x7a4f86], "blocks", 0xcfc4b0, 0xf0bf4a),
        new("7a4030 63301f 8c4d3a", 0xa58a4a, [0x7c1f2e, 0x2b3f78, 0x2f5f4a, 0x5a2f6e, 0xe6dcc4], "blocks", 0xe8e2d4, 0xe8445a),
        new("d8cbb0 c4b491 e6dcc6", 0xb39a5c, [0xf0ead8, 0x3b6ea5, 0xb8902f, 0x7f2f3a], "blocks", 0xe6e1d3, 0x7fe0d8),
        new("6d4a30 573822 825a3c", 0x55565a, [0x1f2a3a, 0x8c2a26, 0x245a5e, 0xd8c8a0], "rock-grey", 0x8f9a96, 0x38d0b0),
        new("80623f 6a4e30 957450", 0x5d5a55, [0x7a3127, 0x5a5a38, 0x4a3b2c], "rock-grey", 0x8e8778, 0xe88a3a),
        new("7e5e3a 6a4b2b 91704a", 0x6f6a55, [0x4f7040, 0x8f5a2a, 0xa8a050], "rock-grey", 0x98a088, 0x8fe06a),
        new("a5834a 8a6a36 bd9a5e", 0x8c7a4a, [0x2f7d5a, 0xc8622e, 0xd8b03a, 0x2e6e8e], "ruin", 0xa3a884, 0x4ae0a0),
        new("5f5a44 4d4836 716c52", 0x5b5d50, [0x5a6a3a, 0x6b4a5e, 0x7d7040], "rock-grey", 0x7f8674, 0xa8e84a),
        new("8d7a66 766452 a3907a", 0x7d8790, [0xc9dbe6, 0x3f6d96, 0xa33c3c, 0xefe9dc], "rock-grey", 0xcdd6dd, 0x8fd8ff),
        new("c08f58 a57544 d3a56e", 0x9a7a44, [0x2f8a8f, 0xc4552e, 0xe0b040, 0x37407a], "adobe", 0xe0bd86, 0x3ad0e0),
        new("5a5048 4a4038 6a6056", 0x5a5c5e, [0x3c3348, 0x5a2a2a, 0x38483f], "ruin", 0xa09c92, 0x9a6ae8),
        new("4d3a33 3d2c27 5f4a40", 0x5e5350, [0xb5401e, 0x3a2a2a, 0xd88a2a], "rock-grey", 0x5f5a5c, 0xff7a2a),
        new("b78a52 9d733f cba066", 0x716a5c, [0xb03c30, 0x4f7f45, 0xe0c060, 0x3f6f9a], "cobbles", 0xc4b99c, 0xf0c040),
        new("6f4f86 5b3f72 8562a0", 0x7f8fa8, [0x3ac0b0, 0xe07ab0, 0x5a4ac8, 0xf0d060], "rock-grey", 0xa79fc4, 0xf07ae0),
        new("e06a50 4aa0c8 f0c850", 0xb0a890, [0xe05a5a, 0x4a90d8, 0xf0c040, 0x58b868, 0xe88ac0], "blocks", 0xf0dcc8, 0xff9ad0),
    ];

    private static Color Rgb(uint c) => new(c << 8 | 0xFF);

    /// <summary>A color as a painter would lay it on, in the same hand as clothes and weapons. See <see cref="Painted"/>.</summary>
    private static Material Plain(Color color, Finish of) => of switch
    {
        Finish.Timber => Painted.Wood(Painted.Pigment(color)), Finish.Stone => Painted.Stone(Muted(color)),
        Finish.Polished or Finish.Hammered or Finish.Cast or Finish.Enamel or Finish.Pearl or Finish.Amber or Finish.Glass => Painted.Metal(Muted(color)),
        _ => Painted.Cloth(Painted.Pigment(color)),
    };

    /// <summary>For metal and stone, whose own colors are pale enough already.</summary>
    private static Color Muted(Color c)
    {
        c.ToHsv(out float h, out float s, out float v);
        return Color.FromHsv(h, Mathf.Min(0.58f, s * 0.86f), Mathf.Lerp(0.12f, 0.84f, v));
    }

    private ChestMaker(ChestLook look, Vector3 room)
    {
        (_look, _grade, _size) = (look, (int)look.Grade, room);
        _dice = new Dice(look.Details * 2654435761u ^ 0x51ed27u);
        var its = Palettes[(int)look.Place];
        var tones = its.Wood.Split(' ').Select(t => new Color(t)).ToArray();
        // No two trees are quite alike.
        float darker = _dice.Between(0.72f, 1.12f), redder = _dice.Between(-0.07f, 0.07f);
        Color Tone(Color c) => new(Mathf.Clamp(c.R * darker * (1f + redder), 0f, 1f), c.G * darker, Mathf.Clamp(c.B * darker * (1f - redder), 0f, 1f));
        Material Wood(Color c) => Painted.Wood(Muted(c));
        (_wood, _wood2, _wood3) = (Wood(Tone(tones[0])), Wood(Tone(tones[1])), Wood(Tone(tones[2])));
        _boards = [_wood, _wood, _wood2, _wood3];
        _beam = Wood(Tone(tones[1]) * 0.72f);
        _metal = _grade switch
        {
            0 => Plain(Rgb(its.Metal), Finish.Cast), 1 => Plain(_dice.Next(2) == 0 ? new Color("a8743c") : new Color("8f9aa3"), Finish.Hammered),
            2 => Plain(_dice.Next(4) == 0 ? new Color("c9d2da") : new Color("d8a93c"), Finish.Polished), _ => Plain(new Color("f0c04a"), Finish.Polished),
        };
        _dark = Painted.Cloth(new Color(0.11f, 0.075f, 0.075f));
        uint first = its.Colors[_dice.Next(its.Colors.Length)], second = its.Colors[_dice.Next(its.Colors.Length)];
        (_hue, _hue2) = (Rgb(first), first == second ? Rgb(first).Darkened(0.35f) : Rgb(second));
        (_cloth, _cloth2) = (Plain(_hue, Finish.Cloth), Plain(_hue2, Finish.Cloth));
        Material Stone(float lit) => Plain((Rgb(its.Stone) * (lit * Between(0.92f, 1.06f))) with { A = 1f }, Finish.Stone);
        (_stone, _stone2) = (Stone(1f), Stone(0.78f));
        _gem = Painted.Metal(Muted(Rgb(its.Gem)), _grade == 3 ? 1.1f : 0.5f);
        _bone = Plain(new Color("dccfae"), Finish.Bone);
    }

    private float Between(float least, float most) => _dice.Between(least, most);
    private bool Chance(float part) => _dice.Between(0f, 1f) < part;

    /// <summary>All of one. What it is made of is only worked out once, however many there are.</summary>
    /// <param name="room">What it may fill, if that isn't the usual.</param>
    public static ChestParts Make(ChestLook look, Vector3? room = null)
    {
        var size = room ?? IslandShape.ChestSize.ToGodot();
        var maker = new ChestMaker(look, size);
        maker.Build();
        if (!Known.TryGetValue((look.Details, size), out var meshes))
            Known[(look.Details, size)] = meshes = (maker._body.Done(), [.. maker._parts.Select(p => p.Made.Done())]);
        var body = new Node3D();
        body.AddChild(new MeshInstance3D { Mesh = meshes.Body });
        var movers = new List<ChestParts.Mover>();
        for (int i = 0; i < maker._parts.Count; i++)
        {
            var part = new Node3D();
            part.AddChild(new MeshInstance3D { Mesh = meshes.Parts[i] });
            body.AddChild(part);
            movers.Add(new(part, maker._parts[i].Way));
        }
        var made = new ChestParts { Body = body, Movers = movers, Mouth = maker._mouth, Room = maker._room, Lean = maker._lean, Size = maker._size, Grips = (maker._right, maker._left) };
        made.Open(0f);
        return made;
    }

    /// <summary>The same as one mesh, shut, for what players put down and carry.</summary>
    public static ArrayMesh Whole(ChestLook look, Vector3 room, Transform3D at, ArrayMesh onto)
    {
        var maker = new ChestMaker(look, room);
        maker.Build();
        foreach (var (mesh, where) in maker._parts.Select(p => (p.Made.Done(), p.Way(0f))).Prepend((maker._body.Done(), Transform3D.Identity)))
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                var tool = new SurfaceTool();
                tool.AppendFrom(mesh, s, at * where);
                Look.Commit(tool, onto);
                onto.SurfaceSetMaterial(onto.GetSurfaceCount() - 1, mesh.SurfaceGetMaterial(s));
            }
        return onto;
    }

    private void Build()
    {
        switch (_look.Shape)
        {
            case ChestShape.Hutch or ChestShape.Shrine: Cabinet(_look.Shape == ChestShape.Shrine); break;
            case ChestShape.Drawers: Drawers(); break;
            case ChestShape.Steamer: Steamer(); break;
            case ChestShape.Tomb: Tomb(); break;
            case ChestShape.Coffin: Coffin(); break;
            case ChestShape.Barrel: Barrel(); break;
            case ChestShape.Casket: Casket(); break;
            case ChestShape.Hamper: Hamper(); break;
            case ChestShape.Clam: Clam(); break;
            case ChestShape.Urn: Urn(); break;
            case ChestShape.Cauldron: Cauldron(); break;
            case ChestShape.Log: Trunklog(); break;
            case ChestShape.Egg: Egg(); break;
            case ChestShape.Pod: Pod(); break;
            case ChestShape.Nut or ChestShape.Hive or ChestShape.Gourd: Round(); break;
            case ChestShape.Geode: Geode(); break;
            case ChestShape.Drum: Drum(); break;
            case ChestShape.Skull: Skull(); break;
            case ChestShape.Remains: Remains(); break;
            default: Boxed(); break;
        }
    }

    // --- What several share ---------------------------------------------------------------------

    /// <summary>The same wood with its grain upright.</summary>
    private static Material Standing(Material of) => of is ShaderMaterial wood && (int)wood.GetShaderParameter("part") == 5 ? Painted.Wood((Color)wood.GetShaderParameter("color"), upright: true) : of;

    private void Part(Joiner made, Func<float, Transform3D> way) => _parts.Add((made, way));

    /// <summary>Swings back around an edge at the back.</summary>
    private static Func<float, Transform3D> Hinge(Vector3 at, float far = Back) => share => new Transform3D(new Basis(Vector3.Right, -far * share), at);

    /// <summary>Is lifted off, carried to one side and leaned there.</summary>
    private static Func<float, Transform3D> LiftedTo(Vector3 from, Vector3 to, Basis turn) => share =>
    {
        float k = Mathf.Clamp(share, 0f, 1f), goes = Mathf.SmoothStep(0.25f, 0.85f, k), falls = Mathf.SmoothStep(0.45f, 1f, k);
        float up = Mathf.SmoothStep(0f, 0.35f, k) * 0.16f * (1f - falls);
        var lean = Basis.Identity.Slerp(turn, goes);
        return new Transform3D(lean, new Vector3(Mathf.Lerp(from.X, to.X, goes), Mathf.Lerp(from.Y, to.Y, falls) + up, Mathf.Lerp(from.Z, to.Z, goes)));
    };

    /// <summary>Four walls with a dark inside. Boards run along them or up and down.</summary>
    /// <param name="flare">How much wider it is at its top.</param>
    private void Walls(Joiner to, float w, float h, float d, float foot, Material[] of, bool upright, float flare = 0f, float thick = 0.035f)
    {
        to.Bend = flare == 0f ? null : at => new Vector3(at.X * (1f + flare * (at.Y / h - 1f)), at.Y, at.Z * (1f + flare * (at.Y / h - 1f)));
        void Side(Vector3 middle, float wide, Basis turn)
        {
            float across = upright ? wide : h - foot;
            int many = Math.Max(2, Mathf.RoundToInt(across / Between(0.1f, 0.17f)));
            for (int i = 0; i < many; i++)
            {
                float from = -across / 2f + across * i / many, wideness = across / many - 0.004f, off = Between(-0.004f, 0.004f);
                var at = upright ? new Vector3(from + across / many / 2f, 0f, off) : new Vector3(0f, from + across / many / 2f, off);
                to.Block(upright ? Standing(of[_dice.Next(of.Length)]) : of[_dice.Next(of.Length)], middle + turn * at, upright ? new Vector3(wideness, h - foot, thick) : new Vector3(wide, wideness, thick), 0.006f, turn);
            }
        }
        float y = (h + foot) / 2f;
        Side(new Vector3(0, y, d / 2f - thick / 2f), w, Basis.Identity);
        Side(new Vector3(0, y, -d / 2f + thick / 2f), w, new Basis(Vector3.Up, Mathf.Pi));
        Side(new Vector3(w / 2f - thick / 2f, y, 0), d - 0.01f, new Basis(Vector3.Up, Mathf.Pi / 2f));
        Side(new Vector3(-w / 2f + thick / 2f, y, 0), d - 0.01f, new Basis(Vector3.Up, -Mathf.Pi / 2f));
        // The inside is dark, and not as deep as it seems.
        Vector3 a = new(-w / 2f + thick, h - 0.004f, d / 2f - thick), b = new(w / 2f - thick, h - 0.004f, d / 2f - thick), c = b with { Z = -b.Z }, e = a with { Z = -a.Z }, down = new(0, foot + (h - foot) * 0.35f - h, 0);
        foreach (var (p, q) in new[] { (a, b), (b, c), (c, e), (e, a) })
            to.Four(_dark, p, q, q + down, p + down);
        to.Four(_dark, a + down, b + down, c + down, e + down);
        to.Bend = null;
    }

    /// <summary>Small round heads along a line.</summary>
    private static void Studs(Joiner to, Material of, Vector3 from, Vector3 until, int many, float large = 0.012f)
    {
        for (int i = 0; i < many; i++)
            to.Ball(of, from.Lerp(until, (i + 0.5f) / many), Vector3.One * large, 6);
    }

    /// <summary>A stone in a setting, that looks along Z.</summary>
    private void Jewel(Joiner to, Vector3 at, float large, Basis? turn = null)
    {
        var before = to.At;
        to.At = before * new Transform3D(turn ?? Basis.Identity, at) * new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), Vector3.Zero);
        to.Turned(_metal, [(large * 1.5f, 0f), (large * 1.45f, large * 0.3f), (large * 1.05f, large * 0.45f)], 10, true, true);
        to.Turned(_gem, [(large, large * 0.4f), (large * 0.95f, large * 0.7f), (large * 0.5f, large * 1.05f)], 6, false, true);
        to.At = before;
    }

    /// <summary>What sits in the middle of the front: a lock, a ring, a shield or a stone. It looks along Z.</summary>
    private void Lock(Joiner to, Vector3 at, float large)
    {
        switch (_grade >= 2 ? 2 + _dice.Next(3) : _dice.Next(3))
        {
            case 0:
                // A hasp with a pin
                to.Block(_metal, at, new Vector3(large * 0.8f, large * 1.5f, 0.02f), 0.006f);
                to.Rod(_metal, at + new Vector3(-large * 0.6f, -large * 0.3f, 0.022f), at + new Vector3(large * 0.6f, -large * 0.3f, 0.022f), 0.011f);
                break;
            case 1:
                // A plate and a ring
                to.Block(_metal, at, new Vector3(large * 1.3f, large * 1.3f, 0.018f), 0.01f, new Basis(Vector3.Back, Mathf.Pi / 4f));
                for (int i = 0; i < 10; i++)
                {
                    Vector3 On(int k) => at + new Vector3(Mathf.Sin(k * Mathf.Tau / 10f) * large * 0.5f, -large * 0.45f + Mathf.Cos(k * Mathf.Tau / 10f) * large * 0.5f, 0.024f);
                    to.Rod(_metal, On(i), On(i + 1), 0.009f, sides: 5);
                }
                break;
            case 2:
                // A lock with a keyhole
                to.Block(_metal, at, new Vector3(large * 1.4f, large * 1.6f, 0.035f), 0.012f);
                to.Ball(_dark, at + new Vector3(0, large * 0.16f, 0.016f), new Vector3(large * 0.2f, large * 0.2f, 0.006f), 8);
                to.Block(_dark, at + new Vector3(0, -large * 0.2f, 0.016f), new Vector3(large * 0.16f, large * 0.5f, 0.01f), 0.002f);
                break;
            case 3:
                Jewel(to, at, large * 0.55f);
                break;
            default:
                // A face of the sun
                for (int i = 0; i < 8; i++)
                    to.Block(_metal, at + new Vector3(Mathf.Sin(i * Mathf.Tau / 8f), Mathf.Cos(i * Mathf.Tau / 8f), 0f) * large * 0.75f, new Vector3(large * 0.24f, large * 0.6f, 0.014f), 0.006f, new Basis(Vector3.Back, -i * Mathf.Tau / 8f));
                Jewel(to, at, large * 0.45f);
                break;
        }
    }

    private void Feet(float w, float d, float high)
    {
        if (high < 0.02f)
            return;
        int kind = _dice.Next(3);
        foreach (float x in new[] { -1f, 1f })
            foreach (float z in new[] { -1f, 1f })
            {
                Vector3 at = new(x * (w / 2f - 0.06f), high / 2f, z * (d / 2f - 0.06f));
                if (kind == 0)
                    _body.Block(_beam, at, new Vector3(0.11f, high, 0.11f), 0.012f);
                else if (kind == 1)
                    _body.Ball(_grade > 0 ? _metal : _beam, at, new Vector3(0.062f, high / 2f + 0.012f, 0.062f), 8);
                else
                    // Claws
                    for (int i = -1; i <= 1; i++)
                        _body.Ball(_grade > 0 ? _metal : _beam, at + new Vector3(i * 0.028f + x * 0.01f, -high * 0.12f, z * (0.03f - Mathf.Abs(i) * 0.01f)), new Vector3(0.024f, high * 0.38f, 0.045f), 6);
            }
    }

    // --- Boxes with a lid -----------------------------------------------------------------------

    /// <summary>Most chests: a box, and a lid that is flat, round, like a roof or like a dome, or two halves of one.</summary>
    private void Boxed()
    {
        var shape = _look.Shape;
        bool ice = shape == ChestShape.Ice, crate = shape == ChestShape.Crate, strong = shape == ChestShape.Strongbox;
        float w = _size.X * (strong ? Between(0.72f, 0.88f) : Between(0.84f, 1.02f)), d = _size.Z * (strong ? Between(0.95f, 1.05f) : Between(0.84f, 1.02f)), foot = crate || ice ? 0f : Chance(0.55f) || _grade > 1 ? Between(0.035f, 0.085f) : 0f;
        float all = _size.Y * shape switch { ChestShape.Trunk => Between(0.72f, 0.95f), ChestShape.Crate => Between(0.8f, 1f), ChestShape.Ark => Between(1.1f, 1.3f), ChestShape.Dome => Between(1.05f, 1.25f), _ => Between(0.92f, 1.14f) };
        float tall = shape switch { ChestShape.Trunk => Between(0.06f, 0.13f), ChestShape.Crate => 0.05f, ChestShape.Strongbox => Between(0.12f, 0.2f), ChestShape.Ark => Between(0.24f, 0.36f), ChestShape.Dome => Between(0.24f, 0.34f), ChestShape.Ice => 0.17f, _ => Between(0.17f, 0.3f) }, h = all - tall;
        bool upright = Chance(crate ? 0.2f : 0.35f), painted = !crate && !ice && Chance(_look.Place is ChestPlace.Toy or ChestPlace.Town or ChestPlace.Noble or ChestPlace.Strange or ChestPlace.Holy ? 0.5f : 0.15f), hide = !painted && !crate && Chance(_look.Place is ChestPlace.Camp or ChestPlace.Snow or ChestPlace.Desert ? 0.35f : 0.1f);
        var clear = Painted.Metal(new Color("8fb9d2"), 0.25f);
        Material[] of = ice ? [clear] : strong && _look.Place is ChestPlace.Ash or ChestPlace.Camp ? [_metal, _metal, Plain(new Color("5c5c60"), Finish.Hammered)] : painted ? [Plain(_hue, Finish.Timber)] : hide ? [Plain(new Color("7d5638") * Between(0.7f, 1.15f), Finish.Leather)] : _boards;
        float flare = shape is ChestShape.Coffer or ChestShape.Dome && Chance(0.5f) ? Between(0.04f, 0.14f) : 0f;
        Walls(_body, w, h, d, foot, of, upright, flare);
        Feet(w * (1f - flare), d * (1f - flare), foot);
        _size = new Vector3(w, all, d);
        (_mouth, _room) = (new Vector3(0, h, 0), new Vector2(w * 0.9f, d * 0.84f));

        // The profile of the lid, from its back over the top to the front, measured from the hinge
        float over = shape is ChestShape.Trunk or ChestShape.Ark ? 0.025f : 0.008f;
        var line = new List<Vector2>();
        void To(float z, float y) => line.Add(new Vector2(z + d / 2f, y));
        float half = d / 2f + over;
        if (shape == ChestShape.Ark)
        {
            float eaves = Between(0.02f, 0.06f);
            To(-half, 0f); To(-half, eaves); To(-0.02f, tall); To(0.02f, tall); To(half, eaves); To(half, 0f);
        }
        else if (shape is ChestShape.Trunk or ChestShape.Crate or ChestShape.Ice)
        {
            float cut = Mathf.Min(tall * 0.4f, 0.03f);
            To(-half, 0f); To(-half, tall - cut); To(-half + cut, tall); To(half - cut, tall); To(half, tall - cut); To(half, 0f);
        }
        else if (strong)
        {
            float edge = tall * 0.35f, top = d * Between(0.18f, 0.3f);
            To(-half, 0f); To(-half, edge); To(-top, tall); To(top, tall); To(half, edge); To(half, 0f);
        }
        else
        {
            int steps = shape == ChestShape.Dome ? 8 : 6 + _dice.Next(3);
            float edge = tall * Between(0f, 0.3f), square = Between(0.75f, 1f);
            To(-half, 0f);
            for (int i = 0; i <= steps; i++)
            {
                float angle = Mathf.Pi * i / steps, c = Mathf.Cos(angle), s = Mathf.Max(0f, Mathf.Sin(angle));
                To(-Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), square) * half, edge + (tall - edge) * Mathf.Pow(s, square));
            }
            To(half, 0f);
        }
        float lw = w + 2f * over;
        // A dome gets lower toward its sides as well.
        Func<Vector3, Vector3>? bend = shape is ChestShape.Dome || strong ? at =>
        {
            float out1 = Mathf.Abs(at.X) / (lw / 2f), lower = shape == ChestShape.Dome ? Mathf.Sqrt(Mathf.Max(0f, 1f - out1 * out1 * 0.86f)) : 1f - 0.65f * Mathf.Clamp((out1 - 0.55f) / 0.45f, 0f, 1f);
            return at with { Y = at.Y <= 0.001f ? at.Y : at.Y * lower };
        } : null;

        var rim = Chance(0.6f) || _grade > 0 ? _metal : _beam;
        int bands = crate || ice ? 0 : _grade == 0 && Chance(0.25f) ? 0 : 2 + (_grade > 0 ? _dice.Next(3) : _dice.Next(2));
        float broad = Between(0.035f, 0.07f);
        var strap = _grade == 0 && Chance(0.4f) ? Plain(new Color("6b4a35"), Finish.Leather) : _metal;

        void Top(Joiner lid, float from, float to)
        {
            lid.Bend = bend;
            // One board along each side of it, in short pieces where it bends
            int pieces = bend == null ? 1 : 8;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                var one = of[_dice.Next(of.Length)];
                for (int p = 0; p < pieces; p++)
                {
                    float x0 = Mathf.Lerp(from, to, p / (float)pieces), x1 = Mathf.Lerp(from, to, (p + 1f) / pieces);
                    lid.Four(one, new(x0, line[i].Y, line[i].X), new(x0, line[i + 1].Y, line[i + 1].X), new(x1, line[i + 1].Y, line[i + 1].X), new(x1, line[i].Y, line[i].X));
                    // Its lining, seen when it is open
                    const float thick = 0.022f;
                    Vector2 In(Vector2 at) => new(Mathf.Lerp(at.X, d / 2f, thick * 2f / d), Mathf.Max(0f, at.Y - thick));
                    var (a, b) = (In(line[i]), In(line[i + 1]));
                    var lining = _grade > 1 ? _cloth : _dark;
                    lid.Four(lining, new(x0, a.Y, a.X), new(x1, a.Y, a.X), new(x1, b.Y, b.X), new(x0, b.Y, b.X));
                }
            }
            // Its two ends
            foreach (float x in new[] { from, to })
                for (int i = 0; i + 1 < line.Count; i++)
                {
                    Vector3 a = new(x, 0f, d / 2f), b = new(x, line[i].Y, line[i].X), c = new(x, line[i + 1].Y, line[i + 1].X);
                    var inward = Vector3.Right * (x == from ? 0.012f : -0.012f);
                    var (p, q) = x == from ? (c, b) : (b, c);
                    lid.Three(of[0], a, p, q);
                    lid.Three(_dark, a + inward, q + inward, p + inward);
                }
            lid.Bend = null;
        }

        // A band over the lid: the same line, a little further out
        void Band(Joiner lid, float x, float wide, Material material, float high = 0.011f)
        {
            lid.Bend = bend;
            var middle = new Vector2(d / 2f, 0f);
            for (int i = 0; i + 1 < line.Count; i++)
            {
                Vector2 a = line[i], b = line[i + 1], a2 = a + (a - middle).Normalized() * high, b2 = b + (b - middle).Normalized() * high;
                if (i == 0) a2 = new(a.X - high, 0f);
                if (i + 2 == line.Count) b2 = new(b.X + high, 0f);
                float l = x - wide / 2f, r = x + wide / 2f;
                lid.Four(material, new(l, a2.Y, a2.X), new(l, b2.Y, b2.X), new(r, b2.Y, b2.X), new(r, a2.Y, a2.X));
                lid.Four(material, new(l, a.Y, a.X), new(l, b.Y, b.X), new(l, b2.Y, b2.X), new(l, a2.Y, a2.X));
                lid.Four(material, new(r, a2.Y, a2.X), new(r, b2.Y, b2.X), new(r, b.Y, b.X), new(r, a.Y, a.X));
            }
            lid.Bend = null;
        }

        void Rim(Joiner lid, float from, float to)
        {
            float high = Mathf.Min(0.045f, tall * 0.5f), middle = (from + to) / 2f, wide = to - from;
            lid.Block(rim, new Vector3(middle, high / 2f, d + over), new Vector3(wide + 0.02f, high, 0.022f), 0.005f);
            foreach (float x in new[] { from, to })
                if (Mathf.Abs(x) > 0.05f)
                    lid.Block(rim, new Vector3(x, high / 2f, d / 2f), new Vector3(0.022f, high, d + 2f * over), 0.005f);
        }

        if (shape == ChestShape.Wings)
        {
            // Two halves, that swing out to either side
            foreach (float side in new[] { -1f, 1f })
            {
                var flap = new Joiner { At = new Transform3D(Basis.Identity, new Vector3(-side * lw / 2f, 0f, -d / 2f)) };
                Top(flap, side < 0f ? -lw / 2f : 0.003f, side < 0f ? -0.003f : lw / 2f);
                Rim(flap, side < 0f ? -lw / 2f : 0.003f, side < 0f ? -0.003f : lw / 2f);
                Band(flap, side * lw * 0.34f, broad, strap);
                Band(flap, side * 0.03f, 0.045f, _metal);
                if (side > 0f)
                    Lock(flap, new Vector3(0.02f, 0.02f, d + over + 0.025f), 0.075f);
                Part(flap, share => new Transform3D(new Basis(Vector3.Back, -side * 1.95f * share), new Vector3(side * lw / 2f, h, 0f)));
            }
            (_left, _right) = (new Vector3(lw / 2f - 0.06f, 0.03f, d / 2f), new Vector3(lw / 2f - 0.34f, 0.03f, d / 2f));
        }
        else
        {
            var lid = new Joiner();
            Top(lid, -lw / 2f, lw / 2f);
            if (!crate && !ice)
                Rim(lid, -lw / 2f, lw / 2f);
            for (int i = 0; i < bands; i++)
                Band(lid, bands == 1 ? 0f : Mathf.Lerp(-0.5f, 0.5f, (i + 0.5f) / bands) * lw * 0.9f, broad, strap);
            if (_grade > 0 && !crate && !ice)
                foreach (float x in new[] { -1f, 1f })
                    Band(lid, x * (lw / 2f - 0.016f), 0.034f, _metal, 0.009f);
            if (crate)
            {
                // Laths across it, nailed down
                foreach (float x in new[] { -0.36f, 0.36f })
                    lid.Block(_wood2, new Vector3(x * w, tall + 0.012f, d / 2f), new Vector3(0.08f, 0.026f, d + 0.02f));
                foreach (float x in new[] { -0.36f, 0.36f })
                    Studs(lid, _metal, new Vector3(x * w, tall + 0.026f, 0.03f), new Vector3(x * w, tall + 0.026f, d - 0.03f), 4, 0.008f);
            }
            else if (!ice)
                Lock(lid, new Vector3(0f, 0f, d + over + 0.02f), strong ? 0.13f : Between(0.075f, 0.11f));
            if (shape == ChestShape.Ark)
                Ridge(lid, lw, tall, d);
            if (shape == ChestShape.Dome && _grade > 0)
                lid.TurnedAt(_metal, new Vector3(0f, 0f, d / 2f), [(0.05f, tall - 0.005f), (0.03f, tall + 0.02f), (0.045f, tall + 0.05f), (0.004f, tall + 0.085f)], 8);
            if (_grade > 1 && shape is ChestShape.Coffer or ChestShape.Old or ChestShape.Strongbox && line.Count > 6)
                for (int i = -1; i <= 1; i++)
                    Jewel(lid, new Vector3(i * lw * 0.16f, tall + 0.002f, d / 2f), i == 0 ? 0.034f : 0.022f, new Basis(Vector3.Right, -Mathf.Pi / 2f));
            Dust(lid, lw, d, tall, shape is ChestShape.Trunk or ChestShape.Crate or ChestShape.Ice);
            Part(lid, crate ? LiftedTo(new Vector3(0, h, -d / 2f), new Vector3(w / 2f + 0.1f, 0.42f, -d / 2f), new Basis(Vector3.Back, -1.15f)) : Hinge(new Vector3(0, h, -d / 2f), shape == ChestShape.Ice ? 1.55f : Back));
            (_left, _right) = (new Vector3(-w * 0.24f, 0.02f, d + 0.02f), new Vector3(w * 0.24f, 0.02f, d + 0.02f));
        }

        // What is on the body
        for (int i = 0; i < bands && shape != ChestShape.Wings; i++)
            Bound(_body, Mathf.Lerp(-0.5f, 0.5f, (i + 0.5f) / bands) * lw * 0.9f, broad, h, d, foot, flare, strap);
        if (shape == ChestShape.Wings)
            foreach (float x in new[] { -0.34f, 0.34f })
                Bound(_body, x * lw, broad, h, d, foot, flare, strap);
        if (crate)
            Laths(w, h, d);
        else if (ice)
            Frozen(w, h, d);
        else
            Corners(w, h, d, foot, flare);
        if (!crate && !ice && !strong && Chance(0.45f))
            Handles(w, h, d);
        if (_grade > 1 && !crate && !ice && bands != 3)
            Panel(w, h, d, foot, flare);
    }

    /// <summary>A strap up the front and back of a box.</summary>
    private void Bound(Joiner to, float x, float wide, float h, float d, float foot, float flare, Material of)
    {
        to.Bend = flare == 0f ? null : at => new Vector3(at.X * (1f + flare * (at.Y / h - 1f)), at.Y, at.Z * (1f + flare * (at.Y / h - 1f)));
        foreach (float z in new[] { -1f, 1f })
        {
            to.Block(of, new Vector3(x, (h + foot) / 2f, z * (d / 2f + 0.004f)), new Vector3(wide, h - foot + 0.004f, 0.016f), 0.004f);
            if (z > 0f)
                Studs(to, _metal, new Vector3(x, foot + 0.02f, d / 2f + 0.012f), new Vector3(x, h - 0.02f, d / 2f + 0.012f), 3 + _grade, 0.009f);
        }
        to.Bend = null;
    }

    private void Corners(float w, float h, float d, float foot, float flare)
    {
        bool posts = Chance(0.5f), caps = _grade > 0 || Chance(0.4f);
        _body.Bend = flare == 0f ? null : at => new Vector3(at.X * (1f + flare * (at.Y / h - 1f)), at.Y, at.Z * (1f + flare * (at.Y / h - 1f)));
        foreach (float x in new[] { -1f, 1f })
            foreach (float z in new[] { -1f, 1f })
            {
                if (posts)
                    _body.Block(_beam, new Vector3(x * (w / 2f - 0.02f), (h + foot) / 2f, z * (d / 2f - 0.02f)), new Vector3(0.062f, h - foot, 0.062f), 0.01f);
                if (caps)
                    foreach (float y in _grade > 1 ? new[] { foot + 0.05f, h - 0.05f } : [foot + 0.045f])
                        _body.Block(_metal, new Vector3(x * (w / 2f - 0.022f), y, z * (d / 2f - 0.022f)), new Vector3(0.076f, 0.09f, 0.076f), 0.012f);
            }
        // Along the foot
        if (Chance(0.5f))
        {
            var of = _grade > 0 ? _metal : _beam;
            foreach (float z in new[] { -1f, 1f })
                _body.Block(of, new Vector3(0, foot + 0.025f, z * d / 2f), new Vector3(w + 0.012f, 0.05f, 0.02f), 0.005f);
            foreach (float x in new[] { -1f, 1f })
                _body.Block(of, new Vector3(x * w / 2f, foot + 0.025f, 0), new Vector3(0.02f, 0.05f, d + 0.012f), 0.005f);
        }
        _body.Bend = null;
    }

    private void Handles(float w, float h, float d)
    {
        bool rope = Chance(0.5f);
        var of = rope ? Plain(new Color("c9ad7c"), Finish.Cloth) : _metal;
        foreach (float x in new[] { -1f, 1f })
        {
            float at = x * (w / 2f + 0.008f), y = h * 0.68f, wide = d * 0.2f;
            _body.Cord(of, rope ? 0.014f : 0.01f, new(at, y, -wide), new(at + x * 0.03f, y - 0.05f, -wide * 0.7f), new(at + x * 0.035f, y - 0.07f, 0), new(at + x * 0.03f, y - 0.05f, wide * 0.7f), new(at, y, wide));
            foreach (float z in new[] { -wide, wide })
                _body.Ball(_metal, new Vector3(at, y, z), Vector3.One * 0.022f, 6);
        }
    }

    /// <summary>A painted field on the front with something in it.</summary>
    private void Panel(float w, float h, float d, float foot, float flare)
    {
        float tall = (h - foot) * 0.52f, wide = w * 0.2f, y = foot + (h - foot) * 0.46f;
        _body.Bend = flare == 0f ? null : at => new Vector3(at.X * (1f + flare * (at.Y / h - 1f)), at.Y, at.Z * (1f + flare * (at.Y / h - 1f)));
        foreach (float x in new[] { -0.3f, 0.3f })
        {
            _body.Block(_metal, new Vector3(x * w, y, d / 2f + 0.004f), new Vector3(wide + 0.03f, tall + 0.03f, 0.014f), 0.004f);
            _body.Block(_cloth, new Vector3(x * w, y, d / 2f + 0.009f), new Vector3(wide, tall, 0.014f), 0.003f);
            if (_grade > 2)
                Jewel(_body, new Vector3(x * w, y, d / 2f + 0.014f), 0.03f);
            else
                _body.Block(_metal, new Vector3(x * w, y, d / 2f + 0.015f), new Vector3(0.05f, 0.05f, 0.012f), 0.004f, new Basis(Vector3.Back, Mathf.Pi / 4f));
        }
        _body.Bend = null;
    }

    /// <summary>What a roof has along its top.</summary>
    private void Ridge(Joiner lid, float w, float tall, float d)
    {
        lid.Rod(_grade > 0 ? _metal : _beam, new Vector3(-w / 2f - 0.02f, tall, d / 2f), new Vector3(w / 2f + 0.02f, tall, d / 2f), 0.022f, sides: 8);
        foreach (float x in new[] { -1f, 1f })
            if (_grade > 0)
                lid.Ball(_metal, new Vector3(x * (w / 2f + 0.03f), tall + 0.01f, d / 2f), new Vector3(0.03f, 0.045f, 0.03f), 8);
        if (_grade > 1)
            Jewel(lid, new Vector3(0, tall * 0.55f, d * 0.79f), 0.03f, new Basis(Vector3.Right, -Mathf.Atan2(d / 2f, tall)));
    }

    /// <summary>What lies or grows on a lid that nobody opened in a long time.</summary>
    private void Dust(Joiner lid, float w, float d, float tall, bool flat)
    {
        if (!flat)
            return;
        var (of, many) = _look.Place switch
        {
            ChestPlace.Snow => (Painted.Cloth(new Color("dfe8ee")), 5),
            ChestPlace.Swamp or ChestPlace.Jungle or ChestPlace.Forest => (Painted.Cloth(new Color("5c6e35")), 3),
            _ => (null, 0),
        };
        for (int i = 0; i < many; i++)
            lid.Ball(of!, new Vector3(Between(-0.42f, 0.42f) * w, tall, Between(0.15f, 0.85f) * d), new Vector3(Between(0.07f, 0.17f), Between(0.012f, 0.03f), Between(0.05f, 0.1f)), 8);
    }

    private void Laths(float w, float h, float d)
    {
        bool cross = Chance(0.5f);
        foreach (float z in new[] { -1f, 1f })
        {
            foreach (float y in new[] { 0.045f, h - 0.045f })
                _body.Block(_wood2, new Vector3(0, y, z * (d / 2f + 0.01f)), new Vector3(w + 0.03f, 0.08f, 0.026f));
            foreach (float x in new[] { -1f, 1f })
            {
                _body.Block(_wood3, new Vector3(x * (w / 2f - 0.035f), h / 2f, z * (d / 2f + 0.016f)), new Vector3(0.08f, h, 0.026f));
                Studs(_body, _metal, new Vector3(x * (w / 2f - 0.035f), 0.02f, z * (d / 2f + 0.03f)), new Vector3(x * (w / 2f - 0.035f), h - 0.02f, z * (d / 2f + 0.03f)), 4, 0.008f);
            }
            if (cross)
                _body.Block(_wood3, new Vector3(0, h / 2f, z * (d / 2f + 0.008f)), new Vector3(new Vector2(w - 0.1f, h - 0.1f).Length(), 0.075f, 0.024f), turn: new Basis(Vector3.Back, z * Mathf.Atan2(h - 0.1f, w - 0.1f)));
        }
        foreach (float x in new[] { -1f, 1f })
            foreach (float y in new[] { 0.045f, h - 0.045f })
                _body.Block(_wood2, new Vector3(x * (w / 2f + 0.01f), y, 0), new Vector3(0.026f, 0.08f, d + 0.03f));
        if (_grade > 0)
            // Whoever sent it burnt their mark into it.
            Lock(_body, new Vector3(0, h * 0.5f, d / 2f + 0.03f), 0.08f + 0.015f * _grade);
    }

    /// <summary>Lumps and spikes of ice around a block of it, with bands of metal frozen in.</summary>
    private void Frozen(float w, float h, float d)
    {
        var frost = Painted.Metal(new Color("bcd6e2"), 0.25f);
        for (int i = 0; i < 14; i++)
        {
            float x = Between(-0.5f, 0.5f) * w, z = Chance(0.6f) ? d / 2f : -d / 2f;
            _body.Rod(frost, new Vector3(x, 0f, z), new Vector3(x + Between(-0.05f, 0.05f), Between(0.12f, 0.4f) * h / 0.5f, z + Mathf.Sign(z) * Between(0f, 0.05f)), Between(0.03f, 0.06f), 0.004f, 5);
        }
        foreach (float x in new[] { -0.3f, 0.3f })
            Bound(_body, x * w, 0.05f, h, d, 0f, 0f, _metal);
        for (int i = 0; i < 9; i++)
        {
            float x = Between(-0.48f, 0.48f) * w;
            _body.Rod(frost, new Vector3(x, h, d / 2f + 0.01f), new Vector3(x, h - Between(0.06f, 0.2f), d / 2f + 0.012f), 0.016f, 0.002f, 5);
        }
        Lock(_body, new Vector3(0, h * 0.62f, d / 2f + 0.012f), 0.09f);
    }
}
