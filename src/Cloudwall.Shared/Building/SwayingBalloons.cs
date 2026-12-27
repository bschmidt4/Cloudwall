using System.Numerics;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.Building;

/// <summary>
/// The balloons of one ship as they are seen: they are drawn upward, hang back while the ship flies on, swing when it turns, give way to the
/// wind, to people and to each other, and pull on ropes that bend. Only for the eye, so each player has their own.
/// </summary>
public sealed class SwayingBalloons
{
    /// <summary>How many points a rope has.</summary>
    public const int Points = 9;
    private const float Longest = 1f / 60f, Lift = 9f, Air = 0.9f, MostAir = 3.5f, Rests = 0.7f, Home = 0.5f, Heavy = 5f, Fastest = 40f, MostOff = 1.7f, Shoves = 60f;

    private uint[] _ids = [];
    private Vector3[] _ties = [], _rest = [], _speeds = [], _local = [];
    private SolidBox[][] _near = [];
    private Vector3[][] _before = [];
    private Placed? _last;

    public int Count => _ids.Length;
    public IReadOnlyList<uint> Ids => _ids;
    /// <summary>The middle of each one, in the world.</summary>
    public Vector3[] Balls { get; private set; } = [];
    /// <summary>From where each is tied to the lower end of the balloon, in the world.</summary>
    public Vector3[][] Ropes { get; private set; } = [];

    /// <summary>Call when something was built or broke. Those that were there already go on from where they are.</summary>
    public void Rig(Building hull)
    {
        var old = _ids.Select((id, i) => (id, i)).ToDictionary(o => o.id, o => (Ball: Balls[o.i], Speed: _speeds[o.i], Rope: Ropes[o.i], Before: _before[o.i]));
        var all = hull.Floating.OrderBy(f => f.Key).ToList();
        _ids = [.. all.Select(f => f.Key)];
        _ties = [.. all.Select(f => f.Value.Tie)];
        _rest = [.. all.Select(f => f.Value.Middle)];
        _near = [.. _ties.Select(hull.SolidNear)];
        _local = new Vector3[_ids.Length];
        (Balls, _speeds, Ropes, _before) = (new Vector3[_ids.Length], new Vector3[_ids.Length], new Vector3[_ids.Length][], new Vector3[_ids.Length][]);
        for (int i = 0; i < _ids.Length; i++)
            if (old.TryGetValue(_ids[i], out var was))
                (Balls[i], _speeds[i], Ropes[i], _before[i]) = (was.Ball, was.Speed, was.Rope, was.Before);
            else
                (Ropes[i], _before[i]) = (new Vector3[Points], new Vector3[Points]);
        if (_last is { } on)
            for (int i = 0; i < _ids.Length; i++)
                if (!old.ContainsKey(_ids[i]))
                {
                    // A new one rises from where it was tied.
                    Calm(i, on);
                    Balls[i] = on.ToWorld(_ties[i] + (_rest[i] - _ties[i]) * 0.5f);
                }
    }

    private void Calm(int i, in Placed on)
    {
        (Balls[i], _speeds[i]) = (on.ToWorld(_rest[i]), on.Speed);
        Vector3 tie = on.ToWorld(_ties[i]), end = EndOf(tie, Balls[i]);
        for (int k = 0; k < Points; k++)
            Ropes[i][k] = _before[i][k] = Vector3.Lerp(tie, end, k / (Points - 1f));
    }

    /// <summary>Something hit it.</summary>
    public void Hit(uint id, Vector3 push)
    {
        if (Array.IndexOf(_ids, id) is >= 0 and var i)
            _speeds[i] += push;
    }

    /// <summary>Which way is up for a balloon that pulls on its rope.</summary>
    public static Vector3 UpOf(Vector3 tie, Vector3 ball) => Vector3.Normalize((ball - tie) / Balloons.Reach + new Vector3(0f, 0.15f, 0f));

    private static Vector3 EndOf(Vector3 tie, Vector3 ball) => ball - UpOf(tie, ball) * Balloons.Below;

    /// <param name="on">Where the ship is now.</param>
    /// <param name="passed">Seconds since the last time.</param>
    /// <param name="wind">In meters per second.</param>
    /// <param name="people">Where the feet of those are that may push them aside.</param>
    /// <param name="clock">For gusts.</param>
    public void Move(in Placed on, float passed, Vector3 wind, IReadOnlyList<Vector3> people, double clock)
    {
        var from = _last;
        _last = on;
        // Seen for the first time, or after it was somewhere else entirely
        if (from is not { } was || !(Vector3.Distance(was.Middle, on.Middle) < 1f + Fastest * passed) || passed > 0.3f)
        {
            for (int i = 0; i < _ids.Length; i++)
                Calm(i, on);
            return;
        }
        if (passed <= 0f)
            return;
        // As many as it takes, but always up to this very moment, or they would tremble beside the ship.
        int steps = (int)MathF.Ceiling(passed / Longest);
        float turned = MathF.IEEERemainder(on.Yaw - was.Yaw, MathF.Tau);
        var before = was;
        for (int s = 1; s <= steps; s++)
        {
            float part = s / (float)steps;
            var there = new Placed(Vector3.Lerp(was.Middle, on.Middle, part), was.Yaw + turned * part, on.Speed, on.Spin);
            Step(before, there, passed / steps, wind, people, clock);
            before = there;
        }
    }

    private void Step(in Placed before, in Placed on, float dt, Vector3 wind, IReadOnlyList<Vector3> people, double clock)
    {
        var old = (Vector3[])Balls.Clone();
        for (int i = 0; i < Balls.Length; i++)
        {
            float phase = (float)(clock * 0.7 % (Math.Tau * 100)) + _ids[i] * 1.7f;
            var air = wind * (1f + 0.6f * MathF.Sin(phase)) + new Vector3(MathF.Sin(phase * 0.61f), 0.5f * MathF.Sin(phase * 0.83f), MathF.Cos(phase * 0.47f)) * 0.8f;
            Vector3 home = on.ToWorld(_rest[i]), ship = (home - before.ToWorld(_rest[i])) / dt, drag = (air - ship) * Air;
            // Never so far aside that shots would miss what they are aimed at
            if (drag.Length() is var hard && hard > MostAir)
                drag *= MostAir / hard;
            _speeds[i] += (drag + new Vector3(0f, Lift, 0f) + (ship - _speeds[i]) * Rests + (home - Balls[i]) * Home) * dt;
            foreach (var feet in people)
            {
                Vector3 body = feet with { Y = Math.Clamp(Balls[i].Y, feet.Y + 0.35f, feet.Y + 1.45f) }, off = Balls[i] - body;
                const float room = Balloons.Radius + 0.3f;
                if (off.Length() is var far && far < room && far > 1e-3f)
                    _speeds[i] += off * (room / far - 1f) * Shoves * dt;
            }
            Balls[i] += _speeds[i] * dt;
            _local[i] = on.ToLocal(Balls[i]);
        }
        Balloons.Settle(_local, _ties, _near);
        for (int i = 0; i < Balls.Length; i++)
        {
            Vector3 off = _local[i] - _rest[i];
            if (off.Length() is var far && far > MostOff)
                _local[i] = _rest[i] + off * (MostOff / far);
            Balls[i] = on.ToWorld(_local[i]);
            _speeds[i] = (Balls[i] - old[i]) / dt;
            if (_speeds[i].Length() is var fast && fast > Fastest)
                _speeds[i] *= Fastest / fast;
            Hang(Ropes[i], _before[i], on.ToWorld(_ties[i]), Balls[i], dt);
        }
    }

    /// <summary>Moves a rope between where it is tied and its balloon.</summary>
    private static void Hang(Vector3[] rope, Vector3[] before, Vector3 tie, Vector3 ball, float dt)
    {
        const float link = Balloons.Rope / (Points - 1);
        Vector3 end = EndOf(tie, ball), along = tie - rope[0], shift = along - (rope[0] - before[0]);
        float keeps = MathF.Exp(-3f * dt);
        for (int k = 1; k < Points - 1; k++)
        {
            // Its swing as seen from the ship, most of which it keeps, and some of what the ship does all of a sudden
            Vector3 swing = rope[k] - before[k] - (rope[0] - before[0]);
            before[k] = rope[k];
            rope[k] += along + swing * keeps - shift * 0.8f - new Vector3(0f, Heavy * dt * dt, 0f);
        }
        before[0] = rope[0];
        for (int round = 0; round < 12; round++)
        {
            (rope[0], rope[^1]) = (tie, end);
            for (int k = 1; k < Points; k++)
            {
                Vector3 to = rope[k] - rope[k - 1];
                float far = to.Length();
                // It bends, but does not stretch.
                if (far <= link || far < 1e-4f)
                    continue;
                Vector3 pull = to * ((far - link) / far / 2f);
                (rope[k - 1], rope[k]) = (rope[k - 1] + pull, rope[k] - pull);
            }
        }
        (rope[0], rope[^1]) = (tie, end);
    }
}
