using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>What whoever steers a pirate ship wants: where to look, and how fast to go that way.</summary>
/// <param name="Heading">The yaw that the bow should have.</param>
/// <param name="Speed">In meters per second, less than 0 for backwards.</param>
internal readonly record struct Course(float Heading, float Speed, float Height);

/// <summary>How pirates fly. Only numbers go in and come out, so that all of it can be tried without a world.</summary>
internal static class Captain
{
    /// <summary>How near they must be to where they want to fire from before they turn their side to someone.</summary>
    private const float InPlace = 30f;
    /// <summary>Slower than this counts as standing still.</summary>
    private const float Still = 1.5f;
    private const float FastEnough = 40f;
    /// <summary>Whoever flies along with others only turns around for a place that is further behind than this.</summary>
    private const float TurnsBack = 90f;
    /// <summary>As slow as a ship can go that still turns as well as it can.</summary>
    private const float SlowTurn = 3f;

    public static float HeadingTo(Vector2 way) => MathF.Atan2(-way.X, -way.Y);
    public static Vector2 Ahead(float heading) => new(-MathF.Sin(heading), -MathF.Cos(heading));
    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
    private static float Turn(float from, float to) => MathF.IEEERemainder(to - from, MathF.Tau);

    /// <summary>Straight to a place.</summary>
    public static Course To(in Placed me, Vector3 goal)
    {
        Vector2 way = Flat(goal - me.Middle);
        return new Course(way.Length() > 1f ? HeadingTo(way) : me.Yaw, FastEnough, goal.Y);
    }

    /// <summary>Keeps to a place that moves, and looks the same way as whoever it belongs to once it is there.</summary>
    /// <param name="lead">Whoever it belongs to, whom the ship must not get in the way of.</param>
    /// <param name="room">How far it keeps from their middle.</param>
    public static Course Along(in Placed me, Vector3 place, Vector3 moving, float yaw, Vector3 lead, float room)
    {
        Vector2 speed = Flat(moving), to = Flat(place - me.Middle), off = Flat(me.Middle - lead);
        // A place behind it comes to it by itself if it only slows down. Turning around would take so long that they are far away afterwards.
        Vector2 way = speed + to * 0.12f;
        float near = off.Length();
        if (near < room && near > 0.1f)
            way += off / near * (room - near) * 0.3f;
        // Unless it is far away, it therefore keeps going more or less their way.
        Vector2 ahead = Ahead(yaw), across = new(-ahead.Y, ahead.X);
        float beside = Vector2.Dot(way, across), on = Vector2.Dot(way, ahead);
        if (to.Length() < TurnsBack && on < MathF.Abs(beside) * 0.5f)
            way = across * beside + ahead * MathF.Abs(beside) * 0.5f;
        float fast = MathF.Min(way.Length(), FastEnough);
        if (fast < Still || to.Length() < 8f && near >= room)
            return new Course(yaw + Closer(yaw, to, 0.35f), Math.Clamp(Vector2.Dot(way, Ahead(yaw)), -1f, FastEnough), place.Y);
        // The slower it goes, the less room it takes to turn.
        float heading = HeadingTo(way);
        return new Course(heading, MathF.Abs(Turn(me.Yaw, heading)) > (near < room ? 1.6f : 0.8f) ? MathF.Min(fast, SlowTurn) : fast, place.Y);
    }

    /// <summary>Beside someone, with one side toward them, and as fast as they are.</summary>
    /// <param name="range">How far beside them.</param>
    /// <param name="side">Which of its own sides, 1 for the right and -1 for the left, or 0 for whichever it is already.</param>
    public static Course Beside(in Placed me, Vector3 prey, Vector3 moving, float range, int side = 0)
    {
        Vector2 off = Flat(me.Middle - prey), speed = Flat(moving);
        float fast = speed.Length();
        off = off.Length() > 1f ? off : Vector2.UnitX;
        if (fast < Still)
        {
            Vector2 out2 = Vector2.Normalize(off), place = Flat(prey) + out2 * range, gap = place - Flat(me.Middle);
            if (gap.Length() > InPlace)
                return new Course(HeadingTo(gap), FastEnough, prey.Y);
            // Either side will do, so whichever takes less turning.
            float right = HeadingTo(new Vector2(-out2.Y, out2.X)), left = HeadingTo(new Vector2(out2.Y, -out2.X));
            float heading = MathF.Abs(Turn(me.Yaw, right)) < MathF.Abs(Turn(me.Yaw, left)) ? right : left;
            return new Course(heading + Closer(heading, gap, 0.4f), Math.Clamp(Vector2.Dot(gap, Ahead(heading)) * 0.15f, -1f, 2f), prey.Y);
        }
        Vector2 along = speed / fast, across = new(-along.Y, along.X);
        float on = Vector2.Dot(off, across) < 0f ? -1f : 1f;
        Vector2 to = Flat(prey) + across * on * range + speed * 2f - Flat(me.Middle);
        if (side != 0 && on == side)
            // They have to be on its other side, so it falls back and crosses behind them.
            to = Flat(prey) - across * side * range * 0.8f - along * range * 0.9f + speed * 2f - Flat(me.Middle);
        if (to.Length() > InPlace + fast * 2f)
            return new Course(HeadingTo(to), FastEnough, prey.Y);
        float with = HeadingTo(along);
        return new Course(with + Closer(with, to, 0.35f), MathF.Max(0.5f, fast + Vector2.Dot(to, along) * 0.15f), prey.Y);
    }

    /// <summary>In a circle around someone who hardly moves, so that one side always points at them and nobody can aim well at the ship itself.</summary>
    /// <param name="side">The side that points at them: 1 for the right and -1 for the left.</param>
    public static Course Orbit(in Placed me, Vector3 prey, Vector3 moving, float range, int side, float pace)
    {
        Vector2 to = Flat(prey - me.Middle);
        float far = to.Length();
        to = far > 1f ? to / far : Vector2.UnitX;
        // Much too near, it gets away first, whichever side that shows them.
        float inward = far < range * 0.85f ? -1.6f : Math.Clamp((far - range) * 0.03f, -0.6f, 2f);
        Vector2 along = new(side * to.Y, -side * to.X), way = Vector2.Normalize(along + to * inward);
        // To show them its other side it turns away from them, and never right across their bow.
        float turn = Turn(me.Yaw, HeadingTo(way)), past = Turn(me.Yaw, HeadingTo(to));
        if (far < range * 1.8f && MathF.Abs(turn) > 1f && MathF.Sign(past) == MathF.Sign(turn) && MathF.Abs(past) < MathF.Abs(turn))
            way = Ahead(me.Yaw - MathF.Sign(turn) * 1.5f);
        // The slower it goes, the less room that takes.
        if (far < range * 1.8f && MathF.Abs(turn) > 1f)
            pace = MathF.Min(pace, SlowTurn);
        Vector2 speed = way * (far > range * 2f ? FastEnough : pace) + Flat(moving);
        return new Course(HeadingTo(speed), speed.Length(), prey.Y);
    }

    /// <summary>Away from someone, as fast as it goes.</summary>
    public static Course From(in Placed me, Vector3 threat, float height)
    {
        Vector2 way = Flat(me.Middle - threat);
        return new Course(way.Length() > 1f ? HeadingTo(way) : me.Yaw, FastEnough, height);
    }

    /// <summary>On which side of a ship a place is: 1 for the right and -1 for the left.</summary>
    public static int SideOf(in Placed me, Vector3 there) => me.ToLocal(there).X >= 0f ? 1 : -1;

    /// <summary>A little to the side that a place is on.</summary>
    private static float Closer(float heading, Vector2 to, float most)
    {
        Vector2 ahead = Ahead(heading), left = new(ahead.Y, -ahead.X);
        return Math.Clamp(Vector2.Dot(to, left) * 0.012f, -most, most);
    }

    /// <summary>Another heading, if something round is in the way.</summary>
    /// <param name="room">How far from its middle the ship has to stay.</param>
    public static float Around(in Placed me, float heading, Vector2 middle, float room, float looks)
    {
        Vector2 to = middle - Flat(me.Middle);
        float far = to.Length();
        if (far < 0.1f || far > room + looks)
            return heading;
        float at = HeadingTo(to), off = Turn(at, heading);
        // The nearer it already is, the more it turns away.
        float wide = far <= room ? MathF.PI / 2f + 0.6f * (1f - far / room) : MathF.Asin(room / far);
        return MathF.Abs(off) >= wide ? heading : at + (off >= 0f ? wide : -wide);
    }

    /// <summary>Which way to turn the wheel: 1 to the right, -1 to the left, 0 for straight on. It begins to turn back in time.</summary>
    public static int Rudder(in Placed me, float heading, float twist)
    {
        float left = Turn(me.Yaw, heading) - me.Spin * MathF.Abs(me.Spin) / (2f * twist);
        return MathF.Abs(left) < 0.05f ? 0 : left > 0f ? -1 : 1;
    }

    /// <param name="before">What it was until now, so that it doesn't change all the time.</param>
    public static int Height(float now, float wanted, int before)
    {
        float up = wanted - now;
        return MathF.Abs(up) < (before != 0 && MathF.Sign(up) == before ? 0.7f : 2.5f) ? 0 : MathF.Sign(up);
    }

    /// <summary>How far to open the throttle to fly this fast, in steps of a tenth.</summary>
    /// <param name="push">What sails and engines do at full throttle, compared with what the ship weighs.</param>
    public static float Throttle(float speed, float top, float push)
    {
        float share = Math.Clamp(MathF.Abs(speed) / top, 0f, 0.95f), needs = push > 0f ? share / (1f - share) / push : 0f;
        return MathF.Round(Math.Clamp(MathF.Sign(speed) * needs, -0.3f, 1f) * 10f) / 10f;
    }
}
