using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "sneaker" strikes out of a run in every way there is at "dummy", who only stands there. Then it walks up to a horse, which runs, sneaks up to another one
/// from behind and strikes it, and shoots a wolf that never saw it. It goes by what is on the screen, like a player.
/// </summary>
public sealed class SneakPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly bool _leads;
    private readonly string _dress;
    private readonly List<BlowNews> _blows = [];
    private readonly List<string> _problems = [], _notes = [];
    private readonly IEnumerator<(Vector2 Move, float Yaw, Buttons Buttons)> _does;
    private readonly HashSet<MoveFlags> _shown = [];
    private double _clock;
    private bool _done;
    private float _pitch = -0.12f, _wide = 3.6f;
    private Vector3? _looks;

    public SneakPilot(ClientSession session, bool leads, string dress = "")
    {
        (_session, _leads, _dress) = (session, leads, dress);
        session.BlowSeen += _blows.Add;
        _does = (leads ? All() : Stands()).GetEnumerator();
    }

    public float? Pitch => _pitch;
    public (Vector3 From, Vector3 At)? Camera { get; private set; }

    private NVector3 Me => _session.Predicted.Position;
    private NVector2 Flat => new(Me.X, Me.Z);
    private int Slot(string id) => _session.Pack.Slots.ToList().FindIndex(s => !s.Empty && s.Item == _session.Data.Find(id)!.Index);
    private static float To(NVector2 way) => MathF.Atan2(-way.X, -way.Y);

    private IEnumerable<(Vector2, float, Buttons)> Wait(int ticks, float yaw = 0f, Buttons buttons = Buttons.None)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, yaw, buttons);
    }

    private IEnumerable<(Vector2, float, Buttons)> Stands()
    {
        while (_session.Terrain == null)
            yield return default;
        foreach (var w in Wait(40)) yield return w;
        var (x, z) = FightPilot.Field(_session.Terrain);
        _session.Teleport(x, z);
        // Enough to live through all of it
        foreach (string worn in _dress != "" ? [] : new[] { "scale_cap", "scale_vest" })
        {
            _session.GiveItem(_session.Data.Find(worn)!.Index, 1);
            foreach (var w in Wait(15)) yield return w;
            _session.Wear(Slot(worn));
        }
        foreach (int w in Dresser.Dress(_session, _dress))
            foreach (var k in Wait(w)) yield return k;
        int since = 0, seen = 0;
        for (int i = 0; i < 30 * 60 && !(_blows.Count >= 4 && since > 45); i++)
        {
            since = _blows.Count > seen ? 0 : since + 1;
            seen = _blows.Count;
            // Back to where the other one expects them
            if (seen > 0 && since == 50)
                _session.Teleport(x, z);
            yield return (Vector2.Zero, MathF.PI, Buttons.None);
        }
    }

    private IEnumerable<(Vector2, float, Buttons)> All()
    {
        while (_session.Terrain == null)
            yield return default;
        foreach (var w in Wait(40)) yield return w;
        var (x, z) = FightPilot.Field(_session.Terrain);
        foreach (int w in Dresser.Dress(_session, _dress))
            foreach (var k in Wait(w)) yield return k;
        foreach (string item in new[] { "iron_sword", "bow" })
            _session.GiveItem(_session.Data.Find(item)!.Index, 1);
        _session.GiveItem(_session.Data.Find("arrow")!.Index, 20);
        foreach (var (key, strike, hand) in new[] { (Buttons.Attack, Strike.Sweep, "iron_sword"), (Buttons.Thrust, Strike.Lunge, "iron_sword"), (Buttons.Overhead, Strike.Leap, "iron_sword"), (Buttons.Attack, Strike.Lunge, "") })
        {
            _session.Teleport(x, z + 11f);
            foreach (var w in Wait(65)) yield return w;
            _session.Hold(hand == "" ? 7 : Slot(hand));
            foreach (var w in Wait(25)) yield return w;
            if (_session.Entities.Values.FirstOrDefault() is not { } other)
            {
                _problems.Add("nobody to strike at");
                yield break;
            }
            int before = _blows.Count;
            bool asked = false, flew = false;
            float from = Flat.Y;
            int swing = _session.Predicted.SwingTicks;
            // As far away as they get until it lands
            float far = 2f + (strike.RaiseTicks(swing) * strike.Kind().Runs + Strikes.FallTicks * strike.Kind().Step) * SimConfig.TickDelta;
            for (int i = 0; i < 100; i++)
            {
                NVector3 there = other.Sample(_session.ViewTick(_clock)).Position;
                var way = new NVector2(there.X, there.Z) - Flat;
                bool now = !asked && way.Length() < far && _session.Predicted.Has(MoveFlags.Sprinting);
                asked |= now;
                flew |= asked && !_session.Predicted.Grounded;
                Watch(Flat, new(there.X, there.Z), 2.5f);
                yield return (asked ? Vector2.Zero : new Vector2(0f, 1f), To(way), Buttons.Sprint | (now ? key : Buttons.None));
            }
            var hit = _blows.Skip(before).Where(b => b.By == _session.LocalId).ToList();
            bool should = strike == Strike.Leap || hand == "";
            _notes.Add($"{(hand == "" ? "fists" : strike)}:{(hit.Count > 0 ? $"{hit[0].Strike}/{hit[0].Result}" : "missed")}{(flew ? "/flew" : "")}");
            if (hit.Count == 0 || hit[0].Strike != strike || hit[0].Result != BlowResult.Hit)
                _problems.Add($"{strike} did not land");
            if (flew != should)
                _problems.Add(should ? $"{strike} stayed on the ground" : $"{strike} left the ground");
        }
        // The other one has gone, and nothing is left that could scare anyone.
        foreach (var w in Wait(70)) yield return w;
        foreach (bool sneaks in new[] { false, true })
            foreach (var w in Horse(x, z, sneaks)) yield return w;
        foreach (var w in Shoot(x, z)) yield return w;
    }

    /// <summary>Lets an animal come, while it stays so low that it isn't noticed at once.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Call(CreatureKind kind, float x, float z, List<uint> found)
    {
        _session.Teleport(x, z + 6f);
        foreach (var w in Wait(50, 0f, Buttons.Crouch)) yield return w;
        var known = _session.Creatures.Keys.ToHashSet();
        _session.Summon(kind);
        for (int i = 0; i < 90 && found.Count == 0; i++)
        {
            found.AddRange(_session.Creatures.Values.Where(c => c.Kind == kind && !known.Contains(c.Id)).Select(c => c.Id));
            yield return (Vector2.Zero, 0f, Buttons.Crouch);
        }
        if (found.Count == 0)
            _problems.Add($"no {kind} came");
    }

    private (NVector2 At, NVector2 Ahead, bool Runs)? Of(uint id)
    {
        if (_session.Creatures.GetValueOrDefault(id) is not { } c)
            return null;
        double tick = _session.ViewTick(_clock);
        var leg = c.Trail.LegAt(tick);
        (float sin, float cos) = MathF.SinCos(leg.Facing);
        return (leg.At(tick), new(-sin, -cos), NVector2.Distance(leg.At(tick), leg.At(tick + 1)) * SimConfig.TickRate > 3f);
    }

    private IEnumerable<(Vector2, float, Buttons)> Horse(float x, float z, bool sneaks)
    {
        float alarm = _session.Data.Animals!.Kinds.First(k => k.Kind == CreatureKind.Horse).Alarm;
        // An animal may turn around just then, as it does for a player.
        for (int tries = 1; tries <= 3; tries++)
        {
            List<uint> found = [];
            foreach (var w in Call(CreatureKind.Horse, x, z, found)) yield return w;
            if (found.Count == 0)
                yield break;
            _session.Hold(Slot("iron_sword"));
            int before = _blows.Count;
            float nearest = 99f;
            for (int i = 0; i < 30 * 16 && Of(found[0]) is var (at, ahead, runs); i++)
            {
                var way = at - Flat;
                float far = way.Length();
                Watch(Flat, at, 3.1f);
                if (runs)
                    break;
                nearest = MathF.Min(nearest, far);
                if (!sneaks)
                {
                    yield return (new Vector2(0f, 1f), To(way), Buttons.None);
                    continue;
                }
                if (_session.Predicted.Crouching)
                    _shown.Add(MoveFlags.Crouching);
                bool behind = NVector2.Dot(-way, ahead) < -0.6f * far;
                if (behind && far < 2.2f)
                {
                    foreach (var w in Wait(1, To(way), Buttons.Crouch | Buttons.Thrust)) yield return w;
                    foreach (var w in Wait(60, To(way), Buttons.Crouch)) yield return w;
                    break;
                }
                // Around it, and not too near before it looks the other way
                var side = new NVector2(-ahead.Y, ahead.X) * (NVector2.Dot(-way, new(-ahead.Y, ahead.X)) < 0f ? -1f : 1f);
                var goal = behind ? at : at + (NVector2.Dot(-way, ahead) > 0f ? side * 7f : side * 3f - ahead * 6f);
                yield return (new Vector2(0f, 1f), To(goal - Flat), Buttons.Crouch);
            }
            var mine = _blows.Skip(before).Where(b => b.By == _session.LocalId).ToList();
            _notes.Add(sneaks ? $"sneaked to {nearest:0.0} m:{(mine.Count > 0 ? mine[0].Result : "noticed")}" : $"walked to {nearest:0.0} m");
            if (!sneaks)
            {
                // It came within that distance only because nobody stood upright there.
                if (nearest < MathF.Min(alarm, 12f) - 3f)
                    _problems.Add($"a horse let someone walk up to {nearest:0.0} m");
                yield break;
            }
            if (mine.Any(b => b.Result == BlowResult.Surprised))
                yield break;
        }
        _problems.Add("no horse was surprised in three tries");
    }

    private IEnumerable<(Vector2, float, Buttons)> Shoot(float x, float z)
    {
        for (int tries = 1; tries <= 3; tries++)
        {
            List<uint> found = [];
            foreach (var w in Call(CreatureKind.Wolf, x, z, found)) yield return w;
            if (found.Count == 0)
                yield break;
            _session.Hold(Slot("bow"));
            int before = _blows.Count;
            var draws = _session.Data.Find("bow")!.Bow!;
            for (int i = 0; i < 110 && Of(found[0]) is var (at, _, _); i++)
            {
                NVector3 target = new(at.X, _session.Terrain!.HeightAt(at.X, at.Y) + 0.55f, at.Y);
                float yaw = To(at - Flat), pitch = 0f;
                for (int k = 0; k < 6; k++)
                {
                    var to = target - ArrowFlight.Shoulder(Me, yaw, low: true);
                    float flat = new NVector2(to.X, to.Z).Length(), seconds = flat / draws.Speed;
                    (yaw, pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y + ArrowFlight.Gravity / 2f * seconds * seconds, flat));
                }
                _pitch = pitch;
                Watch(Flat, Flat + (at - Flat) * 0.25f, 2.3f);
                yield return (Vector2.Zero, yaw, Buttons.Crouch | (i is > 20 and < 70 ? Buttons.Attack : Buttons.None));
            }
            _pitch = -0.12f;
            var hit = _blows.Skip(before).Where(b => b.By == _session.LocalId).ToList();
            _notes.Add($"arrow:{(hit.Count > 0 ? hit[0].Result : "no surprise")}");
            if (hit.Any(b => b.Result == BlowResult.Surprised))
            {
                foreach (var w in Wait(25, 0f, Buttons.Crouch)) yield return w;
                yield break;
            }
        }
        _problems.Add("no wolf was surprised by an arrow in three tries");
    }

    /// <summary>From the side, so that both can be seen.</summary>
    private void Watch(NVector2 me, NVector2 at, float away)
    {
        if (DisplayServer.GetName() == "headless" || _session.Terrain == null)
            return;
        float ground = Me.Y;
        NVector2 way = at - me, across = way.Length() > 0.1f ? NVector2.Normalize(way) : new(0f, -1f);
        var middle = me + across * MathF.Min(way.Length() * 0.5f, 3f);
        _wide = Mathf.Lerp(_wide, away + MathF.Min(way.Length(), 7f) * 0.3f, 0.05f);
        var side = new NVector2(-across.Y, across.X);
        var from = middle + side * _wide - across * (_wide * 0.35f);
        Vector3 wants = new(from.X, MathF.Max(ground, _session.Terrain.HeightAt(from.X, from.Y)) + 1.55f, from.Y), look = new(middle.X, ground + 0.9f, middle.Y);
        // Cut when they were sent elsewhere
        bool cuts = Camera is not { } was || was.At.DistanceTo(look) > 5f;
        _looks = cuts ? look : _looks!.Value.Lerp(look, 0.16f);
        Camera = (cuts ? wants : Camera!.Value.From.Lerp(wants, 0.09f), _looks.Value);
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        if (!_done && _does.MoveNext())
            return _does.Current;
        _done = true;
        return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        if (_leads && !_shown.Contains(MoveFlags.Crouching))
            _problems.Add("never crouched");
        foreach (string p in _problems)
            GD.Print($"[sneak] PROBLEM: {p}");
        GD.Print($"[sneak] RESULT problems={_problems.Count} {string.Join(", ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
