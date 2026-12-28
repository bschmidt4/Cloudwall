using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Voice;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks voices with a hum instead of a microphone. "caller" talks without a pause from one place after another, and at last from a cellar.
/// "hearer" stands still, measures what comes out of the speakers, and mutes them in the end.
/// </summary>
public sealed class VoicePilot : IPilot
{
    /// <summary>How far to the east, and how loudly. No two are equally far, so that the hearer knows which one it is.</summary>
    private static readonly (int East, Loudness Loudness)[] Places =
    [
        (4, Loudness.Talk), (14, Loudness.Talk), (22, Loudness.Talk), (33, Loudness.Talk), (36, Loudness.Shout), (-6, Loudness.Talk), (-3, Loudness.Whisper), (-12, Loudness.Whisper),
    ];
    private const int Each = 120, Start = 90, CellarAt = 8, InCellar = Start + 260, End = InCellar + 480;
    /// <summary>Quieter than this is silence.</summary>
    private const float Silent = 0.0003f;

    private readonly ClientSession _session;
    private readonly VoiceChat _voice;
    private readonly bool _calls;
    private readonly AudioEffectCapture _speakers = new() { BufferLength = 1f };
    private readonly Dictionary<int, List<Vector2>> _loud = [];
    private readonly List<string> _problems = [];
    private readonly List<Vector2> _below = [], _muted = [];
    public string? Picture { get; private set; }
    private bool _pictured;
    private int _step, _place = int.MinValue, _muffled, _echoed;
    private double _since, _belowSince, _mutedSince;
    private bool _done;

    public VoicePilot(ClientSession session, string role, VoiceChat voice)
    {
        (_session, _voice, _calls) = (session, voice, role == "caller");
        if (_calls)
            voice.Instead = t => 0.35f * (float)(Math.Sin(Math.Tau * 220 * t) * 0.7 + Math.Sin(Math.Tau * 440 * t) * 0.3);
        else
        {
            // Before checks are made silent, and only voices
            AudioServer.AddBusEffect(0, _speakers, 0);
            AudioServer.SetBusMute(AudioServer.GetBusIndex(Sounds.All), true);
        }
    }

    /// <summary>Where the hearer stands. The server must be started with "--start 0".</summary>
    private NVector3 Base => new(_session.Terrain!.Land.Starts[0].X, 0, _session.Terrain.Land.Starts[0].Z);

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _step++;
        if (!_calls)
        {
            if (_step == 20)
                _session.Teleport(Base.X, Base.Z);
            _done |= _step > 30 * 100;
            return default;
        }
        _voice.Held = true;
        int turn = (_step - Start) / Each;
        if (_step >= Start && turn < Places.Length)
        {
            if ((_step - Start) % Each == 0)
                _session.Teleport(Base.X + Places[turn].East, Base.Z);
            // Voices arrive a moment before others see where they come from now.
            if ((_step - Start) % Each == 20)
                _voice.Switch(Places[turn].Loudness);
            return default;
        }
        int late = _step - Places.Length * Each;
        if (late < Start)
            return default;
        float x = Base.X + 1f, z = Base.Z + CellarAt;
        if (late == Start)
        {
            _voice.Switch(Loudness.Talk);
            _session.Teleport(x, z - 3f);
        }
        if (late == Start + 60)
            _session.PlaceCellar(new NVector3(Base.X, _session.Terrain!.HeightAt((int)Base.X, (int)z), z));
        _done = late > End;
        if (late < Start + 120)
            return default;
        var me = _session.Predicted.Position;
        float dx = x - me.X, dz = z + 9f - me.Z;
        return (dx * dx + dz * dz > 0.04f ? new Vector2(0, 0.8f) : Vector2.Zero, MathF.Atan2(-dx, -dz), Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        if (_calls)
            return _done;
        var sound = _speakers.GetBuffer(_speakers.GetFramesAvailable());
        double now = tick / Cloudwall.Shared.SimConfig.TickRate;
        if (_session.Entities.Values.FirstOrDefault() is not { } caller)
            // They are done, and so are we.
            return _done || _muted.Count > 0;
        // Someone talking a few meters ahead of the camera
        Picture = !_pictured && _place == 4 && now - _since > 2 ? "voice" : null;
        _pictured |= Picture != null;
        if (sound.Length == 0)
            return _done;
        var volume = new Vector2(Mathf.Sqrt(sound.Sum(s => s.X * s.X) / sound.Length), Mathf.Sqrt(sound.Sum(s => s.Y * s.Y) / sound.Length));
        var at = caller.Sample(tick).Position - local;
        if (at.Y < -2.5f)
        {
            _belowSince = _belowSince == 0 ? now : _belowSince;
            double below = now - _belowSince;
            // Halfway through they have heard enough.
            if (below > 5 && _mutedSince == 0)
            {
                _session.Mute(caller.Id, true);
                _mutedSince = now;
            }
            else if (_mutedSince > 0 && now - _mutedSince > 2)
                _muted.Add(volume);
            else if (_mutedSince == 0 && below > 1.5)
            {
                _below.Add(volume);
                var (muffled, echoes) = _voice.Surroundings(caller.Id) ?? default;
                (_muffled, _echoed) = (_muffled + (muffled ? 1 : 0), _echoed + (echoes ? 1 : 0));
            }
            return _done;
        }
        int place = MathF.Abs(at.Z) < 1.5f ? (int)MathF.Round(at.X) : int.MinValue;
        if (place != _place)
            (_place, _since) = (place, now);
        // What they said elsewhere is still on its way.
        if (place != int.MinValue && now - _since > 1.5)
        {
            if (!_loud.TryGetValue(place, out var all))
                _loud[place] = all = [];
            all.Add(volume);
        }
        return _done;
    }

    private void Expect(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    public int Report()
    {
        if (!_calls)
        {
            static Vector2 Mean(IReadOnlyCollection<Vector2> all) => all.Count == 0 ? new Vector2(-1, -1) : new Vector2(all.Average(v => v.X), all.Average(v => v.Y));
            var loud = Places.ToDictionary(p => p.East, p => Mean(_loud.GetValueOrDefault(p.East) ?? []));
            foreach (var (east, how) in Places)
                GD.Print(FormattableString.Invariant($"[voice]   {how} from {east} m: left {loud[east].X:0.00000} right {loud[east].Y:0.00000} ({_loud.GetValueOrDefault(east)?.Count ?? 0} times)"));
            float Sum(int east) => loud[east].X + loud[east].Y;
            Expect(loud.Values.All(v => v.X >= 0f), "some places were never measured");
            Expect(Sum(4) > Sum(14) * 1.5f && Sum(14) > Sum(22) * 1.5f && Sum(22) > Silent, "voices don't fade with distance");
            Expect(Sum(33) < Silent, "a voice carries too far");
            Expect(Sum(36) > Silent * 10f, "a shout doesn't carry far enough");
            Expect(Sum(-3) > Silent * 10f && Sum(-12) < Silent, "a whisper carries too far, or not at all");
            Expect(loud[4].Y > loud[4].X * 1.3f && loud[-6].X > loud[-6].Y * 1.3f, "voices don't come from where people stand");
            var (below, muted) = (Mean(_below), Mean(_muted));
            GD.Print(FormattableString.Invariant($"[voice]   from the cellar: {below.X + below.Y:0.00000}, muffled {_muffled} and echoing {_echoed} of {_below.Count} times, once muted {muted.X + muted.Y:0.00000}"));
            Expect(_below.Count > 30 && below.X > 0f && below.X + below.Y > Silent, "nothing is heard from the cellar");
            Expect(_muffled > _below.Count * 0.9f && _echoed > _below.Count * 0.9f, "a voice from a cellar isn't muffled or doesn't echo");
            Expect(_muted.Count > 30 && muted.X >= 0f && muted.X + muted.Y < Silent, "someone who was muted can still be heard");
        }
        foreach (string problem in _problems)
            GD.Print($"[voice] PROBLEM: {problem}");
        GD.Print($"[voice] RESULT: {(_problems.Count == 0 ? "ok" : "failed")}, {(_calls ? "caller" : "hearer")}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
