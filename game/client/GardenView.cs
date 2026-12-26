using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Draws what people have planted, and shows where the player would plant or harvest something.</summary>
public partial class GardenView(ClientSession session, ICollisionWorld solid) : Node3D
{
    /// <summary>Growing is slow, so it is enough to redraw now and then.</summary>
    private const double RedrawSeconds = 15;

    private static readonly Mesh Mound = new CylinderMesh { TopRadius = 0.24f, BottomRadius = 0.44f, Height = 0.16f, RadialSegments = 10, Rings = 1 };
    private static readonly Material Soil = Look.Material("cloth", ("color", new Color(0.34f, 0.24f, 0.16f)));

    private readonly Dictionary<(int X, int Z), Node3D> _tiles = [];
    private readonly HashSet<(int X, int Z)> _stale = [];
    private readonly StandardMaterial3D _markColor = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = true,
    };
    private readonly MeshInstance3D _mark = new() { Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Mesh = new TorusMesh { InnerRadius = 0.38f, OuterRadius = 0.46f } };
    private double _redraw;
    private (int X, int Z)? _aim;
    private bool _fits;
    /// <summary>Where something was planted last, and until when that is not tried again, because the answer takes a moment.</summary>
    private ((int X, int Z) At, double Until) _sent;

    public GardenView() : this(null!, null!) { }

    /// <summary>What can be done here, or nothing.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>The crop that E or X would take out of the ground, and whether it is ripe.</summary>
    public ((int X, int Z) At, Crop Crop, bool Ripe)? Target { get; private set; }
    /// <summary>The seedling that X would pull up.</summary>
    public ((int X, int Z) At, NewTree Tree)? Seedling { get; private set; }
    /// <summary>For testing: how many crops are drawn.</summary>
    public int Drawn => _tiles.Values.Sum(tile => ((MultiMeshInstance3D)tile.GetChild(0)).Multimesh.InstanceCount);
    /// <summary>Whether what is in hand can be planted at all.</summary>
    public bool Holding => Seed != null || TreeSeed != null;

    /// <summary>With a hammer in hand, X is for taking down what was built.</summary>
    public bool PullsUp => session.InHand?.Tool != ToolKind.Hammer;

    private CropRules? Seed => session.Predicted.Burden == Burden.None ? session.Data.Farming?.Of(session.InHand) : null;

    private SeedRules? TreeSeed => session.Predicted.Burden == Burden.None ? session.Data.Forest?.Of(session.InHand) : null;

    public override void _Ready()
    {
        _mark.MaterialOverride = _markColor;
        AddChild(_mark);
        session.Crops!.Changed += OnChanged;
        session.Terrain!.Changed += OnDug;
        // Some were already there before this was.
        _stale.UnionWith(session.Crops.All.Keys.Select(at => TerrainMap.TileOf(at.X, at.Z)));
    }

    public override void _ExitTree()
    {
        session.Crops!.Changed -= OnChanged;
        session.Terrain!.Changed -= OnDug;
    }

    private void OnChanged((int X, int Z) tile) => _stale.Add(tile);

    private void OnDug(GroundRect r)
    {
        var (x0, z0) = TerrainMap.TileOf(r.MinX - 1, r.MinZ - 1);
        var (x1, z1) = TerrainMap.TileOf(r.MaxX, r.MaxZ);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (_tiles.ContainsKey((x, z)))
                    _stale.Add((x, z));
    }

    /// <summary>Plants what is in hand where the player looks. Returns false if that is not possible.</summary>
    public bool Plant(double now)
    {
        if (_aim is not { } at || !_fits || (_sent.At == at && now < _sent.Until))
            return false;
        _sent = (at, now + 1);
        session.Plant(session.Hand, at.X, at.Z);
        return true;
    }

    /// <param name="ground">The spot on the ground that the player looks at, or null.</param>
    /// <param name="now">On the clock of the session.</param>
    public void Aim(NVector3? ground, double now)
    {
        (Prompt, Target, Seedling, _aim, _fits, _mark.Visible) = ("", null, null, null, false, false);
        if (session.Data.Farming is not { } rules || session.Terrain is not { } land || !Fishing.CanFish(session.Predicted) || ground is not { } spot)
            return;
        (int X, int Z) at = ((int)MathF.Floor(spot.X), (int)MathF.Floor(spot.Z));
        var middle = new NVector3(at.X + 0.5f, land.StandingHeightAt(at.X + 0.5f, at.Z + 0.5f), at.Z + 0.5f);
        if (!Reaches(middle))
            return;
        if (session.Crops!.At(at.X, at.Z) is { } crop)
        {
            bool ripe = crop.Growth(now, rules) >= 1f;
            Target = (at, crop, ripe);
            string name = crop.Kind.Item.Name;
            Prompt = ripe ? $"E: harvest {name.ToLowerInvariant()} ({crop.Kind.Gives})" : $"{name}, ripe in {Remaining(crop.SecondsLeft(now, rules))}{(PullsUp ? ". X: pull it up" : "")}";
            Mark(middle, ripe ? new Color(1f, 0.85f, 0.35f, 0.8f) : new Color(1f, 1f, 1f, 0.35f));
            return;
        }
        if (SeedlingAround(land, at) is var (stem, seedling))
        {
            Seedling = (stem, seedling);
            Prompt = $"{(seedling.Kind == PropKind.Pine ? "A young pine" : "A young tree")}{(PullsUp ? ". X: pull it up" : "")}";
            Mark(new NVector3(stem.X, land.StandingHeightAt(stem.X, stem.Z), stem.Z), new Color(1f, 1f, 1f, 0.35f));
            return;
        }
        if ((Seed?.Item ?? TreeSeed?.Item) is not { } item)
            return;
        var problem = Seed is { } seed ? session.Crops.Check(land, seed, at.X, at.Z)
            : TreeSeed!.Soil.Contains(land.Land.BiomeAt(at.X, at.Z)) ? ForestRules.Check(land, session.Builds, session.Crops, at.X, at.Z) : BuildProblem.Soil;
        if (problem == BuildProblem.None)
            problem = BuildView.NearStart(session, middle);
        (_aim, _fits) = (at, problem == BuildProblem.None);
        Prompt = _fits ? $"Right click: plant {item.Name.ToLowerInvariant()}" : BuildView.Why(problem);
        Mark(middle, _fits ? new Color(0.5f, 1f, 0.45f, 0.8f) : new Color(1f, 0.35f, 0.3f, 0.8f));
    }

    private bool Reaches(NVector3 middle) => NVector3.Distance(middle, session.Predicted.Position) <= TerrainMap.DigReach
        && !solid.WallBetween(session.Predicted.Position + new NVector3(0, Drinking.EyeHeight, 0), middle + new NVector3(0, 0.3f, 0));

    /// <summary>The seedling in a square meter or right beside it, if the player can reach it.</summary>
    private ((int X, int Z) At, NewTree Tree)? SeedlingAround(TerrainMap land, (int X, int Z) at)
    {
        for (int x = at.X - 1; x <= at.X + 1; x++)
            for (int z = at.Z - 1; z <= at.Z + 1; z++)
                if (NewTree.SpotOf(x, z).Id is var id && land.Flora.NewAt(id) is { Grown: false } tree && tree.At(id.Tile) == (x, z)
                    && Reaches(new NVector3(x + 0.5f, land.StandingHeightAt(x + 0.5f, z + 0.5f), z + 0.5f)))
                    return ((x, z), tree);
        return null;
    }

    private void Mark(NVector3 at, Color color)
    {
        _mark.Visible = true;
        _mark.Position = at.ToGodot() + new Vector3(0, 0.08f, 0);
        _markColor.AlbedoColor = color;
    }

    private static string Remaining(double seconds) => seconds >= 5400 ? $"{seconds / 3600:0.0} hours" : seconds > 90 ? $"{Math.Ceiling(seconds / 60):0} minutes" : "a minute";

    /// <param name="now">On the clock of the session.</param>
    public void Draw(double now)
    {
        if (now > _redraw)
        {
            _redraw = now + RedrawSeconds;
            _stale.UnionWith(_tiles.Keys);
        }
        foreach (var tile in _stale)
        {
            if (_tiles.Remove(tile, out var old))
                old.QueueFree();
            if (session.Crops!.In(tile) is not { Count: > 0 } there)
                continue;
            AddChild(_tiles[tile] = Build(there, now));
        }
        _stale.Clear();
    }

    private Node3D Build(IReadOnlyCollection<(int X, int Z)> there, double now)
    {
        var node = new Node3D();
        var rules = session.Data.Farming!;
        void Many(Mesh mesh, Material? material, List<Transform3D> places)
        {
            var many = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = places.Count };
            for (int i = 0; i < places.Count; i++)
                many.SetInstanceTransform(i, places[i]);
            node.AddChild(new MultiMeshInstance3D { Multimesh = many, MaterialOverride = material });
        }
        Vector3 Middle((int X, int Z) at) => new(at.X + 0.5f, session.Terrain!.StandingHeightAt(at.X + 0.5f, at.Z + 0.5f), at.Z + 0.5f);
        Many(Mound, Soil, [.. there.Select(at => new Transform3D(Basis.Identity, Middle(at)))]);
        foreach (var kind in there.Select(at => (At: at, Crop: session.Crops!.At(at.X, at.Z)!.Value)).GroupBy(c => c.Crop.Kind.Looks))
            Many(Props.Detailed(kind.Key, 0), null, [.. kind.Select(c =>
            {
                // Ripe ones stand out by a jump in size.
                float growth = c.Crop.Growth(now, rules), size = growth >= 1f ? 1f : 0.15f + 0.6f * growth;
                return new Transform3D(new Basis(Vector3.Up, (c.At.X * 7 + c.At.Z * 13) % 6).Scaled(Vector3.One * size), Middle(c.At) + new Vector3(0, 0.05f, 0));
            })]);
        return node;
    }
}
