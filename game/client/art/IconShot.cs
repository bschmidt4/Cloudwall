using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>Takes a small picture of every item that nobody has painted, from its model. Run with: -- --icons [--only id,id]. It needs a graphics card.</summary>
public partial class IconShot(string only) : Node
{
    private readonly SubViewport _studio = new() { Size = new Vector2I(256, 256), TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
    private readonly Camera3D _camera = new() { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2.05f, Position = new Vector3(0, 0, 10f) };
    private readonly Queue<(ItemKind Kind, Node3D Model)> _due = [];
    private Node3D? _shown;
    private int _frame;

    public IconShot() : this("") { }

    public override void _Ready()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        AddChild(_studio);
        _studio.AddChild(_camera);
        _studio.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 35, 0), LightEnergy = 1.5f });
        _studio.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.ClearColor, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.8f, 1f), AmbientLightEnergy = 0.9f } });
        static string Read(string name) => Godot.FileAccess.GetFileAsString("res://data/" + name);
        var data = GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        var wanted = only.Split(',', StringSplitOptions.RemoveEmptyEntries);
        foreach (var kind in data.Items)
            if (wanted.Length > 0 ? wanted.Contains(kind.Id) : !ResourceLoader.Exists($"res://assets/textures/icon-{kind.Id}.res"))
                if (ModelOf(kind, data) is { } model)
                    _due.Enqueue((kind, model));
                else
                    GD.PrintErr($"[icons] {kind.Id}: no model");
    }

    private static Node3D? ModelOf(ItemKind kind, GameData data)
    {
        var all = new Node3D();
        if (CharacterView.InHand(kind, 0.014f) is { } tool)
        {
            // From the lower left to the upper right, seen from its side
            var ahead = new Vector3(1f, 1f, 0f).Normalized();
            all.Basis = new Basis(new Vector3(0, 0, 1), ahead.Cross(new Vector3(0, 0, 1)), -ahead).Orthonormalized() * new Basis(Vector3.Forward, 0.35f);
            all.AddChild(tool);
            return all;
        }
        all.RotationDegrees = new Vector3(0, kind.Id.EndsWith("_shield") || data.PieceOf(kind) is { Shape: Shared.Building.PieceShape.Chest } ? 35 : 180 + 35, 0);
        Node3D? model = CharacterView.OnBody(kind) is { } worn ? Arts.Model(worn) : kind.Id switch
        {
            "glider" or "silk_glider" or "wing_glider" or "feather_glider" or "streamer_glider" => Winged(GliderModel.Of(kind.Id)),
            "hatch" => Hatch(), "cart" => new CartModel(), "campfire" => Lit(), "cannon" => new CannonModel(), "harpoon" => Harpoon(), "boat" => Arts.Model("longboat"), "canoe" or "raft" or "pot" => Arts.Model(kind.Id), "pan" => Arts.Model(kind.Id, degrees: new Vector3(20, 30, 0)),
            _ => data.Pieces.FirstOrDefault(p => p.Item == kind) is { } piece ? new MeshInstance3D { Mesh = BuildingField.MeshOf(piece, shallow: Shared.Building.Prow.Is(piece.Shape)) } : null,
        };
        if (model == null)
            return null;
        all.AddChild(model);
        var tilted = new Node3D { RotationDegrees = new Vector3(22, 0, 0) };
        tilted.AddChild(all);
        return tilted;
    }

    /// <summary>It is no model in the world, where it is a hole in the ground with stairs.</summary>
    internal static Node3D Hatch()
    {
        var all = new Node3D();
        void Part(Vector3 size, string of, Vector3 at) => all.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = Arts.Stuff(of), Position = at });
        foreach (float side in new[] { -0.9f, 0.9f })
        {
            Part(new Vector3(0.3f, 0.35f, 2.1f), "blocks", new Vector3(side, 0f, 0f));
            Part(new Vector3(2.1f, 0.35f, 0.3f), "blocks", new Vector3(0f, 0f, side));
            Part(new Vector3(0.72f, 0.1f, 1.5f), "planks", new Vector3(side * 0.42f, 0.14f, 0f));
            Part(new Vector3(0.1f, 0.06f, 0.4f), "iron", new Vector3(side * 0.14f, 0.22f, 0f));
        }
        return all;
    }

    private static Node3D Winged(GliderForm form)
    {
        var wing = new GliderModel(form) { ProcessMode = ProcessModeEnum.Disabled };
        wing.OpenNow();
        return wing;
    }

    private static Node3D Harpoon()
    {
        var bolt = Harpoons.Bolt();
        bolt.Basis = Basis.LookingAt(new Vector3(-0.75f, 0.65f, 0.2f), Vector3.Up);
        bolt.Scale = new Vector3(1.7f, 1.7f, 1f);
        var all = new Node3D();
        all.AddChild(bolt);
        return all;
    }

    private static Node3D Lit()
    {
        var fire = new FireModel();
        fire.Burn(100f);
        return fire;
    }

    private static Node3D Tinted(string id, Color tint)
    {
        var model = Arts.Model(id);
        model.SetInstanceShaderParameter("tint", tint);
        return model;
    }

    public override void _Process(double delta)
    {
        if (_shown == null)
        {
            if (_due.Count == 0)
            {
                GetTree().Quit();
                return;
            }
            _frame = 0;
            _studio.AddChild(_shown = new Node3D());
            _shown.AddChild(_due.Peek().Model);
            var parts = _shown.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().Where(m => m.IsVisibleInTree() && m.Mesh != null).ToList();
            var box = parts.Select(p => p.GlobalTransform * p.GetAabb()).Aggregate((a, b) => a.Merge(b));
            float scale = 1.7f / Mathf.Max(box.Size.X, box.Size.Y);
            _shown.Scale = Vector3.One * scale;
            _shown.Position = -box.GetCenter() * scale;
            return;
        }
        if (++_frame < 4)
            return;
        var image = _studio.GetTexture().GetImage();
        image.Convert(Image.Format.Rgba8);
        // Something round that is seen at an angle takes up less than its box would.
        var used = image.GetUsedRect();
        int side = Mathf.Max(used.Size.X, used.Size.Y) * 7 / 6;
        if (side is > 0 and < 230)
        {
            var close = Image.CreateEmpty(side, side, false, Image.Format.Rgba8);
            close.BlitRect(image, used, (new Vector2I(side, side) - used.Size) / 2);
            image = close;
        }
        ArtBaker.SaveIcon(_due.Dequeue().Kind.Id, image);
        _shown.QueueFree();
        _shown = null;
    }
}
