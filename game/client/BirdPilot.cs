using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Voice;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks what a tame flying animal does without its rider: it must fly up to something high near its owner, come when they whistle into the
/// microphone or press a key, let them get on, and follow them.
/// </summary>
public sealed class BirdPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly FlyerField _field;
    private readonly IEnumerator<int> _script;
    private readonly List<string> _problems = [];
    private readonly List<FlyerNews> _news = [];
    private double _clock, _whistles = -1;
    private int _step, _wait;
    private float _yaw, _pitch = -0.1f;
    private bool _done;
    private string _picture = "";

    public BirdPilot(ClientSession session, VoiceChat voice, FlyerField field)
    {
        (_session, _field) = (session, field);
        // They hum all the time, which must not call anything, and now and then whistle.
        double begun = 0, since = -1;
        voice.Instead = t =>
        {
            if (_whistles != since)
                (since, begun) = (_whistles, t);
            double into = t - begun;
            return since > 0 && into < 0.5 ? 0.2f * (float)Math.Sin(Math.Tau * (1500 * into + 500 * into * into)) : 0.2f * (float)(Math.Sin(Math.Tau * 180 * t) * 0.6 + Math.Sin(Math.Tau * 720 * t) * 0.3 + Math.Sin(Math.Tau * 2400 * t) * 0.1);
        };
        voice.Held = true;
        session.FlyerTold += (news, kind, much) =>
        {
            _news.Add(news);
            GD.Print($"[bird]   {news} {kind.Name} {much}");
        };
        voice.Whistled += () => _heard++;
        _voice = voice;
        _script = Play().GetEnumerator();
    }

    private readonly VoiceChat _voice;
    public string? Picture { get { var p = _picture; _picture = ""; return p == "" ? null : p; } }
    public float? Pitch => _pitch;

    private RemoteObject? Bird => _session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Flyer);
    private NVector3 BirdAt => Bird is { } b ? _session.Frames.At(b.Frame, _session.FrameTick(_clock)).ToWorld(b.Placed).Position : default;
    private static float Flat(NVector3 a, NVector3 b) => new NVector2(a.X - b.X, a.Z - b.Z).Length();

    private void LookAt(NVector3 at)
    {
        var way = at - _session.Here - new NVector3(0f, 1.6f, 0f);
        (_yaw, _pitch) = (MathF.Atan2(-way.X, -way.Z), Math.Clamp(MathF.Atan2(way.Y, new NVector2(way.X, way.Z).Length()), -0.6f, 0.9f));
    }

    private IEnumerable<int> Until(Func<bool> so, string what, int most = 600)
    {
        for (int i = 0; i < most; i++)
        {
            if (so())
            {
                GD.Print($"[bird] {what} after {_step / 30f:0.0} s");
                yield break;
            }
            yield return 1;
        }
        _problems.Add($"it never happened that {what}");
    }

    private IEnumerable<int> Play()
    {
        yield return 60;
        var flora = _session.Terrain!.Flora;
        var land = _session.Terrain.Land;
        // A place between trees
        var start = land.Starts[0];
        var (tx, tz) = Enumerable.Range(0, 600).Select(i => (X: start.X + MathF.Cos(i * 2.4f) * (40f + i * 0.5f), Z: start.Z + MathF.Sin(i * 2.4f) * (40f + i * 0.5f)))
            .First(p => flora.StandingNear(p.X, p.Z, 15f).Any(t => t.Prop.IsTree) && !flora.StandingNear(p.X, p.Z, 11f).Any());
        _session.Teleport(tx, tz);
        yield return 60;
        _session.MakeCart(ObjectKind.Flyer);
        foreach (int w in Until(() => Bird != null, "there is one"))
            yield return w;
        if (Bird is not { } first)
            yield break;
        var kind = first.Form.Flyer;
        LookAt(BirdAt + new NVector3(0f, 1f, 0f));
        foreach (int w in Until(() => _session.Flights.Count > 0, "it takes off by itself"))
            yield return w;
        for (int i = 0; i < 300 && _session.Flights.Count > 0; i++)
        {
            LookAt(_session.Flights.Values.First().PositionAt(_session.Frames, _session.FrameTick(_clock)));
            if (i == 30)
                _picture = "bird-up";
            yield return 1;
        }
        foreach (int w in Until(() => Bird != null && BirdAt.Y > _session.Here.Y + 3f, "it sits high up"))
            yield return w;
        GD.Print($"[bird] it sits {BirdAt.Y - _session.Here.Y:0.0} m above and {Flat(BirdAt, _session.Here):0.0} m away");
        LookAt(BirdAt);
        yield return 60;
        for (int i = 0; i < 4; i++)
        {
            _picture = $"bird-perch-{i}";
            yield return 25;
        }
        if (_news.Contains(FlyerNews.Comes))
            _problems.Add("it came because of humming");
        _whistles = _clock;
        foreach (int w in Until(() => _news.Contains(FlyerNews.Comes), "it hears a whistle", 90))
            yield return w;
        for (int i = 0; i < 300 && _session.Flights.Count > 0; i++)
        {
            LookAt(_session.Flights.Values.First().PositionAt(_session.Frames, _session.FrameTick(_clock)));
            if (i == 40)
                _picture = "bird-comes";
            yield return 1;
        }
        foreach (int w in Until(() => Bird != null && NVector3.Distance(BirdAt, _session.Here) < 5f, "it is beside its owner"))
            yield return w;
        LookAt(BirdAt + new NVector3(0f, 1f, 0f));
        yield return 40;
        for (int i = 0; i < 4; i++)
        {
            _picture = $"bird-beside-{i}";
            yield return 20;
        }
        for (int i = 0; i < 90 && Bird is { } waits && _session.Predicted.Burden != Burden.Flyer; i++)
        {
            _walk = Flat(BirdAt, _session.Here) > 1.4f;
            if (i % 15 == 14)
                _session.Mount(waits.Id);
            LookAt(BirdAt + new NVector3(0f, 1f, 0f));
            yield return 1;
        }
        _walk = false;
        foreach (int w in Until(() => _session.Predicted.Burden == Burden.Flyer && _session.Predicted.Flyer == kind.Seed, "they sit on it", 60))
            yield return w;
        _session.PutDown();
        foreach (int w in Until(() => _session.Predicted.Burden == Burden.None && Bird != null, "they are off again", 60))
            yield return w;
        // Far away it follows, and the key calls it too.
        _session.Teleport(tx + 60f, tz);
        foreach (int w in Until(() => Bird != null && _session.Flights.Count == 0 && Flat(BirdAt, _session.Here) < 25f && Flat(_session.Here, new NVector3(tx, 0f, tz)) > 40f, "it followed"))
            yield return w;
        _news.Clear();
        _field.Call(whistled: false);
        foreach (int w in Until(() => _news.Contains(FlyerNews.Comes) || Bird != null && NVector3.Distance(BirdAt, _session.Here) < 5f, "it hears the call"))
            yield return w;
        foreach (int w in Until(() => Bird != null && NVector3.Distance(BirdAt, _session.Here) < 5f, "it came again"))
            yield return w;
    }

    private bool _walk;
    private int _heard;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        _step++;
        _voice.Held = true;
        if (_session.Terrain != null && !_done && --_wait <= 0)
        {
            _done = !_script.MoveNext();
            _wait = _done ? 0 : _script.Current;
        }
        return (_walk ? new Vector2(0f, 0.6f) : Vector2.Zero, _yaw, Buttons.None);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[bird] PROBLEM: {problem}");
        GD.Print($"[bird] whistled {_heard} times");
        GD.Print($"[bird] RESULT problems={_problems.Count} in {_step / 30} s");
        return Math.Min(_problems.Count, 100);
    }
}
