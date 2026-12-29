using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "gesturer" says all that can be said without words, one after the other, and walks out of the last one. "audience" stands before them and checks that
/// it sees all of it, that no arm or head jumps on the way, and that it is over when it should be.
/// </summary>
public sealed class GesturePilot(ClientSession session, string role, Func<CharacterView?> other, GestureWheel wheel) : IPilot
{
    private const double Settles = 7, Each = 4.6;
    private readonly List<string> _problems = [];
    private readonly HashSet<Gesture> _seen = [];
    private readonly Dictionary<Gesture, float> _jumps = [];
    private readonly HashSet<int> _shot = [];
    private double _start = -1, _clock;
    private (Vector3 Left, Vector3 Right, Vector3 Head, double At)? _was;
    private int _said = -1;

    public string? Picture { get; private set; }
    public float? Pitch => -0.12f;

    private NVector3? Them => session.Entities.Values.FirstOrDefault()?.Sample(session.ViewTick(_clock)) is { } pose ? pose.Position : null;
    private double Since => _start < 0 ? -1 : _clock - _start - Settles;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        if (Them is not { } them)
            return default;
        var way = them - session.Predicted.Position;
        float yaw = MathF.Atan2(-way.X, -way.Z), far = new Vector2(way.X, way.Z).Length();
        if (_start < 0)
        {
            // The audience comes nearer, or goes back.
            if (role == "audience" && Mathf.Abs(far - 3f) > 0.35f)
                return (new Vector2(0f, far > 3f ? 0.5f : -0.5f), yaw, Buttons.None);
            if (far > 3.6f || session.Predicted.Velocity.Length() > 0.1f)
                return (Vector2.Zero, yaw, Buttons.None);
            _start = clock;
        }
        // A little to the side, or its own back would be in the way.
        if (role == "audience")
            return (Vector2.Zero, yaw + 0.55f, Buttons.None);
        int number = (int)Math.Floor(Since / Each);
        if (number > _said && number < Gestures.All.Count)
        {
            _said = number;
            var gesture = Gestures.All[number];
            if (!session.Say(gesture) || session.Gesture != gesture)
                _problems.Add($"couldn't {gesture}");
        }
        // What lasts until they move ends with a step.
        bool steps = number >= 0 && number < Gestures.All.Count && Gestures.All[number].Ticks() == 0 && Since - number * Each is > 3.3 and < 3.6;
        return (new Vector2(steps ? 1f : 0f, 0f), yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        Picture = null;
        if (_start < 0)
            return false;
        double all = Each * Gestures.All.Count;
        if (role == "audience" && other() is { } view && session.Entities.Values.FirstOrDefault() is { } them)
        {
            if (them.Gesture != Gesture.None)
                _seen.Add(them.Gesture);
            int number = (int)Math.Floor(Since / Each);
            if (number >= 0 && number < Gestures.All.Count && Since - number * Each > 1.1 && _shot.Add(number))
                Picture = $"gesture-{Gestures.All[number]}".ToLowerInvariant();
            var (left, right, head) = view.Ends;
            // Seen from where they are, since they also walk
            (left, right, head) = (left - view.GlobalPosition, right - view.GlobalPosition, head - view.GlobalPosition);
            if (_was is { } was && _clock - was.At is > 0.004 and < 0.1 and var passed && number >= 0)
            {
                // Faster than this no arm goes that isn't swung in a fight.
                float most = new[] { left - was.Left, right - was.Right, head - was.Head }.Max(d => d.Length()) / (float)passed;
                _jumps[them.Gesture] = Math.Max(_jumps.GetValueOrDefault(them.Gesture), most);
            }
            // Keeping a picture holds everything up for a moment.
            if (Picture != null)
                _was = null;
            else if (_was is not { } last || _clock > last.At)
                _was = (left, right, head, _clock);
        }
        else if (role == "gesturer" && Since > all && Since < all + 0.7 && !wheel.Open)
        {
            wheel.Stays = true;
            wheel.Begin();
            wheel.Move(new Vector2(40f, -40f));
        }
        else if (role == "gesturer" && Since > all + 1 && _shot.Add(100))
            Picture = "gesture-wheel";
        return Since > all + 1.6;
    }

    public int Report()
    {
        if (role == "audience")
        {
            foreach (var gesture in Gestures.All.Where(g => !_seen.Contains(g)))
                _problems.Add($"never saw {gesture}");
            if (session.Entities.Values.FirstOrDefault() is { Gesture: not Gesture.None and var still })
                _problems.Add($"they {still} for ever");
            foreach (var (gesture, fast) in _jumps)
            {
                GD.Print(FormattableString.Invariant($"[gesture] {gesture}: at most {fast:0.0} m/s"));
                if (fast > 9f)
                    _problems.Add(FormattableString.Invariant($"something jumps at {fast:0.0} m/s with {gesture}"));
            }
        }
        foreach (string problem in _problems)
            GD.Print("PROBLEM: " + problem);
        GD.Print($"[gesture] {role}: {(_problems.Count == 0 ? "PASS" : "FAIL")}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
