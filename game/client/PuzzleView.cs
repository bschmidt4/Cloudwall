using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What the stones of an island's puzzle show, and the door of its vault. The stones themselves are drawn with the ruins.</summary>
public partial class PuzzleView : Node3D
{
    private static readonly Material Dark = Arts.Stuff("iron", new Color(0.55f, 0.6f, 0.8f), 0.8f), Glowing = Arts.Shining("water", new Color(0.7f, 1.3f, 1.3f), 2.5f, 0.9f), Wrong = Arts.Shining("ground-lava", new Color(1.6f, 0.9f, 0.9f), 2f, 0.9f),
        Gold = Arts.Shining("iron", new Color(1.9f, 1.35f, 0.5f), 0.35f, 0.8f);
    private static readonly StandardMaterial3D Air = new()
    {
        AlbedoColor = new Color(0.8f, 0.97f, 1f, 0.45f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };
    private readonly IslandShape _shape = null!;
    /// <summary>The plate on each rune, or the arrow on each pillar.</summary>
    private readonly List<MeshInstance3D[]> _plates = [];
    private readonly List<Node3D> _arrows = [];
    private readonly Node3D _wind = new();
    private readonly MeshInstance3D _door = null!;
    private byte[] _turned = [];
    private float _open;

    public PuzzleView() { }

    public PuzzleView(IslandShape shape)
    {
        _shape = shape;
        AddChild(_wind);
        var door = shape.Door;
        AddChild(_door = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = door.Size.ToGodot() }, MaterialOverride = Arts.Stuff("ruin", new Color(0.72f, 0.62f, 0.95f), 1.6f), Position = door.Center.ToGodot(),
            Quaternion = new Quaternion(door.Turn.X, door.Turn.Y, door.Turn.Z, door.Turn.W),
        });
        foreach (var plate in shape.Plates)
            _pads.Add(Pad(plate, shape.Puzzle == PuzzleKind.Voices ? IslandShape.PlateRadius : 1f));
        if (shape.Puzzle is PuzzleKind.Balls or PuzzleKind.Beams or PuzzleKind.Elements)
        {
            BuildOthers();
            return;
        }
        foreach (var stone in shape.Stones)
            if (shape.Puzzle == PuzzleKind.Wind)
            {
                var (arrow, _) = Arrow(stone, IslandShape.PillarSize.Y, Gold);
                _arrows.Add(arrow);
            }
            else
                Plate(stone, stone.Rune.ToString(), IslandShape.StoneSize);
        foreach (var tablet in shape.Tablets)
            Plate(tablet, "...", IslandShape.TabletSize);
        if (shape.Mouth is { } mouth)
        {
            var path = new List<(int X, int Z)>();
            shape.Trace(new byte[shape.Stones.Count], path);
            var (arrow, _) = Arrow(mouth, IslandShape.MouthSize.Y, Glowing);
            var to = shape.CellAt(path[1]) - shape.CellAt(path[0]);
            arrow.Rotation = new Vector3(0, MathF.Atan2(to.X, to.Z), 0);
        }
    }

    private static readonly Material Granite = Arts.Stuff("ruin", new Color(1.15f, 1.05f, 0.95f), 2f), Silver = Arts.Shining("sky-billow", new Color(0.8f, 0.92f, 1f), 0.25f, 2f), Crystal = Arts.Shining("sky-billow", new Color(0.55f, 0.42f, 0.95f), 0.15f),
        Lit = Arts.Shining("sky-billow", new Color(1f, 0.85f, 0.4f), 2.5f), Frozen = Arts.Shining("ground-snow", new Color(0.75f, 0.92f, 1.1f), 0.15f, 1f), Burning = Arts.Shining("ground-lava", new Color(1.4f, 1.2f, 1f), 3f, 0.8f),
        Watery = Arts.Shining("water", Colors.White, 0.2f, 1f);
    private static readonly Color Fire = new(1f, 0.6f, 0.28f);
    private static readonly StandardMaterial3D Ray = new()
    {
        AlbedoColor = new Color(1f, 0.93f, 0.55f, 0.75f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };
    /// <summary>Balls, mirrors, or what each bowl holds.</summary>
    private readonly List<Node3D> _things = [];
    private readonly List<MeshInstance3D> _pads = [], _crystals = [];

    /// <summary>A round plate, flat on the ground.</summary>
    private MeshInstance3D Pad(PuzzleStone at, float radius)
    {
        var pad = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius + 0.1f, Height = 0.12f, RadialSegments = 24, Rings = 1 }, MaterialOverride = Dark, Position = at.At.ToGodot() + new Vector3(0, 0.05f, 0) };
        AddChild(pad);
        return pad;
    }

    /// <summary>Gives it another material, and the light that comes from it if it shines.</summary>
    private static void Paint(MeshInstance3D part, Material material)
    {
        if (part.MaterialOverride == material)
            return;
        part.MaterialOverride = material;
        Color? color = material == Glowing ? new Color(0.45f, 1f, 1f) : material == Wrong ? new Color(1f, 0.3f, 0.2f) : material == Lit ? new Color(1f, 0.85f, 0.45f) : material == Burning ? Fire : null;
        var light = part.GetChildren().OfType<OmniLight3D>().FirstOrDefault();
        if (light == null && color != null)
        {
            // In front of plates, above pads
            part.AddChild(light = Glows.Light(color.Value, 4.5f, 0.9f));
            light.Position = new Vector3(0, 0.3f, 0.35f);
        }
        if (light == null)
            return;
        light.Visible = color != null;
        light.LightColor = color ?? light.LightColor;
    }

    private MeshInstance3D Part(Node3D to, Mesh mesh, Material material, float high = 0f)
    {
        var part = new MeshInstance3D { Mesh = mesh, Position = new Vector3(0, high, 0) };
        Paint(part, material);
        to.AddChild(part);
        return part;
    }

    private static void Flame(Node3D to, float tall, float high)
    {
        var flame = new Node3D();
        flame.AddChild(Flames.Flame(tall));
        flame.AddChild(Flames.Embers(8));
        flame.Position = new Vector3(0, high, 0);
        to.AddChild(flame);
        var light = Glows.Light(Fire, 6f, 1.4f);
        light.Position = new Vector3(0, 0.6f, 0);
        flame.AddChild(light);
    }

    private void BuildOthers()
    {
        for (int i = 0; i < _shape.Stones.Count; i++)
        {
            var stone = _shape.Stones[i];
            var size = _shape.SizeOf(i);
            if (_shape.Puzzle == PuzzleKind.Balls && i == _shape.StateCount)
            {
                Plate(stone, "Back", size);
                continue;
            }
            var node = new Node3D { Position = stone.At.ToGodot(), Rotation = new Vector3(0, stone.Yaw, 0) };
            AddChild(node);
            if (_shape.Puzzle == PuzzleKind.Balls)
            {
                Part(node, new SphereMesh { Radius = IslandShape.BallRadius, Height = IslandShape.BallRadius * 2f, RadialSegments = 24, Rings = 12 }, Granite);
                // Something on it that shows how it turns
                Part(node, new TorusMesh { InnerRadius = IslandShape.BallRadius - 0.06f, OuterRadius = IslandShape.BallRadius + 0.03f, Rings = 24, RingSegments = 6 }, Gold);
            }
            else if (_shape.Puzzle == PuzzleKind.Beams)
            {
                Part(node, new BoxMesh { Size = new Vector3(1.1f, 0.75f, 0.06f) }, Silver, size.Y + 0.42f);
                Part(node, new BoxMesh { Size = new Vector3(1.2f, 0.06f, 0.1f) }, Gold, size.Y + 0.82f);
            }
            else if (_shape.Gives(i) is not Element.None and var gives)
            {
                if (gives == Element.Fire)
                    Flame(node, 1f, size.Y - 0.05f);
                else
                    Part(Part(node, new CylinderMesh { TopRadius = 0.4f, BottomRadius = 0.4f, Height = 0.1f, RadialSegments = 12 }, Watery, size.Y + 0.06f), new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.12f, Height = 0.5f, RadialSegments = 8 }, Watery, 0.25f);
                continue;
            }
            else
            {
                Plate(stone, _shape.Wanted(i) == Bowl.Fire ? "Fire" : "Water", size);
                foreach (var plate in _plates[^1])
                    Paint(plate, _shape.Wanted(i) == Bowl.Fire ? Burning : Watery);
                _plates[^1][1].Visible = false;
                var inside = new Node3D { Position = new Vector3(0, size.Y, 0) };
                node.AddChild(inside);
                // In the order of what a bowl can hold
                Part(inside, new BoxMesh { Size = new Vector3(0.55f, 0.5f, 0.55f) }, Frozen, 0.25f);
                Part(inside, new CylinderMesh { TopRadius = 0.35f, BottomRadius = 0.35f, Height = 0.04f, RadialSegments = 16 }, Dark, 0.02f);
                Flame(inside, 0.9f, 0f);
                Part(inside, new CylinderMesh { TopRadius = 0.38f, BottomRadius = 0.38f, Height = 0.12f, RadialSegments = 16 }, Watery, 0.06f);
                node = inside;
            }
            _things.Add(node);
        }
        if (_shape.Puzzle != PuzzleKind.Beams)
            return;
        foreach (var mark in _shape.Marks)
        {
            var node = new Node3D { Position = mark.At.ToGodot(), Rotation = new Vector3(0, mark.Yaw + Mathf.Pi / 4f, 0) };
            AddChild(node);
            _crystals.Add(Part(node, new PrismMesh { Size = new Vector3(0.5f, 0.8f, 0.5f) }, Crystal, IslandShape.CrystalSize.Y + 0.1f));
        }
        Part(this, new SphereMesh { Radius = 0.3f, Height = 0.6f }, Lit).Position = _shape.Mouth!.Value.At.ToGodot() + new Vector3(0, IslandShape.MouthSize.Y + 0.2f, 0);
    }

    /// <summary>Draws the light from its lens to wherever it ends.</summary>
    private void Beam(byte[] turned)
    {
        foreach (var old in _wind.GetChildren())
            old.QueueFree();
        List<(int X, int Z)> path = [], passed = [];
        _shape.Shine(turned, path, passed);
        foreach (var (from, to) in path.Zip(path.Skip(1)).Distinct())
        {
            Vector3 a = _shape.CellAt(from).ToGodot(), b = _shape.CellAt(to).ToGodot();
            // The walls of the vault stop it.
            if (to == (0, 0))
                b = b.MoveToward(a, 1.9f);
            if (a.DistanceTo(b) > 0.05f)
                _wind.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.09f, 0.09f, a.DistanceTo(b)) }, MaterialOverride = Ray, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Transform = new Transform3D(Basis.LookingAt((b - a).Normalized()), (a + b) / 2f + new Vector3(0, IslandShape.PillarSize.Y + 0.42f, 0)),
                });
        }
        for (int i = 0; i < _crystals.Count; i++)
            Paint(_crystals[i], passed.Contains(_shape.Marks[i].Cell) ? Lit : Crystal);
    }

    private void ShowOthers(ClientSession.PuzzleState state, double tick, float delta)
    {
        for (int i = 0; i < _things.Count; i++)
        {
            var thing = _things[i];
            if (_shape.Puzzle == PuzzleKind.Balls && i < state.Moves.Length)
            {
                var (at, size) = _shape.BallAt(state.Stones[i], state.Moves[i], tick);
                Vector3 to = at.ToGodot(), way = (to - thing.Position) with { Y = 0f };
                if (IslandShape.Rolls(state.Stones[i], state.Moves[i]) && way.Length() is > 0.001f and < 1f)
                    thing.Basis = new Basis(Vector3.Up.Cross(way.Normalized()), way.Length() / IslandShape.BallRadius) * thing.Basis.Orthonormalized();
                thing.Position = to;
                thing.Scale = Vector3.One * Mathf.Max(size, 0.01f);
            }
            else if (_shape.Puzzle == PuzzleKind.Beams)
                thing.Rotation = new Vector3(0, Mathf.LerpAngle(thing.Rotation.Y, _shape.VaultYaw + (state.Stones[i] == 0 ? -1f : 1f) * Mathf.Pi / 4f, Mathf.Min(1f, delta * 10f)), 0);
            else if (_shape.Puzzle == PuzzleKind.Elements)
                for (int k = 0; k < thing.GetChildCount(); k++)
                    thing.GetChild<Node3D>(k).Visible = k == state.Stones[i];
        }
        if (_shape.Puzzle == PuzzleKind.Balls)
            for (int i = 0; i < _pads.Count; i++)
                Paint(_pads[i], state.Stones.Select((s, k) => (s, k)).Any(b => IslandShape.CellOf(b.s) == _shape.Plates[i].Cell && tick >= state.Moves[b.k].Still) ? Glowing : Gold);
        if (_shape.Puzzle == PuzzleKind.Beams && !_turned.AsSpan().SequenceEqual(state.Stones))
            Beam(_turned = state.Stones);
    }

    private void Plate(PuzzleStone stone, string text, System.Numerics.Vector3 size)
    {
        var node = new Node3D { Position = stone.At.ToGodot(), Rotation = new Vector3(0, stone.Yaw, 0) };
        AddChild(node);
        var plate = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(size.X * 0.8f, 0.42f, 0.04f) }, MaterialOverride = Dark, Position = new Vector3(0, size.Y * 0.68f, size.Z / 2f) };
        node.AddChild(plate);
        // On top as well, so that it can be seen from every side
        var cap = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(size.X + 0.04f, 0.1f, size.Z + 0.04f) }, MaterialOverride = Dark, Position = new Vector3(0, size.Y + 0.03f, 0) };
        node.AddChild(cap);
        _plates.Add([plate, cap]);
        node.AddChild(new Label3D { Text = text, FontSize = 48, PixelSize = 0.004f, OutlineSize = 10, Position = new Vector3(0, size.Y * 0.68f, size.Z / 2f + 0.04f), VisibilityRangeEnd = 25f });
    }

    private (Node3D, MeshInstance3D) Arrow(PuzzleStone stone, float height, Material material)
    {
        var node = new Node3D { Position = stone.At.ToGodot() + new Vector3(0, height + 0.08f, 0), Rotation = new Vector3(0, stone.Yaw, 0) };
        AddChild(node);
        var mesh = new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(0.6f, 0.9f, 0.14f) }, Rotation = new Vector3(Mathf.Pi / 2f, 0, 0) };
        Paint(mesh, material);
        node.AddChild(mesh);
        return (node, mesh);
    }

    /// <summary>Draws streaks along the way that the wind takes now.</summary>
    private void Blow(byte[] turned)
    {
        foreach (var old in _wind.GetChildren())
            old.QueueFree();
        var path = new List<(int X, int Z)>();
        _shape.Trace(turned, path);
        // Whatever goes round in circles is only drawn once.
        foreach (var (from, to) in path.Zip(path.Skip(1)).Distinct())
        {
            Vector3 a = _shape.CellAt(from).ToGodot(), b = _shape.CellAt(to).ToGodot();
            foreach (float side in new[] { -0.12f, 0.12f })
                _wind.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.05f, a.DistanceTo(b)) }, MaterialOverride = Air, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Transform = new Transform3D(Basis.LookingAt((b - a).Normalized()), (a + b) / 2f + new Vector3(0, 1.1f + side, 0)),
                });
        }
    }

    /// <param name="tick">The moment that everything is drawn at.</param>
    public void Show(ClientSession.PuzzleState? state, bool open, double tick, float delta)
    {
        _open = Mathf.MoveToward(_open, open ? 1f : 0f, delta / 2.5f);
        _door.Position = _shape.Door.Center.ToGodot() - new Vector3(0, _open * (_shape.Door.Size.Y + 0.1f), 0);
        _door.Visible = _open < 1f;
        if (state == null || state.Stones.Length != _shape.StateCount || _shape.Puzzle == PuzzleKind.Balls && state.Moves.Length != state.Stones.Length)
            return;
        if (_things.Count > 0)
        {
            ShowOthers(state, tick, delta);
            return;
        }
        if (_shape.Puzzle != PuzzleKind.Wind)
        {
            for (int i = 0; i < _pads.Count; i++)
                Paint(_pads[i], open || state.Stones[_shape.Stones.Count + i] != 0 ? Glowing : Gold);
            for (int i = 0; i < _shape.Stones.Count; i++)
                foreach (var part in _plates[i])
                    Paint(part, state.Stones[i] == 0 ? Dark : state.Wrong ? Wrong : Glowing);
            return;
        }
        if (!_turned.AsSpan().SequenceEqual(state.Stones))
            Blow(_turned = state.Stones);
        for (int i = 0; i < _arrows.Count; i++)
            _arrows[i].Rotation = new Vector3(0, Mathf.LerpAngle(_arrows[i].Rotation.Y, _shape.VaultYaw + state.Stones[i] * Mathf.Pi / 2f, Mathf.Min(1f, delta * 10f)), 0);
    }

    /// <summary>For checks: how the stones are drawn right now, as the server would say it.</summary>
    public byte[] Drawn => _shape.Puzzle switch
    {
        PuzzleKind.Wind => [.. _arrows.Select(a => (byte)(Mathf.PosMod(Mathf.RoundToInt((a.Rotation.Y - _shape.VaultYaw) / (Mathf.Pi / 2f)), 4)))],
        PuzzleKind.Balls => [.. _things.Select(t => (byte)Enumerable.Range(0, 25).MinBy(n => t.Position.DistanceTo(_shape.CellAt(IslandShape.CellOf((byte)n)).ToGodot())))],
        PuzzleKind.Beams => [.. _things.Select(t => (byte)(Mathf.Sin(t.Rotation.Y - _shape.VaultYaw) < 0f ? 0 : 1))],
        PuzzleKind.Elements => [.. _things.Select(t => (byte)Enumerable.Range(0, t.GetChildCount()).First(k => t.GetChild<Node3D>(k).Visible))],
        _ => [.. _plates.Take(_shape.Stones.Count).Select(p => (byte)(p[0].MaterialOverride == Dark ? 0 : 1))],
    };
    /// <summary>What <see cref="Drawn"/> should be.</summary>
    public byte[] Expected(byte[] state) => _shape.Puzzle is PuzzleKind.Glow or PuzzleKind.Order or PuzzleKind.Voices ? [.. state.Take(_shape.Stones.Count).Select(s => Math.Min((byte)1, s))] : state;
    /// <summary>For checks: whether every crystal is drawn with light in it.</summary>
    public bool AllLit => _crystals.All(c => c.MaterialOverride == Lit);
    public bool DoorDrawn => _door.Visible;

    /// <summary>What opens the vault, for someone who stands near it.</summary>
    public static string Hint(IslandShape shape, IReadOnlyList<Rune?>? clues, bool open) => open ? "The vault is open" : shape.Puzzle switch
    {
        PuzzleKind.Glow => "The vault opens once every rune glows. Touching one changes others too",
        PuzzleKind.Wind => "The vault opens once the wind reaches it. Turn the pillars to lead it there",
        PuzzleKind.Balls => "The vault opens once a ball lies on every plate. A ball rolls until something stops it",
        PuzzleKind.Beams => "The vault opens once the light goes through every crystal. Turn the mirrors to lead it there",
        PuzzleKind.Elements => "The vault opens once every bowl holds what its sign shows. Carry fire and water to them; some change another one too",
        PuzzleKind.Voices => shape.Plates.Count > 1 ? "The runes answer while people stand on the plates in the ruins. Only those there see which rune comes next. Shout!"
            : "The runes answer while someone stands on the plate in the ruins. Only they see which rune comes next. Shout!",
        _ => $"The vault opens once {IslandShape.OrderLength} runes are touched in the right order. " + (clues == null ? "Tablets in the ruins of this island tell it" : Known(clues)),
    };

    /// <summary>What someone sees who stands on a plate.</summary>
    public static string Told(Whisper says, Rune rune) => says switch
    {
        Whisper.Alone => "The plate hums. Someone must stand on the other plate too",
        Whisper.Wait => "The plate is dark. Wait",
        Whisper.Rune => $"The plate shows the rune of the {rune}. Tell whoever is at the vault",
        _ => "",
    };

    public static string Known(IReadOnlyList<Rune?> clues) => "You know: " + string.Join(", ", clues.Select((c, i) => $"{i + 1}. {(c is { } rune ? rune : "?")}"));
}
