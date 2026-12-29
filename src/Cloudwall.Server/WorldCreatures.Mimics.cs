using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// What seemed to be a chest. It bites whoever opens it, climbs out in front of the place where it sat, and hunts them. Small ones hop and snap, large ones
/// walk on long limbs and strike slowly but hard. Once nobody is left it goes home, shuts its lid and waits.
/// </summary>
public sealed partial class WorldCreatures
{
    /// <summary>When it bites after someone touched it, and when it climbs out. Someone who struck it first has longer, and isn't bitten.</summary>
    internal const uint BitesAfter = 8, ClimbsAfter = 26, DazedFor = 34, WakesFor = 46;
    /// <summary>How far in front of its place it stands, and how close someone may come to it once it has hidden again.</summary>
    internal const float Steps = 1.05f, Senses = 4f;
    /// <summary>How far its first bite reaches, however small it is. Someone who opens it from further away, or from behind, is lucky.</summary>
    internal const float Lunge = 2.4f;

    public static bool IsMimic(CreatureKind kind) => kind is CreatureKind.Mimic or CreatureKind.Snapper;

    public sealed partial class Creature
    {
        /// <summary>This is its first bite, which doesn't kill anyone.</summary>
        internal bool Ambushes;
        /// <summary>Which way it looked as a chest.</summary>
        internal float Sat;
    }

    private readonly List<(Creature It, uint Bites, uint Climbs, Vector2 To)> _waking = [];

    /// <summary>Where one that sits at a place could climb out to, first of all to its front, or null if there is no room.</summary>
    /// <param name="facing">Which way it looks, like that of a <see cref="Leg"/>.</param>
    /// <param name="height">How high the chest stands.</param>
    internal Vector2? RoomBefore(Vector2 at, float facing, float height)
    {
        if (MathF.Abs(OnGround(at, 0, height).Y - height) > 0.5f)
            return null;
        foreach (float aside in (ReadOnlySpan<float>)[0f, 0.5f, -0.5f])
        {
            (float sin, float cos) = MathF.SinCos(facing + aside);
            var to = at + new Vector2(-sin, -cos) * Steps;
            if (CanStand(to, height, out _))
                return to;
        }
        return null;
    }

    /// <summary>A chest turns out to be something else.</summary>
    /// <param name="look">What it looks like, as in <see cref="Shared.World.ChestLook.Details"/>.</param>
    /// <param name="struck">Someone hit it before it could bite.</param>
    internal Creature Wake(CreatureRules kind, Vector2 at, float height, float facing, uint look, in Person prey, bool struck, uint tick)
    {
        var to = RoomBefore(at, facing, height) ?? at + new Vector2(-MathF.Sin(facing), -MathF.Cos(facing)) * Steps;
        var c = new Creature(ids?.Invoke() ?? _nextId++, kind, (-2, 0), Leg.Standing(tick, at, facing, struck ? Stance.Stunned : Stance.Strikes) with { Strike = Strike.Overhead },
            MathF.Min(DangerRules.MostStronger, 1f + (rules.Danger?.Stronger ?? 0f) * DangerAt(at))) { Frame = frame, Look = look };
        (c.Home, c.Sat, c.Mood, c.Prey, c.Reached, c.Nearest, c.FirePatience, c.Busy) = (to, facing, Mood.Hunting, prey.Id, tick, float.MaxValue, tick, tick + WakesFor);
        _waking.Add((c, struck ? 0 : tick + BitesAfter, tick + (struck ? DazedFor : ClimbsAfter), to));
        return _all[c.Id] = c;
    }

    private void Emerge(uint tick)
    {
        for (int i = _waking.Count - 1; i >= 0; i--)
        {
            var (c, bites, climbs, to) = _waking[i];
            if (!_all.ContainsKey(c.Id))
            {
                _waking.RemoveAt(i);
                continue;
            }
            if (tick == bites)
            {
                c.Struck.Clear();
                (c.Ambushes, c.Strike) = (true, Strike.Slash);
                Strikes?.Invoke(c);
                c.Ambushes = false;
            }
            if (tick < climbs)
                continue;
            _waking.RemoveAt(i);
            (c.Busy, c.Reached) = (Math.Max(c.Busy, tick + 14), tick);
            Go(c, Leg.Between(tick, c.Trail.At(tick), to, 2.6f, Stance.Warns) with { Facing = c.Sat });
        }
    }

    /// <summary>Nobody is there to hunt, so it goes back and looks like any other chest.</summary>
    private void Hide(Creature c, uint tick, Vector2 here, IReadOnlyList<Person> people)
    {
        if (tick - c.CalmSince > HealTicks)
            c.Health = c.Most;
        if (tick >= c.NextStrike && Notices(c, here, people, Senses) is { } near)
        {
            Rouse(c, near, tick, here);
            return;
        }
        if (Vector2.Distance(here, c.Home) > 0.6f)
            Follow(c, tick, here, c.Home, 0.1f, c.Rules.Walk * 1.6f, Stance.Free);
        else if (c.Trail.Latest is var leg && leg.Stance != Stance.Lurks && leg.Over(tick))
            Go(c, Leg.Standing(tick, here, c.Sat, Stance.Lurks));
    }
}
