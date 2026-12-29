using System;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// A chest somewhere in the world, or what serves as one; see <see cref="ChestMaker"/>. It stands open once it is empty. It isn't solid; the ruin sees to
/// that. While someone opens it, light pours out of it, stronger the better its best thing is. A strange fruit rises out of it and stays in the air above.
/// </summary>
public partial class ChestModel : Node3D
{
    /// <summary>How much of its height is below the lid, as in art/bake.json.</summary>
    private const float Seam = 0.7f, Open = 1.7f;
    private static readonly Vector3 Size = IslandShape.ChestSize.ToGodot() with { Y = IslandShape.ChestSize.Y * 1.12f };
    /// <summary>How far above the ground a fruit hangs in the end.</summary>
    public static readonly float FruitHigh = ChestShow.Middle + 0.8f;

    /// <summary>All of it that rocks, which is everything but the fruit above it.</summary>
    private readonly Node3D _body = new();
    private readonly ChestParts _made;
    /// <summary>Its opening, and what shines out of it. It is turned toward the front if that is where it opens.</summary>
    private readonly Node3D _mouth;
    private readonly bool _opens;
    private readonly ChestLight _light;
    private readonly Node3D? _fruit;
    private readonly Color _color;
    private OmniLight3D? _lamp;
    private Node3D? _rays;
    private StandardMaterial3D? _ray, _pool;
    private CpuParticles3D? _dust;
    private bool _burst;
    private readonly List<Flying> _things = [];
    /// <summary>Turned toward whoever opens it.</summary>
    private readonly Node3D _fan = new();
    private float _ends = ChestShow.Seconds(ChestShow.Takes(0));

    public ChestModel() : this(CacheState.Full) { }

    /// <param name="fruit">What hangs above it, or will once it has opened.</param>
    /// <param name="look">Null for the one that all of them were at first.</param>
    public ChestModel(CacheState state, ChestLight light = ChestLight.Plain, Node3D? fruit = null, Color? glow = null, ChestLook? look = null)
    {
        (_opens, _light) = (state == CacheState.Opening, light);
        _color = fruit != null && glow is { } own ? own.Lerp(Colors.White, 0.25f)
            : light switch { ChestLight.Wonder => new Color(1f, 0.5f, 0.92f), ChestLight.Relic => new Color(1f, 0.76f, 0.22f), ChestLight.Good => new Color(0.5f, 0.88f, 1f), _ => new Color(1f, 0.9f, 0.66f) };
        AddChild(_body);
        AddChild(_fan);
        _made = look is { Shape: not ChestShape.Old } known ? ChestMaker.Make(known) : First();
        _body.AddChild(_made.Body);
        _body.AddChild(_mouth = new Node3D { Position = _made.Mouth, Rotation = new Vector3(_made.Lean, 0f, 0f) });
        _made.Open(state is CacheState.Empty or CacheState.Offers ? 1f : 0f);
        if (fruit != null)
        {
            AddChild(_fruit = fruit);
            fruit.Scale = Vector3.One;
            fruit.AddChild(Glows.Light(_color, 3f, 0.6f));
        }
        if (_opens)
            Kindle();
        if (state != CacheState.Guarded)
            return;
        // Chains all around, and a lock
        var iron = Arts.Stuff("iron", new Color(1.2f, 1.2f, 1.3f), 0.5f);
        void Box(Vector3 of, Vector3 at, Material material) => AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = of }, Position = at, MaterialOverride = material });
        var size = _made.Size;
        Box(new Vector3(size.X + 0.08f, 0.07f, size.Z + 0.09f), new Vector3(0, size.Y * 0.45f, 0), iron);
        Box(new Vector3(0.08f, size.Y + 0.07f, size.Z + 0.1f), new Vector3(0, size.Y / 2f, 0), iron);
        Box(new Vector3(0.24f, 0.26f, 0.1f), new Vector3(0, size.Y * 0.45f, size.Z / 2f + 0.08f), Arts.Stuff("iron", new Color(2.6f, 0.5f, 0.45f), 0.5f));
    }

    /// <summary>The one that all of them were at first.</summary>
    private static ChestParts First()
    {
        float high = Size.Y * Seam;
        var body = new Node3D();
        body.AddChild(Arts.Fit("chest-ruin-base", Size with { Y = high }, 180));
        body.AddChild(new MeshInstance3D { Mesh = Handmade.Box(Size.X * 0.92f, 0.02f, Size.Z * 0.86f), MaterialOverride = Arts.Stuff("canvas", new Color(0.09f, 0.05f, 0.06f)), Position = new Vector3(0, high - 0.03f, 0) });
        var lid = new Node3D();
        body.AddChild(lid);
        var top = Arts.Fit("chest-ruin-lid", Size with { Y = Size.Y - high }, 180);
        top.Position += new Vector3(0, 0, Size.Z / 2f);
        lid.AddChild(top);
        return new ChestParts
        {
            Body = body, Movers = [new(lid, share => new Transform3D(new Basis(Vector3.Right, -Open * share), new Vector3(0, high, -Size.Z / 2f)))],
            Mouth = new Vector3(0, high, 0), Room = new Vector2(Size.X * 0.9f, Size.Z * 0.84f), Lean = 0f, Size = Size, Grips = (new Vector3(Size.X * 0.24f, 0.03f, Size.Z + 0.02f), new Vector3(-Size.X * 0.24f, 0.03f, Size.Z + 0.02f)),
        };
    }

    /// <summary>Where whoever opens it has their hands. They face it, so their left is its right.</summary>
    public (Vector3 Left, Vector3 Right) Grips
    {
        get
        {
            var by = _made.Movers.Count > 0 ? _made.Movers[0].Node : _made.Body;
            return (by.ToGlobal(_made.Grips.Left), by.ToGlobal(_made.Grips.Right));
        }
    }

    private static StandardMaterial3D Shine(Color color) => new()
    {
        AlbedoColor = color with { A = 0f }, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, VertexColorUseAsAlbedo = true,
    };

    private void Kindle()
    {
        _lamp = Glows.Light(_color, 4f + 1.5f * (int)_light, 0f);
        _lamp.Position = new Vector3(0, 0.35f, 0.1f);
        _mouth.AddChild(_lamp);
        (_ray, _pool) = (Shine(_color), Shine(_color.Lerp(Colors.White, 0.4f)));
        _pool.VertexColorUseAsAlbedo = false;
        var room = _made.Room;
        _mouth.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = room }, Rotation = new Vector3(-Mathf.Pi / 2f, 0, 0), MaterialOverride = _pool, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // Flat beams that fan out and fade toward their ends, as games of that time drew light
        _rays = new Node3D { Scale = new Vector3(1f, 0.001f, 1f) };
        _mouth.AddChild(_rays);
        int beams = 7 + 3 * (int)_light;
        float tall = 1.1f + 0.45f * (int)_light;
        var dice = new Dice((uint)(beams * 7919));
        for (int i = 0; i < beams; i++)
        {
            float along = (i + 0.5f) / beams * 2f - 1f, wide = dice.Between(0.05f, 0.13f), long1 = tall * dice.Between(0.65f, 1f);
            var foot = new Vector3(along * room.X * 0.44f, 0f, dice.Between(-0.36f, 0.36f) * room.Y);
            var way = new Vector3(along * 0.55f, 1f, dice.Between(-0.15f, 0.4f)).Normalized();
            var tool = new SurfaceTool();
            tool.Begin(Mesh.PrimitiveType.Triangles);
            // Two crossed, so that it is never seen from its edge
            foreach (var across in new[] { Vector3.Right, Vector3.Back })
            {
                Vector3 a = foot - across * wide * 0.5f, b = foot + across * wide * 0.5f, c = foot + way * long1 + across * wide * 1.6f, d = foot + way * long1 - across * wide * 1.6f;
                foreach (var (at, shown) in new[] { (a, 0.5f), (b, 0.5f), (c, 0f), (a, 0.5f), (c, 0f), (d, 0f) })
                {
                    tool.SetColor(new Color(1f, 1f, 1f, shown));
                    tool.AddVertex(at);
                }
            }
            _rays.AddChild(new MeshInstance3D { Mesh = tool.Commit(), MaterialOverride = _ray, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        _dust = new CpuParticles3D
        {
            Emitting = false, Amount = 24 + 22 * (int)_light, Lifetime = 1.1, Direction = Vector3.Up, Spread = 28f, InitialVelocityMin = 0.6f, InitialVelocityMax = 2f, Gravity = new Vector3(0, -0.5f, 0),
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(room.X * 0.44f, 0.02f, room.Y * 0.42f), ScaleAmountMin = 0.4f, ScaleAmountMax = 1.3f, Mesh = Spark(_color),
        };
        _mouth.AddChild(_dust);
    }

    /// <summary>Small four-cornered sparks.</summary>
    internal static Mesh Spark(Color color, float size = 0.03f) => new SphereMesh
    {
        Radius = size / 2f, Height = size * 1.4f, RadialSegments = 4, Rings = 1, Material = new StandardMaterial3D { AlbedoColor = color.Lerp(Colors.White, 0.45f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
    };

    /// <summary>Something that flies out: its picture as in the inventory, and the thing itself, which falls in the end.</summary>
    /// <param name="Large">How wide the picture is in meters.</param>
    private sealed record Flying(ItemPlate Plate, Node3D Real, Vector3 At, float Since, float Large, CpuParticles3D Trail);

    /// <summary>Hands it what will fly out, in that order. Where each thing hangs is in <see cref="ChestShow"/>.</summary>
    public void Fill(IReadOnlyList<(ItemPlate Plate, Node3D Real, Color Color)> things, float wide, float turn = 0f)
    {
        _fan.Rotation = new Vector3(0f, turn, 0f);
        _ends = ChestShow.Seconds(ChestShow.Takes(things.Count));
        for (int i = 0; i < things.Count; i++)
        {
            var (plate, real, color) = things[i];
            var trail = new CpuParticles3D
            {
                Amount = 26, Lifetime = 0.6, Emitting = false, LocalCoords = false, Direction = Vector3.Up, Spread = 180f, InitialVelocityMin = 0.1f, InitialVelocityMax = 0.5f, Gravity = new Vector3(0f, -1f, 0f),
                ScaleAmountMin = 0.4f, ScaleAmountMax = 1.1f, Mesh = Spark(color),
            };
            (plate.Visible, real.Visible) = (false, false);
            foreach (var part in new Node3D[] { plate, real, trail })
                _fan.AddChild(part);
            // The best is the largest. Many of them are smaller, as they are closer together.
            float large = i == things.Count - 1 ? 0.66f : things.Count > 7 ? 0.4f : 0.5f;
            _things.Add(new Flying(plate, real, ChestShow.PlaceOf(i, things.Count, _fruit != null, wide).ToGodot(), ChestShow.Seconds(ChestShow.FliesAt(i, things.Count)), large, trail));
        }
    }

    /// <summary>
    /// Shows what flies out or hangs in the air. Shortly before the end each picture is flipped over like a card and is the thing itself, just as large and
    /// turned just as what then falls. News of the fall comes a little early.
    /// </summary>
    private void Hang(float t)
    {
        const float early = 0.22f, flips = 0.24f;
        var shown = new Basis(ChestShow.Shown.ToGodot());
        float left = _ends - t, calm = Mathf.Clamp((left - early - flips) / 0.3f, 0f, 1f), flip = Mathf.Clamp(1f - (left - early) / flips, 0f, 1f);
        for (int i = 0; i < _things.Count; i++)
        {
            var it = _things[i];
            float k = Mathf.Clamp((t - it.Since) / ChestShow.Seconds(ChestShow.Rises), 0f, 1f), back = k - 1f;
            (it.Plate.Visible, it.Real.Visible) = (k > 0f && flip < 0.5f, flip >= 0.5f);
            it.Trail.Emitting = k is > 0f and < 1f;
            if (k <= 0f)
                continue;
            // A little too far, and back
            float flown = 1f + 2.3f * back * back * back + 1.3f * back * back;
            var place = (_made.Mouth - Vector3.Up * 0.1f).Lerp(it.At, flown) + Vector3.Up * 0.035f * k * calm * Mathf.Sin(t * 2.4f + i * 1.3f);
            // It turns around twice on its way, and sways a little while it hangs there.
            it.Plate.Face(place, 0.28f * calm * Mathf.Sin(t * 2.1f + i * 0.9f) - 2f * Mathf.Tau * back * back + flip * Mathf.Pi, it.Large * Mathf.Lerp(0.3f, 1f, Mathf.Min(1f, k * 1.6f)));
            it.Real.Transform = new Transform3D(new Basis(Vector3.Up, (flip - 1f) * Mathf.Pi) * shown, place);
            it.Trail.Position = place;
        }
    }

    /// <summary>It rattles from side to side while the lid sticks, tips back as the lid is thrown open, and jumps as the best thing leaves.</summary>
    private void Rock(float t, float lifts, float last)
    {
        static float Swings(float since, float fast, float dies) => since <= 0f ? 0f : Mathf.Exp(-dies * since) * Mathf.Sin(since * fast);
        float rattles = Mathf.Clamp(t / 0.12f, 0f, 1f) * Mathf.Clamp((lifts + 0.12f - t) / 0.12f, 0f, 1f);
        float side = 0.045f * rattles * Mathf.Sin(t * 27f) + 0.055f * Swings(t - last, 17f, 5.5f);
        float back = -0.085f * Swings(t - lifts - 0.12f, 13f, 4.5f);
        // On whichever edge is down, so that it never sinks into the ground
        _body.Rotation = new Vector3(back, 0f, side);
        _body.Position = new Vector3(0f, Mathf.Sin(Mathf.Abs(side)) * _made.Size.X / 2f + Mathf.Sin(Mathf.Abs(back)) * _made.Size.Z / 2f, 0f);
    }

    /// <summary>Shows it as it is at a moment.</summary>
    /// <param name="age">For how many seconds it has been opening.</param>
    /// <param name="clock">In seconds, for what moves up and down for good.</param>
    public void Show(double age, double clock)
    {
        float t = (float)age, lifts = ChestShow.Seconds(ChestShow.Lifts), last = ChestShow.Seconds(ChestShow.Last), ends = _ends;
        if (_opens)
        {
            // It sticks, gives way, swings too far and comes back.
            float k = Mathf.Clamp((t - lifts) / 0.42f, 0f, 1f), back = k - 1f;
            float swing = k <= 0f ? 0.035f * Mathf.Max(0f, Mathf.Sin(t * 55f)) * Mathf.Clamp(t / 0.1f, 0f, 1f) : 1f + 2.4f * back * back * back + 1.4f * back * back;
            _made.Open(swing);
            Rock(t, lifts, last);
            float shines = Mathf.SmoothStep(lifts, lifts + 0.35f, t) * (1f - Mathf.SmoothStep(ends - 0.6f, ends, t));
            // Brighter for a moment as each thing leaves, most of all with the last
            float flares = 1f + 0.9f * Mathf.Exp(-9f * Mathf.Abs(t - last)) + 0.08f * Mathf.Sin(t * 31f);
            // Once all of it hangs there, the light steps back, or pale things could not be made out.
            shines *= 1f - 0.65f * Mathf.SmoothStep(last + 0.1f, last + 0.6f, t);
            _lamp!.LightEnergy = (1.1f + 0.5f * (int)_light) * shines * flares;
            _ray!.AlbedoColor = _color with { A = Mathf.Min(1f, (0.55f + 0.15f * (int)_light) * shines * flares) };
            _pool!.AlbedoColor = _pool.AlbedoColor with { A = 0.5f * shines };
            _rays!.Scale = new Vector3(1f, Mathf.Max(0.001f, shines * (0.9f + 0.1f * flares)), 1f);
            _rays.Rotation = new Vector3(0f, 0.12f * Mathf.Sin(t * 2.6f), 0f);
            if (!_burst && t > lifts)
                (_burst, _dust!.Emitting) = (true, true);
            if (_burst && t > last + 0.2f)
                _dust!.Emitting = false;
            Hang(t);
        }
        if (_fruit == null)
            return;
        float risen = _opens ? Mathf.Clamp((t - last + 0.25f) / 0.75f, 0f, 1f) : 1f;
        float up = 1f - (1f - risen) * (1f - risen) * (1f - risen);
        _fruit.Visible = risen > 0f;
        _fruit.Position = (_made.Mouth - Vector3.Up * 0.15f).Lerp(new Vector3(0f, FruitHigh, 0f), up) + Vector3.Up * 0.05f * up * (float)Math.Sin(clock * 1.7);
        _fruit.Rotation = new Vector3(0f, (float)(clock * 0.8 % Math.Tau) + 7f * (1f - up), 0f);
    }
}
