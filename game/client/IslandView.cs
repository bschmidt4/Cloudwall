using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Draws an island. It has no collision of its own; prediction handles that.</summary>
public partial class IslandView : Node3D
{
    private static readonly Material Ruin = Arts.Stuff("ruin", new Color(1.1f, 1.1f, 1.1f), 2.4f);
    /// <summary>What can be picked, by its spot.</summary>
    private readonly Dictionary<byte, Node3D> _small = [];

    public IslandShape? Shape { get; }
    public PuzzleView? Puzzle { get; }

    public IslandView() { }

    /// <summary>Pale streaks that rise in a column, as long as it reaches.</summary>
    private static Node3D Wind(NVector3 from, float height)
    {
        var column = new Node3D { Position = from.ToGodot() };
        if (height <= 0f)
            return column;
        var pale = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.9f, 0.97f, 1f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY, BillboardKeepScale = true,
        };
        float seconds = height / Locomotion.WindLift;
        column.AddChild(new CpuParticles3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.07f, 3f), Material = pale }, Amount = (int)(height * 1.2f), Lifetime = seconds, Preprocess = seconds,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(Locomotion.WindRadius * 0.7f, 0.5f, Locomotion.WindRadius * 0.7f),
            Direction = Vector3.Up, Spread = 0f, Gravity = Vector3.Zero, InitialVelocityMin = Locomotion.WindLift * 0.85f, InitialVelocityMax = Locomotion.WindLift,
            LocalCoords = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        // A ring of stones shows where to stand.
        for (int i = 0; i < 9; i++)
        {
            float a = MathF.Tau * i / 9f;
            column.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.6f, 0.35f, 0.4f) }, MaterialOverride = Ruin,
                Position = new Vector3(MathF.Cos(a) * 3.6f, 0.05f, MathF.Sin(a) * 3.6f), Rotation = new Vector3(0, -a, 0),
            });
        }
        return column;
    }

    /// <summary>Small clouds that the wind drives past the island, against its way, so that it shows how it moves.</summary>
    private readonly List<(MeshInstance3D View, float Side, float Low, float Size, float Late)> _passed = [];

    /// <summary>Moves the clouds it goes past. The island itself has to be moved as well.</summary>
    /// <param name="velocity">Which way it goes, in meters per second.</param>
    public void Pass(Vector3 velocity, double seconds, bool falls)
    {
        float speed = velocity.Length(), radius = Shape!.Radius;
        if (_passed.Count == 0)
        {
            var random = new Random(radius.GetHashCode());
            for (int i = 0; i < 18; i++)
            {
                var view = Props.Cloudlet();
                AddChild(view);
                // Most go by on either side, and every third comes out from under its stern.
                float side = i % 3 == 0 ? (random.NextSingle() - 0.5f) * 1.2f : (i % 2 == 0 ? 1f : -1f) * (1.25f + random.NextSingle() * 0.5f);
                _passed.Add((view, side, 0.02f + random.NextSingle() * 0.33f, 0.10f + random.NextSingle() * 0.10f, (i + random.NextSingle() * 0.6f) / 18f));
            }
        }
        if (speed < 0.05f)
            return;
        // Many are slower than anyone would notice, or nobody had the time to do anything there.
        float past = MathF.Max(speed, radius * 0.04f);
        Vector3 ahead = velocity / speed, right = new(-ahead.Z, 0f, ahead.X);
        foreach (var (view, side, low, size, late) in _passed)
        {
            // From ahead of it to far behind, or only behind if it would be inside of the island before.
            float from = MathF.Abs(side) < 1f ? -0.7f : 1.8f, way = (from + 3.2f) * radius;
            float part = (float)((seconds * past / way + late) % 1.0), grown = MathF.Min(1f, MathF.Min(part * 7f, (1f - part) * 3f));
            view.Visible = !falls;
            view.Position = ahead * (from * radius - part * way) + right * (side * radius) - new Vector3(0, low * radius, 0);
            view.Scale = new Vector3(1.4f, 0.7f, 1.2f) * MathF.Max(0.01f, size * radius * grown);
        }
    }

    /// <summary>Takes away whatever was picked.</summary>
    public void Update(GoneProps gone)
    {
        foreach (byte index in _small.Keys.Where(i => gone.Has(i)).ToList())
        {
            _small[index].QueueFree();
            _small.Remove(index);
        }
    }

    private MeshInstance3D Grow(Prop p, Biome region)
    {
        var view = new MeshInstance3D { Mesh = Props.Detailed(p.Kind, p.Variant, region), Position = p.Position.ToGodot(), Rotation = new Vector3(0, p.Yaw, 0), Scale = Vector3.One * p.Scale };
        view.SetInstanceShaderParameter("rides", true);
        if (p.Kind == PropKind.Rock)
            view.SetInstanceShaderParameter("tint", region switch { Biome.Canyon => new Vector3(1.8f, 0.95f, 0.6f), Biome.Volcanic => new Vector3(0.4f, 0.38f, 0.4f), _ => new Vector3(1.05f, 1f, 0.95f) });
        AddChild(view);
        return view;
    }

    public IslandView(uint seed, float radius, float wind, WildRules? wild = null)
    {
        var shape = Shape = IslandShape.Of(seed, radius);
        int region = Math.Max(0, (int)shape.Biome - 1);
        AddToGroup(RayScene.Carries);
        var (top, below) = SidesOf(shape);
        AddChild(Side(top, Look.Material("ground", ("rides", true), ("region", region), ("turf", Turf(shape.Biome)))));
        AddChild(Side(below, Look.Material("rock", ("rides", true), ("region", region))));

        var random = new Random((int)seed);
        AddChild(Props.CloudBank(random, radius));
        AddChild(Wind(shape.Site(SiteKind.Wind).At, wind));
        if (shape.HasVault)
            AddChild(Puzzle = new PuzzleView(shape));
        if (shape.Town is { } town)
            AddChild(new TownView(town));
        AddChild(new IslandGrass(shape));
        foreach (var p in shape.Rooted)
            Grow(p, shape.Biome);
        foreach (var p in shape.Small(wild))
        {
            var view = Grow(p, shape.Biome);
            view.VisibilityRangeEnd = 90f;
            _small[p.Index] = view;
        }
        foreach (var wall in shape.Town != null ? [] : shape.Walls)
            // The chests are drawn on their own, as they open.
            if ((wall.Size.X, wall.Size.Z) is var (wide, deep) && ((wide, deep) == (IslandShape.StoneSize.X, IslandShape.StoneSize.Z) || (wide, deep) == (IslandShape.TabletSize.X, IslandShape.TabletSize.Z)))
            {
                // A little larger than what is solid, which stands somewhat in the ground
                var stone = new Node3D { Position = wall.Center.ToGodot(), Quaternion = new Quaternion(wall.Turn.X, wall.Turn.Y, wall.Turn.Z, wall.Turn.W) };
                var model = Arts.Fit("rune-stone", new Vector3(wall.Size.X * 1.12f, wall.Size.Y, wall.Size.Z * 1.1f), 180f);
                model.Position -= new Vector3(0, wall.Size.Y / 2f, 0);
                stone.AddChild(model);
                AddChild(stone);
            }
            else if (wall.Size != IslandShape.ChestSize)
                AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = wall.Size.ToGodot() }, MaterialOverride = Ruin, Position = wall.Center.ToGodot(),
                    Quaternion = new Quaternion(wall.Turn.X, wall.Turn.Y, wall.Turn.Z, wall.Turn.W),
                });
    }

    /// <summary>The color of the grass in a region, and how thickly it grows there.</summary>
    private static Vector4 Turf(Biome biome)
    {
        var (tint, blades, _) = LandColors.GrassOf(biome);
        return new Vector4(tint.R, tint.G, tint.B, blades.Grows);
    }

    /// <summary>What one side of the ground is made of.</summary>
    internal sealed record Shell(Vector3[] Points, Vector3[] Normals, int[] Corners);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IslandShape, Tuple<Shell, Shell>> Shells = new();

    /// <summary>The ground of an island from above and from below. Takes a while, so it is best worked out on the side.</summary>
    internal static Tuple<Shell, Shell> SidesOf(IslandShape shape) => Shells.GetValue(shape, static s =>
        Tuple.Create(ShellOf(s, 0, s.TopIndexCount), ShellOf(s, s.TopIndexCount, s.Indices.Length - s.TopIndexCount)));

    private static Shell ShellOf(IslandShape shape, int first, int count)
    {
        // Rounded over every edge, as if all corners at the same place were one
        var (points, sums, corners, seen) = (new List<Vector3>(), new List<Vector3>(), new int[count], new Dictionary<Vector3, int>());
        for (int i = 0; i < count; i++)
        {
            var at = shape.Vertices[shape.Indices[first + i]].ToGodot();
            if (!seen.TryGetValue(at, out corners[i]))
            {
                seen[at] = corners[i] = points.Count;
                points.Add(at);
                sums.Add(Vector3.Zero);
            }
        }
        for (int i = 0; i + 2 < count; i += 3)
        {
            Vector3 a = points[corners[i]], b = points[corners[i + 1]], c = points[corners[i + 2]];
            var facing = (a - c).Cross(a - b).Normalized();
            for (int k = 0; k < 3; k++)
                sums[corners[i + k]] += facing;
        }
        return new Shell([.. points], [.. sums.Select(n => n.Normalized())], corners);
    }

    private static MeshInstance3D Side(Shell shell, Material material) => new() { Mesh = Look.Mesh(shell.Points, shell.Normals, shell.Corners), MaterialOverride = material };
}
