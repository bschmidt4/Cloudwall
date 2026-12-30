using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "piper" plays a tune on the flute, holds a long note, and plays once more sitting. "listener" stands before them and checks that it hears every note, that
/// both hands lie on the flute, and that nothing jumps on the way there and back.
/// </summary>
public sealed class FlutePilot(ClientSession session, string role, FluteField flutes, Func<CharacterView?> other) : IPilot
{
    private const double Settles = 6, Beat = 0.36;
    /// <summary>Notes with how many beats each. 0 is a rest.</summary>
    private static readonly (byte Note, int Beats)[] Tune =
        [(3, 1), (4, 1), (5, 2), (6, 1), (5, 1), (4, 2), (0, 1), (5, 1), (6, 1), (7, 2), (8, 1), (7, 1), (6, 3), (0, 1), (8, 1), (9, 1), (10, 2), (8, 2), (7, 1), (6, 1), (5, 2), (4, 1), (3, 1), (1, 3), (0, 6), (5, 22), (0, 12), (3, 2), (5, 2), (6, 2), (8, 4), (0, 6)];
    private static readonly int Beats = Tune.Sum(t => t.Beats), Sits = Tune.Take(26).Sum(t => t.Beats) + 2;
    private readonly List<string> _problems = [];
    private readonly HashSet<byte> _heard = [];
    private double _start = -1, _clock;
    private bool _sat;
    private int _shot;
    private byte _note;
    private float _fastest;
    private (Vector3 Left, Vector3 Right, Vector3 Head, double At)? _was;

    public string? Picture { get; private set; }
    public float? Pitch => role == "piper" && Now is > 0 and var note ? Flute.PitchOf(note) : -0.12f;

    private NVector3? Them => session.Entities.Values.FirstOrDefault()?.Sample(session.ViewTick(_clock)) is { } pose ? pose.Position : null;
    private double Beaten => _start < 0 ? -1 : (_clock - _start - Settles) / Beat;

    /// <summary>The note to play now, or 0.</summary>
    private byte Now
    {
        get
        {
            double at = Beaten;
            if (at < 0)
                return 0;
            foreach (var (note, beats) in Tune)
                if ((at -= beats) < 0)
                    // A breath between two that are the same
                    return note;
            return 0;
        }
    }

    public bool Blows => role == "piper" && Now != 0;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        if (Them is not { } them)
            return default;
        var way = them - session.Predicted.Position;
        float yaw = MathF.Atan2(-way.X, -way.Z), far = new Vector2(way.X, way.Z).Length();
        if (_start < 0)
        {
            if (role == "listener" && Mathf.Abs(far - 2.6f) > 0.35f)
                return (new Vector2(0f, far > 2.6f ? 0.5f : -0.5f), yaw, Buttons.None);
            if (far > 3.2f || session.Predicted.Velocity.Length() > 0.1f)
                return (Vector2.Zero, yaw, Buttons.None);
            _start = clock;
            if (role == "piper")
                session.GiveItem(session.Data.Find("flute")!.Index, 1);
        }
        if (role == "listener")
            return (Vector2.Zero, yaw + 0.5f, Buttons.None);
        if (session.InHand is not { Flute: true })
        {
            int slot = session.Pack.Slots.ToList().FindIndex(i => !i.Empty && session.Data.Items[i.Item].Flute);
            if (slot >= 0)
                session.Hold(slot);
        }
        if (Blows)
            flutes.Click();
        if (!_sat && Beaten > Sits)
            _sat = session.Say(Gesture.Sit);
        return (Vector2.Zero, yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        Picture = null;
        if (_start < 0)
            return false;
        if (role == "listener" && other() is { } view && session.Entities.Values.FirstOrDefault() is { } them)
        {
            if (them.Note != 0)
                _heard.Add(them.Note);
            Close(view);
            var (left, right, head) = view.Ends;
            if (_was is { } was && _clock - was.At is > 0.004 and < 0.1 and var passed && Beaten >= 0)
                _fastest = Math.Max(_fastest, new[] { left - was.Left, right - was.Right, head - was.Head }.Max(d => d.Length()) / (float)passed);
            _was = _was is { } last && _clock <= last.At ? _was : (left, right, head, _clock);
            // In the middle of the long note, when the arms are up
            double[] moments = [2, 6, 10, 16, 20, 25, 32, Sits + 17];
            if (_shot < moments.Length && Beaten > moments[_shot] && them.Note != _note)
                (Picture, _was) = ($"flute-{++_shot}", null);
            _note = them.Note;
            if (Beaten > Sits - 18 && Beaten < Sits - 4 && Mathf.Abs(left.DistanceTo(right) - 0.2f) > 0.12f)
                _problems.Add(FormattableString.Invariant($"the hands are {left.DistanceTo(right):0.00} m apart"));
        }
        return Beaten > Beats + 5;
    }

    private Camera3D? _camera;

    /// <summary>Pictures are taken from close by, around the one who plays.</summary>
    private void Close(CharacterView view)
    {
        if (_camera == null)
        {
            _camera = new Camera3D { Fov = 40f, Near = 0.05f, Far = 2000f };
            view.GetParent().AddChild(_camera);
            _camera.MakeCurrent();
        }
        float around = view.GlobalRotation.Y + (float)Beaten * 0.07f - 0.6f;
        var middle = view.GlobalPosition + Vector3.Up * (Beaten > Sits + 8 ? 0.6f : 1.3f);
        _camera.GlobalPosition = middle + new Vector3(-Mathf.Sin(around), 0.12f, -Mathf.Cos(around)) * 2.1f;
        _camera.LookAt(middle);
    }

    public int Report()
    {
        if (role == "listener")
        {
            var missed = Tune.Select(t => t.Note).Where(n => n != 0 && !_heard.Contains(n)).Distinct().ToList();
            if (missed.Count > 0)
                _problems.Add($"never heard {string.Join(", ", missed)}");
            if (session.Entities.Values.FirstOrDefault() is { Note: not 0 })
                _problems.Add("they play for ever");
            GD.Print(FormattableString.Invariant($"[flute] {flutes.Heard} notes, hands at most {_fastest:0.0} m/s"));
            if (_fastest > 10f)
                _problems.Add("something jumps");
        }
        if (flutes.Heard < Tune.Count(t => t.Note != 0))
            _problems.Add($"only {flutes.Heard} notes sounded");
        foreach (string problem in _problems.Distinct())
            GD.Print("PROBLEM: " + problem);
        GD.Print($"[flute] {role}: {(_problems.Count == 0 ? "PASS" : "FAIL")}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
