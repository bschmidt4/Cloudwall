using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// What the powers of strange fruits look and sound like at the place where they happen: a ring on the ground as a warning, and then what comes.
/// Those that only change someone are part of <see cref="CharacterView"/>.
/// </summary>
/// <param name="who">How someone is drawn now, by their id.</param>
public partial class DeedField(ClientSession session, ChargeField effects, GodotCollision solid, StrikeField strikes, Func<uint, CharacterView?> who) : Node3D
{
    private sealed class Scene(DeedInfo info, Node3D view, double begins)
    {
        public readonly DeedInfo Info = info;
        public readonly Node3D View = view;
        /// <summary>When it happens, and when it is over.</summary>
        public readonly double Begins = begins, Ends = begins + info.Lasts;
        public Node3D? Ring;
        /// <summary>What only shows once it happens.</summary>
        public Node3D? Body;
        public bool Happened;
        public double NextPuff;
        /// <summary>How far above where it began a wave runs now.</summary>
        public float Rise;
    }

    private const double AfterGlow = 0.35;
    private readonly Dictionary<uint, Scene> _scenes = [];
    private double _time, _tick;

    public DeedField() : this(null!, null!, null!, null!, null!) { }

    /// <summary>How many there are to see now, and how many there were. For tests.</summary>
    public int Count => _scenes.Count;
    public int Seen { get; private set; }

    public override void _Ready()
    {
        session.DeedSeen += OnSeen;
        session.DeedOver += OnOver;
    }

    public override void _ExitTree()
    {
        session.DeedSeen -= OnSeen;
        session.DeedOver -= OnOver;
    }

    private static Color ColorOf(Deed deed) => Color.Color8((byte)(deed.Color >> 16), (byte)(deed.Color >> 8), (byte)deed.Color);

    internal static StandardMaterial3D Glass(Color color) => new()
    {
        AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    private Placed On(in DeedInfo info) => session.Frames.At(info.Frame, _tick);

    // --- News -----------------------------------------------------------------------------------

    private void OnSeen(DeedInfo info)
    {
        Seen++;
        OnOver(info.Id);
        if (!session.Frames.Has(info.Frame))
            return;
        if (info.Deed.Does is Spell.Thunder or Spell.Meteor)
        {
            strikes.Show(info.Deed.Does == Spell.Meteor ? StrikeKind.Rock : StrikeKind.Lightning, info.Frame, info.At, info.Reach, session.FrameNow + info.Warns * SimConfig.TickRate);
            return;
        }
        var view = new Node3D();
        AddChild(view);
        var scene = _scenes[info.Id] = new Scene(info, view, _time + info.Warns);
        var place = On(info).ToWorld(info.At);
        view.Position = place.ToGodot();
        var color = ColorOf(info.Deed);
        if (info.Warns > 0f || info.Deed.Does is Spell.Repel or Spell.Halt or Spell.Crush or Spell.Vortex or Spell.Sandstorm or Spell.Hail or Spell.Miasma or Spell.Moonwell or Spell.Recall or Spell.Icefield or Spell.Mire or Spell.Whirl)
            view.AddChild(scene.Ring = info.Deed.Shape == DeedShape.Line ? Ring(place, info, -info.Far) : Ring(place, info, 0f));
        scene.Body = BodyOf(info, place, color);
        if (scene.Body is { } body)
        {
            body.Visible = info.Warns <= 0f;
            view.AddChild(body);
        }
        if (info.Warns > 0f && !info.Stood)
            Sounds.At("charm-wakes", view.Position);
    }

    private void OnOver(uint id)
    {
        if (_scenes.Remove(id, out var scene))
            scene.View.QueueFree();
    }

    // --- What there is to see ---------------------------------------------------------------------

    /// <summary>How high the ground is there above where it all is.</summary>
    private float Ground(NVector3 place, float x, float z) =>
        solid.Ray(place + new NVector3(x, 2.5f, z), place + new NVector3(x, -3.5f, z), out var at) ? at.Y - place.Y : 0f;

    /// <summary>A band on the ground around the place, or around a strip ahead.</summary>
    private MeshInstance3D Ring(NVector3 place, in DeedInfo info, float along)
    {
        const int parts = 40;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.TriangleStrip);
        var turned = new Basis(Vector3.Up, On(info).FacingOut(info.Yaw));
        for (int i = 0; i <= parts; i++)
        {
            (float sin, float cos) = Mathf.SinCos(i * Mathf.Tau / parts);
            Vector3 Edge(float r) => along == 0f ? new Vector3(cos * r, 0f, sin * r) : turned * new Vector3(cos * r, 0f, (sin * 0.5f + 0.5f) * along);
            Vector3 outer = Edge(info.Reach);
            float ground = Ground(place, outer.X, outer.Z) + 0.08f;
            st.AddVertex(Edge(info.Reach - 0.22f) with { Y = ground });
            st.AddVertex(outer with { Y = ground });
        }
        return new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = Glass(ColorOf(info.Deed) with { A = 0.8f }), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>Something that covers the ground, also on a slope.</summary>
    private MeshInstance3D Patch(NVector3 place, float reach, Material skin)
    {
        const int parts = 22, rings = 3;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var at = new Vector3[rings + 1, parts + 1];
        for (int r = 0; r <= rings; r++)
            for (int i = 0; i <= parts; i++)
            {
                // Not a perfect circle
                float turn = i % parts * Mathf.Tau / parts, wide = reach * r / rings * (r < rings ? 1f : 0.92f + 0.08f * Mathf.Sin(turn * 5f));
                (float x, float z) = (Mathf.Cos(turn) * wide, Mathf.Sin(turn) * wide);
                at[r, i] = new Vector3(x, Ground(place, x, z) + 0.06f, z);
            }
        for (int r = 0; r < rings; r++)
            for (int i = 0; i < parts; i++)
                foreach (var corner in new[] { at[r, i], at[r + 1, i], at[r + 1, i + 1], at[r, i], at[r + 1, i + 1], at[r, i + 1] })
                {
                    st.SetNormal(Vector3.Up);
                    st.SetUV(new Vector2(corner.X, corner.Z) * 0.4f);
                    st.AddVertex(corner);
                }
        return new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = skin, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    private static StandardMaterial3D Painted(string picture, Color color, float rough = 1f) => new()
    {
        AlbedoTexture = Art.Arts.Picture(picture), AlbedoColor = color, Roughness = rough, Transparency = color.A < 1f ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    private static MeshInstance3D Dome(float reach, Color color) => new()
    {
        Mesh = new SphereMesh { Radius = reach, Height = reach * 2f, RadialSegments = 24, Rings = 10 }, MaterialOverride = Glass(color), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
    };

    private Node3D? BodyOf(DeedInfo info, NVector3 place, Color color)
    {
        float reach = info.Reach;
        var ahead = new Basis(Vector3.Up, On(info).FacingOut(info.Yaw));
        switch (info.Deed.Does)
        {
            case Spell.Icefield:
                return Patch(place, reach, Painted("water", new Color(0.85f, 1.15f, 1.3f, 0.75f), 0.08f));
            case Spell.Mire:
                return Patch(place, reach, Painted("ground-swamp", new Color(0.62f, 0.45f, 0.3f), 0.35f));
            case Spell.Moonwell:
                var well = new Node3D();
                well.AddChild(new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = reach * 0.7f, BottomRadius = reach, Height = 14f, RadialSegments = 20, Rings = 1, CapBottom = false, CapTop = false }, Position = new Vector3(0f, 7f, 0f),
                    MaterialOverride = Glass(color with { A = 0.13f }), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                well.AddChild(new OmniLight3D { Position = new Vector3(0f, 2.5f, 0f), LightColor = color, OmniRange = reach * 2f, LightEnergy = 2f });
                return well;
            case Spell.Repel or Spell.Halt or Spell.Crush:
                return Dome(reach, color with { A = 0.13f });
            case Spell.Vortex:
                var hole = new Node3D();
                hole.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.55f, Height = 1.1f, RadialSegments = 16, Rings = 8 }, Position = new Vector3(0f, 1f, 0f), MaterialOverride = Glass(new Color(0.05f, 0.02f, 0.1f)) });
                for (int i = 0; i < 3; i++)
                    hole.AddChild(new MeshInstance3D
                    {
                        Mesh = new TorusMesh { InnerRadius = 0.8f + i * reach * 0.22f, OuterRadius = 0.95f + i * reach * 0.23f, Rings = 24, RingSegments = 4 }, Position = new Vector3(0f, 1f - i * 0.2f, 0f), RotationDegrees = new Vector3(12f - i * 8f, 0f, 9f * i),
                        MaterialOverride = Glass(color with { A = 0.55f - i * 0.13f }), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                return hole;
            case Spell.Firering or Spell.Firewall:
            {
                var fire = new Node3D();
                bool wall = info.Deed.Does == Spell.Firewall;
                int flames = wall ? (int)(reach * 2f) + 1 : (int)(reach * 5f);
                for (int i = 0; i < flames; i++)
                {
                    Vector3 at = wall ? ahead * new Vector3(Mathf.Lerp(-reach, reach, i / (flames - 1f)), 0f, 0f) : new Vector3(Mathf.Cos(i * Mathf.Tau / flames), 0f, Mathf.Sin(i * Mathf.Tau / flames)) * reach;
                    var flame = Flames.Flame(wall ? 2.6f : 1.7f);
                    flame.Position = at with { Y = Ground(place, at.X, at.Z) - 0.05f };
                    fire.AddChild(flame);
                }
                fire.AddChild(new OmniLight3D { Position = new Vector3(0f, 1.4f, 0f), LightColor = Flames.Light, OmniRange = reach * 2.2f, LightEnergy = 2.5f });
                return fire;
            }
            case Spell.Flood:
                return new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 20, Rings = 8 }, Basis = ahead.Scaled(Vector3.One) * Basis.FromScale(new Vector3(reach, 1.9f, 1.1f)),
                    MaterialOverride = Painted("water", new Color(0.7f, 1.05f, 1.4f, 0.8f), 0.1f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
            case Spell.Tornado:
                var spins = new Node3D();
                for (int i = 0; i < 7; i++)
                    spins.AddChild(new MeshInstance3D
                    {
                        Mesh = new TorusMesh { InnerRadius = 0.35f + i * 0.28f, OuterRadius = 0.75f + i * 0.36f, Rings = 18, RingSegments = 5 }, Position = new Vector3(Mathf.Sin(i * 1.3f) * 0.2f, 0.3f + i * 0.85f, Mathf.Cos(i * 1.7f) * 0.2f),
                        MaterialOverride = Painted("smoke", new Color(0.95f, 0.98f, 1f, 0.55f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                return spins;
            case Spell.Spikes:
            {
                var spikes = new Node3D();
                var random = new Random((int)info.Id);
                for (float along = 1f; along < info.Far; along += 0.75f)
                    for (int side = -1; side <= 1; side++)
                    {
                        Vector3 at = ahead * new Vector3((side + random.NextSingle() * 0.6f - 0.3f) * reach * 0.6f, 0f, -along - random.NextSingle() * 0.4f);
                        float tall = 1f + random.NextSingle() * 0.9f;
                        spikes.AddChild(new MeshInstance3D
                        {
                            Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.22f, Height = tall, RadialSegments = 5, Rings = 1 }, Position = at with { Y = Ground(place, at.X, at.Z) + tall * 0.35f },
                            RotationDegrees = new Vector3(random.NextSingle() * 30f - 15f, random.NextSingle() * 90f, random.NextSingle() * 30f - 15f), MaterialOverride = Art.Arts.Stuff("rock-grey", new Color(1.2f, 1.15f, 1.05f), 0.5f),
                        });
                    }
                return spikes;
            }
            case Spell.Decoy when who(info.By) is { } model:
                // Whoever it is a likeness of is hard to see by now.
                return Likeness(info, model);
            case Spell.Recall:
                return new OmniLight3D { Position = new Vector3(0f, 0.6f, 0f), LightColor = color, OmniRange = 3f, LightEnergy = 1.5f };
        }
        return null;
    }

    private Node3D Likeness(in DeedInfo info, CharacterView model)
    {
        var guise = info.By == session.LocalId ? session.Guise : session.Entities.TryGetValue(info.By, out var them) ? them.Guise : session.Guise;
        var copy = new CharacterView(guise, model.Called, wait: true);
        if (info.By != session.LocalId && session.Entities.TryGetValue(info.By, out var other))
        {
            copy.Hold(other.Held, session.Data, other.Find);
            copy.Wear(other.Head, other.Dress, other.Arm, session.Data, other.Shield, other.Hat);
        }
        copy.Pose(On(info).FacingOut(info.Yaw), MoveFlags.Grounded, swings: false);
        return copy;
    }

    // --- Every frame ------------------------------------------------------------------------------

    /// <param name="now">The moment that islands are drawn at.</param>
    public void Draw(double now, double delta)
    {
        _time += delta;
        _tick = now;
        foreach (var (id, s) in _scenes.ToList())
        {
            if (!session.Frames.Has(s.Info.Frame) || _time > s.Ends + (s.Info.Deed.Does == Spell.Spikes ? 1.2 : AfterGlow))
            {
                OnOver(id);
                continue;
            }
            var on = On(s.Info);
            Vector3 at = on.ToWorld(s.Info.At).ToGodot();
            float yaw = on.FacingOut(s.Info.Yaw), passed = (float)(_time - s.Begins);
            if (s.Info.Deed.Shape is DeedShape.Cloak or DeedShape.Move && who(s.Info.By) is { Visible: true } them)
                at = them.Position;
            if (s.Info.Deed.Shape == DeedShape.Runner && s.Info.Lasts > 0f)
            {
                // The server says how long, and it goes at the same pace all the way. Waves someone comes across later began when they saw them.
                at += CannonRules.Way(yaw, 0f).ToGodot() * Mathf.Clamp(passed / s.Info.Lasts, 0f, 1f) * s.Info.Far;
                float ground = Ground(at.ToShared() + new NVector3(0f, s.Rise, 0f), 0f, 0f);
                s.Rise = Mathf.Lerp(s.Rise, s.Rise + ground, 1f - Mathf.Exp(-18f * (float)delta));
                at.Y += s.Rise;
            }
            s.View.Position = at;
            if (s.Ring is { } ring)
                ((GeometryInstance3D)ring).Transparency = passed < 0f ? 0.3f + 0.3f * Mathf.Sin(30f / (0.6f - passed)) : 0.35f + 0.15f * Mathf.Sin((float)_time * 6f);
            if (passed < 0f)
                continue;
            if (!s.Happened)
            {
                s.Happened = true;
                if (s.Body is { } body)
                    body.Visible = true;
                if (!s.Info.Stood)
                    Happen(s, at, yaw);
            }
            if (_time <= s.Ends)
                Go(s, at, yaw, passed, (float)delta);
        }
    }

    private static BoxMesh Chips => new() { Size = new Vector3(0.14f, 0.1f, 0.12f), Material = Art.Arts.Stuff("rock-grey", new Color(1.2f, 1.2f, 1.2f), 0.4f) };

    /// <summary>What there is to see and hear once, when it happens.</summary>
    private void Happen(Scene s, Vector3 at, float yaw)
    {
        var (deed, color, reach) = (s.Info.Deed, ColorOf(s.Info.Deed), s.Info.Reach);
        Vector3 chest = at + new Vector3(0f, 1.1f, 0f), way = CannonRules.Way(yaw, 0f).ToGodot();
        Sounds.At(deed.Does switch
        {
            Spell.Chain => "thunder", Spell.Frost or Spell.Freeze or Spell.Icefield or Spell.Hail => "spell-stone", Spell.Flood or Spell.Mire => "spell-water", Spell.Firering or Spell.Firewall or Spell.Flare => "spell-fire",
            Spell.Spikes or Spell.Shockwave or Spell.Slam or Spell.Ram => "spell-quake", Spell.Moonwell => "spell-heal", Spell.Vortex or Spell.Fling or Spell.Siphon or Spell.Sap or Spell.Crush => "spell-pull",
            Spell.Decoy or Spell.Recall => "spell-jump", _ => deed.Nature == Shared.Items.Nature.Mind ? "spell-light" : "spell-wind",
        }, chest);
        switch (deed.Shape)
        {
            case DeedShape.Around:
                effects.Burst(chest, 70, 0.6, reach * 1.2f, reach * 1.8f, 0f, ChargeField.Glowing(0.09f, color), Vector3.Up, 180f);
                if (deed.Does == Spell.Flare)
                    effects.Flash(chest, 40f, 24f);
                break;
            case DeedShape.Cone:
                Vector3 front = chest + way * 0.5f;
                if (deed.Does == Spell.Chain)
                {
                    foreach (var struck in Struck(at, way, reach))
                        Spark(front, struck);
                    effects.Flash(front, 14f, 8f);
                }
                else
                    effects.Burst(front, 46, 0.6, reach, reach * 1.7f, 0f, ChargeField.Smoke(0.14f), way, 34f);
                effects.Burst(front, 40, 0.55, reach, reach * 1.8f, 0f, ChargeField.Glowing(0.06f, color), way, 36f);
                break;
            case DeedShape.One:
                effects.Burst(chest, 34, 0.6, 1f, 4f, -1f, ChargeField.Glowing(0.07f, color), Vector3.Up, 180f);
                if (who(s.Info.By) is { } by)
                    Trail(by.Position + new Vector3(0f, 1.3f, 0f), chest, color, back: deed.Does is Spell.Siphon or Spell.Sap or Spell.Fling);
                break;
            case DeedShape.Aimed:
                effects.Burst(at, 60, 0.9, 3f, 9f, deed.Does == Spell.Drift ? 1f : -4f, ChargeField.Glowing(0.09f, color), Vector3.Up, deed.Does == Spell.Uplift ? 12f : 60f);
                effects.Burst(at, 30, 0.9, 3f, 9f, 0f, ChargeField.Smoke(0.25f), Vector3.Up, 20f);
                break;
            case DeedShape.Line:
                for (float along = 1f; along < s.Info.Far; along += 2f)
                    effects.Burst(at + way * along, 14, 0.8, 2f, 6f, -14f, Chips);
                break;
            case DeedShape.Move:
                effects.Burst(at + new Vector3(0f, 0.15f, 0f), 50, 0.7, 5f, 10f, 0f, ChargeField.Smoke(0.2f), Vector3.Up, 90f);
                if (deed.Does == Spell.Slam)
                {
                    effects.Burst(at + new Vector3(0f, 0.2f, 0f), 26, 0.9, 3f, 8f, -16f, Chips);
                    Ripples.Hit(at, reach * 1.6f, 0.8f);
                }
                break;
            default:
                effects.Burst(chest, 30, 0.7, 1f, 4f, 0f, ChargeField.Glowing(0.07f, color), Vector3.Up, 180f);
                break;
        }
    }

    /// <summary>What goes on for as long as it lasts.</summary>
    private void Go(Scene s, Vector3 at, float yaw, float passed, float delta)
    {
        var (deed, reach) = (s.Info.Deed, s.Info.Reach);
        // It grows out of the ground, and sinks back into it.
        float whole = s.Info.Lasts <= 0f ? 1f : Mathf.Clamp(Mathf.Min((s.Info.Stood ? 1f : passed * 5f), (float)(s.Ends - _time) * 3f), 0.02f, 1f);
        if (s.Body is { } body)
            switch (deed.Does)
            {
                case Spell.Vortex or Spell.Tornado:
                    body.RotateY(delta * 9f);
                    body.Scale = Vector3.One * whole;
                    break;
                case Spell.Firering or Spell.Firewall:
                    body.Scale = new Vector3(1f, whole, 1f);
                    break;
                case Spell.Spikes:
                    body.Scale = new Vector3(1f, Mathf.Clamp(passed * 14f, 0.02f, 1f), 1f);
                    break;
                case Spell.Repel or Spell.Halt or Spell.Crush:
                    body.Scale = Vector3.One * (whole * (1f + 0.015f * Mathf.Sin((float)_time * 9f)));
                    break;
            }
        if (_time < s.NextPuff)
            return;
        s.NextPuff = _time + 0.12;
        Vector3 Somewhere(float within) => at + new Vector3(Mathf.Cos(GD.Randf() * Mathf.Tau), 0f, Mathf.Sin(GD.Randf() * Mathf.Tau)) * (Mathf.Sqrt(GD.Randf()) * within);
        var color = ColorOf(deed);
        switch (deed.Does)
        {
            case Spell.Shockwave:
                effects.Burst(at, 16, 0.6, 2f, 7f, -14f, Chips, Vector3.Up, 35f);
                effects.Burst(at, 12, 0.7, 1f, 4f, 0f, ChargeField.Smoke(0.3f), Vector3.Up, 70f);
                break;
            case Spell.Flood:
                effects.Burst(at + new Vector3(0f, 1.2f, 0f), 16, 0.7, 2f, 6f, -12f, ChargeField.Glowing(0.07f, new Color(0.75f, 0.92f, 1f)), Vector3.Up, 70f);
                break;
            case Spell.Tornado:
                effects.Burst(at, 8, 0.8, 2f, 6f, 0f, ChargeField.Smoke(0.3f), Vector3.Up, 60f);
                break;
            case Spell.Hail:
                for (int i = 0; i < 4; i++)
                    effects.Burst(Somewhere(reach) + new Vector3(0f, 7f, 0f), 2, 0.55, 13f, 15f, 0f, ChargeField.Glowing(0.12f, new Color(0.86f, 0.95f, 1f)), Vector3.Down, 4f);
                break;
            case Spell.Miasma:
                effects.Burst(Somewhere(reach * 0.8f) + new Vector3(0f, 0.3f, 0f), 5, 1.4, 0.2f, 0.9f, 0.3f, Cloud(new Color(0.55f, 0.85f, 0.25f, 0.5f), 0.55f), Vector3.Up, 80f);
                break;
            case Spell.Sandstorm:
                for (int i = 0; i < 3; i++)
                {
                    Vector3 from = Somewhere(reach) + new Vector3(0f, 0.5f + GD.Randf() * 2.5f, 0f), away = from - at;
                    effects.Burst(from, 4, 0.9, 4f, 7f, 0f, Cloud(new Color(0.88f, 0.74f, 0.48f, 0.55f), 0.7f), new Vector3(-away.Z, 0f, away.X).Normalized(), 15f);
                }
                break;
            case Spell.Whirl:
                for (int i = 0; i < 3; i++)
                {
                    float turn = (float)_time * 9f + i * Mathf.Tau / 3f;
                    effects.Burst(at + new Vector3(Mathf.Cos(turn) * reach * 0.8f, 1f, Mathf.Sin(turn) * reach * 0.8f), 4, 0.4, 5f, 8f, 0f, ChargeField.Smoke(0.18f), new Vector3(-Mathf.Sin(turn), 0f, Mathf.Cos(turn)), 12f);
                }
                break;
            case Spell.Moonwell:
                effects.Burst(Somewhere(reach), 3, 1.6, 0.6f, 1.6f, 0.4f, ChargeField.Glowing(0.05f, color), Vector3.Up, 10f);
                break;
            case Spell.Crush:
                effects.Burst(Somewhere(reach) + new Vector3(0f, 3f, 0f), 4, 0.5, 5f, 7f, 0f, ChargeField.Glowing(0.05f, color), Vector3.Down, 5f);
                break;
            case Spell.Vortex:
                Vector3 edge = Somewhere(0.1f) + new Vector3(Mathf.Cos((float)_time * 5f), 0.12f, Mathf.Sin((float)_time * 5f)) * reach;
                effects.Burst(edge, 6, 0.6, reach * 1.3f, reach * 1.6f, 0f, ChargeField.Glowing(0.06f, color), (at + Vector3.Up - edge).Normalized(), 10f);
                break;
            case Spell.Icefield or Spell.Halt or Spell.Recall:
                effects.Burst(Somewhere(reach) + new Vector3(0f, 0.1f, 0f), 2, 1.0, 0.2f, 0.8f, 0.2f, ChargeField.Glowing(0.04f, color), Vector3.Up, 40f);
                break;
            case Spell.Ram:
                effects.Burst(at + new Vector3(0f, 0.6f, 0f), 10, 0.4, 1f, 3f, 0f, ChargeField.Smoke(0.2f));
                break;
        }
    }

    private static QuadMesh Cloud(Color color, float wide)
    {
        var puff = ChargeField.Smoke(wide);
        ((StandardMaterial3D)puff.Material).AlbedoColor = color;
        return puff;
    }

    /// <summary>Everyone and every animal that lightning would jump to.</summary>
    private IEnumerable<Vector3> Struck(Vector3 at, Vector3 way, float reach)
    {
        bool any = false;
        foreach (uint id in session.Entities.Keys)
            if (who(id) is { Visible: true } other && (other.Position - at) is var to && to.Length() < reach && to.Length() > 0.5f && to.Normalized().Dot(way) > SpellKind.GustCos)
            {
                any = true;
                yield return other.Position + new Vector3(0f, 1.1f, 0f);
            }
        if (!any)
            for (int i = -1; i <= 1; i++)
                yield return at + way.Rotated(Vector3.Up, i * 0.4f) * reach * 0.7f + new Vector3(0f, 0.4f, 0f);
    }

    /// <summary>A jagged line of light that is gone at once.</summary>
    private void Spark(Vector3 from, Vector3 to)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 last = from, way = to - from;
        for (int i = 1; i <= 8; i++)
        {
            Vector3 next = from + way * (i / 8f) + (i < 8 ? new Vector3(GD.Randf() - 0.5f, GD.Randf() - 0.5f, GD.Randf() - 0.5f) * 0.8f : Vector3.Zero);
            foreach (var side in new[] { Vector3.Up * 0.04f, way.Cross(Vector3.Up).Normalized() * 0.04f })
                foreach (var corner in new[] { last - side, last + side, next + side, last - side, next + side, next - side })
                    st.AddVertex(corner);
            last = next;
        }
        var spark = new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = Glass(new Color(0.85f, 0.94f, 1f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(spark);
        var ends = new Godot.Timer { WaitTime = 0.18, OneShot = true, Autostart = true };
        ends.Timeout += spark.QueueFree;
        spark.AddChild(ends);
    }

    /// <summary>Sparks along the way between two, so that everyone sees who does it to whom.</summary>
    private void Trail(Vector3 from, Vector3 to, Color color, bool back)
    {
        Vector3 way = (to - from) * (back ? -1f : 1f);
        if (way.Length() < 0.5f)
            return;
        for (int i = 1; i <= 6; i++)
            effects.Burst(from.Lerp(to, i / 7f), 4, 0.5, 2f, 5f, 0f, ChargeField.Glowing(0.05f, color), way.Normalized(), 14f);
    }
}
