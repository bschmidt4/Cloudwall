using System;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>Saves pictures of a small house with every kind of piece that houses have. Run with: -- --house folder --of wood</summary>
public partial class HouseShow(string folder, string material) : Node3D
{
    private static readonly (string Name, Vector3 From, Vector3 To)[] Views =
    [
        ("front", new(9.5f, 2.2f, 15f), new(4.2f, 3.6f, 2f)), ("corner", new(-7.5f, 5.5f, 13f), new(3.8f, 3.4f, 3f)), ("back", new(15f, 7f, -9f), new(4.5f, 3.8f, 3f)),
        ("near", new(2.6f, 1.7f, 9.6f), new(1.2f, 1.6f, 6f)), ("inside", new(8.4f, 1.7f, 5.4f), new(1f, 1.9f, 1f)), ("above", new(8.4f, 4.7f, 5.2f), new(1f, 5.2f, 1.2f)), ("low", new(-4.5f, 1.3f, 11.5f), new(3f, 3.4f, 4f)), ("close", new(0.4f, 4.6f, -0.85f), new(0.95f, 4.5f, -0.1f)), ("slant", new(3.7f, 4.5f, -0.75f), new(4.35f, 4.35f, -0.1f)), ("eave", new(9.5f, 6.2f, -3.2f), new(7f, 5.8f, 0f)),
    ];
    private readonly Atmosphere _air = new();
    private readonly Camera3D _camera = new() { Fov = 60f };
    private int _frame;

    public HouseShow() : this("", "wood") { }

    public override void _Ready()
    {
        AddChild(_air);
        _air.SetTime(0.4f);
        AddChild(_camera);
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(80f, 80f) }, Position = new Vector3(0, -0.5f, 0), MaterialOverride = Arts.Stuff("ground-meadow", meters: 4f) });
        static string Read(string file) => Godot.FileAccess.GetFileAsString("res://data/" + file);
        var data = GameData.Parse(Read("items.json"), Read("rules.json"), Read("recipes.json"), Read("pieces.json"));
        var map = new BuildingMap(data.Building!);
        var house = map.Open(1, System.Numerics.Vector3.Zero, 0f);
        uint id = 0;
        void Put(PieceShape shape, int x, int level, int z, int turn = 0, bool open = false)
        {
            var kind = data.Pieces.First(p => p.Shape == shape && p.Material == Enum.Parse<PieceMaterial>(material, true));
            if (!map.Add(house, new Piece(++id, kind, new Place(x, level, z, turn)) { Open = open }))
                GD.Print($"[house] {shape} at {x} {level} {z} is left out");
        }
        for (int x = 0; x < 3; x++)
            for (int z = 0; z < 2; z++)
            {
                Put(PieceShape.Foundation, x, 0, z);
                if (x != 2 || z != 0)
                    Put(PieceShape.Floor, x, 1, z);
                Put(PieceShape.Roof, x, 2, z, z == 0 ? 2 : 0);
            }
        Put(PieceShape.Stairs, 2, 0, 0, 1);
        for (int level = 0; level < 2; level++)
        {
            for (int x = 0; x < 3; x++)
            {
                Put(level == 1 && x == 1 ? PieceShape.Window : PieceShape.Wall, x, level, 0);
                Put(level == 0 && x == 1 ? PieceShape.Doorway : x == 1 || level == 1 && x == 0 ? PieceShape.Window : PieceShape.Wall, x, level, 2);
            }
            for (int z = 0; z < 2; z++)
            {
                Put(z == 1 ? PieceShape.Window : PieceShape.Wall, 0, level, z, 1);
                Put(PieceShape.Wall, 3, level, z, 1);
            }
        }
        Put(PieceShape.Door, 1, 0, 2);
        foreach (int x in new[] { 0, 3 })
        {
            Put(PieceShape.Gable, x, 2, 0, 3);
            Put(PieceShape.Gable, x, 2, 1, 1);
        }
        // A porch
        for (int x = 0; x < 3; x++)
            Put(PieceShape.Foundation, x, 0, 2);
        Put(PieceShape.HalfWall, 0, 0, 3);
        Put(PieceShape.QuarterWall, 2, 0, 3);
        Put(PieceShape.Pillar, 0, 0, 3);
        Put(PieceShape.Pillar, 3, 0, 3);
        AddChild(new BuildingField(map));
        AddChild(new CharacterView("man", "") { Position = new Vector3(5.8f, 0f, 7.4f), Rotation = new Vector3(0f, Mathf.Pi, 0f) });
    }

    public override void _Process(double delta)
    {
        const int each = 30;
        if (_frame == each * Views.Length)
        {
            GetTree().Quit();
            return;
        }
        var (name, from, to) = Views[_frame / each];
        _camera.LookAtFromPosition(from, to);
        if (_frame++ % each == each - 1)
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{name}.png");
    }
}
