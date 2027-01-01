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
    private sealed record Dome(ushort Frame, NVector3 At, float Radius, MeshInstance3D View, ShaderMaterial Skin, double Ends)
    {
        public float Share { get; set; } = 1f;
        public double StruckAt { get; set; } = -10;
    }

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
        session.CharmWoke += OnWoke;
        session.WardRaised += OnRaised;
        session.WardStruck += OnStruck;
        session.ArrowEnded += OnEnded;
    }

    public override void _ExitTree()
    {
        session.SpellCast -= OnCast;
        session.CharmWoke -= OnWoke;
        session.WardRaised -= OnRaised;
        session.WardStruck -= OnStruck;
        session.ArrowEnded -= OnEnded;
    }

    public static string Describe(SpellKind spell) => spell.Does switch
    {
        Spell.Bolt => "throw a bolt of fire",
        Spell.Gust => "throw back everyone in front of you, and arrows too",
        Spell.Ward => $"raise a dome that takes the next blows for everyone in it, for {spell.Seconds:0} seconds",
        Spell.Pull => $"drag everyone within {spell.Reach:0} meters in front of you closer",
        Spell.Quake => $"stamp, which throws back everyone within {spell.Reach:0} meters",
        Spell.Leap => $"leap about {spell.Strength * spell.Strength / (2f * Locomotion.Gravity):0} meters up, and land softly",
        Spell.Mend => $"give {spell.Strength:0} health to everyone within {spell.Reach:0} meters",
        Spell.Toss => "throw it",
        _ => $"jump up to {spell.Reach:0} meters through the air",
    };

    public static string Describe(EngineKind engine) => engine.Does switch
    {
        EngineDoes.Jet => "fly where you look", EngineDoes.Kick => "be thrown where you look", _ => "rise slowly",
    };

    public void Aim(in MoveState me)
    {
        if (session.InHand?.Engine is { } engine)
        {
            int left = 100 * Math.Max(0, engine.Lasts - me.EngineSpent) / engine.Lasts;
            Prompt = me.Climbing || me.Gliding || me.Burden != Burden.None || me.Down > 0 ? "" : (engine.Does == EngineDoes.Kick ? me.EngineSpent + EngineKind.KickTakes > engine.Lasts : left == 0) ? "Empty. It fills up again while you stand on the ground" : $"{(engine.Does == EngineDoes.Kick ? "Click" : "Hold the click")}: {Describe(engine)} ({left}%)";
            return;
        }
        Prompt = session.InHand?.Spell is not { } spell || session.Settling || me.Swimming || me.Climbing || me.Gliding || me.Burden is not (Burden.None or Burden.Flyer) || me.Buck > 0 || me.Down > 0 ? ""
            : me.Burden == Burden.Flyer && spell.Does == Spell.Blink ? "This staff would take you away from what you ride"
            : me.Has(MoveFlags.Exhausted) || me.Stamina < me.SpellCost ? spell.Does == Spell.Toss ? "You are too short of breath to throw it" : "You are too short of breath to use this staff"
            : spell.Does == Spell.Toss ? "Click: throw it"
            : me.SpellWait > 0 ? $"You can use a staff again in {(me.SpellWait + SimTicks - 1) / SimTicks} s" : $"Click: {Describe(spell)}";
    }

    private const int SimTicks = Shared.SimConfig.TickRate;

    private static string Called(Spell deed) => Shared.Items.Deed.Of(deed)?.Call ?? "";

    /// <summary>What someone's own power does and when they can use it again, or "" without one.</summary>
    /// <param name="rests">For how many seconds a legendary power still rests.</param>
    public static string Line(in MoveState me, int rests = 0)
    {
        static int Seconds(int ticks) => (ticks + SimTicks - 1) / SimTicks;
        string own = me.Gift == Spell.None ? "" : $"{(me.GiftAlone ? "By itself" : "G")}: {Called(me.Gift)}{(rests > 0 ? $", rests for {LegendField.Rest(rests)}" : me.GiftFor > 0 ? $", {Seconds(me.GiftFor)} s left" : me.GiftSpent == 0 && me.GiftWait > 0 ? $", again in {Seconds(me.GiftWait)} s" : me.GiftTimes > 1 ? $", {me.GiftTimes - me.GiftSpent} left" : "")}";
        string hex = me.HexFor == 0 ? "" : $"You {me.Hex switch
        {
            Hex.Slowed => "are slow", Hex.Frozen => "are frozen", Hex.Rooted => "are bound to the ground", Hex.Heavy => "are too heavy to jump", Hex.Adrift => "have lost your weight", Hex.Confused => "are confused", Hex.Silenced => "can use no powers",
            Hex.Blind => "are blinded", Hex.Weak => "are weak", Hex.Marked => "are marked", _ => "are slipping",
        }}, {Seconds(me.HexFor)} s";
        return own != "" && hex != "" ? $"{hex}\n{own}" : own + hex;
    }

    /// <summary>Why someone can't use their power right now, or null if they can or already see it.</summary>
    public string? WhyNot(in MoveState me, Shared.Items.Gift gift, int rests = 0) => rests > 0 ? $"Your power rests for another {LegendField.Rest(rests)}." : me.GiftAlone ? "Your power goes off by itself."
        : me.Under(Hex.Silenced) ? "Someone silenced your power."
        : me.GiftWait > 0 ? null
        : me.GiftCost == MoveState.NoPrice ? gift.Price switch { Shared.Items.Price.Food => "You are too hungry for that.", Shared.Items.Price.Water => "You are too thirsty for that.", _ => "You are too weak for that." }
        : me.GiftCost > 0 && (me.Has(MoveFlags.Exhausted) || me.Stamina < me.GiftCost) ? "You are too short of breath for that."
        : (me.Swimming || me.Climbing) && Shared.Items.Deed.Anywhere(me.Gift, me.Swimming) ? null
        : me.Gift is Spell.Airstep or Spell.Slam && me.Grounded ? "You have to be in the air for that."
        : me.Swimming || me.Climbing || me.Gliding || me.Burden != Burden.None || me.Rope > 0f ? "You need to stand on your own feet for that."
        : me.Gift == Spell.Leap && !me.Grounded ? "You can only leap from the ground." : null;

    private void OnWoke(int which)
    {
        Vector3 belt = session.Predicted.Position.ToGodot() + session.VisualOffset.ToGodot() + new Vector3(0f, 1f, 0f);
        if (session.Predicted.Frame != 0)
            belt = session.Frames.At(session.Predicted.Frame, _tick).ToWorld(session.Predicted.Position).ToGodot() + new Vector3(0f, 1f, 0f);
        effects.Burst(belt, 14, 0.6, 0.6f, 2.2f, 1f, ChargeField.Glowing(0.04f, new Color(1f, 0.88f, 0.45f)), Vector3.Up, 180f);
        Sounds.At("charm-wakes", belt);
    }

    /// <param name="at">Where their feet are, or were before a jump.</param>
    private void OnCast(uint by, Spell spell, NVector3 at, float yaw, float pitch)
    {
        Vector3 chest = at.ToGodot() + new Vector3(0f, 1.2f, 0f), way = CannonRules.Way(yaw, pitch).ToGodot();
        switch (spell)
        {
            case Spell.Bolt:
                // Where a ball of fire lands nobody throws anything.
                effects.Flash(by == 0 ? chest : chest + way * 0.6f, 6f, 3f);
                if (by == 0)
                    effects.Burst(at.ToGodot(), 30, 0.5, 1.5f, 6f, -4f, ChargeField.Glowing(0.09f, new Color(1f, 0.6f, 0.2f)));
                Sounds.At(by == 0 ? "spell-fire-hits" : "spell-fire", chest);
                break;
            case Spell.Gust:
                effects.Burst(chest + way, 36, 0.5, 9f, 16f, 0f, ChargeField.Smoke(0.14f), way, 38f);
                Sounds.At("spell-wind", chest);
                break;
            case Spell.Pull:
                if (by == 0)
                {
                    // From all around
                    for (int i = 0; i < 8; i++)
                        if (new Vector3(Mathf.Cos(i * Mathf.Tau / 8f), 0f, Mathf.Sin(i * Mathf.Tau / 8f)) is var from)
                            effects.Burst(at.ToGodot() + from * 7f + Vector3.Up * 0.6f, 8, 0.6, 7f, 12f, 0f, ChargeField.Smoke(0.12f), -from, 14f);
                    Sounds.At("spell-pull", chest);
                    break;
                }
                // From far away towards them
                effects.Burst(chest + way * 7f, 40, 0.6, 7f, 13f, 0f, ChargeField.Smoke(0.12f), -way, 30f);
                Sounds.At("spell-pull", chest);
                break;
            case Spell.Quake:
                effects.Burst(at.ToGodot() + new Vector3(0f, 0.15f, 0f), 70, 0.7, 6f, 11f, 0f, ChargeField.Smoke(0.2f), Vector3.Up, 90f);
                effects.Burst(at.ToGodot() + new Vector3(0f, 0.2f, 0f), 24, 0.9, 3f, 7f, -16f, new BoxMesh { Size = new Vector3(0.12f, 0.09f, 0.1f), Material = Art.Arts.Stuff("rock-grey", new Color(1.2f, 1.2f, 1.25f), 0.4f) });
                Sounds.At("spell-quake", chest);
                break;
            case Spell.Stone:
                effects.Burst(chest, 26, 0.6, 1f, 3f, -10f, new BoxMesh { Size = Vector3.One * 0.07f, Material = Art.Arts.Stuff("rock-grey", new Color(1.3f, 1.3f, 1.35f), 0.4f) });
                Sounds.At("spell-stone", chest);
                break;
            case Spell.Feather or Spell.Leap:
                effects.Burst(at.ToGodot() + new Vector3(0f, 0.2f, 0f), 30, 0.7, 1.5f, 5f, 0f, ChargeField.Smoke(0.12f), Vector3.Up, spell == Spell.Leap ? 90f : 50f);
                Sounds.At(spell == Spell.Leap ? "spell-leap" : "spell-light", chest);
                break;
            case Spell.Tread:
                effects.Burst(at.ToGodot() + new Vector3(0f, 0.1f, 0f), 30, 0.7, 1f, 4f, -6f, ChargeField.Glowing(0.05f, new Color(0.45f, 0.85f, 1f)), Vector3.Up, 70f);
                Sounds.At("spell-water", chest);
                break;
            case Spell.Toss:
                Sounds.At("swing-heavy", chest);
                break;
            case Spell.Mend:
                effects.Burst(chest, 40, 1.1, 0.6f, 3f, 1.2f, ChargeField.Glowing(0.06f, new Color(0.55f, 1f, 0.6f)), Vector3.Up, 180f);
                Sounds.At("spell-heal", chest);
                break;
            default:
                if (Shared.Items.Deed.Of(spell) is not { } deed)
                    break;
                var shine = Color.Color8((byte)(deed.Color >> 16), (byte)(deed.Color >> 8), (byte)deed.Color);
                effects.Burst(chest, 26, 0.6, 1f, 3.5f, 0.5f, ChargeField.Glowing(0.06f, shine), Vector3.Up, 180f);
                if (deed.Shape == Shared.Items.DeedShape.Move)
                    effects.Burst(at.ToGodot() + new Vector3(0f, 0.2f, 0f), 24, 0.6, 1.5f, 5f, 0f, ChargeField.Smoke(0.14f), Vector3.Up, 80f);
                // What happens at a place is heard there.
                if (deed.Shape is Shared.Items.DeedShape.Self or Shared.Items.DeedShape.Move or Shared.Items.DeedShape.Trick)
                    Sounds.At(deed.Nature == Shared.Items.Nature.Mind ? "spell-light" : deed.Shape == Shared.Items.DeedShape.Move ? "spell-leap" : deed.Nature == Shared.Items.Nature.Body ? "spell-heal" : "spell-pull", chest);
                break;
            case Spell.Blink:
                effects.Burst(chest, 30, 0.5, 0.5f, 3f, 1f, ChargeField.Glowing(0.07f, new Color(0.6f, 0.75f, 1f)), Vector3.Up, 180f);
                Sounds.At("spell-jump", chest);
                break;
        }
    }

    private void OnRaised(uint id, ushort frame, NVector3 at, float radius, float seconds, bool stood)
    {
        Remove(id);
        var skin = Scenery.Look.Material("dome", ("picture", Art.Arts.Picture("water")));
        var view = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = radius, Height = radius * 2f, RadialSegments = 32, Rings = 16 }, MaterialOverride = skin, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(view);
        _domes[id] = new Dome(frame, at, radius, view, skin, _time + seconds);
        Place(_domes[id], session.Frames.At(frame, _tick));
        view.Visible = false;
        if (!stood)
            Sounds.At("ward-rises", session.Frames.At(frame, _tick).ToWorld(at).ToGodot());
    }

    private static void Place(Dome dome, in Placed on) => dome.View.Position = on.ToWorld(dome.At).ToGodot();

    private void OnStruck(uint id, float share)
    {
        if (!_domes.TryGetValue(id, out var dome))
            return;
        (dome.Share, dome.StruckAt) = (share, _time);
        if (share > 0f)
        {
            Sounds.At("ward-hit", dome.View.Position);
            return;
        }
        Sounds.At("ward-breaks", dome.View.Position);
        Remove(id);
    }

    private void OnEnded(RemoteArrow arrow)
    {
        if (arrow.Look is ShotLook.Fire or ShotLook.FireArrow && arrow.End != ArrowEnd.Lost)
            _ended.Add(arrow);
    }

    private void Explode(RemoteArrow arrow)
    {
        Vector3 at = arrow.Shown(arrow.EndsAt ?? 0, _tick, session.Frames).ToGodot();
        effects.Flash(at, 8f, 4f);
        effects.Burst(at, 24, 0.4, 1.5f, 5f, -4f, ChargeField.Glowing(0.09f, new Color(1f, 0.6f, 0.2f)));
        Sounds.At("spell-fire-hits", at);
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
            if (left <= 0f || !session.Frames.Has(dome.Frame))
            {
                Remove(id);
                continue;
            }
            Place(dome, session.Frames.At(dome.Frame, now));
            dome.View.Visible = true;
            float hit = Mathf.Max(0f, 1f - (float)(_time - dome.StruckAt) * 3f);
            // Fainter the less it can still take, and blinking before it ends.
            float alpha = (0.07f + 0.11f * dome.Share + 0.35f * hit) * (left < 2f ? 0.6f + 0.4f * Mathf.Sin((float)_time * 14f) : 1f);
            dome.Skin.SetShaderParameter("color", new Color(0.45f, 0.75f, 1f, alpha));
        }
    }

    private void Remove(uint id)
    {
        if (_domes.Remove(id, out var dome))
            dome.View.QueueFree();
    }
}
