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
    public PuzzleView? Puzzle { get; private set; }

    public IslandView() { }

    private Shared.Sim.Wildfire? _struck;

    /// <summary>Shows what lightning set on fire there.</summary>
    public void Burn(Shared.Sim.Wildfire? struck)
    {
        if (struck == null || struck == _struck)
            return;
        AddChild(new FireField(_struck = struck, paints: false));
    }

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

    private MeshInstance3D Grow(Prop p, Biome region, TreeSort? sort = null)
    {
        var view = new MeshInstance3D { Mesh = sort != null ? Props.Grown(sort, p.Variant) : Props.Detailed(p.Kind, p.Variant, region), Position = p.Position.ToGodot(), Rotation = new Vector3(0, p.Yaw, 0), Scale = Vector3.One * p.Scale };
        view.SetInstanceShaderParameter("rides", true);
        if (p.Kind == PropKind.Rock)
            view.SetInstanceShaderParameter("tint", Shape!.Nature is { } nature ? nature.Rock.ToGodot() : region switch { Biome.Canyon => new Vector3(1.8f, 0.95f, 0.6f), Biome.Volcanic => new Vector3(0.4f, 0.38f, 0.4f), _ => new Vector3(1.05f, 1f, 0.95f) });
        AddChild(view);
        return view;
    }

    /// <summary>The buildings, if there are any.</summary>
    public TownView? Town { get; private set; }

    /// <summary>What is still to be built, in this order.</summary>
    private readonly Queue<Action> _left = [];

    /// <summary>For how many pictures it is built already, and after how many the rest comes at once.</summary>
    private int _turns;
    private const int MostTurns = 60;

    /// <summary>Whether all of it is there. Until then nothing of it is shown.</summary>
    public bool Whole => _left.Count == 0;

    /// <summary>Builds on. One that comes into sight is far away, so nobody waits for it, but all of it at once would hold up the picture.</summary>
    /// <param name="turn">How much time there is, or nothing if it has to be there now.</param>
    public void Build(Pace.Turn? turn)
    {
        // While much else comes in there may be hardly any time, but it must not be missing for long.
        if (++_turns > MostTurns)
            turn = null;
        while (turn?.Over != true && _left.TryDequeue(out var part))
            part();
        Visible = Whole;
    }

    /// <param name="slowly">Whether <see cref="Build"/> puts it together bit by bit. If not, all of it is there at once.</param>
    public IslandView(uint seed, float radius, float wind, WildRules? wild = null, bool slowly = false)
    {
        var shape = Shape = IslandShape.Of(seed, radius);
        int region = Math.Max(0, (int)shape.Biome - 1);
        AddToGroup(RayScene.Carries);
        var (over, under) = IslandShell.SidesOf(shape);
        var top = Look.Material("ground", ("rides", true), ("region", region), ("turf", Turf(shape)), ("patches", shape.Nature?.Among is { } among ? (int)among - 1 : -1), ("earth", shape.Nature is { } own ? new Vector4(own.Soil.X, own.Soil.Y, own.Soil.Z, own.Soil.W) : new Vector4(1, 1, 1, 0)));
        if (StreamView.Scorched(shape) is var (scorch, span))
        {
            top.SetShaderParameter("scorch", scorch);
            top.SetShaderParameter("scorch_span", span);
        }
        if (shape.Landform == Landform.Shaft)
        {
            top.SetShaderParameter("shaft", new Vector2(shape.PitWide, shape.PitDeep));
            // The crystals at its end light it.
            for (int i = 0; i < 5; i++)
                AddChild(new OmniLight3D { Position = new Vector3(MathF.Sin(i * Mathf.Tau / 5f + 0.4f) * 4.4f, 2.6f - shape.PitDeep, MathF.Cos(i * Mathf.Tau / 5f + 0.4f) * 4.4f), LightColor = new Color(HangView.Gleam(shape).X, HangView.Gleam(shape).Y, HangView.Gleam(shape).Z).LinearToSrgb(), OmniRange = 17f, LightEnergy = 1.6f });
        }
        if (shape.Landform is Landform.Shaft or Landform.Spores)
            top.SetShaderParameter("gleam", HangView.Gleam(shape));
        if (shape.Landform == Landform.Hanging)
        {
            top.SetShaderParameter("gleam", HangView.Gleam(shape));
            top.SetShaderParameter("moss", 1f);
        }
        if (shape.Landform == Landform.Volcano)
        {
            top.SetShaderParameter("burned", radius * 0.58f);
            AddChild(Plume(shape));
        }
        Visible = false;
        void Then(Action part) => _left.Enqueue(part);
        Then(() => AddChild(Side(over, top)));
        Then(() => AddChild(Side(under, Look.Material("rock", ("rides", true), ("region", region)))));
        Then(() => AddChild(Props.CloudBank(new Random((int)seed), radius, shape.Stream.Count > 0 ? new Vector2(shape.Stream[^1].At.X, shape.Stream[^1].At.Y).Normalized() : null, shape.Shaped ? 0.24f : 0f)));
        Then(() => AddChild(Wind(shape.Site(SiteKind.Wind).At, wind)));
        if (shape.HasVault)
            Then(() => AddChild(Puzzle = new PuzzleView(shape)));
        if (shape.Town is { } town)
            Then(() => AddChild(Town = new TownView(town)));
        else if (shape.Relic is { } relic)
        {
            Then(() => AddChild(new TownView(relic)));
            foreach (var crag in relic.Crags)
                Then(() => AddChild(new MeshInstance3D { Mesh = Rock(crag), MaterialOverride = Skinned(shape, crag, top) }));
            foreach (var air in relic.Airs)
                Then(() => AddChild(PoisonAir.Build(((int)air.At.X, (int)air.At.Z), air)));
            if (relic.Hangs.Count > 0)
                Then(() => AddChild(new HangView(shape)));
        }
        Then(() => AddChild(new IslandGrass(shape)));
        if (shape.Stream.Count > 0)
            Then(() => AddChild(new StreamView(shape)));
        if (shape.Cove != null)
            Then(() => AddChild(new CoveView(shape)));
        if (shape.Wonders.Sky is { } sky)
            Then(() => AddChild(new OwnSky(shape, sky)));
        if (shape.Embers is { } embers)
            Then(() => AddChild(new FireField(embers, paints: false, lasts: true)));
        if (shape.Nature is { Drift: not Drift.None })
            Then(() => AddChild(new Drifting(shape.Nature, radius)));
        else if (shape is { Landform: Landform.Hanging or Landform.Spores or Landform.Shaft, Nature: { } dark })
            Then(() => AddChild(new Drifting(dark, radius, Drift.Motes)));
        foreach (var p in shape.Rooted)
            Then(() => Grow(p, shape.Biome, shape.Landform == Landform.Hanging && shape.SortOf(p) is { } own1 ? own1 with { Glow = true } : shape.SortOf(p)));
        foreach (var p in shape.Small(wild))
            Then(() =>
            {
                var view = Grow(p, shape.Biome);
                view.VisibilityRangeEnd = 90f;
                _small[p.Index] = view;
            });
        foreach (var wall in shape.Town != null || shape.Relic != null ? [] : shape.Walls)
            Then(() => Stand(wall));
        if (!slowly)
            Build(null);
    }

    private void Stand(Cloudwall.Shared.Building.SolidBox wall)
    {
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

    /// <summary>What rises out of a crater, so that a volcano is known from far away. The lava lights it from below.</summary>
    private static Node3D Plume(IslandShape shape)
    {
        float wide = shape.Crater;
        var lava = new Vector3(0f, shape.GroundAt(0f, 0f) + 1f, 0f);
        var all = new Node3D { Position = lava };
        all.AddChild(new OmniLight3D { Position = new Vector3(0f, 3f, 0f), LightColor = new Color(1f, 0.42f, 0.12f), OmniRange = wide * 3.5f, LightEnergy = 5f });
        all.AddChild(new CpuParticles3D
        {
            Amount = 80, Lifetime = 15, Preprocess = 15, Direction = Vector3.Up, Spread = 9f, InitialVelocityMin = 2.2f, InitialVelocityMax = 3.6f, Gravity = new Vector3(0.10f, 0.02f, 0.05f),
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = wide * 0.35f, ScaleAmountMin = 0.7f, ScaleAmountMax = 1.3f, ScaleAmountCurve = Widening,
            AngleMin = 0f, AngleMax = 360f, Color = new Color(0.42f, 0.38f, 0.38f), ColorRamp = Thinning, Mesh = ChargeField.Smoke(wide * 0.75f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        return all;
    }

    private static readonly Gradient Thinning = new() { Offsets = [0f, 0.12f, 0.5f, 1f], Colors = [new Color(1.6f, 0.8f, 0.5f, 0f), new Color(1.3f, 0.95f, 0.85f, 0.6f), new Color(1f, 1f, 1f, 0.35f), new Color(1.2f, 1.2f, 1.2f, 0f)] };
    private static readonly Curve Widening = Wider();

    private static Curve Wider()
    {
        var curve = new Curve { MaxValue = 2.4f };
        curve.AddPoint(new Vector2(0f, 0.45f));
        curve.AddPoint(new Vector2(1f, 2.2f));
        return curve;
    }

    /// <summary>The color of the grass in a region, and how thickly it grows there.</summary>
    private static Vector4 Turf(IslandShape shape)
    {
        if (shape.Nature is { } nature)
            return new Vector4(nature.Grass.X, nature.Grass.Y, nature.Grass.Z, nature.Blades.Grows);
        var (tint, blades, _) = LandColors.GrassOf(shape.Biome);
        return new Vector4(tint.R, tint.G, tint.B, blades.Grows);
    }

    /// <summary>The material for a rock, or for something alive that is as large as one.</summary>
    private static Material Skinned(IslandShape shape, Crag crag, Material ground)
    {
        var gleam = HangView.Gleam(shape);
        var random = new Random((int)shape.Seed + (int)(crag.Points[0].X * 64f));
        switch (crag.Skin)
        {
            case CragSkin.Mushroom:
                // The first row goes around the stem.
                var middle = crag.Points.Take(28).Aggregate(NVector3.Zero, (sum, p) => sum + p) / 28f;
                float close = new Random((int)shape.Seed + 9).NextSingle() + random.NextSingle() * 0.16f;
                return Look.Material("mushroom", ("cap", Color.FromHsv(close - MathF.Floor(close), 0.72f, 0.8f)), ("gleam", gleam), ("stands", new Vector2(middle.X, middle.Z)));
            default:
                return ground;
        }
    }

    /// <summary>Drawn like the ground, so grass grows on whatever of it is level.</summary>
    private static ArrayMesh Rock(Crag crag)
    {
        var sums = new Dictionary<NVector3, NVector3>();
        for (int i = 0; i < crag.Corners.Length; i += 3)
        {
            NVector3 a = crag.Points[crag.Corners[i]], b = crag.Points[crag.Corners[i + 1]], c = crag.Points[crag.Corners[i + 2]], facing = NVector3.Cross(a - c, a - b);
            foreach (var p in (ReadOnlySpan<NVector3>)[a, b, c])
                sums[p] = sums.GetValueOrDefault(p) + facing;
        }
        return Look.Mesh(crag.Points.Select(p => p.ToGodot()), crag.Points.Select(p => sums.GetValueOrDefault(p, NVector3.UnitY).ToGodot().Normalized()), crag.Corners, crag.Light.Select(l => new Color(l, l, l)));
    }

    private static MeshInstance3D Side(IslandShell.Shell shell, Material material) => new() { Mesh = Look.Mesh(shell.Points, shell.Normals, shell.Corners), MaterialOverride = material };
}
