using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Rockets: they stand and hiss, go up with a tail of sparks, and burst into stars that light up everything below. The bang comes as late as sound
/// takes from there.
/// </summary>
public partial class RocketField(ClientSession session, GodotCollision solid, Func<double> clock) : Node3D
{
    private const float SoundSpeed = 340f, Shines = 1.1f;
    /// <summary>More than these at once are only heard, or a ship full of them would stop the picture.</summary>
    private const int MostAlive = 24;

    private sealed class Flight
    {
        public required Rocket How;
        public required Color Color;
        public required Node3D View;
        public required ushort Frame;
        public required NVector3 At;
        public required double Up;
        public CpuParticles3D? Tail;
        public Vector3? From;
    }

    private readonly List<Flight> _flights = [];
    private readonly List<(OmniLight3D Light, double Since)> _lights = [];
    private readonly List<(double At, Vector3 Where, bool Crackles)> _bangs = [];
    private readonly List<(double Since, Vector3 Where, Color Color, uint Seed)> _later = [];
    private static readonly Lazy<AudioStreamWav> Rises = new(MakeRise), Crackling = new(MakeCrackle);
    private double _time;

    public RocketField() : this(null!, null!, null!) { }

    /// <summary>How many burst since the start, for checks.</summary>
    public int Burst { get; private set; }

    public string Prompt => CanLight ? "Click: light the rocket" : "";

    private bool CanLight => session.InHand is { Rocket: true } && session.Predicted is { Burden: Burden.None, Swimming: false, Climbing: false, Down: 0, Grounded: true };

    public override void _Ready()
    {
        if (session != null)
            session.RocketLit += OnLit;
    }

    public override void _ExitTree()
    {
        if (session != null)
            session.RocketLit -= OnLit;
    }

    /// <summary>Lights the one in hand. Returns whether they hold one.</summary>
    public bool Click()
    {
        if (session.InHand is not { Rocket: true })
            return false;
        if (CanLight)
            session.LightRocket(session.Hand);
        return true;
    }

    private void OnLit(ushort item, ushort frame, NVector3 at, float seconds, Rocket how)
    {
        if (_flights.Count >= MostAlive)
            return;
        var kind = session.Data.Items[item];
        // On the ground as it is drawn here
        if (frame == 0 && solid.Ray(at + new NVector3(0f, 1f, 0f), at - new NVector3(0f, 1.2f, 0f), out var ground))
            at = ground;
        Light(kind, frame, at, seconds, how);
    }

    /// <summary>Lets one burn that nobody else may know of.</summary>
    public void Light(ItemKind kind, ushort frame, NVector3 at, float seconds, Rocket how)
    {
        var view = new Node3D();
        var model = Arts.Model(kind.Id);
        // Its tip up, with the stick in the ground
        (model.RotationDegrees, model.Position) = (new Vector3(90, 0, 0), new Vector3(0, 0.3f, 0));
        view.AddChild(model);
        var tail = new CpuParticles3D
        {
            Position = new Vector3(0f, 0.44f, 0f), Amount = 20, Lifetime = 0.4, Direction = Vector3.Down, Spread = 50f, InitialVelocityMin = 0.6f, InitialVelocityMax = 1.8f, Gravity = new Vector3(0f, -5f, 0f),
            Mesh = Star(0.03f), Color = new Color(1f, 0.8f, 0.4f), LocalCoords = false,
        };
        view.AddChild(tail);
        view.AddChild(new OmniLight3D { Position = new Vector3(0f, 0.35f, 0f), LightColor = new Color(1f, 0.75f, 0.4f), OmniRange = 4f, LightEnergy = 1.6f });
        AddChild(view);
        var flight = new Flight { How = how, Color = Color.FromHtml(kind.Color.ToString("x6")), View = view, Frame = frame, At = at, Up = _time + seconds, Tail = tail };
        _flights.Add(flight);
        Place(flight);
        Sounds.At("fire-lights", view.Position, -4f, 1.3f);
    }

    /// <summary>If what it stood on is gone, it goes on from where it was last.</summary>
    private Vector3 Stands(Flight f) => session != null && !session.Frames.Has(f.Frame) ? f.View.Position : (session == null ? f.At : session.Frames.At(f.Frame, session.FrameTick(clock())).ToWorld(f.At)).ToGodot();

    /// <summary>Puts it where it is now. Returns whether it is still on its way.</summary>
    private bool Place(Flight f)
    {
        if (_time < f.Up)
        {
            f.View.Position = Stands(f);
            return true;
        }
        if (f.From is not { } from)
        {
            f.From = from = Stands(f);
            Sounds.Made(Rises.Value, from + new Vector3(0f, 12f, 0f), 14f, 260f);
            // From here on sparks and smoke stay where it was.
            (f.Tail!.Amount, f.Tail.Lifetime, f.Tail.Spread, f.Tail.InitialVelocityMin, f.Tail.InitialVelocityMax, f.Tail.Gravity) = (260, 1.0, 18f, 1f, 7f, new Vector3(0f, -5f, 0f));
            f.Tail.Mesh = Star(0.05f);
        }
        float part = (float)(_time - f.Up) / (Rocket.FlightTicks * Cloudwall.Shared.SimConfig.TickDelta);
        if (part >= 1f)
            return false;
        var top = f.How.Top.ToGodot();
        f.View.Position = from + top * Rocket.Way(part);
        // It points where it flies, and trembles a little.
        f.View.Rotation = new Vector3(Mathf.Atan2(top.Z, top.Y) + 0.03f * Mathf.Sin((float)_time * 41f), 0f, -Mathf.Atan2(top.X, top.Y) + 0.03f * Mathf.Sin((float)_time * 53f));
        return true;
    }

    public override void _Process(double delta)
    {
        _time += delta;
        for (int i = _flights.Count - 1; i >= 0; i--)
            if (!Place(_flights[i]))
            {
                var f = _flights[i];
                _flights.RemoveAt(i);
                Open(f.From!.Value + f.How.Top.ToGodot(), f.Color, f.How);
                // Its last sparks go on falling.
                f.Tail!.Emitting = false;
                foreach (var child in f.View.GetChildren())
                    if (child != f.Tail)
                        child.QueueFree();
                var ends = new Godot.Timer { WaitTime = 1.2, OneShot = true, Autostart = true };
                ends.Timeout += f.View.QueueFree;
                f.View.AddChild(ends);
            }
        for (int i = _lights.Count - 1; i >= 0; i--)
        {
            float left = 1f - (float)(_time - _lights[i].Since) / Shines;
            if (left > 0f)
            {
                _lights[i].Light.LightEnergy = 9f * left * left;
                continue;
            }
            _lights[i].Light.QueueFree();
            _lights.RemoveAt(i);
        }
        for (int i = _bangs.Count - 1; i >= 0; i--)
            if (_time >= _bangs[i].At)
            {
                var (_, where, crackles) = _bangs[i];
                _bangs.RemoveAt(i);
                if (Sounds.Of("blast") is { } bang)
                    Sounds.Made(bang.Next(), where, 45f, 1500f);
                if (crackles)
                    Sounds.Made(Crackling.Value, where, 30f, 700f);
            }
        for (int i = _later.Count - 1; i >= 0; i--)
            if (_time >= _later[i].Since)
            {
                var (_, where, color, seed) = _later[i];
                _later.RemoveAt(i);
                var dice = new Random((int)(seed & 0x7FFFFFFF));
                for (int k = 0; k < 9; k++)
                    Stars(where + new Vector3(dice.NextSingle() - 0.5f, dice.NextSingle() - 0.6f, dice.NextSingle() - 0.5f) * 34f, 14, 0.5, 5f, 9f, -3f, color, 0.4f);
            }
    }

    private void Open(Vector3 at, Color color, Rocket how)
    {
        Burst++;
        var pale = color.Lerp(Colors.White, 0.55f);
        var light = new OmniLight3D { Position = at, LightColor = color.Lerp(Colors.White, 0.25f), OmniRange = 150f, LightEnergy = 9f, OmniAttenuation = 0.7f };
        AddChild(light);
        _lights.Add((light, _time));
        Stars(at, 10, 0.25, 0f, 2f, 0f, Colors.White, 3.2f);
        switch (how.Burst)
        {
            case RocketBurst.Ball:
                Trails(at, 110, 2.2, 27f, 30f, -3.6f, color, 0.95f);
                Stars(at, 60, 1.7, 9f, 16f, -2.6f, pale, 0.7f);
                break;
            case RocketBurst.Ring:
                Trails(at, 70, 2.1, 29f, 30f, -3f, color, 1f, how.Top.ToGodot().Normalized());
                Stars(at, 60, 1.7, 5f, 13f, -2.4f, pale, 0.7f);
                break;
            case RocketBurst.Willow:
                // Long branches of sparks that hang down for a while
                Trails(at, 70, 3.8, 17f, 21f, -5f, new Color(1f, 0.72f, 0.3f), 0.6f, damped: 3.4f, tails: 7);
                Stars(at, 60, 3.2, 14f, 20f, -4.6f, color, 0.8f, damped: 3.4f);
                break;
            case RocketBurst.Double:
                Trails(at, 90, 2.3, 30f, 32f, -3f, color, 0.95f);
                Stars(at, 90, 1.9, 13f, 14.5f, -2.6f, new Color(1f, 0.97f, 0.85f), 0.75f);
                break;
            default:
                Trails(at, 90, 1.6, 23f, 28f, -3f, color, 0.8f);
                _later.Add((_time + 0.9, at, pale, how.Seed));
                break;
        }
        float far = (GetViewport().GetCamera3D()?.GlobalPosition ?? at).DistanceTo(at);
        _bangs.Add((_time + far / SoundSpeed, at, how.Burst == RocketBurst.Crackle));
    }

    /// <summary>Stars with tails. The tails are the same stars once more, as the same seed throws them the same way, only a little slower and smaller.</summary>
    private void Trails(Vector3 at, int count, double seconds, float slow, float fast, float pull, Color color, float size, Vector3? flat = null, float damped = 5f, int tails = 5)
    {
        uint seed = GD.Randi();
        for (int i = 0; i <= tails; i++)
        {
            float back = 1f - 0.045f * i;
            Stars(at, count, seconds * (1f - 0.05f * i), slow * back, fast * back, pull, color.Darkened(0.07f * i), size * (1f - 0.11f * i), flat, damped * back, seed);
        }
    }

    /// <summary>Glowing points that fly apart, get slower in the air, sink and go out.</summary>
    /// <param name="flat">For a ring: what it goes around.</param>
    private void Stars(Vector3 at, int count, double seconds, float slow, float fast, float pull, Color color, float size, Vector3? flat = null, float damped = 5f, uint? seed = null)
    {
        var stars = new CpuParticles3D
        {
            Position = at, OneShot = true, Emitting = true, Explosiveness = 1f, Amount = count, Lifetime = seconds, LifetimeRandomness = 0.25, Direction = Vector3.Up, Spread = 180f,
            InitialVelocityMin = slow, InitialVelocityMax = fast, DampingMin = damped, DampingMax = damped * 1.2f, Gravity = new Vector3(0f, pull, 0f), ScaleAmountMin = 0.7f, ScaleAmountMax = 1.2f,
            Mesh = Star(size), Color = color, ColorRamp = Fading, ScaleAmountCurve = Shrinks, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(-Vector3.One * 45f, Vector3.One * 90f),
        };
        if (seed is { } same)
            (stars.UseFixedSeed, stars.Seed) = (true, same);
        if (flat is { } around)
        {
            // Tilted, so that it is seen as a ring from below as well
            stars.Flatness = 1f;
            stars.Direction = Vector3.Right;
            stars.Basis = new Basis(new Quaternion(Vector3.Up, (around + new Vector3(0.5f, 0f, 0.35f)).Normalized()));
        }
        AddChild(stars);
        stars.Finished += stars.QueueFree;
    }

    private static readonly Gradient Fading = new() { Offsets = [0f, 0.08f, 0.6f, 1f], Colors = [Colors.White, Colors.White, new Color(1f, 1f, 1f, 0.95f), new Color(1f, 1f, 1f, 0f)] };
    private static readonly Curve Shrinks = MakeShrinks();

    private static Curve MakeShrinks()
    {
        var curve = new Curve();
        curve.AddPoint(new Vector2(0f, 1f));
        curve.AddPoint(new Vector2(0.6f, 0.85f));
        curve.AddPoint(new Vector2(1f, 0.25f));
        return curve;
    }

    private static readonly Lazy<Texture2D> Dot = new(MakeDot);

    /// <summary>Bright in the middle and soft around it.</summary>
    private static Texture2D MakeDot() => new GradientTexture2D
    {
        Width = 32, Height = 32, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
        Gradient = new Gradient { Offsets = [0f, 0.28f, 0.5f, 1f], Colors = [Colors.White, new Color(1f, 1f, 1f, 0.95f), new Color(1f, 1f, 1f, 0.35f), new Color(1f, 1f, 1f, 0f)] },
    };

    private static QuadMesh Star(float size) => new()
    {
        Size = Vector2.One * size * 2f,
        Material = Stuff.Value,
    };

    private static readonly Lazy<StandardMaterial3D> Stuff = new(() => new StandardMaterial3D
    {
        AlbedoTexture = Dot.Value, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, BillboardKeepScale = true, VertexColorUseAsAlbedo = true, DisableFog = true,
    });

    // --- Sounds that nobody has a recording of ----------------------------------------

    /// <summary>Air that rushes past, and a whistle that climbs with it.</summary>
    private static AudioStreamWav MakeRise()
    {
        var random = new Random(3);
        float low = 0f, turn = 0f;
        const float all = 1.9f;
        return ChargeField.Sound(all, false, t =>
        {
            float part = t / all, loud = Mathf.Min(1f, t * 9f) * Mathf.Pow(1f - part, 1.4f);
            low += (random.NextSingle() * 2f - 1f - low) * 0.35f;
            turn += (900f + 1500f * part + 25f * Mathf.Sin(t * 60f)) / 22050f;
            return loud * (low * 0.8f + 0.12f * Mathf.Sin(turn * Mathf.Tau));
        });
    }

    /// <summary>Many small snaps, fewer and fewer.</summary>
    private static AudioStreamWav MakeCrackle()
    {
        var random = new Random(5);
        float snap = 0f;
        return ChargeField.Sound(2.2f, false, t =>
        {
            float when = t < 0.75f ? 0f : 1f - (t - 0.75f) / 1.45f;
            if (random.NextSingle() < 0.0035f * when)
                snap = 0.5f + 0.5f * random.NextSingle();
            snap *= 0.985f;
            return snap * (random.NextSingle() * 2f - 1f) * 0.6f;
        });
    }
}
