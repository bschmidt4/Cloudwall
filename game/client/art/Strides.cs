using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Makes the steps of an animal longer or shorter while it moves, so that its feet keep to the ground at any speed. The clips stay as they are.
/// How fast each foot goes back in each of them is measured once. In the game every leg then swings further or less far around its hip.
/// </summary>
public sealed class Strides
{
    /// <summary>How fast a foot goes back while it stands, in meters a second, how far ahead of its hip the middle of that is, as an angle, and how fast all of them go together.</summary>
    private readonly record struct Way(float Fast, float Middle, float Pace = 0f);

    // The first bone of a front leg and its foot, then the same behind. @ is the side.
    private static readonly (string Top, string Foot)[] Names =
    [
        ("FrontUpperLeg.@", "IKFrontLeg.@"), ("BackLeg.@", "IKBackLeg.@"), ("frontUpr.@", "frontHorselink.@"), ("clavicle.@", "frontHorselink.@"), ("rearLeg.@_01", "rearToe.@"),
        ("rearUpr.@", "rearFoot.@"), ("rearUpr.@", "rearHorselink.@"), ("thigh@", "foot@"),
    ];
    private const float Most = 2.1f, Furthest = 0.95f, Nods = 0.1f;

    private static readonly Dictionary<string, Dictionary<string, Way[]>> Known = [];

    private readonly Puppet _body;
    private readonly (int Top, int Foot)[] _legs;
    private readonly string _model;
    private readonly string[] _clips;
    private Dictionary<string, Way[]>? _ways;
    private readonly float[] _by, _middles;

    /// <summary>How the trunk and the ears are on average in each clip: how each bone is turned, and where those of the trunk are.</summary>
    private static readonly Dictionary<string, Dictionary<string, (Quaternion[] Turns, Vector3[] At)>> Averages = [];
    // From the hips to the head, and then the ears
    private readonly int[] _trunk, _ears;
    private readonly int _neck;
    private readonly Quaternion[] _calm;
    private readonly Vector3[] _calmAt;
    private float _still, _stillEars, _leant;
    private static readonly Dictionary<string, Quaternion[]> Upright = [];
    private bool _calmed;

    public Strides(Puppet body, string model, string[] clips)
    {
        (_body, _model, _clips) = (body, model, clips);
        var legs = new List<(int, int)>();
        foreach (char side in "LR")
        {
            var tops = new HashSet<int>();
            foreach (var (top, foot) in Names)
                if (body.Bone(top.Replace('@', side)) is >= 0 and var a && body.Bone(foot.Replace('@', side)) is >= 0 and var b && tops.Add(b))
                    legs.Add((a, b));
        }
        // Some have a shorter chain to the same hip.
        _legs = [.. legs.DistinctBy(l => l.Item1)];
        _by = [.. _legs.Select(_ => 1f)];
        _middles = new float[_legs.Length];
        var trunk = new List<int>();
        for (int bone = body.Bone("head"); bone >= 0; bone = body.Bones.GetBoneParent(bone))
            trunk.Insert(0, bone);
        // A horse is tipped as a whole by the bone that carries its hips, so all of them count. In others only what is from the hips on does.
        int hips = _legs.Length == 0 ? -1 : trunk.FindIndex(b => _legs.Any(l => Within(l.Top, b)) && !_legs.All(l => Within(l.Top, b)));
        _trunk = hips < 0 ? [] : [.. trunk.Skip(Ridden ? 0 : Math.Max(0, hips - 1))];
        _neck = Array.FindIndex(_trunk, b => body.Bones.GetBoneName(b).StartsWith("neck", StringComparison.OrdinalIgnoreCase)) is >= 0 and var neck ? neck : _trunk.Length;
        _ears = _trunk.Length == 0 ? [] : [.. Enumerable.Range(0, body.Bones.GetBoneCount()).Where(b => body.Bones.GetBoneName(b).StartsWith("Ear"))];
        _calm = new Quaternion[_trunk.Length + _ears.Length];
        _calmAt = new Vector3[_trunk.Length];
    }

    private bool Ridden => _model is "horse" or "mule";

    private bool Within(int bone, int of)
    {
        while (bone >= 0 && bone != of)
            bone = _body.Bones.GetBoneParent(bone);
        return bone == of;
    }

    /// <summary>
    /// How much of what the trunk does in a clip is left out. Someone sits on a horse, so its back stays nearly level at every pace and only gives a little
    /// with each stride. In its clip for running it tips like a rocking chair. Others arch their backs when they run, and need more of it.
    /// </summary>
    private float Stillness(string clip, float rate) => (Ridden, clip) switch
    {
        (true, "run") => 0.8f,
        (true, "trot") => 0.5f,
        (true, _) => 0.4f,
        (false, "run") => 1f - Mathf.Clamp(0.66f / Mathf.Max(0.1f, rate), 0.3f, 0.75f),
        _ => 0f,
    };

    /// <summary>
    /// The faster a clip is played, the harder the body goes up and down in it, until it is shaken more than carried. So it moves less and less around
    /// how it is on average, and the ears hardly do. The feet stay where they were, and the legs bend for it.
    /// </summary>
    private void Calm(string clip, float rate, float delta)
    {
        if (_trunk.Length == 0)
            return;
        bool gait = Averages[_model].TryGetValue(clip, out var mean);
        float soon = _calmed ? 1f - Mathf.Exp(-9f * delta) : 1f;
        _still = Mathf.Lerp(_still, gait ? Stillness(clip, rate) : 0f, 1f - Mathf.Exp(-9f * delta));
        _stillEars = Mathf.Lerp(_stillEars, gait ? 0.94f : 0f, 1f - Mathf.Exp(-9f * delta));
        if (gait)
        {
            for (int i = 0; i < _calm.Length; i++)
                _calm[i] = _calmed ? _calm[i].Slerp(mean.Turns[i], soon).Normalized() : mean.Turns[i];
            for (int i = 0; i < _calmAt.Length; i++)
                _calmAt[i] = _calmAt[i].Lerp(mean.At[i], soon);
            _calmed = true;
        }
        if (!_calmed)
            return;
        // The ears stay up as they are while it stands, and lean back a little in the wind. In the clips they are pressed flat into the mane at a run.
        var up = Upright[_model];
        for (int i = 0; i < _ears.Length && _stillEars > 0.01f; i++)
            _body.Mix(_ears[i], up[i], _stillEars);
        _leant = Mathf.Lerp(_leant, gait && clip == "run" ? 0.28f : 0f, 1f - Mathf.Exp(-5f * delta));
        if (_leant > 0.005f)
            foreach (int ear in _ears)
                if (_body.Bones.GetBoneName(ear).StartsWith("Ear1"))
                    _body.Turn(ear, new Quaternion(Vector3.Right, _leant));
        if (_still < 0.01f)
            return;
        Span<Vector3> stood = stackalloc Vector3[_legs.Length];
        Span<Quaternion> flat = stackalloc Quaternion[_legs.Length];
        for (int l = 0; l < _legs.Length; l++)
        {
            var foot = _body.PoseOf(_legs[l].Foot);
            (stood[l], flat[l]) = (foot.Origin, foot.Basis.GetRotationQuaternion());
        }
        for (int i = 0; i < _trunk.Length; i++)
        {
            // The neck of a horse goes on nodding with each stride, however level its back is.
            _body.Mix(_trunk[i], _calm[i], Ridden && i >= _neck ? _still * Nods : _still);
            _body.Bones.SetBonePosePosition(_trunk[i], _body.Bones.GetBonePosePosition(_trunk[i]).Lerp(_calmAt[i], _still));
        }
        for (int l = 0; l < _legs.Length; l++)
        {
            // Bends each joint a little towards where the foot was, a few times over.
            for (int again = 0; again < 4; again++)
                for (int bone = _body.Bones.GetBoneParent(_legs[l].Foot); bone >= 0; bone = _body.Bones.GetBoneParent(bone))
                {
                    _body.Point(bone, _legs[l].Foot, stood[l] - _body.PoseOf(bone).Origin);
                    if (bone == _legs[l].Top)
                        break;
                }
            _body.Aim(_legs[l].Foot, flat[l], 1f);
        }
    }

    /// <summary>How far ahead of straight down the foot is, as seen from the hip.</summary>
    private static float AngleOf(Vector3 to) => Mathf.Atan2(-to.Z, -to.Y);

    /// <summary>Halfway between the furthest ahead and the furthest back, but for single moments in which it is somewhere else.</summary>
    private static float Middle(float[] angles) => (angles[angles.Length / 12] + angles[^(angles.Length / 12 + 1)]) / 2f;

    private Way[] Measure(string clip)
    {
        const int count = 36;
        // Those with eight legs, or none that swing, only go faster.
        if (_legs.Length == 0)
            return [];
        // Whatever a clip doesn't mention is at rest in it.
        _body.Rest();
        float step = _body.LengthOf(clip) / count;
        var hips = new Vector3[_legs.Length, count];
        var feet = new Vector3[_legs.Length, count];
        var turns = new Quaternion[_calm.Length];
        var place = new Vector3[_trunk.Length];
        for (int k = 0; k < count; k++)
        {
            _body.Show(clip, k * step);
            for (int i = 0; i < turns.Length; i++)
            {
                var now = _body.Local(i < _trunk.Length ? _trunk[i] : _ears[i - _trunk.Length]);
                turns[i] = k == 0 ? now : turns[i].Dot(now) < 0f ? turns[i] - now : turns[i] + now;
            }
            for (int i = 0; i < place.Length; i++)
                place[i] += _body.Bones.GetBonePosePosition(_trunk[i]) / count;
            for (int l = 0; l < _legs.Length; l++)
                (hips[l, k], feet[l, k]) = (_body.PoseOf(_legs[l].Top).Origin, _body.PoseOf(_legs[l].Foot).Origin);
        }
        Averages[_model][clip] = ([.. turns.Select(q => q.Normalized())], place);
        float Angle(int l, int k) => AngleOf(feet[l, k] - hips[l, k]);
        var ways = new Way[_legs.Length];
        for (int l = 0; l < ways.Length; l++)
        {
            float middle = Middle([.. Enumerable.Range(0, count).Select(k => Angle(l, k)).Order()]);
            ways[l] = new Way(Fast(l, 1f, middle), middle);
        }

        // How fast a foot goes back if the leg swings that much further: it stands wherever it is low and goes back.
        float Fast(int l, float by, float middle)
        {
            var at = Enumerable.Range(0, count).Select(k => hips[l, k] + (feet[l, k] - hips[l, k]).Rotated(Vector3.Right, (by - 1f) * (Angle(l, k) - middle))).ToArray();
            float low = at.Min(p => p.Y), under = low + 0.13f * (at.Max(p => p.Y) - low) + 1e-4f;
            var fast = Enumerable.Range(0, count).Where(k => at[k].Y < under).Select(k => (at[(k + 1) % count].Z - at[(k + count - 1) % count].Z) / (2f * step)).Where(v => v > 0f).Order().ToArray();
            return fast.Length == 0 ? 0f : fast[fast.Length / 2];
        }

        // Both sides do the same in the end, so what is odd about one of them evens out.
        int half = ways.Length / 2;
        for (int l = 0; l < half; l++)
            if (ways[l].Fast > 0f && ways[l + half].Fast > 0f)
                ways[l] = ways[l + half] = new Way((ways[l].Fast + ways[l + half].Fast) / 2f, (ways[l].Middle + ways[l + half].Middle) / 2f);
        if (ways.Any(w => w.Fast <= 0f))
            return ways;
        // Which part of its step a foot is on the ground changes with how far it swings, so what comes out is looked at again.
        float mean = ways.Average(w => w.Fast);
        for (int again = 0; again < 4; again++)
            for (int l = 0; l < half; l++)
            {
                float by = Mathf.Clamp(mean / ways[l].Fast, 0.6f, Most), now = (Fast(l, by, ways[l].Middle) + Fast(l + half, by, ways[l].Middle)) / 2f;
                if (now > 0f)
                    ways[l] = ways[l + half] = ways[l] with { Fast = ways[l].Fast * Mathf.Clamp(Mathf.Pow(now / mean, 0.7f), 0.7f, 1.4f) };
            }
        return [.. ways.Select(w => w with { Pace = mean })];
    }

    /// <summary>What is known about all of its kind. Bones only know where they are once they are in the game, so it can't be measured any earlier.</summary>
    private Dictionary<string, Way[]> Ways()
    {
        if (_ways != null || Known.TryGetValue(_model, out _ways))
            return _ways;
        if (!_body.IsInsideTree())
            return [];
        Averages[_model] = [];
        _body.Rest();
        if (_body.Has("idle"))
            _body.Show("idle", 0f);
        Upright[_model] = [.. _ears.Select(_body.Local)];
        Known[_model] = _ways = _clips.Where(_body.Has).ToDictionary(c => c, Measure);
        _body.Rest();
        if (OS.GetCmdlineUserArgs().Contains("--beasts"))
            foreach (var (clip, ways) in _ways)
                GD.Print($"[strides] {_model} {clip} {_body.LengthOf(clip):0.00} s: {string.Join(" ", ways.Select(w => $"{w.Fast:0.00}@{w.Middle:0.00}"))}");
        return _ways;
    }

    /// <summary>How fast the ground goes by in a clip as it is, or 0 if nobody knows.</summary>
    public float PaceOf(string clip) => Ways().TryGetValue(clip, out var ways) && ways.Length > 0 ? ways[0].Pace : 0f;

    /// <summary>
    /// Which part of a speed its legs reach further for. They do the rest by going faster. Whoever goes faster does some of both.
    /// </summary>
    public static float Share(float more) => Mathf.Clamp(Mathf.Pow(more, 0.5f), 0.75f, 1.75f);

    /// <summary>Comes after the clip, and before all that moves with its bones.</summary>
    /// <param name="clip">What it does now.</param>
    /// <param name="by">How much further than in the clip it should step.</param>
    /// <param name="rate">How fast the clip is played.</param>
    public void Step(string clip, float by, float rate, float delta)
    {
        float soon = 1f - Mathf.Exp(-10f * delta), mean = PaceOf(clip);
        Ways().TryGetValue(clip, out var ways);
        if (Averages.ContainsKey(_model))
            Calm(clip, rate, delta);
        for (int l = 0; l < _legs.Length; l++)
        {
            // In some clips the forefeet go back more slowly than the hind ones, although there is only one ground below them.
            float wants = mean <= 0f ? 1f : Mathf.Clamp(by * mean / ways![l].Fast, 0.6f, Most);
            _by[l] = Mathf.Lerp(_by[l], wants, soon);
            if (mean > 0f)
                _middles[l] = Mathf.Lerp(_middles[l], ways![l].Middle, soon);
            if (Mathf.Abs(_by[l] - 1f) < 0.01f)
                continue;
            float now = AngleOf(_body.PoseOf(_legs[l].Foot).Origin - _body.PoseOf(_legs[l].Top).Origin), off = now - _middles[l];
            // No leg swings further than it can.
            float to = Mathf.Clamp(_middles[l] + off * _by[l], -Furthest, Furthest);
            var turn = new Quaternion(Vector3.Right, to - now);
            _body.Turn(_legs[l].Top, turn);
            // The foot itself stays as level as it was.
            _body.Turn(_legs[l].Foot, turn.Inverse());
        }
    }
}
