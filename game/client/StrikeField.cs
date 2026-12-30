using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Lightning and glowing rocks: a ring on the ground where a rock is about to come down, and crackling air where lightning is, and what it looks and sounds like when it does.</summary>
public partial class StrikeField(ClientSession session, ChargeField effects, Atmosphere atmosphere) : Node3D
{
    private sealed record Coming(StrikeKind Kind, ushort Island, Vector3 Local, double Lands, Node3D Mark, float Reach, MeshInstance3D? Ring, Node3D? Rock)
    {
        /// <summary>Tiny lightning that jumps about on the ground where a large one is about to follow, and when it jumps next.</summary>
        public MeshInstance3D? Arcs { get; init; }
        public double Jumps { get; set; }
        /// <summary>Where that is now. An island moves on while it comes down.</summary>
        public Vector3 At { get; set; } = Local;
    }

    /// <summary>How long a rock can be seen falling, and where it comes from.</summary>
    private const float FallSeconds = 2.2f;
    private static readonly Vector3 From = new(-55f, 170f, -30f);
    private const float BoltSeconds = 0.28f, BoltHeight = 140f;

    private static readonly Lazy<AudioStreamWav> Hum = new(MakeHum);
    private static readonly Color Blue = new(0.65f, 0.82f, 1f), Orange = new(1f, 0.45f, 0.12f);

    private readonly List<Coming> _coming = [];
    private readonly List<(Node3D View, OmniLight3D Light, double Ends)> _bolts = [];
    /// <summary>Thunder comes later than the light.</summary>
    private readonly List<(double At, Vector3 Where, float Size)> _heard = [];
    private double _time, _nextFar;
    private float _flare;

    public StrikeField() : this(null!, null!, null!) { }

    /// <summary>How many the player was shown so far. For tests.</summary>
    public int Seen { get; private set; }
    public int Landed { get; private set; }
    /// <summary>Where the nearest one is about to come down. For tests.</summary>
    public (StrikeKind Kind, NVector3 At, double Lands)? Next => _coming.Count > 0 ? (_coming[0].Kind, _coming[0].At.ToShared(), _coming[0].Lands) : null;

    public override void _Ready() => session.Strike += OnStrike;
    public override void _ExitTree() => session.Strike -= OnStrike;

    private static StandardMaterial3D Bright(Color color) => new()
    {
        AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = color.A < 1f ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled, DisableFog = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    private void OnStrike(StrikeKind kind, ushort island, NVector3 at, uint lands)
    {
        Seen++;
        Show(kind, island, at, session.Data.Weather?.Strong is { } rules ? kind == StrikeKind.Rock ? rules.RockReach : rules.BoltReach : 3f, lands);
    }

    /// <summary>Lets one come down, from the weather or because someone called it.</summary>
    /// <param name="lands">At which tick.</param>
    public void Show(StrikeKind kind, ushort island, NVector3 at, float reach, double lands)
    {
        bool rock = kind == StrikeKind.Rock;
        var mark = new Node3D { Position = at.ToGodot() + new Vector3(0f, 0.12f, 0f) };
        MeshInstance3D? ring = null, arcs = null;
        if (rock)
            mark.AddChild(ring = new MeshInstance3D
        {
            Mesh = MakeRing(island, at, reach), MaterialOverride = Bright(Orange with { A = 0.85f }), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        if (rock)
            mark.AddChild(new OmniLight3D { Position = new Vector3(0f, 1f, 0f), LightColor = Orange, OmniRange = reach * 2.2f, LightEnergy = 2.5f });
        Node3D? stone = null;
        if (rock)
        {
            AddChild(stone = new Node3D { Position = at.ToGodot() + From, Visible = false });
            stone.AddChild(new MeshInstance3D { Mesh = Scenery.Props.Boulder(1), Scale = Vector3.One * 0.8f, MaterialOverride = Art.Arts.Shining("ground-lava", Colors.White, 3f, 1.6f) });
            stone.AddChild(new OmniLight3D { LightColor = Orange, OmniRange = 26f, LightEnergy = 5f });
            stone.AddChild(new CpuParticles3D
            {
                Amount = 60, Lifetime = 0.8, LocalCoords = false, Direction = Vector3.Up, Spread = 40f, InitialVelocityMin = 0.5f, InitialVelocityMax = 2f, Gravity = Vector3.Zero, ScaleAmountMin = 0.4f, ScaleAmountMax = 1.3f, Mesh = ChargeField.Smoke(0.6f),
            });
        }
        else
        {
            // Only a faint crackling, for whoever looks and listens
            mark.AddChild(arcs = new MeshInstance3D { MaterialOverride = Bright(new Color(0.80f, 0.90f, 1f, 0.6f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            mark.AddChild(new CpuParticles3D
            {
                Amount = 12, Lifetime = 0.45, Randomness = 1f, LifetimeRandomness = 0.6, EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = reach * 0.8f, Direction = Vector3.Up, Spread = 25f,
                InitialVelocityMin = 0.4f, InitialVelocityMax = 1.8f, Gravity = Vector3.Zero, Mesh = ChargeField.Glowing(0.016f, new Color(0.8f, 0.92f, 1f)),
            });
            mark.AddChild(new AudioStreamPlayer3D { Stream = Hum.Value, UnitSize = 4f, MaxDistance = 30f, Autoplay = true, Bus = Sounds.World });
        }
        AddChild(mark);
        _coming.Add(new Coming(kind, island, at.ToGodot(), lands, mark, reach, ring, stone) { Arcs = arcs });
    }

    /// <param name="tick">Now, on the server.</param>
    /// <param name="drawn">The moment that islands are drawn at.</param>
    /// <param name="open">How much of the light gets to the player.</param>
    public void Draw(double tick, double drawn, in SkyState weather, float delta, float open = 1f)
    {
        _time += delta;
        for (int i = _coming.Count - 1; i >= 0; i--)
        {
            var c = _coming[i];
            c.At = session.Frames.At(c.Island, drawn).ToWorld(c.Local.ToShared()).ToGodot();
            c.Mark.Position = c.At + new Vector3(0f, 0.12f, 0f);
            float left = (float)(c.Lands - tick) * SimConfig.TickDelta;
            if (left > 0f)
            {
                // Faster and faster until it lands
                if (c.Ring is { } ring)
                    ring.Transparency = 0.3f + 0.3f * Mathf.Sin(30f / (0.6f + left));
                if (c.Arcs is { } arcs && _time >= c.Jumps)
                {
                    // Most of the time there is nothing. It comes more often towards the end.
                    bool jumps = arcs.Mesh == null && GD.Randf() < 0.45f + 0.4f * Mathf.Clamp(1f - left / 2f, 0f, 1f);
                    arcs.Mesh = jumps ? MakeArcs(c.Reach) : null;
                    c.Jumps = _time + (jumps ? 0.04 + 0.05 * GD.Randf() : 0.03 + 0.10 * GD.Randf());
                }
                if (c.Rock is { } rock)
                {
                    rock.Visible = left < FallSeconds;
                    rock.Position = c.At + From * MathF.Max(0f, left / FallSeconds);
                }
                continue;
            }
            _coming.RemoveAt(i);
            c.Mark.QueueFree();
            c.Rock?.QueueFree();
            Landed++;
            // Someone who joins late, or comes back from a pause, need not see it.
            if (left > -1f)
                Land(c);
        }
        for (int i = _bolts.Count - 1; i >= 0; i--)
        {
            float left = (float)(_bolts[i].Ends - _time) / BoltSeconds;
            if (left > 0f)
            {
                _bolts[i].Light.LightEnergy = 14f * left;
                continue;
            }
            _bolts[i].View.QueueFree();
            _bolts.RemoveAt(i);
        }
        if ((weather.Bolts > 0.6f || weather.Fire > 0.4f) && _time > _nextFar && GetViewport().GetCamera3D() is { } camera)
        {
            // Some of it is too far away to matter, but shows what kind of weather it is.
            bool first = _nextFar == 0.0;
            _nextFar = _time + 6.0 + 10.0 * GD.Randf();
            float turn = GD.Randf() * Mathf.Tau;
            if (!first)
            {
                if (weather.Bolts > 0.6f)
                    _flare = MathF.Max(_flare, 0.35f);
                _heard.Add((_time + 1.0 + GD.Randf(), camera.GlobalPosition + new Vector3(Mathf.Cos(turn), 0.3f, Mathf.Sin(turn)) * 160f, 40f));
            }
        }
        for (int i = _heard.Count - 1; i >= 0; i--)
            if (_time >= _heard[i].At)
            {
                // Far away only the rumble is left of it.
                Sounds.At(GetViewport().GetCamera3D() is { } ears && ears.GlobalPosition.DistanceTo(_heard[i].Where) < 450f && _heard[i].Size > 50f ? "thunder" : "thunder-far", _heard[i].Where);
                _heard.RemoveAt(i);
            }
        _flare = Mathf.MoveToward(_flare, 0f, delta * 4f);
        atmosphere.Flare = _flare * open;
    }

    private void Land(Coming c)
    {
        Scenery.Ripples.Hit(c.At, c.Kind == StrikeKind.Rock ? 13f : 7f, c.Kind == StrikeKind.Rock ? 1.2f : 0.6f);
        if (c.Kind == StrikeKind.Rock)
        {
            effects.Flash(c.At + Vector3.Up, 20f, 10f);
            effects.Burst(c.At, 40, 1.2, 4f, 10f, -12f, ChargeField.Glowing(0.2f, new Color(1f, 0.5f, 0.15f)));
            effects.Burst(c.At, 30, 2.4, 0.6f, 3f, 0.6f, ChargeField.Smoke(0.5f));
            Sounds.At("blast", c.At, -4f, 0.85f);
            return;
        }
        float away = GetViewport().GetCamera3D() is { } camera ? camera.GlobalPosition.DistanceTo(c.At) : 0f;
        _flare = MathF.Max(_flare, Mathf.Clamp(1.1f - away / 500f, 0.2f, 1f));
        _heard.Add((_time + away / 340f, c.At + new Vector3(0f, 4f, 0f), 70f));
        var view = new Node3D { Position = c.At };
        var light = new OmniLight3D { Position = new Vector3(0f, 5f, 0f), LightColor = Blue, OmniRange = 60f, LightEnergy = 14f };
        view.AddChild(light);
        view.AddChild(new MeshInstance3D { Mesh = MakeBolt(), MaterialOverride = Bright(new Color(0.92f, 0.96f, 1f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        AddChild(view);
        _bolts.Add((view, light, _time + BoltSeconds));
        effects.Burst(c.At, 40, 0.6, 3f, 9f, -9f, ChargeField.Glowing(0.09f, new Color(0.8f, 0.92f, 1f)));
        effects.Burst(c.At, 16, 1.6, 0.5f, 2f, 0.6f, ChargeField.Smoke(0.3f));
    }

    /// <summary>A band that lies on the ground, also on a slope.</summary>
    private ArrayMesh MakeRing(ushort island, NVector3 at, float reach)
    {
        var shape = session.Frames.Get(island) is { } frame ? IslandShape.Of(frame.ShapeSeed, frame.Radius) : null;
        const int parts = 48;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.TriangleStrip);
        for (int i = 0; i <= parts; i++)
            foreach (float r in new[] { reach - 0.2f, reach })
            {
                (float sin, float cos) = Mathf.SinCos(i * Mathf.Tau / parts);
                float ground = shape?.GroundAt(at.X + cos * r, at.Z + sin * r) ?? session.Terrain?.HeightAt(at.X + cos * r, at.Z + sin * r) ?? at.Y;
                // On water it lies on the surface.
                st.AddVertex(new Vector3(cos * r, (float.IsNaN(ground) ? 0f : MathF.Max(ground - at.Y, (shape?.GroundAt(at.X, at.Z) ?? session.Terrain!.HeightAt(at.X, at.Z)) < at.Y - 0.05f ? 0f : -99f)) + 0.05f, sin * r));
            }
        return st.Commit();
    }

    /// <summary>One to three thin jagged lines that leap from one place on the ground to another close by.</summary>
    private static ArrayMesh MakeArcs(float reach)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int n = 1 + (int)(GD.Randf() * 2.4f); n > 0; n--)
        {
            Vector3 Spot() => Vector2.FromAngle(GD.Randf() * Mathf.Tau) * reach * 0.8f * MathF.Sqrt(GD.Randf()) is var p ? new Vector3(p.X, 0f, p.Y) : default;
            Vector3 from = Spot(), way = (Spot() - from).LimitLength(1.1f), at = from;
            const int parts = 7;
            float high = 0.12f + 0.3f * GD.Randf();
            for (int i = 1; i <= parts; i++)
            {
                float t = i / (float)parts;
                var next = from + way * t + new Vector3((GD.Randf() - 0.5f) * 0.13f, high * 4f * t * (1f - t) + (GD.Randf() - 0.5f) * 0.09f, (GD.Randf() - 0.5f) * 0.13f);
                foreach (var side in new[] { Vector3.Up, Vector3.Right, Vector3.Back })
                    foreach (var corner in new[] { at - side * 0.0045f, at + side * 0.0045f, next + side * 0.0045f, at - side * 0.0045f, next + side * 0.0045f, next - side * 0.0045f })
                        st.AddVertex(corner);
                at = next;
            }
        }
        return st.Commit();
    }

    /// <summary>A jagged line down from the clouds, with a few side branches.</summary>
    private static ArrayMesh MakeBolt()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Piece(Vector3 a, Vector3 b, float thick)
        {
            // Two crossed bands can be seen from every side.
            foreach (var side in new[] { Vector3.Right, Vector3.Back })
                foreach (var corner in new[] { a - side * thick, a + side * thick, b + side * thick, a - side * thick, b + side * thick, b - side * thick })
                    st.AddVertex(corner);
        }
        Vector3 at = Vector3.Zero;
        for (int i = 1; at.Y < BoltHeight; i++)
        {
            var next = new Vector3(at.X + (GD.Randf() - 0.5f) * 7f, at.Y + 5f + GD.Randf() * 6f, at.Z + (GD.Randf() - 0.5f) * 7f);
            Piece(at, next, 0.09f + i * 0.012f);
            if (i > 2 && GD.Randf() < 0.45f)
            {
                var branch = next;
                for (int k = 0; k < 3; k++)
                {
                    var end = branch + new Vector3((GD.Randf() - 0.5f) * 14f, -3f - GD.Randf() * 4f, (GD.Randf() - 0.5f) * 14f);
                    Piece(branch, end, 0.06f);
                    branch = end;
                }
            }
            at = next;
        }
        var mesh = st.Commit();
        mesh.CustomAabb = new Aabb(new Vector3(-60f, -5f, -60f), new Vector3(120f, BoltHeight + 20f, 120f));
        return mesh;
    }

    // --- Sounds ---------------------------------------------------------------------

    private static AudioStreamWav MakeHum()
    {
        var random = new Random(6);
        // Snaps that come in little bursts, over a hum that can hardly be heard
        float snap = 0f;
        return ChargeField.Sound(1.7f, true, t =>
        {
            bool busy = MathF.Sin(MathF.Tau * 3f * t / 1.7f * 2f) + MathF.Sin(MathF.Tau * 5f * t / 1.7f) > 0.2f;
            if (random.NextSingle() < (busy ? 0.0032f : 0.0004f))
                snap = 0.25f + 0.45f * random.NextSingle();
            snap *= 0.982f;
            return 0.02f * MathF.Sin(MathF.Tau * 100f * t) + snap * (random.NextSingle() - 0.5f) * 1.4f;
        });
    }
}
