using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What the stones of an island's puzzle show, and the door of its vault. The stones themselves are drawn with the ruins.</summary>
public partial class PuzzleView : Node3D
{
    private static readonly StandardMaterial3D Dark = Plain(new Color(0.2f, 0.22f, 0.28f)), Glowing = Plain(new Color(0.45f, 0.95f, 1f), 2.5f), Wrong = Plain(new Color(1f, 0.25f, 0.2f), 2f),
        Gold = Plain(new Color(0.95f, 0.75f, 0.3f), 0.4f);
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

    private static StandardMaterial3D Plain(Color color, float shine = 0f) => new() { AlbedoColor = color, EmissionEnabled = shine > 0f, Emission = color, EmissionEnergyMultiplier = shine };

    public PuzzleView() { }

    public PuzzleView(IslandShape shape)
    {
        _shape = shape;
        AddChild(_wind);
        var door = shape.Door;
        AddChild(_door = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = door.Size.ToGodot() }, MaterialOverride = Look.Material("cloth", ("color", new Color(0.45f, 0.4f, 0.52f))), Position = door.Center.ToGodot(),
            Quaternion = new Quaternion(door.Turn.X, door.Turn.Y, door.Turn.Z, door.Turn.W),
        });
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
        var mesh = new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(0.6f, 0.9f, 0.14f) }, MaterialOverride = material, Rotation = new Vector3(Mathf.Pi / 2f, 0, 0) };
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

    public void Show(ClientSession.PuzzleState? state, bool open, float delta)
    {
        _open = Mathf.MoveToward(_open, open ? 1f : 0f, delta / 2.5f);
        _door.Position = _shape.Door.Center.ToGodot() - new Vector3(0, _open * (_shape.Door.Size.Y + 0.1f), 0);
        _door.Visible = _open < 1f;
        if (state == null || state.Stones.Length != _shape.Stones.Count)
            return;
        if (_shape.Puzzle != PuzzleKind.Wind)
        {
            for (int i = 0; i < state.Stones.Length; i++)
                foreach (var part in _plates[i])
                    part.MaterialOverride = state.Stones[i] == 0 ? Dark : state.Wrong ? Wrong : Glowing;
            return;
        }
        if (!_turned.AsSpan().SequenceEqual(state.Stones))
            Blow(_turned = state.Stones);
        for (int i = 0; i < _arrows.Count; i++)
            _arrows[i].Rotation = new Vector3(0, Mathf.LerpAngle(_arrows[i].Rotation.Y, _shape.VaultYaw + state.Stones[i] * Mathf.Pi / 2f, Mathf.Min(1f, delta * 10f)), 0);
    }

    /// <summary>For checks: how the stones are drawn right now, as the server would say it.</summary>
    public byte[] Drawn => _shape.Puzzle == PuzzleKind.Wind
        ? [.. _arrows.Select(a => (byte)(Mathf.PosMod(Mathf.RoundToInt((a.Rotation.Y - _shape.VaultYaw) / (Mathf.Pi / 2f)), 4)))]
        : [.. _plates.Take(_shape.Stones.Count).Select(p => (byte)(p[0].MaterialOverride == Dark ? 0 : 1))];
    public bool DoorDrawn => _door.Visible;

    /// <summary>What opens the vault, for someone who stands near it.</summary>
    public static string Hint(IslandShape shape, IReadOnlyList<Rune?>? clues, bool open) => open ? "The vault is open" : shape.Puzzle switch
    {
        PuzzleKind.Glow => "The vault opens once every rune glows. Touching one changes others too",
        PuzzleKind.Wind => "The vault opens once the wind reaches it. Turn the pillars to lead it there",
        _ => $"The vault opens once {IslandShape.OrderLength} runes are touched in the right order. " + (clues == null ? "Tablets in the ruins of this island tell it" : Known(clues)),
    };

    public static string Known(IReadOnlyList<Rune?> clues) => "You know: " + string.Join(", ", clues.Select((c, i) => $"{i + 1}. {(c is { } rune ? rune : "?")}"));
}
