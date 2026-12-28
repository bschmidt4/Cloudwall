using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What figureheads do, as it looks and sounds, and the prompt with which whoever steers wakes theirs.</summary>
public partial class FigureField(ClientSession session, ChargeField effects, ShipField ships, StrikeField strikes, Action<string> say) : Node3D
{
    private sealed class Acting(ushort ship, double ends)
    {
        public readonly ushort Ship = ship;
        public double Ends = ends;
        public readonly List<Node3D> Parts = [];
    }

    private const double FadeSeconds = 5;
    /// <summary>Those aboard still see through their own.</summary>
    private static readonly QuadMesh ThinFog = Soft(8f, new Color(0.86f, 0.91f, 0.97f, 0.1f));
    private static readonly QuadMesh Fog = Soft(9f, new Color(0.86f, 0.91f, 0.97f, 0.6f)), Breeze = Soft(1.3f, new Color(1f, 1f, 1f, 0.45f)), Flame = Soft(2.6f, new Color(1f, 0.46f, 0.1f, 0.9f), glows: true);
    private static readonly Mesh Spark = ChargeField.Glowing(0.09f, new Color(0.65f, 1f, 0.7f)), Ember = ChargeField.Glowing(0.07f, new Color(1f, 0.75f, 0.3f));

    private readonly List<Acting> _acting = [];
    /// <summary>When each one can wake again, whichever ship it hangs on, as far as anyone told.</summary>
    private readonly Dictionary<Find, double> _rests = [];
    private readonly List<(MeshInstance3D Ring, StandardMaterial3D Look, float Far, double From)> _rings = [];
    private double _time, _tick;

    public FigureField() : this(null!, null!, null!, null!, null!) { }

    /// <summary>What a click does at the helm.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>How many were seen waking. For tests.</summary>
    public int Seen { get; private set; }

    public override void _Ready() => session.FigureWoke += OnWoke;
    public override void _ExitTree() => session.FigureWoke -= OnWoke;

    private static QuadMesh Soft(float size, Color color, bool glows = false) => new()
    {
        Size = new Vector2(size, size),
        Material = new StandardMaterial3D
        {
            AlbedoColor = color, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, VertexColorUseAsAlbedo = true,
            // Or those that are not there yet can be seen, all black.
            BillboardKeepScale = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BlendMode = glows ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            AlbedoTexture = new GradientTexture2D
            {
                Width = 32, Height = 32, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
                Gradient = new Gradient { Offsets = [0f, 0.4f, 1f], Colors = [Colors.White, new Color(1f, 1f, 1f, 0.55f), new Color(1f, 1f, 1f, 0f)] },
            },
        },
    };

    private (Piece Piece, Building Hull)? FigureOf(ushort ship) => session.Frames.Ship(ship)?.Hull?.Buildings.Values.FirstOrDefault() is { } hull
        && hull.Pieces.FirstOrDefault(p => p.Shape == PieceShape.Figurehead) is { } piece ? (piece, hull) : null;

    /// <summary>Wakes the one of the ship that the player steers. Returns whether there is one.</summary>
    public bool Click()
    {
        if (session.Predicted is not { Burden: Burden.Helm } me || FigureOf(me.Frame) is not var (piece, _) || piece.Kind.Item.Part is not { Wakes: true })
            return false;
        // If it still rests, the answer says for how long.
        session.WakeFigure();
        return true;
    }

    private void Aim()
    {
        Prompt = "";
        if (session.Predicted is not { Burden: Burden.Helm } me || FigureOf(me.Frame) is not var (piece, _) || piece.Kind.Item is not { Part: { Wakes: true } part } kind)
            return;
        string name = kind.Find.Grade >= FindGrade.Relic ? kind.Name : $"the {kind.Find.Shape.Name}";
        double left = _rests.GetValueOrDefault(kind.Find) - _time;
        Prompt = left > 0.0 ? $"{char.ToUpperInvariant(name[0])}{name[1..]} rests for {Math.Ceiling(left):0} seconds" : $"Click: wake {name}, which {part.Tells}";
    }

    private void OnWoke(FigureInfo info)
    {
        if (FigureOf(info.Ship) is var (woken, _))
            _rests[woken.Kind.Find] = _time + info.Rest;
        if (info is { Seconds: <= 0f, Rest: <= 0f })
            say("No other ship is near enough");
        if (info.Seconds <= 0f || session.Frames.Ship(info.Ship) is not { } ship || ships.Of(info.Ship) is not { } root || FigureOf(info.Ship) is not var (piece, hull))
            return;
        Seen++;
        // A ship only does one thing at a time.
        foreach (var old in _acting.Where(a => a.Ship == info.Ship))
            old.Ends = Math.Min(old.Ends, _time);
        var acting = new Acting(info.Ship, _time + info.Seconds);
        _acting.Add(acting);
        // As seen from its deck
        var (least, most) = ship.Box;
        Vector3 low = least.ToGodot(), high = most.ToGodot(), middle = (low + high) / 2f, half = (high - low) / 2f, head = hull.MiddleOf(piece).ToGodot() + new Vector3(0f, 0.35f, -0.4f);
        var color = Blades.ColorOf(piece.Kind.Find.Of.Color);
        void Put(Node3D part)
        {
            root.AddChild(part);
            acting.Parts.Add(part);
        }
        Vector3 On(Vector3 at) => root.ToGlobal(at);
        CpuParticles3D Stream(Vector3 at, int amount, double seconds, Mesh mesh, Vector3 way, float spread, float slow, float fast, float pull = 0f) => new()
        {
            Position = at, Amount = amount, Lifetime = seconds, Mesh = mesh, Direction = way, Spread = spread, InitialVelocityMin = slow, InitialVelocityMax = fast, Gravity = new Vector3(0f, pull, 0f),
            ScaleAmountMin = 0.6f, ScaleAmountMax = 1.4f, LocalCoords = false, ColorRamp = new Gradient { Offsets = [0f, 0.15f, 0.7f, 1f], Colors = [new Color(1f, 1f, 1f, 0f), Colors.White, Colors.White, new Color(1f, 1f, 1f, 0f)] },
        };
        // Its eyes light up, whatever it does.
        Put(new OmniLight3D { Position = head, LightColor = color, OmniRange = 9f, LightEnergy = 3f });
        effects.Burst(On(head), 24, 0.8, 1f, 4f, 0f, Ember);
        switch (info.Deed)
        {
            case ShipDeed.Cloak:
                // As large as the ship, and some of it stays behind while that flies on
                bool own = session.Predicted.Frame == info.Ship;
                var fog = Stream(middle, own ? 130 : 220, 3.5, own ? ThinFog : Fog, Vector3.Up, 180f, 0.2f, 1f);
                // Around it rather than in it
                (fog.EmissionShape, fog.EmissionPoints) = (CpuParticles3D.EmissionShapeEnum.Points, [.. Enumerable.Range(0, 240).Select(_ =>
                    new Vector3(Random.Shared.NextSingle() - 0.5f, Random.Shared.NextSingle() - 0.5f, Random.Shared.NextSingle() - 0.5f).Normalized() * (half * 1.25f + Vector3.One * 2.5f))]);
                Put(fog);
                Sounds.At("spell-wind", On(middle), 12f, 0.55f);
                break;
            case ShipDeed.Lunge:
                var wind = Stream(middle + new Vector3(0f, 0f, -half.Z - 2f), 70, 0.9, Breeze, Vector3.Back, 6f, 18f, 32f);
                (wind.EmissionShape, wind.EmissionBoxExtents) = (CpuParticles3D.EmissionShapeEnum.Box, new Vector3(half.X + 1.5f, half.Y, 2f));
                Put(wind);
                Sounds.At("engine-kick", On(head), 16f, 0.6f);
                Sounds.At("spell-wind", On(middle), 12f, 0.8f);
                break;
            case ShipDeed.Breath:
                var fire = Stream(head + new Vector3(0f, 0f, -0.8f), 120, 0.75, Flame, new Vector3(0f, 0.08f, -1f), 11f, 16f, 26f);
                Put(fire);
                Put(new OmniLight3D { Position = head + new Vector3(0f, 0f, -5f), LightColor = new Color(1f, 0.5f, 0.18f), OmniRange = 18f, LightEnergy = 5f });
                Sounds.At("spell-fire", On(head), 18f, 0.5f);
                break;
            case ShipDeed.Shout:
                Ring(root, head, color, ReachOf(info));
                Ring(root, head, Colors.White, ReachOf(info) * 0.7f);
                Sounds.At("bear-warns", On(head), 26f, 0.5f);
                Sounds.At("chief-warns", On(head), 26f, 0.42f);
                break;
            case ShipDeed.Ward:
                var skin = Scenery.Look.Material("dome", ("picture", Arts.Picture("water")));
                Put(new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 36, Rings = 18 }, MaterialOverride = skin, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Position = middle, Scale = half * 1.35f + Vector3.One * 1.5f,
                });
                Sounds.At("ward-rises", On(middle), 16f, 0.7f);
                break;
            case ShipDeed.Mend:
                foreach (var part in hull.Pieces.Where((_, i) => i % 3 == 0).Take(40))
                    effects.Burst(On(hull.MiddleOf(part).ToGodot()), 9, 1.7, 0.4f, 1.6f, 1.2f, Spark, Vector3.Up, 50f, fades: true);
                Sounds.At("spell-heal", On(middle), 14f, 0.7f);
                Sounds.At("hammer", On(middle), 8f);
                break;
            case ShipDeed.Thunder:
                strikes.Show(StrikeKind.Lightning, 0, info.At, 4f, _tick);
                effects.Burst(info.At.ToGodot(), 60, 1.1, 4f, 14f, -9f, ChargeField.Glowing(0.1f, new Color(0.75f, 0.9f, 1f)));
                Sounds.At("thunder", info.At.ToGodot(), 30f);
                break;
            case ShipDeed.Leap:
                var gust = Stream(new Vector3(middle.X, low.Y, middle.Z), 80, 1.2, Breeze, Vector3.Down, 35f, 8f, 16f);
                (gust.EmissionShape, gust.EmissionBoxExtents) = (CpuParticles3D.EmissionShapeEnum.Box, new Vector3(half.X, 0.4f, half.Z));
                Put(gust);
                Sounds.At("spell-leap", On(middle), 16f, 0.6f);
                break;
        }
    }

    private static float ReachOf(in FigureInfo info) => new PartKind(Deed: info.Deed, Might: info.Might).Reach;

    /// <summary>A ring that runs outward around the head, as far as its shout can be felt.</summary>
    private void Ring(Node3D from, Vector3 at, Color color, float far)
    {
        var look = new StandardMaterial3D { AlbedoColor = color with { A = 0.6f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        var ring = new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.93f, OuterRadius = 1f, Rings = 48, RingSegments = 5 }, MaterialOverride = look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(ring);
        ring.GlobalPosition = from.ToGlobal(at);
        _rings.Add((ring, look, far, _time));
    }

    /// <param name="tick">The server's tick for which ships are drawn.</param>
    public void Draw(double tick, double delta)
    {
        const float runs = 1.1f;
        (_time, _tick) = (_time + delta, tick);
        Aim();
        for (int i = _rings.Count - 1; i >= 0; i--)
        {
            var (ring, look, far, from) = _rings[i];
            float t = (float)(_time - from) / runs;
            if (t >= 1f)
            {
                ring.QueueFree();
                _rings.RemoveAt(i);
                continue;
            }
            ring.Scale = Vector3.One * Mathf.Lerp(1f, far, 1f - (1f - t) * (1f - t));
            look.AlbedoColor = look.AlbedoColor with { A = 0.6f * (1f - t) };
        }
        for (int i = _acting.Count - 1; i >= 0; i--)
        {
            var it = _acting[i];
            if (it.Parts.TrueForAll(p => !IsInstanceValid(p)))
            {
                // The ship is gone, and all of it with that.
                _acting.RemoveAt(i);
                continue;
            }
            if (_time < it.Ends)
                continue;
            foreach (var part in it.Parts.Where(IsInstanceValid))
                if (part is CpuParticles3D stream)
                    stream.Emitting = false;
                else
                    part.Visible = false;
            if (_time < it.Ends + FadeSeconds)
                continue;
            foreach (var part in it.Parts.Where(IsInstanceValid))
                part.QueueFree();
            _acting.RemoveAt(i);
        }
    }
}
