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

/// <summary>Lightning and glowing rocks: the mark on the ground where one is about to come down, and what it looks and sounds like when it does.</summary>
public partial class StrikeField(ClientSession session, ChargeField effects, Atmosphere atmosphere) : Node3D
{
    private sealed record Coming(StrikeKind Kind, ushort Island, Vector3 Local, double Lands, Node3D Mark, MeshInstance3D Ring, Node3D? Rock)
    {
        /// <summary>Where that is now. An island moves on while it comes down.</summary>
        public Vector3 At { get; set; } = Local;
    }

    /// <summary>How long a rock can be seen falling, and where it comes from.</summary>
    private const float FallSeconds = 2.2f;
    private static readonly Vector3 From = new(-55f, 170f, -30f);
    private const float BoltSeconds = 0.28f, BoltHeight = 140f;

    private static readonly Lazy<AudioStreamWav> Thunder = new(MakeThunder), Thud = new(ChargeField.MakeBoom), Hum = new(MakeHum);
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
        bool rock = kind == StrikeKind.Rock;
        var color = rock ? Orange : Blue;
        float reach = session.Data.Weather?.Strong is { } rules ? rock ? rules.RockReach : rules.BoltReach : 3f;
        var mark = new Node3D { Position = at.ToGodot() + new Vector3(0f, 0.12f, 0f) };
        var ring = new MeshInstance3D
        {
            Mesh = MakeRing(island, at, reach), MaterialOverride = Bright(color with { A = 0.85f }), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        mark.AddChild(ring);
        mark.AddChild(new OmniLight3D { Position = new Vector3(0f, 1f, 0f), LightColor = color, OmniRange = reach * 2.2f, LightEnergy = 2.5f });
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
            // Sparks climb out of the ground where it is about to strike.
            mark.AddChild(new CpuParticles3D
            {
                Amount = 50, Lifetime = 0.5, EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = reach * 0.8f, Direction = Vector3.Up, Spread = 25f,
                InitialVelocityMin = 2f, InitialVelocityMax = 5f, Gravity = Vector3.Zero, Mesh = ChargeField.Glowing(0.05f, new Color(0.8f, 0.92f, 1f)),
            });
            mark.AddChild(new AudioStreamPlayer3D { Stream = Hum.Value, UnitSize = 6f, MaxDistance = 40f, Autoplay = true });
        }
        AddChild(mark);
        _coming.Add(new Coming(kind, island, at.ToGodot(), lands, mark, ring, stone));
    }

    /// <param name="tick">Now, on the server.</param>
    /// <param name="open">How much of the light gets to the player.</param>
    public void Draw(double tick, in SkyState weather, float delta, float open = 1f)
    {
        _time += delta;
        for (int i = _coming.Count - 1; i >= 0; i--)
        {
            var c = _coming[i];
            c.At = session.Frames.At(c.Island, tick).ToWorld(c.Local.ToShared()).ToGodot();
            c.Mark.Position = c.At + new Vector3(0f, 0.12f, 0f);
            float left = (float)(c.Lands - tick) * SimConfig.TickDelta;
            if (left > 0f)
            {
                // Faster and faster until it lands
                c.Ring.Transparency = 0.3f + 0.3f * Mathf.Sin(30f / (0.6f + left));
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
                effects.Play(Thunder.Value, _heard[i].Where, _heard[i].Size, 900f);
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
            effects.Play(Thud.Value, c.At, 40f, 300f);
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

    // --- Sounds, until there are real ones ------------------------------------------------------

    private static AudioStreamWav MakeThunder()
    {
        var random = new Random(5);
        float low = 0f, lower = 0f;
        return ChargeField.Sound(4.5f, false, t =>
        {
            float noise = random.NextSingle() * 2f - 1f;
            low += (noise - low) * (0.02f + 0.5f * MathF.Exp(-t * 12f));
            lower += (low - lower) * 0.12f;
            // It rolls: several claps after each other.
            float roll = 0.55f + 0.45f * MathF.Sin(t * 5.1f + MathF.Sin(t * 2.3f) * 2f);
            return low * 1.6f * MathF.Exp(-t * 5f) + lower * 5f * roll * MathF.Exp(-t * 0.9f);
        });
    }

    private static AudioStreamWav MakeHum()
    {
        var random = new Random(6);
        return ChargeField.Sound(1f, true, t => 0.18f * MathF.Sin(MathF.Tau * 100f * t) * (0.6f + 0.4f * MathF.Sin(MathF.Tau * 7f * t)) + (random.NextSingle() < 0.01f ? 0.5f * (random.NextSingle() - 0.5f) : 0f));
    }
}
