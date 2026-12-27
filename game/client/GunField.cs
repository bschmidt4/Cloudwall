using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Loading guns and cannons, aiming the latter, and what a shot looks and sounds like.</summary>
public partial class GunField(ClientSession session, ChargeField effects, GodotCollision solid) : Node3D
{
    /// <summary>A little less than the server allows.</summary>
    private const float Reach = 1.4f;
    /// <summary>How far away something they look at can be to be aimed at.</summary>
    private const float Furthest = 250f;

    private static readonly Lazy<AudioStreamWav> Crack = new(MakeCrack), Thunder = new(ChargeField.MakeBoom);

    public GunField() : this(null!, null!, null!) { }

    /// <summary>What a click or R would do right now, or nothing.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>The cannon that R would load or fire, and which way it would point then.</summary>
    public (uint Id, NVector3 Way)? Aimed { get; private set; }
    private bool _loaded;
    private (float Yaw, float Pitch) _look;

    public override void _Ready() => session.Shot += OnShot;
    public override void _ExitTree() => session.Shot -= OnShot;

    /// <summary>Whether R would fire a cannon.</summary>
    public bool Fires => Aimed != null && _loaded;

    /// <param name="skip">How far from the camera to begin, which is where the player's head is.</param>
    public void Aim(Camera3D camera, float skip, in MoveState me, float yaw)
    {
        (Prompt, Aimed) = ("", null);
        if (me.Swimming || me.Climbing || me.Burden is not (Burden.None or Burden.Flyer) || me.Buck > 0 || me.Down > 0)
            return;
        if (session.InHand is { Loads: { } load } && session.Making == null)
            Prompt = Missing(load.Needs) is { Length: > 0 } missing ? $"To load this you need {missing}" : $"Click: load it ({List(load.Needs)})";
        else if (session.InHand is { Bow.Gun: true } && !me.Gliding)
            Prompt = me.Has(MoveFlags.Exhausted) ? "You are too short of breath to aim" : "Hold the left button to aim, let go to fire";
        if (me.Frame != 0 || me.Burden != Burden.None || session.Data.Cannon is not { } rules)
            return;
        var forward = new NVector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));
        NVector3 feet = me.Position, chest = feet + new NVector3(0f, 0.9f, 0f);
        RemoteObject? cannon = null;
        float nearest = Reach;
        foreach (var o in session.Objects.Values)
        {
            if (o.Kind != ObjectKind.Cannon || !o.Resting || NVector3.DistanceSquared(o.Latest.Position, feet) > 40f)
                continue;
            float distance = CartShape.AtShafts(o.Latest, feet, 0f) ? 0f : CartShape.DistanceTo(o.Latest, chest);
            NVector3 to = (o.Latest.Position - feet) with { Y = 0f };
            if (distance < nearest && NVector3.Dot(to, forward) > 0.3f * to.Length())
                (cannon, nearest) = (o, distance);
        }
        if (cannon == null)
            return;
        NVector3 look = (-camera.Basis.Z).ToShared(), from = camera.Position.ToShared() + look * skip, middle = CannonRules.Middle(cannon.Latest);
        _look = rules.Towards(cannon.Latest, LookedAt(from, look, middle));
        (float turned, float raised) = rules.Aim(cannon.Latest, _look.Yaw, _look.Pitch);
        _loaded = cannon.Cargo.Length > 0;
        bool safe = session.Data.Combat is { } combat && session.Terrain?.Land.Starts.Any(s => new Vector2(s.X - feet.X, s.Z - feet.Z).Length() < combat.Peace
            || new Vector2(s.X - cannon.Latest.Position.X, s.Z - cannon.Latest.Position.Z).Length() < combat.Peace) == true;
        if (safe)
        {
            // It could still be loaded, but that would only be a waste of time for whoever doesn't know.
            Prompt = "Cannons can't be fired this close to where new players arrive. Pull it further away";
            return;
        }
        Aimed = (cannon.Id, CannonRules.Way(turned, raised));
        if (_loaded)
            Prompt = "R: fire the cannon" + (MathF.Abs(MathF.IEEERemainder(turned - _look.Yaw, MathF.Tau)) > 0.01f ? ". It can't turn that far, so pull it around first"
                : raised > _look.Pitch + 0.01f ? ". It can't aim that low" : raised < _look.Pitch - 0.01f ? ". It can't aim that high" : "");
        else if (session.Making == null)
            Prompt = Missing(rules.Needs) is { Length: > 0 } missing ? $"To load this cannon you need {missing}" : $"R: load the cannon ({List(rules.Needs)})";
    }

    /// <summary>Whatever is in the middle of the screen, but not the cannon itself or anything beside it.</summary>
    private NVector3 LookedAt(NVector3 from, NVector3 look, NVector3 middle)
    {
        const float beside = 4f, step = 0.5f;
        float nearest = NVector3.Dot(middle - from, look), aside = NVector3.DistanceSquared(from + look * nearest, middle);
        float begin = aside < beside * beside ? MathF.Max(0f, nearest + MathF.Sqrt(beside * beside - aside)) : 0f, far = Furthest;
        // The ground far away is only solid once someone was there, so it is looked up on the map.
        if (session.Terrain is { } map)
            for (float d = begin; d < Furthest; d += step)
                if (from + look * d is var p && map.HeightAt(p.X, p.Z) >= p.Y)
                {
                    far = d;
                    break;
                }
        return far > begin && solid.FarRay(from + look * begin, from + look * far, out var at) ? at : from + look * far;
    }

    private static string List(IEnumerable<(ItemKind Kind, int Count)> needs) => string.Join(" and ", needs.Select(n => $"{n.Count} {n.Kind.Name.ToLowerInvariant()}"));
    private string Missing(IReadOnlyList<(ItemKind Kind, int Count)> needs) => List(needs.Where(n => session.Pack.CountOf(n.Kind.Index) < n.Count));

    /// <summary>Loads the gun in hand. Returns whether they hold an empty one.</summary>
    public bool Click()
    {
        if (session.InHand?.Loads == null || session.Predicted.Burden is not (Burden.None or Burden.Flyer))
            return false;
        if (session.Making == null)
            session.LoadGun();
        return true;
    }

    /// <summary>Loads or fires the cannon beside them. Returns whether there is one.</summary>
    public bool Use()
    {
        if (Aimed is not { } aimed)
            return false;
        if (_loaded || session.Making == null)
            session.UseCannon(aimed.Id, _loaded, _look.Yaw, _look.Pitch);
        return true;
    }

    private void OnShot(NVector3 at, bool cannon)
    {
        var place = at.ToGodot();
        effects.Flash(place, cannon ? 18f : 9f, cannon ? 10f : 5f);
        effects.Burst(place, cannon ? 40 : 14, cannon ? 2.4 : 1.4, 0.4f, cannon ? 2.6f : 1.3f, 0.6f, ChargeField.Smoke(cannon ? 0.4f : 0.18f));
        effects.Burst(place, cannon ? 24 : 10, 0.25, 2f, cannon ? 7f : 4f, -2f, ChargeField.Glowing(cannon ? 0.16f : 0.06f, new Color(1f, 0.7f, 0.3f)));
        effects.Play(cannon ? Thunder.Value : Crack.Value, place, cannon ? 60f : 30f, cannon ? 400f : 200f);
    }

    /// <summary>A sharp crack and a short rumble.</summary>
    private static AudioStreamWav MakeCrack()
    {
        var random = new Random(3);
        float low = 0f;
        return ChargeField.Sound(1.1f, false, t =>
        {
            float noise = random.NextSingle() * 2f - 1f;
            low += (noise - low) * (0.08f + 0.6f * MathF.Exp(-t * 30f));
            return noise * 0.7f * MathF.Exp(-t * 45f) + low * 1.6f * MathF.Exp(-t * 6f);
        });
    }
}
