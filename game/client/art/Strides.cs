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
    private const float Most = 2.1f, Furthest = 0.95f;

    private static readonly Dictionary<string, Dictionary<string, Way[]>> Known = [];

    private readonly Puppet _body;
    private readonly (int Top, int Foot)[] _legs;
    private readonly string _model;
    private readonly string[] _clips;
    private Dictionary<string, Way[]>? _ways;
    private readonly float[] _by, _middles;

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
        for (int k = 0; k < count; k++)
        {
            _body.Show(clip, k * step);
            for (int l = 0; l < _legs.Length; l++)
                (hips[l, k], feet[l, k]) = (_body.PoseOf(_legs[l].Top).Origin, _body.PoseOf(_legs[l].Foot).Origin);
        }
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
    public static float Share(float more) => Mathf.Clamp(Mathf.Pow(more, 0.42f), 0.75f, 1.6f);

    /// <summary>Comes after the clip, and before all that moves with its bones.</summary>
    /// <param name="clip">What it does now.</param>
    /// <param name="by">How much further than in the clip it should step.</param>
    public void Step(string clip, float by, float delta)
    {
        float soon = 1f - Mathf.Exp(-10f * delta), mean = PaceOf(clip);
        Ways().TryGetValue(clip, out var ways);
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
