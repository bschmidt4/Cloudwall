using System;
using System.Linq;
using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Game.Client;

/// <summary>
/// Fights an animal the way a careful player with a spear would, going only by what can be seen: keeps away while a blow is
/// coming, and strikes while the animal rests. The unit tests use it as well, so nothing in here may need Godot.
/// </summary>
public sealed class BeastFighter(ClientSession session)
{
    private const float SpearReach = 3.2f;
    private int _side = 1, _aside, _open;
    private bool _pressed;
    /// <summary>The one that has struck at them already, and will do so again.</summary>
    private uint _woken;
    private int _quiet;
    /// <summary>For how many ticks after a blow there is still time for one of their own.</summary>
    private const int Patience = 18;
    /// <summary>How far they get out of the way of a blow.</summary>
    private const float Room = 3.4f;
    private Vector3 _before;

    /// <summary>The animal it deals with now.</summary>
    public RemoteCreature? Foe { get; private set; }
    /// <summary>The only kind it cares about, or null. A wolf that lost its pack runs, and there is no point in following it.</summary>
    public CreatureKind? Only { get; set; }

    public (float X, float Y, float Yaw, Buttons Buttons) Decide(double now)
    {
        double tick = session.ViewTick(now);
        var me = session.Predicted.Position;
        float Away(RemoteCreature c) => Vector2.Distance(c.Trail.At(tick), new Vector2(me.X, me.Z));
        Foe = session.Creatures.Values.Where(c => Only != null ? c.Kind == Only : c.Kind is > CreatureKind.Fowl and < CreatureKind.Horse or >= CreatureKind.Bandit).MinBy(c =>
            Away(c) - (c.Trail.LegAt(tick).Stance is Stance.Readies || c.Trail.LegAt(tick) is { Stance: Stance.Strikes, Speed: > 0f } ? 6f : 0f));
        if (Foe is not { } foe || session.Terrain == null)
            return default;
        var leg = foe.Trail.LegAt(tick);
        var at = leg.At(tick);
        float distance = Away(foe), yaw = MathF.Atan2(me.X - at.X, me.Z - at.Y), radius = ArrowFlight.SizeOf(foe.Kind, foe.Grown).Radius;
        // Stuck against something, so it goes around the other way.
        if (_aside > 0 && Vector3.Distance(me, _before) < 0.02f)
            _side = -_side;
        _before = me;
        bool rushes = foe.Kind is CreatureKind.Boar or CreatureKind.Wolf or CreatureKind.Cat or CreatureKind.Snapper;
        bool danger = leg.Stance is Stance.Readies or Stance.Drops || leg is { Stance: Stance.Strikes, Speed: > 0f } && !leg.Over(tick);
        if (danger)
        {
            (_open, _woken, _quiet) = (0, foe.Id, 0);
            _aside++;
            if (rushes)
                // Out of its way. Sideways is enough, as it can't turn.
                return (_side, 0f, yaw, _aside > 2 && leg.Stance == Stance.Strikes ? Buttons.Dodge : Buttons.None);
            return distance < Room ? (0f, -1f, yaw, Buttons.None) : (0f, 0f, yaw, Buttons.None);
        }
        _aside = 0;
        // It lost interest, so somebody has to begin again.
        if (++_quiet > 90)
            _woken = 0;
        // Nobody who keeps moving to the side is hit by arrows from further away.
        float strafe = session.Creatures.Values.Any(c => c.Kind == CreatureKind.Archer && Away(c) > 6f && c.Trail.LegAt(tick).Stance is Stance.Readies or Stance.Strikes) ? _side : 0f;
        bool open = leg.Stance is Stance.Rests or Stance.Stunned or Stance.Strikes;
        // Its claws stop everything while they are up. One that has not noticed anyone yet is only woken by a blow.
        bool worth = open || leg.Stance != Stance.Guards && leg.Stance != Stance.Warns || foe.Kind is not (CreatureKind.Scorpion or CreatureKind.Chief);
        float reach = SpearReach + radius - 0.5f;
        _open = open ? _open + 1 : 0;
        float ahead = distance > reach ? 1f : distance < reach - 1f && !open ? -1f : 0f;
        // Whoever strikes has to go through with it. What hits hard must rest for long enough, and with so little time left it is better to step back.
        bool late = foe.Id == _woken && leg.Stance != Stance.Stunned && (foe.Kind is CreatureKind.Bear or CreatureKind.Lizard or CreatureKind.Chief or CreatureKind.Bandit or CreatureKind.Mimic) && (_open == 0 || _open > Patience);
        if (late)
            // Just out of its reach, so that it strikes at nothing
            ahead = distance > reach + 0.4f ? 1f : distance < reach - 0.2f ? -1f : 0f;
        // One press for each strike, or the next would follow by itself.
        bool strikes = worth && !late && distance < reach + 0.2f && !session.Predicted.Committed && !_pressed;
        _pressed = strikes;
        return (strafe, ahead, yaw, strikes ? Buttons.Thrust : Buttons.None);
    }
}
