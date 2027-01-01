using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>
/// Whoever stays low can get near animals and enemies before they notice: nearer from behind than from in front, and nearer still in grass. Once one of
/// them is after someone, or runs from them, none of that helps any more.
/// </summary>
public sealed partial class WorldCreatures
{
    /// <summary>How much of the usual distance is left at which they notice someone who sneaks: from in front and from behind. From there even a horse, which notices everything, lets them come as near as a blade gets.</summary>
    private const float SneaksAhead = 0.5f, SneaksBehind = 0.1f;
    /// <summary>The same for grass, on top of that, and the least of all together.</summary>
    private const float InGrass = 0.6f, LeastSeen = 0.06f;
    /// <summary>How far to the side they still see: the cosine of the angle.</summary>
    private const float SeesCos = 0.1f;
    /// <summary>For how long one looks out after it was hurt.</summary>
    private const uint AlertTicks = 12 * SimConfig.TickRate;

    /// <summary>Whether a place is in front of one, where it would see someone.</summary>
    private static bool Faces(Creature c, Vector2 here, Vector2 at)
    {
        Vector2 to = at - here;
        (float sin, float cos) = MathF.SinCos(c.Trail.Latest.Facing);
        return to.Length() is > 0.1f and var far && Vector2.Dot(to, new Vector2(-sin, -cos)) > SeesCos * far;
    }

    /// <summary>Whether one knows that somebody is there, so that hiding from it is over.</summary>
    private static bool IsAlert(Creature c, uint tick) => c.Mood != Mood.Calm || c.RunsSince != 0 || c.StrikeAt != 0 || c.RushesUntil != 0 || tick < c.StampedesUntil || c.HurtAt != 0 && tick - c.HurtAt < AlertTicks;

    /// <summary>What part of its usual distance one notices someone at.</summary>
    private float SeenOf(Creature c, Vector2 here, in Person p)
    {
        float seen = 1f - p.Hidden;
        if (!p.Sneaks || IsAlert(c, _now))
            return seen;
        seen *= Faces(c, here, p.Flat) ? SneaksAhead : SneaksBehind;
        return MathF.Max(LeastSeen, p.InGrass ? seen * InGrass : seen);
    }

    /// <summary>Whoever seems to be nearest to one.</summary>
    private (Vector2 Where, float Distance) NearestTo(Vector2 at, Creature c, IReadOnlyList<Person> people)
    {
        (Vector2 Where, float Distance) best = (default, float.MaxValue);
        foreach (var p in people)
            if (Seems(c, at, p) is var distance && distance < best.Distance)
                best = (p.Flat, distance);
        return best;
    }

    /// <summary>How far away someone seems to be to one of them. Whoever is hidden well counts as further away.</summary>
    private float Seems(Creature c, Vector2 here, in Person p) => Vector2.Distance(here, p.Flat) / SeenOf(c, here, p);

    /// <summary>Whether one of a crew sees someone aboard who sneaks.</summary>
    private bool Discovers(Creature c, Vector2 here, in Person p) => Seems(c, here, p) < c.Rules.Alarm && !wall(OnGround(here, c) + new Vector3(0f, 1.5f, 0f), p.At + new Vector3(0f, 0.9f, 0f));

    /// <summary>Whether one has no idea that someone is there, who sneaks up to it or aims at it. Then a blow does far more.</summary>
    public bool IsUnaware(Creature c, in Person by, uint tick)
    {
        if (!by.Sneaks || IsMimic(c.Rules.Kind) || c.Penned > 0f || IsAlert(c, tick))
            return false;
        // Those who just gave up on someone are still on the lookout.
        if (!c.Asleep && c.Rules.Attack != null && tick < c.NextStrike)
            return false;
        var here = c.Trail.At(tick);
        // Not everyone runs or fights as soon as they see someone, but they have seen them all the same.
        return c.Asleep || c.Trail.Latest.Stance == Stance.Sleeps || !Faces(c, here, by.Flat) || Seems(c, here, by) > c.Rules.Alarm;
    }
}
