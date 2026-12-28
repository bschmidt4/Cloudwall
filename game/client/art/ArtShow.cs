using System;
using System.IO;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Saves a picture of baked models side by side, to see whether they came out right. Run with:
/// -- --show folder --ids axe-stone,man:walk:0.4,@woman/run/iron_cap/hide_vest/wooden_shield/iron_axe [--across 6] [--turn 30]
/// </summary>
public partial class ArtShow(string folder, string ids, int across, float turn) : Node3D
{
    /// <summary>How far to look down on things, in degrees.</summary>
    public float Tilt;
    private int _frame;
    private float _age;
    private readonly System.Collections.Generic.List<Action<float, float>> _acts = [];
    private Shared.Items.GameData? _data;

    /// <summary>An animal or a thing: #wolf/run/0.4 with its head up, #horse/2/walk, #flyer/123/air, #tree/Pine/1, or #cart and others.</summary>
    private Node3D Thing(string words)
    {
        string[] w = words.Split('=')[0].Split('/');
        string Of(int i) => w.Length > i ? w[i] : "0";
        var node = new Node3D();
        switch (w[0])
        {
            case "horse" or "mule":
                var horse = new HorseModel(Of(1).ToInt(), saddle: Of(3) == "saddle", mule: w[0] == "mule");
                node.AddChild(horse);
                _acts.Add((age, delta) => horse.Position = new Vector3(0, 0, Of(2) switch { "walk" => -2f, "run" => -9f, _ => 0f } * age));
                _acts.Add((_, delta) => { horse.Step(delta, false); node.Position = -(node.Basis * horse.Position); });
                break;
            case "flyer":
                var flyer = new FlyerModel(new FlyerKind((uint)Of(1).ToInt()), saddle: Of(3) == "saddle");
                node.AddChild(flyer);
                _acts.Add((_, delta) => flyer.Step(delta, stands: Of(2) != "air"));
                break;
            case "bench": node.AddChild(new BenchModel()); break;
            case "cart": node.AddChild(new CartModel()); break;
            case "cannon": node.AddChild(new CannonModel()); break;
            case "boat": node.AddChild(new BoatModel((BoatKind)Of(1).ToInt())); break;
            case "chest": node.AddChild(new ChestModel(Enum.Parse<CacheState>(Of(1)))); break;
            case "camp": node.AddChild(new CampModel(Enum.Parse<CampThing>(Of(1)))); break;
            case "fire":
                var fire = new FireModel();
                node.AddChild(fire);
                fire.Burn(100f);
                break;
            case "piece":
                node.AddChild(new MeshInstance3D { Mesh = BuildingField.MeshOf(Enum.Parse<Shared.Building.PieceShape>(Of(1)), Enum.Parse<Shared.Building.PieceMaterial>(Of(2) == "0" ? "Wood" : Of(2)), open: Of(3) == "open") });
                break;
            case "prop":
                var (plant, region) = (Enum.Parse<Shared.World.PropKind>(Of(1)), Of(3) == "0" ? Shared.World.Biome.Meadow : Enum.Parse<Shared.World.Biome>(Of(3)));
                var grown = new MeshInstance3D { Mesh = Of(4) == "far" ? Props.Simple(plant, Of(2).ToInt(), region) : Props.Detailed(plant, Of(2).ToInt(), region) };
                grown.SetInstanceShaderParameter("rides", true);
                node.AddChild(grown);
                break;
            default:
                var beast = new BeastModel(Enum.Parse<CreatureKind>(w[0], true));
                node.AddChild(beast);
                _acts.Add((_, delta) => beast.Step(delta, Of(1) switch { "walk" => 1.2f, "run" => 5f, _ => 0f }, Of(1) == "run", Of(2).ToFloat()));
                break;
        }
        // "=0.3" at the end makes it smaller.
        if (words.Split('=') is { Length: 2 } sized)
            node.Scale = Vector3.One * sized[1].ToFloat();
        return node;
    }

    /// <summary>Someone who does something, with what they wear and hold.</summary>
    private Node3D Person(string words)
    {
        static string Read(string name) => Godot.FileAccess.GetFileAsString("res://data/" + name);
        _data ??= Shared.Items.GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        string[] w = words.Split('/');
        ushort? Of(int i) => w.Length > i && w[i] != "" ? _data.Find(w[i])!.Index : null;
        // "man+Fat=1+Hair=Bun" is someone in particular.
        var person = w[0].Contains('+') ? new CharacterView(FaceShow.Read(w[0].Replace('+', '/')), "") : new CharacterView(w[0], "");
        person.Wear(Of(2), Of(3), Of(4), _data);
        person.Hold(Of(5), _data);
        string does = w.Length > 1 ? w[1] : "";
        if (does == "ride")
            person.Ride(new Ridden(new ObjectForm(ObjectKind.Horse)));
        person.Sits = does == "sit";
        bool struck = false;
        _acts.Add((age, delta) =>
        {
            var flags = does switch
            {
                "wind" or "aim" => MoveFlags.Winding, "guard" => MoveFlags.Guarding, "swim" => MoveFlags.Swimming, "climb" => MoveFlags.Climbing, "glide" => MoveFlags.Gliding, "sleep" => MoveFlags.Down, "stun" => MoveFlags.Staggered,
                _ => MoveFlags.None,
            } | (does is "swim" or "climb" or "glide" or "jump" or "fall" ? 0 : MoveFlags.Grounded);
            var way = does switch { "walk" => new Vector3(0, 0, -1.7f), "run" => new Vector3(0, 0, -5.5f), "swim" => new Vector3(0, 0, -2f), "climb" => new Vector3(0, 1.4f, 0), "fall" => new Vector3(0, -12f, 0), _ => default };
            person.Tread(way * age, 0f, 0, delta);
            person.Pose(0f, flags, swings: false);
            if (does == "swing" && !struck && _frame > 22)
            {
                struck = true;
                person.Swing();
            }
        });
        return person;
    }
    private readonly Atmosphere _air = new();

    public ArtShow() : this("", "", 1, 0f) { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.3f);
        var all = ids.Split(',');
        int rows = (all.Length + across - 1) / across;
        const float cell = 2f;
        for (int i = 0; i < all.Length; i++)
        {
            string[] words = all[i].Split(':');
            var spot = new Node3D { Position = new Vector3((i % across - (across - 1) / 2f) * cell, ((rows - 1) / 2f - i / across) * cell, 0) };
            AddChild(spot);
            Node3D model;
            if (words[0][0] is '@' or '#')
            {
                var stand = new Node3D { RotationDegrees = new Vector3(Tilt, 180 + turn, 0), Scale = Vector3.One * 0.85f, Position = new Vector3(0, -0.8f, 0) };
                spot.AddChild(stand);
                stand.AddChild(words[0][0] == '@' ? Person(words[0][1..]) : Thing(words[0][1..]));
                spot.AddChild(new Label3D { Text = all[i], Position = new Vector3(0, -cell * 0.47f, 1f), PixelSize = 0.0035f, FontSize = 26 });
                continue;
            }
            if (words[0].StartsWith("icon-"))
            {
                var picture = Arts.Picture(words[0]);
                spot.AddChild(new Sprite3D { Texture = picture, PixelSize = 1.7f / picture.GetWidth(), TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest });
                continue;
            }
            string scene = $"res://assets/models/{words[0]}.scn";
            if (ResourceLoader.Exists(scene))
            {
                model = GD.Load<PackedScene>(scene).Instantiate<Node3D>();
                if (words.Length > 2)
                {
                    var player = new AnimationPlayer();
                    Find<Skeleton3D>(model)!.GetParent().AddChild(player);
                    var holder = new Node3D { RotationDegrees = new Vector3(Tilt, 180 + turn, 0) };
                    spot.AddChild(holder);
                    holder.AddChild(model);
                    player.AddAnimationLibrary("", GD.Load<AnimationLibrary>($"res://assets/models/{words[0]}-rig-moves.res"));
                    player.Play(words[1]);
                    player.Seek(words[2].ToFloat() * player.CurrentAnimationLength, true);
                    player.Pause();
                }
            }
            else
                model = new MeshInstance3D { Mesh = GD.Load<Mesh>($"res://assets/models/{words[0]}.res") };
            var turned = new Node3D { RotationDegrees = new Vector3(Tilt, 180 + turn, 0) };
            spot.AddChild(turned);
            if (model.GetParent() is { } old)
                old.RemoveChild(model);
            turned.AddChild(model);
            // As large as fits
            var parts = model.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().Concat(model is MeshInstance3D self ? [self] : []).ToList();
            var box = parts.Select(p => Under(p, spot) * p.GetAabb()).Aggregate((a, b) => a.Merge(b));
            float scale = cell * 0.85f / Mathf.Max(box.Size.X, box.Size.Y);
            turned.Scale = Vector3.One * scale;
            turned.Position = -(box.Position + box.Size / 2f) * scale;
            spot.AddChild(new Label3D { Text = $"{all[i]} {box.Size.X:0.00} x {box.Size.Y:0.00} x {box.Size.Z:0.00}", Position = new Vector3(0, -cell * 0.47f, 1f), PixelSize = 0.004f, FontSize = 26 });
        }
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = rows * cell, Position = new Vector3(0, 0, 20f) };
        AddChild(camera);
        camera.MakeCurrent();
        GetWindow().Size = new Vector2I(Math.Min(1900, across * 320), Math.Min(1900, across * 320) * rows / across);
    }

    private static Transform3D Under(Node3D node, Node3D top) => node == top ? Transform3D.Identity : Under((Node3D)node.GetParent(), top) * node.Transform;

    private static T? Find<T>(Node node) where T : Node => node as T ?? node.GetChildren().Select(Find<T>).FirstOrDefault(n => n != null);

    public override void _Process(double delta)
    {
        _age += (float)delta;
        foreach (var act in _acts)
            act(_age, (float)delta);
        if (++_frame < 45)
            return;
        Directory.CreateDirectory(folder);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, "show.png"));
        GetTree().Quit();
    }
}
