using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks hostile people on the full mainland. "avenger" clears a small camp and takes what is in its chest, is attacked beside a road, sees a
/// star fall and opens it, and looks at a huge animal and at robbers.
/// </summary>
public sealed class BanditPilot(ClientSession session, Func<string> prompt, Func<string> news) : IPilot
{
    private static readonly string[] Outfit = ["iron_spear", "hide_vest", "iron_cap"];
    private readonly List<string> _problems = [], _notes = [];
    private readonly HashSet<string> _taken = [];
    private readonly HashSet<Stance> _seen = [];
    private readonly List<HappeningEnd> _ends = [];
    private readonly BeastFighter _fighter = new(session);
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    private bool _done;
    private double _tick, _clock;
    private int _deaths, _slain, _arrows;

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; }
    private NVector3 Me => session.Predicted.Position;
    private int Coins => session.Pack.CountOf(session.Data.Trade!.Coin.Index);

    private void Check(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private void Shoot(string name)
    {
        if (_taken.Add(name))
            Picture = $"bandits-{name}";
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (Picture, _clock) = (null, clock);
        if (_script == null)
        {
            session.Died += (cause, _) =>
            {
                _deaths++;
                _notes.Add($"died of {cause}");
            };
            session.CreatureGone += (_, killed) => _slain += killed ? 1 : 0;
            session.HappeningEnded += (_, end) => _ends.Add(end);
            _script = Play().GetEnumerator();
        }
        _arrows = Math.Max(_arrows, session.Arrows.Count);
        foreach (var c in Hostile)
            _seen.Add(c.Trail.LegAt(_tick).Stance);
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    private IEnumerable<RemoteCreature> Hostile => session.Creatures.Values.Where(c => c.Kind is CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief);
    private IEnumerable<RemoteObject> Things(ObjectKind kind, NVector2 near) => session.Objects.Values.Where(o => o.Kind == kind && NVector2.Distance(new(o.Latest.Position.X, o.Latest.Position.Z), near) < 30f);
    private float Toward(NVector2 at) => MathF.Atan2(Me.X - at.X, Me.Z - at.Y);
    private float Away(NVector2 at) => NVector2.Distance(at, new(Me.X, Me.Z));

    private IEnumerable<(Vector2, float, Buttons)> Wait(int ticks, NVector2? look = null)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, look is { } at ? Toward(at) : session.Predicted.Facing, Buttons.None);
    }

    private IEnumerable<(Vector2, float, Buttons)> Until(Func<bool> so, string what, float seconds, NVector2? look = null, Action? ask = null)
    {
        for (int i = 0; i < seconds * 30 && !so(); i++)
        {
            if (i % 20 == 0)
                ask?.Invoke();
            yield return (Vector2.Zero, look is { } at ? Toward(at) : session.Predicted.Facing, Buttons.None);
        }
        Check(so(), $"waited in vain until {what} (at {Me})");
    }

    /// <summary>Walks somewhere, around whatever is in the way.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Walk(NVector2 to, float near, float seconds)
    {
        var last = Me;
        int aside = 0, stuck = 0;
        for (int i = 0; i < seconds * 30 && Away(to) > near; i++)
        {
            if (i % 20 == 19)
            {
                aside = NVector3.Distance(last, Me) < 0.5f ? 25 : 0;
                // Around it on the other side, if this one leads nowhere
                stuck += aside > 0 ? 1 : 0;
                last = Me;
            }
            aside--;
            yield return (new Vector2(aside <= 0 ? 0f : stuck % 4 < 2 ? 1f : -1f, 1f), Toward(to), Buttons.None);
        }
        Check(Away(to) <= near, $"is still {Away(to):0.0} m from {to}");
    }

    private int Slot(string id) => session.Pack.Slots.ToList().FindIndex(s => !s.Empty && session.Data.Items[s.Item].Id == id);

    private IEnumerable<(Vector2, float, Buttons)> Equip()
    {
        foreach (string id in Outfit)
            if (Slot(id) < 0 && !session.Pack.Worn.Any(s => !s.Empty && session.Data.Items[s.Item].Id == id))
                session.GiveItem(session.Data.Find(id)!.Index, 1);
        foreach (var s in Wait(30)) yield return s;
        foreach (string id in Outfit.Skip(1))
            if (Slot(id) is >= 0 and var slot)
            {
                session.Wear(slot);
                foreach (var s in Wait(15)) yield return s;
            }
        session.Hold(Math.Max(0, Slot(Outfit[0])));
        foreach (var s in Wait(10)) yield return s;
    }

    /// <summary>Fights until none are left. Whoever dies gets everything again and goes back.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Fight(NVector2 middle, NVector2 start, float seconds, string name)
    {
        int before = _deaths, quiet = 0;
        for (int i = 0; i < seconds * 30 && quiet < 45; i++)
        {
            if (_deaths > before)
            {
                before = _deaths;
                foreach (var s in Wait(60)) yield return s;
                foreach (var s in Equip()) yield return s;
                session.Teleport(start.X, start.Y);
                foreach (var s in Wait(45, middle)) yield return s;
            }
            var foe = Hostile.Where(c => NVector2.Distance(c.Trail.At(_tick), middle) < 90f).ToList();
            quiet = foe.Count == 0 ? quiet + 1 : 0;
            if (foe.Count == 0)
            {
                yield return (Vector2.Zero, Toward(middle), Buttons.None);
                continue;
            }
            var play = _fighter.Decide(_clock);
            if (foe.Any(c => Away(c.Trail.At(_tick)) < 5f && c.Trail.LegAt(_tick).Stance == Stance.Readies))
                Shoot($"{name}-fight");
            yield return (new Vector2(play.X, play.Y), play.Yaw, play.Buttons);
        }
        Check(quiet >= 45, $"{name}: {Hostile.Count()} are still alive");
    }

    private IEnumerable<(Vector2, float, Buttons)> Open(RemoteObject? chest, string name)
    {
        Check(chest != null, $"{name}: there is no chest");
        if (chest == null)
            yield break;
        var at = new NVector2(chest.Latest.Position.X, chest.Latest.Position.Z);
        foreach (var s in Walk(at, 1.7f, 20)) yield return s;
        Pitch = -0.5f;
        foreach (var s in Wait(25, at)) yield return s;
        // Arrows that missed may lie before it.
        for (int i = 0; i < 6 && prompt().Contains("pick up") && Things(ObjectKind.Drop, at).FirstOrDefault() is { } loose; i++)
        {
            session.PickUp(loose.Id);
            foreach (var s in Wait(15, at)) yield return s;
        }
        Check(prompt().Contains("open the chest"), $"{name}: the screen says \"{prompt()}\"");
        Shoot($"{name}-chest");
        foreach (var s in Wait(5, at)) yield return s;
        RemoteObject? Box() => Things(ObjectKind.Cache, at).FirstOrDefault();
        foreach (var s in Until(() => Box()?.State is CacheState.Empty or CacheState.Offers, $"{name}: the chest bursts open", 8, at, () =>
        {
            if (Box() is { Full: true } full)
                session.PickUp(full.Id);
        })) yield return s;
        Shoot($"{name}-burst");
        foreach (var s in Wait(45, at)) yield return s;
        // One thing after another off the ground, and nothing that others lost further away
        RemoteObject? Nearest() => Things(ObjectKind.Drop, at).Where(o => NVector2.Distance(new(o.Latest.Position.X, o.Latest.Position.Z), at) < 5f).MinBy(o => NVector3.Distance(o.Latest.Position, Me));
        int before = session.Pack.Grams;
        for (int i = 0; i < 25 && Nearest() is { } lies; i++)
        {
            var there = new NVector2(lies.Latest.Position.X, lies.Latest.Position.Z);
            foreach (var s in Walk(there, 1.5f, 3)) yield return s;
            session.PickUp(lies.Id);
            foreach (var s in Wait(12, there)) yield return s;
        }
        Check(session.Pack.Grams > before, $"{name}: nothing was taken out of the chest");
        Pitch = null;
    }

    private IEnumerable<(Vector2, float, Buttons)> Play()
    {
        foreach (var s in Wait(30)) yield return s;
        foreach (var s in Equip()) yield return s;

        // The small camp closest to where the first players arrive
        var land = session.Terrain!.Land;
        var home = new NVector2(land.Starts[0].X, land.Starts[0].Z);
        var camp = Mainland.RoadsOf(land)!.Camps.Where(c => c.Size == 0).MinBy(c => NVector2.Distance(c.At, home));
        var front = camp.At + new NVector2(MathF.Sin(camp.Turn), MathF.Cos(camp.Turn)) * 32f;
        session.Teleport(front.X, front.Y);
        foreach (var s in Wait(75, camp.At)) yield return s;
        Check(Things(ObjectKind.Camp, camp.At).Count() > 8, $"only {Things(ObjectKind.Camp, camp.At).Count()} things stand in the camp at {camp.At}");
        Check(Hostile.Count() == 3, $"{Hostile.Count()} people live in the camp");
        Check(Things(ObjectKind.Cache, camp.At).FirstOrDefault()?.State == CacheState.Guarded, "the chest is not guarded");
        Shoot("camp");
        foreach (var s in Wait(10, camp.At)) yield return s;
        foreach (var s in Fight(camp.At, front, 150, "camp")) yield return s;
        _notes.Add($"camp: {_slain} slain, {_deaths} deaths, {session.Vitals?.Health:0} health left");
        Check(_slain >= 3, $"only {_slain} were slain");
        int coins = Coins;
        foreach (var s in Open(Things(ObjectKind.Cache, camp.At).FirstOrDefault(), "camp")) yield return s;
        _notes.Add($"{Coins - coins} coins and {session.Pack.Slots.Count(s => !s.Empty)} stacks");

        // An ambush, on open ground where nobody lives
        var field = camp.At + (home - camp.At) * 0.4f;
        session.Teleport(field.X, field.Y);
        foreach (var s in Wait(60)) yield return s;
        int slain = _slain;
        session.Summon(CreatureKind.Bandit);
        foreach (var s in Until(() => Hostile.Any(), "someone jumps up", 6)) yield return s;
        foreach (var s in Fight(field, field, 90, "ambush")) yield return s;
        Check(_slain >= slain + 3, $"{_slain - slain} of those in the ambush were slain");

        // A star
        session.Summon(CreatureKind.Chief);
        foreach (var s in Until(() => session.Happenings.Count > 0, "a star falls", 5)) yield return s;
        if (session.Happenings.FirstOrDefault() is { Kind: HappeningKind.Star } star)
        {
            Pitch = 0.35f;
            foreach (var s in Until(() => star.Lands < _tick + 14 * 30, "it is close", 45, star.At)) yield return s;
            Shoot("star");
            foreach (var s in Wait(5, star.At)) yield return s;
            Check(news().Contains("Falling star") && news().Contains("lands in"), $"the screen says \"{news()}\"");
            Pitch = null;
            foreach (var s in Until(() => Things(ObjectKind.Cache, star.At).Any(), "it lands", 20, star.At)) yield return s;
            Shoot("star-landed");
            foreach (var s in Wait(5, star.At)) yield return s;
            foreach (var s in Open(Things(ObjectKind.Cache, star.At).FirstOrDefault(), "star")) yield return s;
            foreach (var s in Until(() => _ends.Count > 0, "it is over", 5)) yield return s;
            Check(_ends.FirstOrDefault() == HappeningEnd.Won && session.Happenings.Count == 0, $"it ended with {string.Join(" ", _ends)}");
        }
        else
            Check(false, $"something else than a star: {session.Happenings.FirstOrDefault()}");
        // The others are only looked at, from further away.
        foreach (string name in new[] { "beast", "robbers" })
        {
            int had = session.Happenings.Count;
            session.Summon(CreatureKind.Chief);
            foreach (var s in Until(() => session.Happenings.Count > had, $"{name} come", 5)) yield return s;
            if (session.Happenings.Count <= had)
                yield break;
            var at = session.Happenings[^1].At;
            foreach (var s in Until(() => session.Creatures.Values.Any(c => NVector2.Distance(c.Trail.At(_tick), at) < 40f), $"{name} can be seen", 8, at)) yield return s;
            foreach (var s in Walk(at, 34f, 15)) yield return s;
            foreach (var s in Wait(5, at)) yield return s;
            Shoot(name);
            foreach (var s in Wait(10, at)) yield return s;
            _notes.Add(news().Split('\n')[^1]);
            session.Teleport(field.X + 400f * (had + 1), field.Y);
            foreach (var s in Wait(60)) yield return s;
        }
        Check(_seen.Contains(Stance.Readies) && _seen.Contains(Stance.Strikes), $"they only did {string.Join(" ", _seen)}");
        Check(_arrows > 0, "nobody shot an arrow");
        Check(_deaths <= 2, $"died {_deaths} times");
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        _tick = tick - SimConfig.InterpolationTicks;
        return _done;
    }

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[bandits] PROBLEM: {p}");
        GD.Print($"[bandits] RESULT problems={_problems.Count} corrections={session.Corrections} largest={session.LargestCorrection:0.00} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
