using System;
using Cloudwall.Shared;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// How people strike, guard and reel. Each strike is a path of the weapon, and hands, back and legs follow it. Whatever they do next goes on from how
/// they stood, so nothing jumps.
/// </summary>
public partial class CharacterView
{
    /// <summary>How someone holds a weapon, as seen from themselves: X to their right, Y up, and -Z ahead.</summary>
    private struct Hold3
    {
        /// <summary>Where the right hand is, where the weapon points, and which way the flat of it looks.</summary>
        public Vector3 Right, Blade, Side;
        /// <summary>Where the left hand is.</summary>
        public Vector3 Left;
        /// <summary>How much of all that comes from here and not from the clip they play, for the left hand and the legs as well.</summary>
        public float Arm, LeftArm, Legs;
        /// <summary>How far the back turns to the left, bends forward and leans to the right.</summary>
        public float Twist, Bend, Roll;
        /// <summary>How low they are, how far apart their feet, and how high the foot in front is.</summary>
        public float Sink, Stride, Lift;
        /// <summary>How much they keep their eyes on what is ahead, whatever the clip and their shoulders do.</summary>
        public float Eyes;

        public static Hold3 Mix(in Hold3 a, in Hold3 b, float t)
        {
            static Vector3 Way(Vector3 a, Vector3 b, float t)
            {
                var mixed = a.Lerp(b, t);
                // Right around, it goes over the top.
                return mixed.LengthSquared() < 0.02f ? (mixed + Vector3.Up * 0.2f).Normalized() : mixed.Normalized();
            }
            return new Hold3
            {
                Right = a.Right.Lerp(b.Right, t), Blade = Way(a.Blade, b.Blade, t), Side = Way(a.Side, b.Side, t), Left = a.Left.Lerp(b.Left, t),
                Arm = Mathf.Lerp(a.Arm, b.Arm, t), LeftArm = Mathf.Lerp(a.LeftArm, b.LeftArm, t), Legs = Mathf.Lerp(a.Legs, b.Legs, t),
                Twist = Mathf.Lerp(a.Twist, b.Twist, t), Bend = Mathf.Lerp(a.Bend, b.Bend, t), Roll = Mathf.Lerp(a.Roll, b.Roll, t),
                Sink = Mathf.Lerp(a.Sink, b.Sink, t), Stride = Mathf.Lerp(a.Stride, b.Stride, t), Lift = Mathf.Lerp(a.Lift, b.Lift, t), Eyes = Mathf.Lerp(a.Eyes, b.Eyes, t),
            };
        }
    }

    /// <param name="T">1 is where the weapon is raised as far as it goes, at 2 it lands, and at 3 they have hold of it again.</param>
    private readonly record struct Key3(float T, Vector3 Right, Vector3 Blade, Vector3 Side, float Twist, float Bend, float Sink, float Stride);

    private static readonly Vector3 Flat = Vector3.Down, Back2 = Vector3.Up, Edge = Vector3.Right;

    private static readonly Key3[][] Paths =
    [
        // Slash, from their right to their left and a little down
        [
            new(1f, new(0.42f, 1.42f, 0.16f), new(0.62f, 0.62f, 0.55f), Flat, -0.75f, -0.02f, 0.06f, 0.35f),
            new(1.45f, new(0.44f, 1.3f, -0.26f), new(0.96f, 0.2f, -0.1f), Flat, -0.25f, 0.08f, 0.09f, 0.6f),
            new(2f, new(0.12f, 1.16f, -0.52f), new(0.05f, -0.06f, -1f), Flat, 0.35f, 0.18f, 0.12f, 0.85f),
            new(2.12f, new(-0.24f, 1.06f, -0.42f), new(-0.92f, -0.2f, -0.35f), Flat, 0.7f, 0.2f, 0.12f, 0.9f),
            new(2.3f, new(-0.36f, 1.02f, -0.16f), new(-0.72f, -0.16f, 0.68f), Flat, 0.85f, 0.18f, 0.11f, 0.85f),
            new(3f, new(-0.3f, 1.04f, -0.2f), new(-0.75f, 0.05f, 0.4f), Flat, 0.55f, 0.1f, 0.07f, 0.5f),
        ],
        // The same way back
        [
            new(1f, new(-0.34f, 1.28f, -0.1f), new(-0.7f, 0.42f, 0.6f), Back2, 0.95f, 0.08f, 0.08f, 0.45f),
            new(1.45f, new(-0.26f, 1.24f, -0.4f), new(-0.97f, 0.16f, -0.2f), Back2, 0.5f, 0.12f, 0.1f, 0.6f),
            new(2f, new(0.1f, 1.18f, -0.54f), new(0.05f, 0f, -1f), Back2, -0.1f, 0.16f, 0.12f, 0.85f),
            new(2.12f, new(0.44f, 1.2f, -0.34f), new(0.94f, 0.12f, -0.3f), Back2, -0.55f, 0.12f, 0.12f, 0.9f),
            new(2.3f, new(0.54f, 1.24f, -0.02f), new(0.72f, 0.24f, 0.62f), Back2, -0.75f, 0.06f, 0.11f, 0.85f),
            new(3f, new(0.44f, 1.12f, -0.08f), new(0.6f, 0.3f, 0.2f), Back2, -0.4f, 0.04f, 0.06f, 0.5f),
        ],
        // Thrust: the whole body is behind it.
        [
            new(1f, new(0.32f, 1.16f, 0.24f), new(-0.08f, 0.03f, -1f), Edge, -0.95f, -0.04f, 0.1f, 0.35f),
            new(1.35f, new(0.3f, 1.2f, 0.12f), new(-0.08f, 0.02f, -1f), Edge, -0.7f, 0.06f, 0.12f, 0.6f),
            new(2f, new(0.08f, 1.34f, -0.6f), new(0f, 0f, -1f), Edge, 0.55f, 0.24f, 0.2f, 1.15f),
            new(2.1f, new(0.06f, 1.34f, -0.64f), new(0f, -0.01f, -1f), Edge, 0.65f, 0.27f, 0.21f, 1.2f),
            new(2.35f, new(0.08f, 1.3f, -0.58f), new(0f, -0.04f, -1f), Edge, 0.55f, 0.25f, 0.19f, 1.15f),
            new(3f, new(0.28f, 1.12f, -0.12f), new(-0.04f, 0.1f, -1f), Edge, -0.2f, 0.06f, 0.08f, 0.55f),
        ],
        // Overhead: up behind the head, and down with all their weight
        [
            new(0.5f, new(0.26f, 1.6f, -0.24f), new(0.05f, 1f, -0.1f), Edge, -0.2f, -0.06f, 0.02f, 0.25f),
            new(1f, new(0.12f, 1.88f, 0.08f), new(0f, 0.3f, 0.95f), Edge, -0.25f, -0.26f, 0f, 0.3f),
            new(1.5f, new(0.08f, 1.88f, -0.3f), new(0f, 0.92f, -0.4f), Edge, -0.05f, 0.02f, 0.05f, 0.6f),
            new(2f, new(0.04f, 1.2f, -0.6f), new(0f, -0.08f, -1f), Edge, 0.15f, 0.42f, 0.18f, 1f),
            new(2.1f, new(0.03f, 0.82f, -0.52f), new(0f, -0.62f, -0.78f), Edge, 0.2f, 0.62f, 0.26f, 1.05f),
            new(2.5f, new(0.03f, 0.8f, -0.5f), new(0f, -0.6f, -0.8f), Edge, 0.2f, 0.6f, 0.25f, 1.05f),
            new(3f, new(0.2f, 1f, -0.38f), new(0f, 0.05f, -1f), Edge, 0f, 0.2f, 0.1f, 0.6f),
        ],
    ];

    /// <summary>The same with bare hands. The left one strikes in the second, and both together in the last. The right one is told first and then the left one, in place of a blade.</summary>
    private static readonly Key3[][] Punches =
    [
        [
            new(1f, new(0.3f, 1.3f, 0.08f), new(-0.16f, 1.36f, -0.34f), Edge, -0.7f, 0f, 0.05f, 0.4f),
            new(2f, new(0.04f, 1.42f, -0.66f), new(-0.2f, 1.3f, -0.16f), Edge, 0.6f, 0.16f, 0.08f, 0.7f),
            new(2.25f, new(0f, 1.41f, -0.6f), new(-0.2f, 1.3f, -0.14f), Edge, 0.62f, 0.15f, 0.08f, 0.7f),
            new(3f, new(0.2f, 1.34f, -0.3f), new(-0.17f, 1.36f, -0.34f), Edge, 0f, 0.06f, 0.05f, 0.45f),
        ],
        [
            new(1f, new(0.18f, 1.36f, -0.32f), new(-0.3f, 1.3f, 0.06f), Edge, 0.65f, 0f, 0.05f, 0.4f),
            new(2f, new(0.22f, 1.32f, -0.16f), new(-0.02f, 1.43f, -0.66f), Edge, -0.55f, 0.15f, 0.08f, 0.7f),
            new(2.25f, new(0.22f, 1.32f, -0.14f), new(0.02f, 1.42f, -0.6f), Edge, -0.58f, 0.14f, 0.08f, 0.7f),
            new(3f, new(0.18f, 1.35f, -0.32f), new(-0.18f, 1.35f, -0.32f), Edge, 0f, 0.06f, 0.05f, 0.45f),
        ],
        // With the whole body, from the hip
        [
            new(1f, new(0.34f, 1.08f, 0.24f), new(-0.12f, 1.36f, -0.4f), Edge, -1f, 0.02f, 0.13f, 0.5f),
            new(2f, new(0.04f, 1.38f, -0.72f), new(-0.26f, 1.2f, 0.04f), Edge, 0.85f, 0.26f, 0.2f, 1.2f),
            new(2.35f, new(0.03f, 1.36f, -0.68f), new(-0.26f, 1.18f, 0.06f), Edge, 0.85f, 0.26f, 0.2f, 1.2f),
            new(3f, new(0.2f, 1.32f, -0.28f), new(-0.18f, 1.34f, -0.3f), Edge, 0f, 0.08f, 0.08f, 0.55f),
        ],
        // Both hands folded, from above
        [
            new(0.5f, new(0.12f, 1.6f, -0.32f), new(-0.08f, 1.6f, -0.32f), Edge, 0f, -0.04f, 0.02f, 0.3f),
            new(1f, new(0.07f, 1.98f, 0f), new(-0.07f, 1.98f, 0f), Edge, 0f, -0.28f, 0f, 0.3f),
            new(2f, new(0.05f, 1.26f, -0.6f), new(-0.05f, 1.26f, -0.6f), Edge, 0f, 0.42f, 0.16f, 0.95f),
            new(2.15f, new(0.05f, 0.92f, -0.52f), new(-0.05f, 0.92f, -0.52f), Edge, 0f, 0.6f, 0.23f, 1f),
            new(2.5f, new(0.05f, 0.92f, -0.5f), new(-0.05f, 0.92f, -0.5f), Edge, 0f, 0.58f, 0.22f, 1f),
            new(3f, new(0.18f, 1.25f, -0.3f), new(-0.18f, 1.25f, -0.3f), Edge, 0f, 0.12f, 0.08f, 0.55f),
        ],
    ];

    private enum Does3 : byte { Nothing, Strikes, Guards, Reels }

    private Does3 _fights;
    private Strike _strike;
    private StrikePhase _phase;
    /// <summary>Where on the path they are, and for how many seconds each part of it lasts.</summary>
    private float _along;
    private (float Raise, float Fall, float Follow) _lasts = (0.3f, 0.13f, 0.6f);
    /// <summary>What they stood like when they began something else, how long ago that was, and how long it takes to get from there to it.</summary>
    private Hold3 _began, _stance;
    private float _since = 1f, _takes = 0.2f;
    /// <summary>For how long they stand still after a blow, and how much time they have to make up for that.</summary>
    private float _stopped, _owes;
    /// <summary>How long they have been reeling.</summary>
    private float _reels;
    private bool _fists = true, _bothHands, _longShaft, _lands;
    private float _bladeLength = 1f;
    /// <summary>How far a blow throws them, and how fast: forward and to their left, and how far it turns them.</summary>
    private Vector3 _jolt, _jolting;
    /// <summary>1 when they turned a blow aside, and then less.</summary>
    private float _turnsAside;
    private Trail3? _trail;

    /// <summary>Shows a strike, by what is known of it.</summary>
    /// <param name="swing">What the weapon needs from one strike to the next, in ticks.</param>
    /// <param name="raise">For how long it goes up, in seconds, or 0 to go by the weapon.</param>
    public void Strikes(Strike strike, StrikePhase phase, int swing, float raise = 0f)
    {
        if (!_weapon && !_fists)
            phase = StrikePhase.None;
        // News of what is over already
        if (phase == _phase && (phase == StrikePhase.None || strike == _strike) || _lands && phase is StrikePhase.Raises or StrikePhase.Falls && strike == _strike)
            return;
        bool starts = phase == StrikePhase.Raises || phase != StrikePhase.None && (_phase == StrikePhase.None || strike != _strike);
        (_strike, _phase, _lands) = (strike, phase, false);
        if (phase == StrikePhase.None)
            return;
        if (starts)
        {
            _lasts = (raise > 0f ? raise : strike.RaiseTicks(swing) * SimConfig.TickDelta, Shared.Sim.Strikes.FallTicks * SimConfig.TickDelta, strike.RestTicks(swing) * SimConfig.TickDelta);
            _owes = 0f;
            _along = phase switch { StrikePhase.Raises => 0f, StrikePhase.Falls => 1f, _ => 2f };
            Go3(Does3.Strikes, _lasts.Raise * 0.9f);
        }
        // Whatever is left of the part before is made up for.
        else if (phase == StrikePhase.Falls)
            _along = Mathf.Max(_along, 1f);
        if (phase == StrikePhase.Falls)
            Swish();
    }

    /// <summary>Holds them somewhere along a strike, to be looked at.</summary>
    public void Halt(Strike strike, float along)
    {
        if (_fights != Does3.Strikes)
            Go3(Does3.Strikes, 0.01f);
        (_strike, _phase, _along) = (strike, StrikePhase.Raises, along);
    }

    private void Swish()
    {
        if (!IsInsideTree())
            return;
        Sounds.At(_strike == Strike.Overhead ? "swing-heavy" : "swing", GlobalPosition + Vector3.Up * 1.3f, _fists ? -4f : _strike == Strike.Overhead ? 2f : 1f, _strike switch { Strike.Thrust => 1.18f, Strike.Backslash => 1.06f, Strike.Overhead => 0.92f, _ => 1f });
        Scenery.Ripples.Hit(GlobalPosition + GlobalBasis * new Vector3(0f, 0f, -0.9f), 3f, 0.25f, deep: 1.6f);
    }

    /// <summary>Their blow landed just now, though they are shown a moment in the past. The weapon gets there at once.</summary>
    public void Lands()
    {
        if (_fights != Does3.Strikes || _along >= 2f)
            return;
        if (_phase == StrikePhase.Raises)
            Swish();
        (_phase, _lands) = (StrikePhase.Falls, true);
        _along = Mathf.Max(_along, 1f);
        _lasts.Fall = 0.05f;
    }

    /// <summary>They stop for a moment, as the blow meets something.</summary>
    public void Stop(float seconds)
    {
        // Not on the way there.
        if (_lands && _fights == Does3.Strikes)
            _along = Mathf.Max(_along, 2f);
        if (_stopped < seconds)
        {
            _owes += seconds - _stopped;
            _stopped = seconds;
        }
    }

    /// <summary>A blow throws them.</summary>
    /// <param name="way">Where it pushes them, in the world.</param>
    /// <param name="hard">1 for a plain one.</param>
    public void Jolt(Vector3 way, float hard)
    {
        if (!IsInsideTree())
            return;
        var turned = GlobalBasis.Orthonormalized().Inverse() * way with { Y = 0f };
        if (turned.LengthSquared() < 1e-4f)
            return;
        turned = turned.Normalized();
        _jolting += new Vector3(-turned.Z, turned.X, (GetInstanceId() & 1) == 0 ? 0.8f : -0.8f) * 7f * hard;
    }

    /// <summary>They turned a blow aside with what they hold.</summary>
    public void TurnAside() => _turnsAside = 1f;

    private void Go3(Does3 does, float takes)
    {
        (_fights, _since, _takes, _began) = (does, 0f, Mathf.Max(takes, 0.03f), _stance);
    }

    private static Hold3 On(Key3[] path, float t)
    {
        // It gets faster until it lands.
        if (t is > 1f and < 2f)
            t = 1f + Mathf.Pow(t - 1f, 1.5f);
        int i = 0;
        while (i < path.Length - 2 && t >= path[i + 1].T)
            i++;
        if (t <= path[0].T)
            return Of(path[0], path[0], path[0], path[0], 0f);
        return Of(path[Math.Max(0, i - 1)], path[i], path[i + 1], path[Math.Min(path.Length - 1, i + 2)], Mathf.Min(1f, (t - path[i].T) / (path[i + 1].T - path[i].T)));

        // Through all of them, without a corner anywhere
        static Hold3 Of(in Key3 before, in Key3 a, in Key3 b, in Key3 after, float u)
        {
            float span = b.T - a.T, into = MathF.Max(b.T - before.T, 1e-3f), out2 = MathF.Max(after.T - a.T, 1e-3f), u2 = u * u, u3 = u2 * u;
            (float pa, float ma, float pb, float mb) = (2f * u3 - 3f * u2 + 1f, u3 - 2f * u2 + u, -2f * u3 + 3f * u2, u3 - u2);
            float One(float p, float x, float y, float n) => pa * x + ma * (y - p) / into * span + pb * y + mb * (n - x) / out2 * span;
            Vector3 All(Vector3 p, Vector3 x, Vector3 y, Vector3 n) => new(One(p.X, x.X, y.X, n.X), One(p.Y, x.Y, y.Y, n.Y), One(p.Z, x.Z, y.Z, n.Z));
            return new Hold3
            {
                Right = All(before.Right, a.Right, b.Right, after.Right), Blade = All(before.Blade, a.Blade, b.Blade, after.Blade), Side = a.Side, Arm = 1f, Legs = 1f,
                Twist = One(before.Twist, a.Twist, b.Twist, after.Twist), Bend = One(before.Bend, a.Bend, b.Bend, after.Bend), Sink = One(before.Sink, a.Sink, b.Sink, after.Sink), Stride = One(before.Stride, a.Stride, b.Stride, after.Stride),
            };
        }
    }

    /// <summary>How much time passes for them: none while a blow stops them, and a little more afterwards.</summary>
    private float Passes(float delta)
    {
        if (_stopped > 0f)
        {
            _stopped -= delta;
            return 0f;
        }
        if (_owes <= 0f)
            return delta;
        float more = Mathf.Min(_owes, delta * 0.7f);
        _owes -= more;
        return delta + more;
    }

    /// <summary>Comes after everything else that moves the arms.</summary>
    /// <param name="delta">Without what a blow stops.</param>
    private void Fight(float delta)
    {
        bool reels = (_flags & MoveFlags.Staggered) != 0 && !_down, guards = _guarding && _weapon, busy = _down || _glider != null || _load != null || (_flags & (MoveFlags.Swimming | MoveFlags.Climbing)) != 0 || _rolls > 0f || Flows;
        var wants = busy ? Does3.Nothing : reels ? Does3.Reels : _phase != StrikePhase.None ? Does3.Strikes : guards ? Does3.Guards : Does3.Nothing;
        if (wants != _fights)
        {
            if (wants == Does3.Reels)
                _reels = 0f;
            Go3(wants, wants switch { Does3.Reels => 0.11f, Does3.Guards => 0.1f, Does3.Strikes => 0.15f, _ => busy ? 0.08f : 0.28f });
        }
        // A spring that swings past the middle once
        for (float left = delta; left > 0f; left -= 0.01f)
        {
            float step = Mathf.Min(left, 0.01f);
            _jolting += (-_jolt * 190f - _jolting * 17f) * step;
            _jolt += _jolting * step;
        }
        _jolt = _jolt.LimitLength(0.75f);
        _turnsAside = Mathf.MoveToward(_turnsAside, 0f, delta * 2.6f);
        _since += delta;
        float before = _along;
        if (_fights == Does3.Strikes)
        {
            // It waits at the top until the blow comes, and at the end until they are free.
            float most = _phase switch { StrikePhase.Raises => 1f, StrikePhase.Falls => 2f, _ => 3f };
            float left = delta;
            while (left > 1e-5f && _along < most)
            {
                float lasts = _along < 1f ? _lasts.Raise : _along < 2f ? _lasts.Fall : _lasts.Follow, end = Mathf.Min(most, Mathf.Floor(_along + 1e-4f) + 1f), need = (end - _along) * lasts;
                if (need > left)
                {
                    _along += left / lasts;
                    break;
                }
                (_along, left) = (end, left - need);
            }
        }
        Vector3 hand = _body.PoseOf(_rightHand).Origin, other = _body.PoseOf(_leftHand).Origin;
        var hangs = new Hold3 { Right = hand, Left = other, Blade = -_grip.Basis.Z.Normalized(), Side = _grip.Basis.X.Normalized() };
        float mix = Mathf.Min(1f, _since / _takes);
        if (_fights == Does3.Nothing && mix >= 1f && _jolt.LengthSquared() < 1e-6f && _jolting.LengthSquared() < 1e-4f)
        {
            _stance = hangs;
            _trail?.Fade(delta);
            Clench(0f);
            return;
        }
        var goal = _fights switch { Does3.Strikes => On((_fists ? Punches : Paths)[(int)_strike], _along), Does3.Guards => Guarding3(), Does3.Reels => Reeling3(hangs, delta), _ => hangs };
        bool rides = _rides != null, moves = new Vector2(_pace.X, _pace.Z).Length() > 0.7f;
        if (_fights == Does3.Strikes)
        {
            if (_fists)
                (goal.Left, goal.LeftArm, goal.Blade, goal.Side) = (goal.Blade, 1f, hangs.Blade, hangs.Side);
            else
                goal.Blade = goal.Blade.Normalized();
            // Whoever walks with a raised weapon still walks.
            goal.Legs = _along < 1f && moves ? 0f : 1f;
            goal.Lift = _along is > 1f and < 2f ? 0.13f * Mathf.Sin((_along - 1f) * Mathf.Pi) : 0f;
        }
        if (_fights is Does3.Strikes or Does3.Guards && !_fists)
            LeftHand(ref goal);
        goal.Eyes = _fights switch { Does3.Strikes or Does3.Guards => 1f, Does3.Reels => 0.5f, _ => 0f };
        if (rides || !_stands)
            (goal.Legs, goal.Sink) = (0f, 0f);
        _stance = mix >= 1f ? goal : Hold3.Mix(_began, goal, Mathf.SmoothStep(0f, 1f, mix));
        Show3(_stance, hangs);
        float fists = _fists && (_fights == Does3.Strikes || _began.Arm > 0f) ? _stance.Arm : 0f;
        Clench(fists);
        if (fists > 0f)
            foreach (var (elbow, wrist, tip) in new[] { (_rightElbow, _rightHand, _rightTip), (_leftElbow, _leftHand, _leftTip) })
                _body.Point(wrist, tip, _body.PoseOf(wrist).Origin - _body.PoseOf(elbow).Origin, fists);
        if (_trail == null && _weapon)
        {
            _trail = new Trail3 { TopLevel = true };
            AddChild(_trail);
        }
        // Only where it cuts
        bool cuts = _weapon && _fights == Does3.Strikes && _along > 1.25f && before < 2.3f && delta > 0f;
        _trail?.Step(cuts ? (_grip.ToGlobal(new Vector3(0f, 0f, -_bladeLength)), _grip.ToGlobal(new Vector3(0f, 0f, -_bladeLength * (_strike == Strike.Thrust ? 0.8f : 0.45f)))) : null, delta, _strike == Strike.Overhead);
    }

    /// <summary>The left hand holds on as well if the weapon needs that, or if nothing else is in it and the blow is a hard one.</summary>
    private void LeftHand(ref Hold3 hold)
    {
        if (_longShaft)
            // The right one is the one behind.
            hold.Right -= hold.Blade * 0.24f;
        bool grips = _bothHands || _shield == null && (_fights == Does3.Guards || _strike == Strike.Overhead);
        hold.LeftArm = 1f;
        if (grips)
            // Behind the right one on a sword, and further ahead on a shaft
            hold.Left = hold.Right + hold.Blade * (_longShaft ? 0.42f : -0.13f);
        else if (_shield != null)
            hold.Left = new Vector3(-0.2f, 1.18f, -0.34f);
        else
        {
            // It swings the other way, for balance.
            float out2 = Mathf.Clamp(hold.Twist, -1f, 1f);
            hold.Left = new Vector3(-0.4f - 0.05f * out2, 1.12f - 0.05f * out2, -0.18f + 0.42f * out2);
        }
    }

    private Hold3 Guarding3()
    {
        float push = _turnsAside * _turnsAside;
        if (_shield != null)
            return new Hold3
            {
                Right = new(0.36f, 1.04f, -0.02f), Blade = new Vector3(0.1f, 0.45f, -1f).Normalized(), Side = Edge, Arm = 1f, Legs = Walks ? 0f : 1f, Twist = -0.35f + 0.5f * push, Bend = 0.1f, Sink = 0.07f, Stride = 0.5f,
            };
        // Across the chest, and out to the side against a blow
        return new Hold3
        {
            Right = new Vector3(0.28f, 1.2f, -0.4f) + new Vector3(0.1f, 0.16f, -0.12f) * push, Blade = (new Vector3(-0.72f, 0.72f, -0.16f) + new Vector3(0.9f, 0.3f, -0.3f) * push).Normalized(), Side = new Vector3(0.3f, 0.2f, 1f).Normalized(),
            Arm = 1f, Legs = Walks ? 0f : 1f, Twist = -0.15f - 0.45f * push, Bend = 0.06f - 0.12f * push, Sink = 0.06f, Stride = 0.5f + 0.2f * push,
        };
    }

    private float _strafes;

    /// <summary>Whoever walks to the side turns the hips that way, or their feet would slide. The back stays turned to the other.</summary>
    private void Strafe(float delta)
    {
        float over = new Vector2(_pace.X, _pace.Z).Length(), wants = 0f;
        if (over > 0.5f && _stands && !_down && !Sits && !Flows && _rides == null && _rolls <= 0f && _body.Clip is "walk" or "run")
        {
            // Backwards, the clip runs the other way around.
            bool back = -_pace.Z < -0.3f * over;
            wants = Mathf.Clamp(back ? Mathf.Atan2(_pace.X, _pace.Z) : Mathf.Atan2(-_pace.X, -_pace.Z), -1.2f, 1.2f);
            if (Mathf.Abs(wants) < 0.15f)
                wants = 0f;
        }
        _strafes = Mathf.Lerp(_strafes, wants, 1f - Mathf.Exp(-11f * delta));
        if (Mathf.Abs(_strafes) < 0.01f)
            return;
        _body.Turn(_straight[0], new Quaternion(Vector3.Up, _strafes));
        _body.Turn(_waist, new Quaternion(Vector3.Up, -_strafes * 0.55f));
        _body.Turn(_chest, new Quaternion(Vector3.Up, -_strafes * 0.45f));
    }

    private bool Walks => new Vector2(_pace.X, _pace.Z).Length() > 0.5f;

    /// <summary>Thrown back with the arms wide open, and then bent over until they have found their feet again.</summary>
    private Hold3 Reeling3(in Hold3 hangs, float delta)
    {
        _reels += delta;
        float slumps = Mathf.SmoothStep(0.25f, 0.75f, _reels), sways = Mathf.Sin(_reels * 5.2f) * slumps;
        Vector3 right = new Vector3(0.6f, 1.5f, 0.12f).Lerp(new Vector3(0.4f, 0.86f, -0.2f), slumps), left = new Vector3(-0.58f, 1.36f, 0.06f).Lerp(new Vector3(-0.36f, 0.88f, -0.26f), slumps);
        return hangs with
        {
            Right = right + new Vector3(0.04f * sways, 0f, 0.03f * sways), Left = left + new Vector3(0.04f * sways, 0f, -0.03f * sways), Blade = new Vector3(0.75f, 0.6f, 0.35f).Lerp(new Vector3(0.3f, -0.75f, -0.6f), slumps).Normalized(), Side = Edge,
            Arm = 1f, LeftArm = 1f, Legs = Walks ? 0f : 1f, Twist = Mathf.Lerp(-0.45f, 0.12f * sways, slumps), Bend = Mathf.Lerp(-0.32f, 0.46f + 0.06f * sways, slumps), Roll = 0.09f * sways, Sink = 0.05f + 0.09f * slumps, Stride = 0.6f,
        };
    }

    private void Show3(in Hold3 hold, in Hold3 hangs)
    {
        // What the clip does with the feet, before anything else moves them.
        Vector3 leftFoot = _body.PoseOf(_leftFoot).Origin, rightFoot = _body.PoseOf(_rightFoot).Origin;
        Quaternion leftTurn = _body.Local(_leftFoot), rightTurn = _body.Local(_rightFoot);
        float bend = hold.Bend + _jolt.X, roll = hold.Roll + _jolt.Y, twist = hold.Twist + _jolt.Z;
        if (!_down)
        {
            _body.Turn(_waist, new Quaternion(Vector3.Right, -bend * 0.45f) * new Quaternion(Vector3.Forward, roll * 0.5f) * new Quaternion(Vector3.Up, twist * 0.3f));
            _body.Turn(_chest, new Quaternion(Vector3.Right, -bend * 0.55f) * new Quaternion(Vector3.Forward, roll * 0.5f) * new Quaternion(Vector3.Up, twist * 0.7f));
            // They keep their eyes on the other: the neck takes back half of what the back and the clip did to the head, and the head the rest.
            float eyes = Mathf.Max(hold.Eyes, Mathf.Min(1f, _jolt.Length() * 3f));
            Quaternion Off() => new Quaternion(Vector3.Right, -0.06f - bend * 0.3f) * (_body.PoseOf(_skull).Basis.GetRotationQuaternion() * _body.RestOf(_skull).Basis.GetRotationQuaternion().Inverse()).Inverse();
            if (_skull >= 0 && eyes > 0f)
            {
                _body.Turn(_straight[4], Quaternion.Identity.Slerp(Off().Normalized(), 0.5f * eyes));
                _body.Turn(_skull, Quaternion.Identity.Slerp(Off().Normalized(), eyes));
            }
        }
        if (_rides == null && !_down)
        {
            float size = _lean.Scale.Y;
            var forward = new Vector3(0f, -hold.Sink, -0.1f * hold.Stride * hold.Legs - Mathf.Clamp(_jolt.X, -0.3f, 0.3f) * 0.25f);
            _lean.Position += forward * size;
            Vector3 left = new Vector3(-0.13f, 0.1f + hold.Lift, -0.42f * hold.Stride), right = new Vector3(0.15f, 0.1f, 0.4f * hold.Stride);
            left = leftFoot.Lerp(left, hold.Legs) - forward;
            right = rightFoot.Lerp(right, hold.Legs) - forward;
            Grasp(_leftHip, _leftKnee, _leftFoot, left, new Vector3(-0.15f, 0f, -1f), 0f);
            Grasp(_rightHip, _rightKnee, _rightFoot, right, new Vector3(0.25f, 0f, -1f), 0f);
            _body.Mix(_leftFoot, leftTurn, 1f);
            _body.Mix(_rightFoot, rightTurn, 1f);
            _body.Straighten(_leftFoot, hold.Legs);
            _body.Straighten(_rightFoot, hold.Legs);
        }
        if (hold.Arm > 0.01f)
        {
            Grasp(_rightArm, _rightElbow, _rightHand, _body.PoseOf(_rightHand).Origin.Lerp(hold.Right, hold.Arm), new Vector3(0.7f, -0.75f, 0.35f), 0f);
            var at = _body.PoseOf(_rightHand).Origin;
            var way = (at - _body.PoseOf(_rightElbow).Origin).Normalized();
            Vector3 back = -hold.Blade, side = (hold.Side - back * hold.Side.Dot(back)).Normalized();
            _grip.Transform = new Transform3D(new Basis(side, back.Cross(side), back), at + way * 0.07f);
        }
        if (hold.LeftArm > 0.01f)
        {
            Grasp(_leftArm, _leftElbow, _leftHand, _body.PoseOf(_leftHand).Origin.Lerp(hold.Left, hold.LeftArm), new Vector3(-0.7f, -0.75f, 0.35f), 0f);
            Hand(_strap, _leftElbow, _leftHand, Basis.Identity, 0f, -0.08f);
        }
    }

    private readonly int _rightTip, _leftTip;
    private float _clenched;

    /// <summary>Makes fists. Their hands have no fingers that move, but a short and thick hand looks closed.</summary>
    private void Clench(float share)
    {
        if (share == _clenched)
            return;
        _clenched = share;
        var tight = Vector3.One.Lerp(new Vector3(1.12f, 0.58f, 1.35f), share);
        _body.Squash(_rightHand, tight);
        _body.Squash(_leftHand, tight);
    }

    /// <summary>What there is to know about a weapon before anyone swings it.</summary>
    private void Weigh(Shared.Items.ItemKind kind)
    {
        _bothHands = kind.Weapon?.TwoHanded == true;
        _longShaft = kind.Weapon is { TwoHanded: true, Reach: > 2.8f };
        _bladeLength = 1f;
        if (_tool == null || !_weapon)
            return;
        float tip = 0f;
        void Each(Node node, Transform3D stands)
        {
            if (node is Node3D at)
                stands *= at.Transform;
            if (node is MeshInstance3D { Mesh: { } mesh })
                tip = Mathf.Max(tip, -(stands * mesh.GetAabb()).Position.Z);
            foreach (var child in node.GetChildren())
                Each(child, stands);
        }
        Each(_tool, Transform3D.Identity);
        _bladeLength = Mathf.Clamp(tip, 0.4f, 2.6f);
    }

    /// <summary>What a blade leaves in the air for a moment.</summary>
    private sealed partial class Trail3 : MeshInstance3D
    {
        private const float Lasts = 0.13f;
        private readonly System.Collections.Generic.List<(Vector3 Tip, Vector3 Root, float Age)> _spots = [];
        private readonly ImmediateMesh _mesh = new();
        private static readonly StandardMaterial3D Look = new()
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, VertexColorUseAsAlbedo = true, DisableReceiveShadows = true,
        };
        private bool _hard;

        public override void _Ready()
        {
            (Mesh, MaterialOverride, CastShadow) = (_mesh, Look, ShadowCastingSetting.Off);
            Transform = Transform3D.Identity;
        }

        public void Fade(float delta)
        {
            if (_spots.Count > 0)
                Step(null, delta, _hard);
        }

        public void Step((Vector3 Tip, Vector3 Root)? now, float delta, bool hard)
        {
            _hard = hard;
            for (int i = _spots.Count - 1; i >= 0; i--)
                if (_spots[i].Age + delta is var age && age > Lasts)
                    _spots.RemoveAt(i);
                else
                    _spots[i] = _spots[i] with { Age = age };
            if (now is var (tip, root))
                _spots.Add((tip, root, 0f));
            _mesh.ClearSurfaces();
            if (_spots.Count < 2 || !IsInsideTree())
                return;
            GlobalTransform = Transform3D.Identity;
            const int between = 5;
            _mesh.SurfaceBegin(Godot.Mesh.PrimitiveType.TriangleStrip);
            for (int i = 0; i < _spots.Count - 1; i++)
            {
                var (p, a, b, n) = (_spots[Math.Max(0, i - 1)], _spots[i], _spots[i + 1], _spots[Math.Min(_spots.Count - 1, i + 2)]);
                for (int k = i == 0 ? 0 : 1; k <= between; k++)
                {
                    float u = k / (float)between, fresh = 1f - Mathf.Lerp(a.Age, b.Age, u) / Lasts;
                    // Thin where it is old
                    Vector3 top = a.Tip.CubicInterpolate(b.Tip, p.Tip, n.Tip, u), low = top.Lerp(a.Root.CubicInterpolate(b.Root, p.Root, n.Root, u), 0.25f + 0.75f * fresh);
                    var color = _hard ? new Color(1f, 0.9f, 0.62f) : new Color(0.86f, 0.96f, 1f);
                    _mesh.SurfaceSetColor(color with { A = 0.75f * fresh });
                    _mesh.SurfaceAddVertex(top);
                    _mesh.SurfaceSetColor(color with { A = 0f });
                    _mesh.SurfaceAddVertex(low);
                }
            }
            _mesh.SurfaceEnd();
        }
    }
}
