using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Charges of fire powder: where the one in hand would go, those that burn, and what it looks and sounds like when one goes off.</summary>
public partial class ChargeField(ClientSession session, GodotCollision solid) : Node3D
{
    /// <summary>From the eyes. The server allows a little more.</summary>
    private const float Reach = 4f;

    private sealed record Burning(Node3D View, OmniLight3D Spark, double Ends);

    private readonly Dictionary<uint, Burning> _burning = [];
    private readonly List<(OmniLight3D Light, double Since, float Energy)> _flashes = [];
    private readonly MeshInstance3D _ghost = new()
    {
        Visible = false, Mesh = Keg(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.35f, 0.9f, 0.45f, 0.45f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true,
        },
    };
    private static readonly Lazy<AudioStreamWav> Fuse = new(MakeFuse), Boom = new(MakeBoom);
    private NVector3? _at;
    private double _time;

    public ChargeField() : this(null!, null!) { }

    public string Prompt { get; private set; } = "";
    /// <summary>How many burn that the player can see.</summary>
    public int Count => _burning.Count;

    public override void _Ready()
    {
        AddChild(_ghost);
        // Only shown, for pictures
        if (session == null)
            return;
        session.ChargeSet += OnSet;
        session.Blast += OnBlast;
    }

    public override void _ExitTree()
    {
        if (session == null)
            return;
        session.ChargeSet -= OnSet;
        session.Blast -= OnBlast;
    }

    private static CylinderMesh Keg() => new() { TopRadius = 0.16f, BottomRadius = 0.16f, Height = 0.4f, RadialSegments = 12 };

    /// <summary>Works out where the charge in hand would go. Call once per frame.</summary>
    /// <param name="skip">How far from the camera to begin, which is where the player's head is.</param>
    public void Aim(Camera3D camera, float skip, in MoveState me)
    {
        (Prompt, _at, _ghost.Visible) = ("", null, false);
        if (session.InHand is not { Blast: { } blast } charge || me.Frame != 0 || me.Swimming || me.Climbing || me.Burden != Burden.None || me.Down > 0)
            return;
        NVector3 look = (-camera.Basis.Z).ToShared(), from = camera.Position.ToShared() + look * skip, eyes = me.Position + new NVector3(0f, Drinking.EyeHeight, 0f);
        NVector3 to = eyes + look * 2.5f;
        // A little in front of what they look at, or it would be inside of it.
        if (solid.Ray(from, from + look * Reach, out var hit))
            to = hit - look * 0.3f;
        if (NVector3.Distance(to, eyes) > Reach)
            to = eyes + NVector3.Normalize(to - eyes) * Reach;
        if (!solid.Ray(to, to - new NVector3(0f, 6f, 0f), out var ground))
            return;
        if (solid.WaterAt(ground, out _) > ground.Y || session.Objects.Values.Any(o => NVector3.DistanceSquared(o.Latest.Position, ground) < 100f && o.Form.Holds(o.Latest, ground))
            || session.Data.Combat is { } combat && session.Terrain?.Land.Starts.Any(s => new Vector2(s.X - ground.X, s.Z - ground.Z).Length() < combat.Peace + blast.HurtReach) == true)
        {
            Prompt = BuildView.Why(BuildProblem.NotHere);
            return;
        }
        _at = to;
        _ghost.Visible = true;
        _ghost.Position = ground.ToGodot() + new Vector3(0f, 0.2f, 0f);
        Prompt = $"Click: set the {charge.Name.ToLowerInvariant()} here and light it. It goes off after {blast.Seconds:0.#} seconds";
    }

    /// <summary>Sets down and lights the charge in hand. Returns whether they hold one.</summary>
    public bool Click()
    {
        if (session.InHand?.Blast == null || session.Predicted.Burden != Burden.None)
            return false;
        if (_at is { } at)
            session.SetCharge(session.Hand, at);
        return true;
    }

    private void OnSet(uint id, NVector3 at, float seconds)
    {
        var view = new Node3D { Position = at.ToGodot() };
        view.AddChild(Arts.Model("keg", scale: 0.85f));
        var spark = new OmniLight3D { Position = new Vector3(0f, 0.55f, 0f), LightColor = new Color(1f, 0.75f, 0.35f), OmniRange = 3.5f };
        view.AddChild(spark);
        view.AddChild(new CpuParticles3D
        {
            Position = new Vector3(0f, 0.45f, 0f), Amount = 24, Lifetime = 0.35, Direction = Vector3.Up, Spread = 60f, InitialVelocityMin = 1f, InitialVelocityMax = 2.5f,
            Gravity = new Vector3(0f, -6f, 0f), Mesh = Glowing(0.025f, new Color(1f, 0.8f, 0.4f)),
        });
        var hiss = new AudioStreamPlayer3D { Stream = Fuse.Value, UnitSize = 4f, MaxDistance = 40f, Autoplay = true };
        view.AddChild(hiss);
        AddChild(view);
        if (_burning.Remove(id, out var old))
            old.View.QueueFree();
        _burning[id] = new Burning(view, spark, _time + seconds);
    }

    internal static BoxMesh Glowing(float size, Color color) => new()
    {
        Size = Vector3.One * size, Material = new StandardMaterial3D { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
    };

    private void OnBlast(uint id, NVector3 at)
    {
        if (_burning.Remove(id, out var burning))
            burning.View.QueueFree();
        var place = at.ToGodot();
        Flash(place + new Vector3(0f, 0.8f, 0f), 22f, 12f);
        Scenery.Ripples.Hit(place, 13f, 1.6f, deep: 4f);
        Burst(place, 60, 0.5, 4f, 9f, -4f, Flames(1.1f));
        Burst(place, 50, 1.6, 4f, 12f, -14f, new BoxMesh { Size = new Vector3(0.16f, 0.08f, 0.12f), Material = Arts.Stuff("planks", new Color(0.6f, 0.5f, 0.4f), 0.3f) });
        Burst(place, 40, 2.6, 0.6f, 3f, 0.8f, Smoke(0.45f));
        Play(Boom.Value, place, 60f, 400f);
    }

    /// <summary>Painted puffs, each always seen from its front.</summary>
    internal static QuadMesh Smoke(float radius) => new()
    {
        Size = Vector2.One * radius * 2.4f, Material = Sprite("smoke", new Color(1f, 0.97f, 0.93f, 0.55f), BaseMaterial3D.ShadingModeEnum.PerPixel),
    };

    internal static QuadMesh Flames(float tall) => new() { Size = new Vector2(tall * 0.5f, tall), Material = Sprite("flame", new Color(1.5f, 1.35f, 1.2f), BaseMaterial3D.ShadingModeEnum.Unshaded) };

    private static StandardMaterial3D Sprite(string picture, Color color, BaseMaterial3D.ShadingModeEnum shading) => new()
    {
        AlbedoTexture = Arts.Picture(picture), AlbedoColor = color, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = shading,
        BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, BillboardKeepScale = true, VertexColorUseAsAlbedo = true,
    };

    /// <summary>A light that fades within half a second.</summary>
    internal void Flash(Vector3 at, float range, float energy)
    {
        var light = new OmniLight3D { Position = at, LightColor = new Color(1f, 0.7f, 0.35f), OmniRange = range, LightEnergy = energy };
        AddChild(light);
        _flashes.Add((light, _time, energy));
    }

    internal void Play(AudioStream sound, Vector3 at, float size, float heard)
    {
        var player = new AudioStreamPlayer3D { Stream = sound, Position = at, UnitSize = size, MaxDistance = heard, VolumeDb = 6f };
        AddChild(player);
        player.Finished += player.QueueFree;
        player.Play();
    }

    private static readonly Gradient Fading = new() { Offsets = [0f, 0.4f, 1f], Colors = [Colors.White, Colors.White, new Color(1f, 1f, 1f, 0f)] };

    internal void Burst(Vector3 at, int count, double seconds, float slow, float fast, float pull, Mesh mesh, Vector3? way = null, float spread = 85f, bool fades = false)
    {
        var burst = new CpuParticles3D
        {
            Position = at, OneShot = true, Emitting = true, Explosiveness = 1f, Amount = count, Lifetime = seconds, Direction = way ?? Vector3.Up, Spread = spread,
            InitialVelocityMin = slow, InitialVelocityMax = fast, Gravity = new Vector3(0f, pull, 0f), ScaleAmountMin = 0.4f, ScaleAmountMax = 1.4f, Mesh = mesh,
        };
        if (fades)
            burst.ColorRamp = Fading;
        AddChild(burst);
        burst.Finished += burst.QueueFree;
    }

    public override void _Process(double delta)
    {
        _time += delta;
        // The news that one went off never comes to someone who has gone far away.
        foreach (var (id, burning) in _burning.ToList())
            if (_time > burning.Ends + 3)
            {
                burning.View.QueueFree();
                _burning.Remove(id);
            }
            else
            {
                burning.Spark.LightEnergy = 1.5f + GD.Randf();
            }
        for (int i = _flashes.Count - 1; i >= 0; i--)
        {
            float left = 1f - (float)(_time - _flashes[i].Since) / 0.5f;
            if (left > 0f)
            {
                _flashes[i].Light.LightEnergy = _flashes[i].Energy * left * left;
                continue;
            }
            _flashes[i].Light.QueueFree();
            _flashes.RemoveAt(i);
        }
    }

    // --- Sounds, until there are real ones ------------------------------------------------------

    internal static AudioStreamWav Sound(float seconds, bool loops, Func<float, float> at)
    {
        const int rate = 22050;
        int length = (int)(rate * seconds);
        var data = new byte[length * 2];
        for (int i = 0; i < length; i++)
        {
            short s = (short)(Math.Clamp(at(i / (float)rate), -1f, 1f) * 32000f);
            (data[i * 2], data[i * 2 + 1]) = ((byte)s, (byte)(s >> 8));
        }
        return new AudioStreamWav
        {
            Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, LoopMode = loops ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled, LoopEnd = length,
        };
    }

    private static AudioStreamWav MakeFuse()
    {
        var random = new Random(1);
        float last = 0f;
        return Sound(1f, true, _ =>
        {
            float noise = random.NextSingle() * 2f - 1f, high = noise - last;
            last = noise;
            return high * 0.22f;
        });
    }

    internal static AudioStreamWav MakeBoom()
    {
        var random = new Random(2);
        float low = 0f;
        return Sound(2.5f, false, t =>
        {
            // Noise that gets duller as it fades, over a falling thump.
            low += (random.NextSingle() * 2f - 1f - low) * (0.03f + 0.4f * MathF.Exp(-t * 9f));
            return low * 2.2f * MathF.Exp(-t * 2.2f) + 0.8f * MathF.Sin(MathF.Tau * (32f * t + 6f * (1f - MathF.Exp(-t * 8f)))) * MathF.Exp(-t * 4f);
        });
    }
}
