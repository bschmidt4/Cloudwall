using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Gives blows their weight: both stop for a moment when one meets the other, sparks fly, whoever is hit is thrown back, and the view shakes for those
/// who take part.
/// </summary>
/// <param name="effects">What puts bursts and lights into the world.</param>
/// <param name="find">How a player is shown.</param>
/// <param name="shown">How a creature is shown.</param>
/// <param name="jolt">Pushes a creature.</param>
public partial class BlowField(ClientSession session, ChargeField effects, Func<uint, CharacterView?> find, Func<uint, (Node3D Node, CharacterView? Person)?> shown, Action<uint, Vector3, float, Strike?> jolt) : Node3D
{
    private sealed class Star
    {
        public required MeshInstance3D Node;
        public required float Lasts;
        public float Age;
    }

    /// <summary>What is shown a moment later, once the weapon has got there.</summary>
    private readonly List<(float In, Action Does)> _soon = [];
    private readonly List<Star> _stars = [];
    private static readonly Dictionary<Color, ShaderMaterial> Looks = [];
    private readonly RandomNumberGenerator _random = new();

    /// <summary>How hard the view shakes, where it was pushed to, and how fast that moves.</summary>
    private float _shakes;
    private Vector3 _pushed, _pushing;
    private float _time, _foreseen = -10f, _lit = -10f;

    public BlowField() : this(null!, null!, null!, null!, null!) { }

    public override void _Ready()
    {
        session.BlowSeen += OnBlow;
        CharacterView.Skids = Skid;
    }

    public override void _ExitTree()
    {
        session.BlowSeen -= OnBlow;
        CharacterView.Skids = null;
    }

    /// <summary>What flies up where feet slide along the ground.</summary>
    private void Skid(Vector3 at) => effects.Burst(at + Vector3.Up * 0.06f, 3, 0.55, 0.5f, 1.4f, 0.5f, ChargeField.Smoke(0.11f), spread: 70f, fades: true);

    /// <summary>How the view is turned away from where they look.</summary>
    public Vector3 Shake(float delta)
    {
        for (float left = Mathf.Min(delta, 0.1f); left > 0f; left -= 0.01f)
        {
            float step = Mathf.Min(left, 0.01f);
            _pushing += (-_pushed * 260f - _pushing * 24f) * step;
            _pushed += _pushing * step;
        }
        _shakes = Mathf.MoveToward(_shakes, 0f, delta * (1.6f + _shakes * 3f));
        float much = _shakes * _shakes * 0.022f;
        return _pushed + new Vector3(Mathf.Sin(_time * 71f), Mathf.Sin(_time * 59f + 1f), Mathf.Sin(_time * 83f + 2f) * 0.7f) * much;
    }

    /// <param name="hard">1 for a plain blow.</param>
    /// <param name="push">Which way the view is thrown: up and to the left, in parts of a full one.</param>
    private void Rattle(float hard, Vector2 push)
    {
        _shakes = Mathf.Min(1.6f, Mathf.Max(_shakes, hard));
        _pushing += new Vector3(push.X, push.Y, -push.Y * 0.6f) * 0.75f * hard;
    }

    private static Vector2 PushOf(Strike? strike) => strike?.Base() switch { Strike.Slash => new(0.1f, 0.8f), Strike.Backslash => new(0.1f, -0.8f), Strike.Thrust => new(0.7f, 0f), Strike.Overhead => new(-1f, 0f), _ => new(0.3f, 0.2f) };

    /// <summary>
    /// Their own blow lands now. News of that takes a moment to come back, but they have to feel it at once, so whoever is in front of them counts as hit.
    /// </summary>
    /// <param name="me">Whoever plays.</param>
    /// <param name="reach">How far the weapon gets.</param>
    public void Foresee(CharacterView me, Strike strike, float reach)
    {
        Vector3 ahead = -me.GlobalBasis.Z;
        float wide = strike.Kind().Cos;
        bool Meets(Vector3 at, float radius)
        {
            Vector3 to = at - me.GlobalPosition;
            if (Mathf.Abs(to.Y) > Locomotion.CapsuleHeight)
                return false;
            to.Y = 0f;
            float far = to.Length(), straight = far > 0.3f ? to.Dot(ahead) / far : 1f;
            return far - radius + 0.3f <= reach && (straight >= wide || straight > 0f && far * Mathf.Sqrt(Mathf.Max(0f, 1f - straight * straight)) < radius + 0.15f);
        }
        bool met = false;
        Vector3? lights = null;
        foreach (uint id in session.Entities.Keys)
            if (find(id) is { Visible: true } other && Meets(other.GlobalPosition, Locomotion.CapsuleRadius))
            {
                met = true;
                // What becomes of it is up to them, if they roll or have something in the way.
                if (!other.Answers)
                    lights ??= other.GlobalPosition + Vector3.Up * 1.2f;
            }
        foreach (var c in session.Creatures.Values)
            if (shown(c.Id) is { } view && ArrowFlight.SizeOf(c.Kind, c.Grown) is var size && Meets(view.Node.GlobalPosition, size.Radius))
            {
                met = true;
                if (view.Person?.Answers != true)
                    lights ??= view.Node.GlobalPosition + Vector3.Up * (view.Person != null ? 1.2f : size.Height * 0.6f);
            }
        if (!met)
        {
            if (IsAbove(strike))
            {
                // It goes into the ground.
                Dust(me.GlobalPosition + ahead * Mathf.Min(reach, 2f) * 0.8f, 1f);
                Rattle(0.45f, PushOf(strike) * 0.5f);
            }
            return;
        }
        _foreseen = _time;
        if (lights is { } spot)
        {
            _lit = _time;
            Vector3 to = (spot - me.GlobalPosition) with { Y = 0f };
            to = to.LengthSquared() > 0.01f ? to.Normalized() : ahead;
            Bite(spot - to * 0.25f + (IsAbove(strike) ? Vector3.Up * 0.18f : Vector3.Zero), to, IsAbove(strike));
        }
        me.Stop(StopOf(strike));
        Rattle(IsAbove(strike) ? 1f : strike.Runs() ? 0.8f : 0.55f, PushOf(strike));
    }

    private static float StopOf(Strike? strike) => strike switch { Strike.Leap => 0.16f, Strike.Overhead => 0.13f, Strike.Lunge => 0.11f, Strike.Thrust or Strike.Sweep => 0.09f, null => 0.05f, _ => 0.075f };

    private static bool IsAbove(Strike? strike) => strike?.Base() == Strike.Overhead;

    private void OnBlow(BlowNews blow)
    {
        bool mine = blow.By != 0 && blow.By == session.LocalId, me = blow.Target != 0 && blow.Target == session.LocalId;
        CharacterView? by = blow.By != 0 ? find(blow.By) : shown(blow.ByCreature)?.Person, whom = blow.Target != 0 ? find(blow.Target) : shown(blow.TargetCreature)?.Person;
        Node3D? from = by ?? shown(blow.ByCreature)?.Node, target = whom ?? shown(blow.TargetCreature)?.Node;
        if (target == null || !target.IsInsideTree())
            return;
        // Others are shown a moment in the past, so their weapon has to hurry.
        if (!mine)
            by?.Lands();
        if (mine)
            Show();
        else
            _soon.Add((0.05f, Show));

        void Show()
        {
            if (!IsInstanceValid(target) || !target.IsInsideTree() || from != null && (!IsInstanceValid(from) || !from.IsInsideTree()))
                return;
            Vector3 to = from == null ? target.GlobalBasis.Z : (target.GlobalPosition - from.GlobalPosition) with { Y = 0f };
            to = to.LengthSquared() > 0.01f ? to.Normalized() : -target.GlobalBasis.Z;
            bool above = IsAbove(blow.Strike), surprised = blow.Result == BlowResult.Surprised, stopped = blow.Result is BlowResult.Blocked or BlowResult.Parried or BlowResult.Broken;
            float tall = blow.TargetCreature != 0 && whom == null && session.Creatures.GetValueOrDefault(blow.TargetCreature) is { } beast ? ArrowFlight.SizeOf(beast.Kind, beast.Grown).Height * 0.6f : 1.2f;
            Vector3 at = target.GlobalPosition - to * (stopped ? 0.55f : 0.25f) + Vector3.Up * (above ? tall * 1.15f : tall);
            float stop = blow.Result == BlowResult.Parried ? 0.17f : blow.Result is BlowResult.Dodged or BlowResult.Untouched ? 0f : surprised ? 0.17f : StopOf(blow.Strike);
            // They have stopped already for a blow they saw coming, but not for a parry.
            if (stop > 0f && blow.Result is not (BlowResult.Peaceful or BlowResult.Warded))
            {
                // Nor does an arrow stop whoever shot it.
                if ((!mine || _time - _foreseen > 0.5f || blow.Result == BlowResult.Parried || surprised) && !(surprised && blow.Strike == null))
                    by?.Stop(stop);
                whom?.Stop(stop);
            }
            switch (blow.Result)
            {
                case BlowResult.Surprised:
                    // Deep, and nothing like any other blow: they never saw it coming.
                    Meet(at, new Color(1f, 0.95f, 0.85f), 1.9f, ring: 1f);
                    Sparks(at, 22, to * 0.7f + Vector3.Up * 0.5f, 4f, 10f, new Color(1f, 0.9f, 0.7f), 60f);
                    Throw(blow, to, above ? 2f : 1.6f);
                    Sounds.At("hit-heavy", at, 4f, 0.72f);
                    Sounds.At("parry", at, -9f, 0.55f);
                    break;
                case BlowResult.Hit:
                    if (!mine || _time - _lit > 0.5f)
                        Bite(at, to, above);
                    Throw(blow, to, blow.Strike switch { Strike.Leap => 2f, Strike.Overhead => 1.7f, Strike.Sweep or Strike.Lunge => 1.4f, null => 0.6f, _ => 1f });
                    if (above)
                        Dust(target.GlobalPosition, 0.8f);
                    if (above && blow.TargetCreature != 0 || !mine && !me && blow.Target != 0)
                        Sounds.At(above ? "hit-heavy" : "hit", at);
                    break;
                case BlowResult.Blocked:
                    Meet(at, new Color(1f, 0.72f, 0.35f), 0.6f, ring: 0f);
                    Sparks(at, 12, -to * 0.5f + Vector3.Up * 0.6f, 3f, 7f, new Color(1f, 0.72f, 0.32f), 60f);
                    Throw(blow, to, 0.4f);
                    if (!mine && !me && blow.Target != 0)
                        Sounds.At("block", at);
                    break;
                case BlowResult.Untouched:
                    // It glances off the light around them.
                    Meet(at, new Color(0.95f, 0.97f, 1f), 0.45f, ring: 0f);
                    Sparks(at, 5, -to * 0.6f + Vector3.Up * 0.5f, 3f, 6f, new Color(1f, 1f, 1f), 60f);
                    if (!mine && !me)
                        Sounds.At("block", at, -4f, 1.35f);
                    break;
                case BlowResult.Parried:
                    whom?.TurnAside();
                    if (blow.Target != 0)
                        whom?.Untouchable(CombatRules.SafeTicks / (float)SimConfig.TickRate);
                    by?.Jolt(-to, 1.6f);
                    Meet(at, new Color(0.95f, 0.97f, 1f), 1.7f, ring: 1f);
                    Sparks(at, 34, -to * 0.4f + Vector3.Up * 0.7f, 5f, 12f, new Color(1f, 0.93f, 0.7f), 80f);
                    effects.Flash(at, 7f, 4f);
                    // Clear and high, so that nobody misses that the other is open now.
                    Sounds.At("parry", at, 5f, 1.12f);
                    Sounds.At("block", at, 1f, 0.8f);
                    break;
                case BlowResult.Broken:
                    Meet(at, new Color(1f, 0.5f, 0.3f), 1.4f, ring: 1f);
                    Sparks(at, 26, to * 0.5f + Vector3.Up * 0.5f, 4f, 10f, new Color(1f, 0.6f, 0.3f), 70f);
                    Throw(blow, to, 1.8f);
                    if (!mine && !me)
                        Sounds.At("hit-heavy", at);
                    break;
            }
            if (me && blow.Result is not (BlowResult.Dodged or BlowResult.Peaceful or BlowResult.Untouched))
                Rattle(blow.Result switch { BlowResult.Parried => 0.75f, BlowResult.Blocked => 0.6f, BlowResult.Broken => 1.3f, _ => above ? 1.3f : 0.95f }, new Vector2(0.9f, _random.RandfRange(-0.5f, 0.5f)));
            else if (mine && blow.Result == BlowResult.Parried)
                Rattle(1.2f, new Vector2(1.2f, -0.6f));
            else if (mine && surprised)
                Rattle(1.15f, blow.Strike == null ? new Vector2(0.3f, 0f) : PushOf(blow.Strike));
            else if (mine && blow.Result is BlowResult.Hit or BlowResult.Broken or BlowResult.Blocked && _time - _foreseen > 0.5f)
                Rattle(above ? 1f : 0.55f, PushOf(blow.Strike));
        }
    }

    private void Throw(in BlowNews blow, Vector3 way, float hard)
    {
        if (blow.TargetCreature != 0)
            jolt(blow.TargetCreature, way, hard, blow.Strike);
        else
            find(blow.Target)?.Jolt(way, hard, blow.Strike);
    }

    /// <summary>What can be seen of a blow that hits someone.</summary>
    private void Bite(Vector3 at, Vector3 to, bool above)
    {
        Meet(at, new Color(1f, 0.82f, 0.5f), above ? 1.25f : 0.85f, ring: above ? 1f : 0f);
        Sparks(at, above ? 16 : 9, to * 0.6f + Vector3.Up * 0.5f, 3f, 7f, new Color(1f, 0.86f, 0.55f), 55f);
    }

    /// <summary>A star of light where they meet.</summary>
    private void Meet(Vector3 at, Color color, float size, float ring)
    {
        if (!Looks.TryGetValue(color, out var look))
        {
            Looks[color] = look = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/impact.gdshader") };
            look.SetShaderParameter("color", color);
        }
        var node = new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * size * 1.5f }, MaterialOverride = look, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(node);
        node.SetInstanceShaderParameter("seed", _random.RandfRange(0f, 6f));
        node.SetInstanceShaderParameter("ring", ring);
        _stars.Add(new Star { Node = node, Lasts = 0.16f + 0.08f * ring });
    }

    /// <summary>Thin streaks that fly the way they point.</summary>
    private void Sparks(Vector3 at, int count, Vector3 way, float slow, float fast, Color color, float spread)
    {
        var burst = new CpuParticles3D
        {
            Position = at, OneShot = true, Emitting = true, Explosiveness = 1f, Amount = count, Lifetime = 0.42, Direction = way.Normalized(), Spread = spread, InitialVelocityMin = slow, InitialVelocityMax = fast,
            Gravity = new Vector3(0f, -13f, 0f), DampingMin = 3f, DampingMax = 6f, ScaleAmountMin = 0.5f, ScaleAmountMax = 1.3f, ParticleFlagAlignY = true, ScaleAmountCurve = Thins, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new BoxMesh { Size = new Vector3(0.018f, 0.24f, 0.018f), Material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(color.R * 1.7f, color.G * 1.6f, color.B * 1.5f) } },
        };
        AddChild(burst);
        burst.Finished += burst.QueueFree;
    }

    private static readonly Curve Thins = MadeOf((0f, 1f), (0.5f, 0.7f), (1f, 0f));

    private static Curve MadeOf(params (float At, float Value)[] points)
    {
        var curve = new Curve();
        foreach (var (at, value) in points)
            curve.AddPoint(new Vector2(at, value));
        return curve;
    }

    private void Dust(Vector3 feet, float much) =>
        effects.Burst(feet + Vector3.Up * 0.12f, (int)(12 * much), 0.7, 0.8f, 2.4f, 0.3f, ChargeField.Smoke(0.16f), spread: 85f, fades: true);

    public override void _Process(double delta)
    {
        _time += (float)delta;
        for (int i = _soon.Count - 1; i >= 0; i--)
        {
            var (wait, does) = _soon[i];
            _soon[i] = (wait - (float)delta, does);
            if (wait > (float)delta)
                continue;
            _soon.RemoveAt(i);
            does();
        }
        for (int i = _stars.Count - 1; i >= 0; i--)
        {
            var star = _stars[i];
            star.Age += (float)delta;
            if (star.Age >= star.Lasts)
            {
                star.Node.QueueFree();
                _stars.RemoveAt(i);
                continue;
            }
            star.Node.SetInstanceShaderParameter("age", star.Age / star.Lasts);
        }
    }
}
