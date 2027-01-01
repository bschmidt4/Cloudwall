using System;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// What makes a body out of the poses of a fight. A blow begins in the hips and runs up the back into the arm. Whatever is heavy comes late and swings on
/// past where it should stop, and feet stand on the ground until they take a step.
/// </summary>
public partial class CharacterView
{
    /// <summary>Goes after something as if it hung on a spring.</summary>
    private struct Spring3
    {
        public Vector3 At, Goes;

        /// <param name="hertz">How often it would swing in a second.</param>
        /// <param name="damp">1 stops where it should, and less than that goes past it first.</param>
        public void Step(Vector3 to, float hertz, float damp, float delta)
        {
            float w = hertz * Mathf.Tau;
            for (float left = Mathf.Min(delta, 0.1f); left > 0f; left -= 0.006f)
            {
                float step = Mathf.Min(left, 0.006f);
                Goes += ((to - At) * w * w - Goes * (2f * damp * w)) * step;
                At += Goes * step;
            }
        }

        /// <summary>It is there already, and keeps the speed it came with.</summary>
        public void Set(Vector3 to, float delta, float fastest)
        {
            if (delta > 1e-4f)
                Goes = ((to - At) / delta).LimitLength(fastest);
            At = to;
        }
    }

    /// <summary>A foot, on the ground as seen from where they are.</summary>
    private struct Foot3
    {
        public Vector3 At, From;
        /// <summary>How much of a step is done, and how long the whole of it takes.</summary>
        public float Way, Takes;
        public float Heel;
    }

    /// <summary>The joints of the back from below, how much of a turn each of them does, how far ahead of the hands each is in a blow, and how fast it follows.</summary>
    private static readonly (int Bone, float Share, float Leads, float Hertz)[] Spine3 = [(0, 0.3f, 0.34f, 5.2f), (1, 0.22f, 0.22f, 4.5f), (2, 0.26f, 0.1f, 3.9f), (3, 0.3f, 0f, 3.3f)];

    private readonly Spring3[] _back = new Spring3[4];
    private Spring3 _handR, _handL, _point, _hips, _whip, _drags;
    /// <summary>0 while a blow falls, when all of them have to be where they belong, and 1 when they may swing.</summary>
    private float _loose = 1f;
    private readonly Foot3[] _stands3 = new Foot3[2];
    private float _planted, _alive, _buckle, _buckling, _leans3;
    /// <summary>For how long they still expect a fight, and how far they stand ready for it.</summary>
    private float _wary, _ready;
    /// <summary>How far they moved and turned since the feet last heard of it.</summary>
    private Vector3 _slid;
    private float _spun, _faced;

    /// <summary>Seconds they stay on their guard after the last blow.</summary>
    private const float Wary = 3.5f;

    /// <summary>How far they lean to their right while a strike is raised, when it lands, and at the end of it.</summary>
    private static readonly (float Raised, float Lands, float Ends)[] Tips = [(0.13f, -0.15f, -0.08f), (-0.12f, 0.15f, 0.08f), (0.12f, -0.1f, -0.02f), (0.06f, -0.05f, 0f), (0.17f, -0.2f, -0.1f), (0.13f, -0.12f, -0.02f), (0.06f, -0.05f, 0f)];
    /// <summary>Where their weight is: to the right, down, and back. Raised it is on the foot behind, and it lands on the one in front.</summary>
    private static readonly (Vector3 Raised, Vector3 Lands, Vector3 Ends)[] Weights =
    [
        (new(0.055f, 0f, 0.11f), new(-0.05f, 0.02f, -0.15f), new(-0.03f, 0f, -0.05f)),
        (new(-0.05f, 0.02f, 0.05f), new(0.045f, 0.02f, -0.15f), new(0.03f, 0f, -0.04f)),
        (new(0.05f, 0.03f, 0.16f), new(-0.03f, 0f, -0.25f), new(0f, 0f, -0.05f)),
        (new(0.02f, -0.02f, 0.1f), new(-0.02f, 0.04f, -0.2f), new(0f, 0f, -0.04f)),
        // Out of a run the weight is ahead all along, and comes back over the feet as they skid.
        (new(0.04f, 0f, 0.02f), new(-0.05f, 0.02f, -0.14f), new(-0.03f, 0f, 0f)),
        (new(0.03f, 0.02f, 0.04f), new(-0.03f, 0f, -0.24f), new(0f, 0f, 0f)),
        (new(0.02f, 0f, 0.02f), new(-0.02f, 0.04f, -0.16f), new(0f, 0f, 0f)),
    ];

    /// <summary>Between what is raised, what lands and how it ends, without a corner.</summary>
    private static float Weighs(float along) => along < 1f ? Mathf.SmoothStep(0f, 1f, along) : along < 2f ? 1f + Mathf.SmoothStep(0f, 1f, along - 1f) : 2f + Mathf.SmoothStep(2.35f, 3f, along);

    private static Vector3 Through(Vector3 raised, Vector3 lands, Vector3 ends, float along)
    {
        float at = Weighs(along);
        return at < 1f ? raised * at : at < 2f ? raised.Lerp(lands, at - 1f) : lands.Lerp(ends, at - 2f);
    }

    /// <summary>How the back bends, leans and turns at some point of a strike.</summary>
    private Vector3 BackAt(float along)
    {
        var hold = On(Path3, along, _lands, _strike.Runs());
        var (raised, lands, ends) = Tips[(int)_strike];
        // In the second punch the left arm does it, which is the other way around already.
        return new Vector3(hold.Bend, Through(Vector3.Right * raised, Vector3.Right * lands, Vector3.Right * ends, along).X, hold.Twist * 1.12f);
    }

    /// <summary>On their guard: low, never quite still, and with what they fight with between them and the other.</summary>
    private Hold3 Ready3()
    {
        // Two swings that never meet at the same place again, so nobody sees them repeat.
        float breath = Mathf.Sin(_alive * 2.3f), sway = Mathf.Sin(_alive * 1.07f) + 0.4f * Mathf.Sin(_alive * 1.73f);
        var hold = new Hold3
        {
            Side = Edge, Arm = 1f, LeftArm = 1f, Legs = 1f, Twist = -0.34f + 0.05f * sway, Bend = 0.13f + 0.018f * breath, Roll = 0.022f * sway, Sink = 0.085f + 0.01f * breath, Stride = 0.52f, Eyes = 1f,
        };
        var floats = new Vector3(0.012f * sway, 0.014f * breath, 0.012f * Mathf.Sin(_alive * 1.4f));
        if (_fists)
        {
            // Up on the balls of their feet
            float bobs = Mathf.Sin(_alive * 6.6f);
            hold.Right = new Vector3(0.17f, 1.33f, -0.27f) + floats + new Vector3(0f, 0.008f * bobs, 0f);
            hold.Left = new Vector3(-0.13f, 1.37f, -0.43f) - floats with { Y = -floats.Y } + new Vector3(0f, 0.01f * bobs, 0f);
            (hold.Sink, hold.Twist) = (hold.Sink + 0.009f * bobs, -0.42f + 0.05f * sway);
            return hold;
        }
        if (_longShaft)
            (hold.Right, hold.Blade) = (new(0.24f, 1.02f, -0.12f), new(-0.2f, 0.2f, -1f));
        else if (_bothHands)
            (hold.Right, hold.Blade) = (new(0.14f, 1.0f, -0.34f), new(-0.08f, 0.72f, -0.7f));
        else
            (hold.Right, hold.Blade) = (new(0.33f, 1.06f, -0.24f), new(-0.2f, 0.55f, -0.82f));
        hold.Right += floats;
        hold.Blade = (hold.Blade + new Vector3(0.05f * sway, 0.035f * breath, 0f)).Normalized();
        hold.Left = _shield != null ? new Vector3(-0.23f, 1.16f, -0.33f) + floats : new Vector3(-0.33f, 1.08f, -0.24f) - floats;
        if (_bothHands)
        {
            if (_longShaft)
                hold.Right -= hold.Blade * 0.24f;
            hold.Left = hold.Right + hold.Blade * (_longShaft ? 0.42f : -0.13f);
        }
        return hold;
    }

    /// <summary>How far they fall into a run and lean back out of it, and into a turn. That is so whether they fight or not.</summary>
    private void Carry(float delta)
    {
        bool walks = _stands && !_down && !Sits && !Still && !Flows && _rides == null && _rolls <= 0f && _glider == null && (_flags & (MoveFlags.Swimming | MoveFlags.Climbing)) == 0 && Does == Stance.Free;
        var flat = _pace with { Y = 0f };
        _drags.Step(flat, 1.9f, 0.5f, delta);
        _leans3 = Mathf.MoveToward(_leans3, walks ? 1f : 0f, delta * 4f);
        if (_leans3 <= 0f)
            return;
        var late = (flat - _drags.At).LimitLength(3.5f) * _leans3;
        if (late.LengthSquared() < 1e-4f)
            return;
        for (int i = 0; i < 4; i++)
            _body.Turn(_straight[i], new Quaternion(Vector3.Right, late.Z * 0.017f) * new Quaternion(Vector3.Forward, late.X * 0.015f));
    }

    /// <summary>Lets everything follow where it should be, as what it weighs allows.</summary>
    /// <param name="mix">How far they got from what they did before.</param>
    private Hold3 Follow3(in Hold3 goal, float mix, float delta)
    {
        bool falls = _fights == Does3.Strikes && _along is > 1f and < 2.06f;
        _loose = falls ? Mathf.Min(_loose, 1f - Mathf.SmoothStep(1f, 1.6f, _along)) : Mathf.MoveToward(_loose, _frozen ? 0f : 1f, delta * (_frozen ? 100f : 7f));
        // Something long takes longer.
        float quick = _fights is Does3.Guards ? 1.7f : _bothHands ? 0.85f : 1f;
        var shown = goal;
        One(ref _handR, goal.Right, ref shown.Right, 4.6f, 0.55f, 3.6f);
        One(ref _handL, goal.Left, ref shown.Left, 4.1f, 0.55f, 3.6f);
        One(ref _point, goal.Blade, ref shown.Blade, 3.7f, 0.5f, 13f);
        shown.Blade = shown.Blade.LengthSquared() > 0.01f ? shown.Blade.Normalized() : goal.Blade;
        bool grips = _weapon && (_bothHands || _shield == null && (_fights == Does3.Guards || _fights == Does3.Strikes && _strike.Base() == Strike.Overhead && _along > 0.3f)) && (_fights != Does3.Reels || _longShaft);
        _gripped = Mathf.MoveToward(_gripped, grips ? 1f : 0f, delta * (9f - 4f * Sneaks));
        // The other hand stays on it, wherever it swings.
        if (_gripped > 0f)
            shown.Left = shown.Left.Lerp(shown.Right + shown.Blade * (_longShaft ? 0.42f : -0.13f), Mathf.SmoothStep(0f, 1f, _gripped) * goal.LeftArm);

        void One(ref Spring3 spring, Vector3 to, ref Vector3 seen, float hertz, float damp, float fastest)
        {
            if (_loose <= 0.02f)
            {
                spring.Set(to, delta, fastest);
                return;
            }
            spring.Step(to, hertz * quick, damp, delta);
            seen = to.Lerp(spring.At, _loose);
        }

        bool strikes = _fights == Does3.Strikes;
        float leads = _along < 1f ? 0.45f * Mathf.Sin(_along * Mathf.Pi) : Mathf.Min(1f, (_along - 1f) * 3f);
        for (int i = 0; i < 4; i++)
        {
            var wants = new Vector3(goal.Bend, goal.Roll, goal.Twist);
            if (strikes)
            {
                float most = _along <= 1f ? 1f : 3f;
                wants = wants.Lerp(BackAt(Mathf.Min(most, _along + Spine3[i].Leads * leads)), mix);
            }
            if (_loose <= 0.02f)
                _back[i].Set(wants, delta, 5f);
            else
                _back[i].Step(wants, Spine3[i].Hertz * quick, 0.55f, delta);
            _turns[i] = wants.Lerp(_back[i].At, _loose);
        }
        // The hips go first here as well.
        var weight = strikes ? WeightAt(Mathf.Min(_along <= 1f ? 1f : 3f, _along + 0.3f * leads)) * mix : _fights == Does3.Ready ? new Vector3(0.028f * Mathf.Sin(_alive * 1.07f), 0f, 0.022f * Mathf.Sin(_alive * 1.73f)) : _fights == Does3.Guards ? new Vector3(0f, 0.01f, 0.05f + 0.07f * _turnsAside) : Vector3.Zero;
        weight.Y += goal.Sink;
        if (_loose <= 0.02f)
            _hips.Set(weight, delta, 1.2f);
        else
            _hips.Step(weight, 3.8f * quick, 0.6f, delta);
        _shifts3 = weight.Lerp(_hips.At, _loose);
        return shown;
    }

    private Vector3 WeightAt(float along)
    {
        var (raised, lands, ends) = Weights[(int)_strike];
        return Through(raised, lands, ends, along);
    }

    private readonly Vector3[] _turns = new Vector3[4];
    private Vector3 _shifts3;
    private float _gripped;
    private bool _frozen;

    /// <summary>What a blow does to them besides the push: the head is late, and the knees give way.</summary>
    private void Shudder(float delta)
    {
        _whip.Step(_jolt, 3.1f, 0.42f, delta);
        for (float left = delta; left > 0f; left -= 0.01f)
        {
            float step = Mathf.Min(left, 0.01f);
            _buckling += (-_buckle * 150f - _buckling * 15f) * step;
            _buckle += _buckling * step;
        }
        _buckle = Mathf.Clamp(_buckle, -0.05f, 0.24f);
    }

    /// <summary>The feet stand where they are until the body is too far from them. Then one of them takes a step, and after that the other one.</summary>
    /// <param name="clips">Where the clip has them.</param>
    private void Tread3(in Hold3 hold, ReadOnlySpan<Vector3> clips, float delta)
    {
        bool falls = _fights == Does3.Strikes && _along is >= 1f and < 2.4f;
        // Nobody stops dead out of a run: the feet slide on along the ground, and less and less.
        float skids = _fights == Does3.Strikes && _strike.Runs() && _along >= 1f ? Mathf.SmoothStep(0.8f, 3f, new Vector2(_pace.X, _pace.Z).Length()) : 0f;
        _slid *= 1f - skids;
        if (skids > 0.3f && _planted > 0.5f && _stands)
            Skid(delta * skids);
        for (int i = 0; i < 2; i++)
        {
            ref var foot = ref _stands3[i];
            if (_planted <= 0.01f)
            {
                foot = new Foot3 { At = clips[i] with { Y = 0f }, Way = 1f };
                continue;
            }
            foot.At = (foot.At - _slid).Rotated(Vector3.Up, -_spun);
            foot.From = (foot.From - _slid).Rotated(Vector3.Up, -_spun);
            var home = i == 0 ? new Vector3(-0.13f - 0.02f * hold.Stride, 0f, -0.42f * hold.Stride) : new Vector3(0.15f + 0.03f * hold.Stride, 0f, 0.4f * hold.Stride);
            float off = foot.At.DistanceTo(home);
            if (foot.Way >= 1f)
            {
                // Whoever puts all they have into a blow pushes off with the foot behind, and only the one in front goes along.
                float most = _frozen ? 0f : falls ? i == 0 ? 0.09f : 0.6f : 0.17f;
                if (off > most && (_stands3[1 - i].Way >= 1f || off > 0.55f))
                    (foot.From, foot.Way, foot.Takes) = (foot.At, 0f, falls ? 0.13f : off > 0.45f ? 0.17f : 0.23f);
            }
            if (foot.Way < 1f)
            {
                foot.Way = _frozen ? 1f : Mathf.Min(1f, foot.Way + delta / foot.Takes);
                float far = foot.From.DistanceTo(home);
                foot.At = foot.From.Lerp(home, Mathf.SmoothStep(0f, 1f, foot.Way)) with { Y = Mathf.Min(0.15f, 0.035f + far * 0.2f) * Mathf.Sin(foot.Way * Mathf.Pi) };
                if (foot.Way >= 1f)
                    foot.At.Y = 0f;
            }
            // The heel comes up where the weight has left it.
            float wants = i == 1 ? Mathf.Clamp((foot.At.Z - _shifts3.Z - 0.3f) * 1.5f, 0f, 0.75f) : Mathf.Clamp((_shifts3.Z - 0.08f) * 2.5f, 0f, 0.25f);
            foot.Heel = Mathf.Lerp(foot.Heel, wants, _frozen ? 1f : 1f - Mathf.Exp(-(falls ? 30f : 12f) * delta));
        }
        (_slid, _spun) = (default, 0f);
    }
}
