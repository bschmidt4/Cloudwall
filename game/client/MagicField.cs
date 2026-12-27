using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>What staffs look and sound like, and what the one in hand would do.</summary>
public partial class MagicField(ClientSession session, ChargeField effects) : Node3D
{
    private sealed record Dome(ushort Frame, NVector3 At, float Radius, MeshInstance3D View, StandardMaterial3D Skin, double Ends)
    {
        public float Share { get; set; } = 1f;
        public double StruckAt { get; set; } = -10;
    }

    private static readonly Lazy<AudioStreamWav> Whoosh = new(() => MakeWind(0.7f, 5f)), Flame = new(() => MakeWind(0.45f, 9f)), Chime = new(() => MakeChime(330f)), Pop = new(() => MakeChime(660f));
    private readonly Dictionary<uint, Dome> _domes = [];
    private readonly List<RemoteArrow> _ended = [];
    private double _time;

    public MagicField() : this(null!, null!) { }

    public string Prompt { get; private set; } = "";
    /// <summary>How many wards the player can see.</summary>
    public int Domes => _domes.Count;

    public override void _Ready()
    {
        session.SpellCast += OnCast;
        session.WardRaised += OnRaised;
        session.WardStruck += OnStruck;
        session.ArrowEnded += OnEnded;
    }

    public override void _ExitTree()
    {
        session.SpellCast -= OnCast;
        session.WardRaised -= OnRaised;
        session.WardStruck -= OnStruck;
        session.ArrowEnded -= OnEnded;
    }

    public static string Describe(SpellKind spell) => spell.Does switch
    {
        Spell.Bolt => "throw a bolt of fire",
        Spell.Gust => "throw back everyone in front of you, and arrows too",
        Spell.Ward => $"raise a dome that takes the next blows for everyone in it, for {spell.Seconds:0} seconds",
        _ => $"jump up to {spell.Reach:0} meters through the air",
    };

    public void Aim(in MoveState me)
    {
        Prompt = session.InHand?.Spell is not { } spell || session.Settling || me.Swimming || me.Climbing || me.Gliding || me.Burden is not (Burden.None or Burden.Flyer) || me.Buck > 0 || me.Down > 0 ? ""
            : me.Burden == Burden.Flyer && spell.Does == Spell.Blink ? "This staff would take you away from what you ride"
            : me.Has(MoveFlags.Exhausted) || me.Stamina < me.SpellCost ? "You are too short of breath to use this staff"
            : me.SpellWait > 0 ? $"You can use a staff again in {(me.SpellWait + SimTicks - 1) / SimTicks} s" : $"Click: {Describe(spell)}";
    }

    private const int SimTicks = Shared.SimConfig.TickRate;

    /// <param name="at">Where their feet are, or were before a jump.</param>
    private void OnCast(uint by, Spell spell, NVector3 at, float yaw, float pitch)
    {
        Vector3 chest = at.ToGodot() + new Vector3(0f, 1.2f, 0f), way = CannonRules.Way(yaw, pitch).ToGodot();
        switch (spell)
        {
            case Spell.Bolt:
                effects.Flash(chest + way * 0.6f, 6f, 3f);
                effects.Play(Flame.Value, chest, 12f, 80f);
                break;
            case Spell.Gust:
                effects.Burst(chest + way, 36, 0.5, 9f, 16f, 0f, ChargeField.Smoke(0.14f), way, 38f);
                effects.Play(Whoosh.Value, chest, 14f, 90f);
                break;
            case Spell.Blink:
                effects.Burst(chest, 30, 0.5, 0.5f, 3f, 1f, ChargeField.Glowing(0.07f, new Color(0.6f, 0.75f, 1f)), Vector3.Up, 180f);
                effects.Play(Pop.Value, chest, 8f, 50f);
                break;
        }
    }

    private void OnRaised(uint id, ushort frame, NVector3 at, float radius, float seconds, bool stood)
    {
        Remove(id);
        var skin = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.45f, 0.75f, 1f, 0.18f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled, RimEnabled = true,
        };
        var view = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = radius, Height = radius * 2f, RadialSegments = 32, Rings = 16 }, MaterialOverride = skin, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(view);
        _domes[id] = new Dome(frame, at, radius, view, skin, _time + seconds);
        Place(_domes[id], session.Frames.PositionAt(frame, 0));
        view.Visible = false;
        if (!stood)
            effects.Play(Chime.Value, (session.Frames.PositionAt(frame, _tick) + at).ToGodot(), 12f, 80f);
    }

    private static void Place(Dome dome, NVector3 island) => dome.View.Position = (island + dome.At).ToGodot();

    private void OnStruck(uint id, float share)
    {
        if (!_domes.TryGetValue(id, out var dome))
            return;
        (dome.Share, dome.StruckAt) = (share, _time);
        if (share > 0f)
            return;
        effects.Play(Pop.Value, dome.View.Position, 14f, 90f);
        Remove(id);
    }

    private void OnEnded(RemoteArrow arrow)
    {
        if (arrow.Look == ShotLook.Fire && arrow.End != ArrowEnd.Lost)
            _ended.Add(arrow);
    }

    private void Explode(RemoteArrow arrow)
    {
        Vector3 at = arrow.Shown(arrow.EndsAt ?? 0, _tick, session.Frames).ToGodot();
        effects.Flash(at, 8f, 4f);
        effects.Burst(at, 24, 0.4, 1.5f, 5f, -4f, ChargeField.Glowing(0.09f, new Color(1f, 0.6f, 0.2f)));
        effects.Play(Flame.Value, at, 10f, 60f);
    }

    private double _tick;

    /// <param name="now">The moment that islands are drawn at.</param>
    /// <param name="view">The moment that everyone else and whatever flies is shown at.</param>
    public void Draw(double now, double view, double delta)
    {
        // The news arrives before the bolt that everyone sees does.
        foreach (var arrow in _ended.Where(a => view >= (a.EndsAt ?? 0)).ToList())
        {
            _ended.Remove(arrow);
            Explode(arrow);
        }
        _time += delta;
        _tick = now;
        foreach (var (id, dome) in _domes.ToList())
        {
            float left = (float)(dome.Ends - _time);
            if (left <= 0f || dome.Frame != 0 && session.Frames.Get(dome.Frame) == null)
            {
                Remove(id);
                continue;
            }
            Place(dome, session.Frames.PositionAt(dome.Frame, now));
            dome.View.Visible = true;
            float hit = Mathf.Max(0f, 1f - (float)(_time - dome.StruckAt) * 3f);
            // Fainter the less it can still take, and blinking before it ends.
            float alpha = (0.07f + 0.11f * dome.Share + 0.35f * hit) * (left < 2f ? 0.6f + 0.4f * Mathf.Sin((float)_time * 14f) : 1f);
            dome.Skin.AlbedoColor = new Color(0.45f, 0.75f, 1f, alpha);
        }
    }

    private void Remove(uint id)
    {
        if (_domes.Remove(id, out var dome))
            dome.View.QueueFree();
    }

    // --- Sounds, until there are real ones ------------------------------------------------------

    private static AudioStreamWav MakeWind(float seconds, float fades)
    {
        var random = new Random(4);
        float low = 0f;
        return ChargeField.Sound(seconds, false, t =>
        {
            low += (random.NextSingle() * 2f - 1f - low) * (0.12f + 0.25f * MathF.Exp(-t * 6f));
            return low * 1.6f * MathF.Min(1f, t * 25f) * MathF.Exp(-t * fades);
        });
    }

    private static AudioStreamWav MakeChime(float pitch) => ChargeField.Sound(0.9f, false, t =>
        0.35f * (MathF.Sin(MathF.Tau * pitch * t) + 0.5f * MathF.Sin(MathF.Tau * pitch * 1.5f * t) + 0.3f * MathF.Sin(MathF.Tau * pitch * 2.02f * t)) * MathF.Min(1f, t * 60f) * MathF.Exp(-t * 5f));
}
