using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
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

    private static readonly Lazy<AudioStreamWav> Crack = new(MakeCrack), Thunder = new(ChargeField.MakeBoom), Impact = new(MakeImpact);

    public GunField() : this(null!, null!, null!) { }

    /// <summary>What a click or R would do right now, or nothing.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>The cannon that R would load or fire, and which way it would point then.</summary>
    public (uint Id, NVector3 Way)? Aimed { get; private set; }
    /// <summary>The same for one on a ship, as seen from its deck.</summary>
    public (uint Id, NVector3 Way)? OnShip { get; private set; }
    private bool _loaded;
    private (float Yaw, float Pitch) _look;

    public override void _Ready() => session.Shot += OnShot;
    public override void _ExitTree() => session.Shot -= OnShot;

    /// <summary>Whether R would fire a cannon.</summary>
    public bool Fires => (Aimed ?? OnShip) != null && _loaded;
    /// <summary>The same, and for a moment after a shot, so that they see where it goes.</summary>
    public bool Aims => Fires || (Aimed ?? OnShip) != null && Time.GetTicksMsec() < _until;
    private ulong _until;

    /// <param name="skip">How far from the camera to begin, which is where the player's head is.</param>
    /// <param name="tick">The moment that ships are drawn at.</param>
    public void Aim(Camera3D camera, float skip, in MoveState me, float yaw, double tick)
    {
        (Prompt, Aimed, OnShip) = ("", null, null);
        if (me.Swimming || me.Climbing || me.Burden is not (Burden.None or Burden.Flyer) || me.Buck > 0 || me.Down > 0)
            return;
        if (session.InHand is { Loads: { } load } && session.Making == null)
            Prompt = Missing(load.Needs) is { Length: > 0 } missing ? $"To load this you need {missing}" : $"Click: load it ({List(load.Needs)})";
        else if (session.InHand is { Bow.Gun: true } && !me.Gliding)
            Prompt = me.Has(MoveFlags.Exhausted) ? "You are too short of breath to aim" : "Hold the left button to aim, let go to fire";
        if (me.Burden != Burden.None || session.Data.Cannon is not { } rules)
            return;
        if (session.Frames.Ship(me.Frame) is { } ship)
            AimOnShip(camera, skip, me, ship, yaw, tick);
        if (me.Frame != 0)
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
        Tell(rules, turned, raised, "pull it around first");
    }

    private void Tell(CannonRules rules, float turned, float raised, string otherwise)
    {
        if (_loaded)
            Prompt = "R: fire the cannon" + (MathF.Abs(MathF.IEEERemainder(turned - _look.Yaw, MathF.Tau)) > 0.01f ? ". It can't turn that far, so " + otherwise
                : raised > _look.Pitch + 0.01f ? ". It can't aim that low" : raised < _look.Pitch - 0.01f ? ". It can't aim that high" : "");
        else if (session.Making == null)
            Prompt = Missing(rules.Needs) is { Length: > 0 } missing ? $"To load this cannon you need {missing}" : $"R: load the cannon ({List(rules.Needs)})";
    }

    /// <summary>The same for a cannon that is built on the ship they are on, all of it as seen from its deck.</summary>
    private void AimOnShip(Camera3D camera, float skip, in MoveState me, ShipFrame ship, float yaw, double tick)
    {
        if (session.Data.ShipCannon is not { } rules || ship.Hull?.Buildings.Values.FirstOrDefault() is not { } hull)
            return;
        var on = ship.PlacedAt(tick, session.Frames);
        NVector3 ahead = CannonRules.Way(on.FacingIn(yaw), 0f), chest = me.Position + new NVector3(0f, 0.9f, 0f);
        Piece? cannon = null;
        float nearest = ShipCannon.Reach;
        foreach (var piece in hull.Pieces)
            if (piece.Shape == PieceShape.Cannon && hull.BoxesOf(piece).Min(b => b.DistanceTo(chest)) is var away && away < nearest
                && (hull.MiddleOf(piece) - me.Position) with { Y = 0f } is var to && NVector3.Dot(to, ahead) > 0.3f * to.Length())
                (cannon, nearest) = (piece, away);
        if (cannon == null)
            return;
        NVector3 look = (-camera.Basis.Z).ToShared(), from = camera.Position.ToShared() + look * skip, middle = ShipCannon.Middle(hull, cannon);
        // Past everything that is a part of this ship
        NVector3 a = on.ToLocal(from), b = on.ToLocal(from + look * Furthest);
        float past = 0f;
        foreach (var piece in hull.Pieces)
            foreach (var box in hull.BoxesOf(piece))
                if (box.Meets(b, a) is { } back)
                    past = MathF.Max(past, (1f - back) * Furthest);
        NVector3 at = on.ToLocal(LookedAt(from, look, on.ToWorld(middle), past));
        _look = rules.Towards(middle, at, on.In(on.VelocityAt(on.ToWorld(middle))));
        (float turned, float raised) = rules.Aim(ShipCannon.Straight(cannon), _look.Yaw, _look.Pitch);
        var way = CannonRules.Way(turned, raised);
        _loaded = cannon.Open;
        OnShip = (cannon.Id, way);
        if (_loaded && ShipCannon.Blocked(hull, cannon, way))
            Prompt = "Your own ship is in the way of the shot";
        else
            Tell(rules, turned, raised, "turn the ship first");
    }

    /// <summary>Whatever is in the middle of the screen, but not the cannon itself or anything beside it.</summary>
    /// <param name="past">From where on something counts, at least.</param>
    private NVector3 LookedAt(NVector3 from, NVector3 look, NVector3 middle, float past = 0f)
    {
        const float beside = 4f, step = 0.5f;
        float nearest = NVector3.Dot(middle - from, look), aside = NVector3.DistanceSquared(from + look * nearest, middle);
        float begin = aside < beside * beside ? MathF.Max(0f, nearest + MathF.Sqrt(beside * beside - aside)) : 0f, far = Furthest;
        begin = MathF.Max(begin, past + 0.2f);
        // The ground far away is only solid once someone was there, so it is looked up on the map.
        if (session.Terrain is { } map)
            for (float d = begin; d < Furthest; d += step)
                if (from + look * d is var p && map.HeightAt(p.X, p.Z) >= p.Y)
                {
                    far = d;
                    break;
                }
        if (far > begin && solid.FarRay(from + look * begin, from + look * far, out var at))
            return at;
        // With nothing but sky there, the ball goes through the middle of the screen at the distance of whatever flies beside that.
        return from + look * (far < Furthest ? far : MathF.Max(begin, Beside(from, look)));
    }

    /// <summary>How far away the ship is that someone aims just past, or a usual distance.</summary>
    private float Beside(NVector3 from, NVector3 look)
    {
        const float usual = 80f;
        (float best, float far) = (0.2f, usual);
        foreach (var ship in session.Frames.Ships)
        {
            if (ship.Id == session.Predicted.Frame)
                continue;
            NVector3 to = ship.PlacedAt(session.FrameNow, session.Frames).Middle - from;
            float along = NVector3.Dot(to, look), aside = MathF.Sqrt(MathF.Max(0f, to.LengthSquared() - along * along));
            if (along > 15f && along < Furthest && aside / along is var off && off < best)
                (best, far) = (off, along);
        }
        return far;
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
        if (OnShip is { } mounted)
        {
            Follow();
            if (_loaded || session.Making == null)
                session.UseShipCannon(mounted.Id, _loaded, _look.Yaw, _look.Pitch);
            return true;
        }
        if (Aimed is not { } aimed)
            return false;
        Follow();
        if (_loaded || session.Making == null)
            session.UseCannon(aimed.Id, _loaded, _look.Yaw, _look.Pitch);
        return true;
    }

    private void Follow()
    {
        if (_loaded)
            _until = Time.GetTicksMsec() + 1800;
    }

    private void OnShot(NVector3 at, bool cannon)
    {
        var place = at.ToGodot();
        if (cannon)
        {
            // The ball is seen a little later than this is heard of, and the barrel flashes when it is.
            if (!session.Arrows.Any(a => a.Look == ShotLook.Cannonball && a.Flight.From == at))
                Blast(place, Vector3.Up);
            return;
        }
        effects.Flash(place, 9f, 5f);
        effects.Burst(place, 14, 1.4, 0.4f, 1.3f, 0.6f, ChargeField.Smoke(0.18f));
        effects.Burst(place, 10, 0.25, 2f, 4f, -2f, ChargeField.Glowing(0.06f, new Color(1f, 0.7f, 0.3f)));
        effects.Play(Crack.Value, place, 30f, 200f);
    }

    /// <summary>A cannon goes off.</summary>
    public void Blast(Vector3 mouth, Vector3 way)
    {
        CannonShots.Fire(effects, mouth, way);
        effects.Play(Thunder.Value, mouth, 60f, 400f);
    }

    /// <summary>A cannonball hits something.</summary>
    public void Struck(Vector3 at, Vector3 way)
    {
        var place = at.ToShared();
        bool built = session.Frames.FrameFor(place, 0, session.FrameNow) is var frame && session.Frames.Ship(frame) != null || session.Builds?.PiecesNear(place, 0.6f).Any() == true;
        CannonShots.Hit(effects, at, way, Away(at), built);
        effects.Play(Impact.Value, at, 45f, 400f);
    }

    public void Splash(Vector3 at) => CannonShots.Splash(effects, at, Away(at));
    private float Away(Vector3 at) => GetViewport().GetCamera3D()?.GlobalPosition.DistanceTo(at) ?? 0f;

    /// <summary>A crash of splinters over a dull thump.</summary>
    private static AudioStreamWav MakeImpact()
    {
        var random = new Random(5);
        float low = 0f;
        return ChargeField.Sound(1.4f, false, t =>
        {
            float noise = random.NextSingle() * 2f - 1f;
            low += (noise - low) * (0.05f + 0.5f * MathF.Exp(-t * 14f));
            // Pieces that fall one after another
            float bits = random.NextSingle() < 0.004f * MathF.Exp(-t * 2f) ? noise : 0f;
            return low * 2.4f * MathF.Exp(-t * 4f) + 0.9f * MathF.Sin(MathF.Tau * 48f * t) * MathF.Exp(-t * 9f) + bits;
        });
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
