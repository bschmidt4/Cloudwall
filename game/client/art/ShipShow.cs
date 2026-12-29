using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>Saves pictures of whole ships from all sides, and says what is wrong with them. Run with: -- --ships folder --only sloop,galleon</summary>
public partial class ShipShow(string folder, string only) : Node3D
{
    private static readonly (string Name, Vector3 From)[] Views = [("side", new(-1f, 0.12f, 0.02f)), ("bow", new(-0.62f, 0.3f, -0.8f)), ("stern", new(0.6f, 0.45f, 0.85f)), ("below", new(-0.8f, -0.35f, -0.5f))];
    private readonly Atmosphere _air = new();
    private readonly Camera3D _camera = new() { Fov = 45f };
    private readonly Queue<string> _due = new(only.Split(',', StringSplitOptions.RemoveEmptyEntries));
    private Node3D? _ship;
    private Vector3 _middle;
    private float _size;
    private string _name = "";
    private int _frame;
    private static readonly float _yaw = Mathf.Atan2(-SkyState.WindWay.X, -SkyState.WindWay.Y);
    private readonly List<BalloonField> _balloons = [];
    private Building _hull = null!;
    private SailField? _sails;
    private BuildingField? _built;
    private bool _film;

    public ShipShow() : this("", "") { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.32f);
        AddChild(_camera);
    }

    /// <summary>A raft with every kind of sail, or one with masts on all points of its middle.</summary>
    private static List<(PieceKind Kind, Place At)> Trial(string name, GameData data)
    {
        var all = new List<(PieceKind, Place)>();
        void Add(string item, int x, int level, int z, int turn = 0) => all.Add((data.PieceOf(data.Find(item))!, new Place(x, level, z, turn)));
        for (int x = -2; x <= 2; x++)
            for (int z = -3; z <= 3; z++)
                Add("keel", x, 0, z);
        if (name == "nine")
            for (int i = 0; i < 9; i++)
                Add("wood_pillar", i % 3 / 2, 0, i / 3 / 2, 4 * (i % 3 % 2 + i / 3 % 2 * 2));
        string[] sails = ["mast_sail", "top_sail", "great_sail", "lateen_sail", "gaff_sail", "ribbed_sail", "jib", "tall_sail"];
        for (int i = 0; i < sails.Length && name == "sails"; i++)
        {
            var (x, z) = i < 3 ? (0, i * 3 - 3) : i == 7 ? (1, 1) : i % 2 == 0 ? (-2, i < 5 ? -1 : 2) : (2, i < 5 ? -1 : 2);
            Add("wood_pillar", x, 0, z, 12);
            if (sails[i] is "great_sail" or "tall_sail")
                Add("wood_pillar", x, 1, z, 12);
            Add(sails[i], x, sails[i] is "great_sail" or "tall_sail" ? 1 : 0, z, 12);
        }
        return all;
    }

    /// <summary>Builds as much of it as holds together, and tells about the rest.</summary>
    private bool Next()
    {
        _balloons.Clear();
        if (!_due.TryDequeue(out string? name))
            return false;
        _name = name;
        if (_film = name.StartsWith("film-"))
            name = name[5..];
        // With the colors that the balloons of players have
        bool own = name.StartsWith("own-");
        name = own ? name[4..] : name;
        static string Read(string file) => Godot.FileAccess.GetFileAsString("res://data/" + file);
        var data = GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        IEnumerable<(PieceKind Kind, Place At)> pieces = name.StartsWith("found") ? [] : name is "sails" or "nine" ? Trial(name, data) : name == "plain" ? Cloudwall.Server.PirateShip.Plan(data)! : Cloudwall.Server.PirateFleet.PiecesOf(name, data);
        // The same ship, with whatever its crew found, and what is left of one
        if (name.StartsWith("found"))
        {
            string[] words = name.Split(':');
            var dice = new Shared.World.Dice(words.Length > 2 ? uint.Parse(words[2]) : 1);
            pieces = words[1] == "wreck" ? Cloudwall.Server.GameServer.PlanWreck(data, true, Craftwork.Any(true, ref dice), ref dice) : Cloudwall.Server.GameServer.WithFinds(data, Cloudwall.Server.PirateFleet.PiecesOf(words[1], data), ref dice);
            _name = string.Join('-', words);
        }
        var map = new BuildingMap(data.Hulls);
        var hull = _hull = map.Open(1, ShipFrame.Corner, 0f);
        var left = pieces.OrderBy(p => p.At != default || p.Kind.Shape != PieceShape.Keel).ToList();
        uint id = 0;
        while (left.RemoveAll(p => hull.Fits(p.Kind, p.At) == BuildProblem.None && map.Add(hull, new Piece(++id, p.Kind, p.At))) > 0)
        {
        }
        foreach (var (kind, at) in left)
            GD.Print($"[ships] {name}: {kind.Item.Id} at {at.X} {at.Level} {at.Z} turned {at.Turn} is left out: {hull.Fits(kind, at)}");
        var shape = ShipShape.Of(hull);
        GD.Print($"[ships] {name}: {hull.Pieces.Count} pieces, {shape.Grams / 1000} kg, lifts {shape.LiftGrams / 1000} kg, climbs {data.Ships!.Rise(shape):0.0} m/s, {data.Ships.Speed(shape.Engines + shape.Sails * 0.6f, shape):0.0} m/s fast");
        _ship = new Node3D();
        AddChild(_ship);
        _ship.AddChild(_built = new BuildingField(map, ship: true));
        var balloons = new BalloonField(map);
        _ship.AddChild(balloons);
        _balloons.Add(balloons);
        _ship.AddChild(_sails = new SailField(map));
        Vector3 low = Vector3.One * 1000f, high = -low;
        foreach (var piece in hull.Pieces)
        {
            var at = BuildingCollision.PoseOf(hull, piece);
            (low, high) = (low.Min(at.Origin - Vector3.One * 1.5f), high.Max(at.Origin + Vector3.One * (piece.Shape == PieceShape.Balloon ? 4f : 3f)));
            if (piece.Shape == PieceShape.Helm)
                _ship.AddChild(new MeshInstance3D { Mesh = piece.Kind.Find.Made ? Fittings.Of(piece.Kind.Find, Pose.Moving) : BuildingField.Wheel, Transform = at.TranslatedLocal(BuildingField.Hub) });
            else if (piece.Shape == PieceShape.Cannon)
                _ship.AddChild(new MeshInstance3D { Mesh = piece.Kind.Find.Made ? Fittings.Of(piece.Kind.Find, Pose.Moving) : BuildingField.Barrel, Transform = at.TranslatedLocal(ShipCannon.Pivot(PieceShape.Cannon).ToGodot()) });
            else if (piece.Shape == PieceShape.Ballista)
            {
                var arm = new MeshInstance3D { Mesh = BuildingField.Arm(loaded: true), Transform = at.TranslatedLocal(ShipCannon.Pivot(PieceShape.Ballista).ToGodot()) };
                var bolt = Harpoons.Bolt();
                bolt.Position = new Vector3(0f, 0.03f, 0.7f - ShipRope.Bolt);
                arm.AddChild(bolt);
                _ship.AddChild(arm);
            }
        }
        // Someone on the lowest deck and the highest one, to see how large it is
        foreach (var floor in new[] { hull.Pieces.First(), hull.Pieces.Where(p => p.Shape == PieceShape.Floor).MaxBy(p => p.At.Level) ?? hull.Pieces.First() })
            _ship.AddChild(new CharacterView("man", "") { Position = hull.MiddleOf(floor).ToGodot() });
        (_middle, _size) = ((low + high) / 2f, (high - low).Length());
        _frame = 0;
        return true;
    }

    /// <summary>For a film of eleven seconds, with --write-movie: the sails are let go, the ship turns and stops, and someone looks at them from all around.</summary>
    private void Film()
    {
        float t = _frame++ / 30f, turns = 1.5f * Mathf.SmoothStep(4.5f, 8f, t);
        var on = new Placed(default, _yaw + turns, new System.Numerics.Vector3(-6f, 0f, -3f) * Mathf.SmoothStep(1f, 3f, t), 0f);
        float around = -2.3f + t * 0.16f;
        _camera.LookAtFromPosition(_middle + new Vector3(Mathf.Sin(around), 0.24f, Mathf.Cos(around)) * _size * 0.62f, _middle + Vector3.Up * _size * 0.03f);
        foreach (var balloons in _balloons)
            balloons.Draw(on, 1f / 30f, [], t);
        _built!.Furled = t < 0.8f;
        _sails!.Draw(on, 1f / 30f, 0.6f, t < 0.8f, _middle);
        SailField.Finish();
        if (t > 11f)
            GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        const int each = 24;
        if (_ship != null && _film)
        {
            Film();
            return;
        }
        if (_ship == null && !Next())
        {
            GetTree().Quit();
            return;
        }
        var view = Views[Math.Min(_frame / each, Views.Length - 1)];
        _camera.LookAtFromPosition(_middle + view.From.Normalized() * _size * 0.98f, _middle);
        foreach (var balloons in _balloons)
            balloons.Draw(new Placed(default, 0f, default, 0f), 1f / 60f, [], _frame / 60.0);
        // It blows from behind.
        _sails?.Draw(new Placed(default, _yaw, default, 0f), 1f / 60f, 0.7f, furled: false, _middle);
        SailField.Finish();
        if (_frame % each == each - 1)
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{_name}-{view.Name}.png");
        if (++_frame == each * Views.Length)
        {
            _ship!.QueueFree();
            _ship = null;
        }
    }
}
