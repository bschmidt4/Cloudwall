using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// "customer" deals with a trader on the road the way a player does, only by what the screen says: watches them put up their stand, buys what lies
/// there, sells something, takes on work, and watches them leave. "nightowl" looks at how they spend the night. "stallgoer" and "stroller" do the same
/// on an island: with a trader who has a stall, and with one who holds out what they sell.
/// </summary>
public sealed class ShopPilot(ClientSession session, string role, StallField stalls, TradeView trade, Func<string> prompt) : IPilot
{
    private readonly List<string> _problems = [], _notes = [];
    private readonly HashSet<string> _taken = [];
    private readonly List<TradeResult> _dealt = [];
    private IEnumerator<(Vector2, float, Buttons)>? _script;
    /// <summary>How far the hands of the trader were from whatever they moved.</summary>
    private readonly List<float> _misses = [];
    private readonly Dictionary<string, (float Sum, int Count, Godot.Vector3 Way)> _moments = [];
    private readonly List<(double At, Vector3 Left, Vector3 Right, Vector3 Head)> _path = [];
    private readonly Dictionary<string, (float Hand, float Head)> _speeds = [];
    private double _since;
    private bool _kneels;
    private bool _done;
    private double _tick, _clock;
    /// <summary>On an island: the trader they deal with.</summary>
    private uint _with;
    private float _yaw, _pitch;
    /// <summary>What to look at, or null to keep looking where they do.</summary>
    private Func<NVector3?>? _looks;

    public string? Picture { get; private set; }
    public float? Pitch => _pitch;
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
            Picture = $"shop-{name}";
    }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        _clock = clock;
        if (_script == null)
        {
            session.Dealt += (result, _) => _dealt.Add(result);
            _script = (role switch { "customer" => Customer(), "nightowl" => Night(), _ => Islander(role == "stallgoer" ? ShopKind.Stall : ShopKind.Hands) }).GetEnumerator();
        }
        if (_looks?.Invoke() is { } there)
        {
            var at = session.Frames.At(session.Predicted.Frame, session.FrameTick(clock)).ToWorld(there);
            // Turns the head as a person would, from where the camera is
            var to = new Vector3(at.X, at.Y, at.Z) - stalls.Eye;
            static float Up(Vector3 way) => MathF.Atan2(way.Y, MathF.Sqrt(way.X * way.X + way.Z * way.Z));
            _yaw += Mathf.AngleDifference(MathF.Atan2(-stalls.Way.X, -stalls.Way.Z), MathF.Atan2(-to.X, -to.Z)) * 0.1f;
            _pitch = Mathf.Clamp(_pitch + (Up(to) - Up(stalls.Way)) * 0.1f, -1.1f, 0.5f);
        }
        if (Trader is { } busy)
        {
            var hands = stalls.Misses(busy.Id);
            if (hands is { } miss)
                _misses.Add(miss);
            // Which moment that was
            var up = session.Objects.Values.FirstOrDefault(o => o.Kind == ObjectKind.Camp && (CampThing)o.Form.Variant == CampThing.Stand);
            if (up == null)
                _since = clock;
            string when = $"{(Shop is { } stall ? stall.Phase == ShopPhase.Unfolds ? up == null ? stall.Stand.ToString() : $"{clock - _since:0}s" : stall.Phase + (stall.Stand == StandIs.Up ? "" : $"-{stall.Stand}") : "gone")}";
            if (hands is { } off)
                _moments[when] = _moments.GetValueOrDefault(when) is var (sum, count, way) ? (sum + off, count + 1, way + stalls.Lacks(busy.Id)) : default;
            // How fast hands and head get over a tenth of a second
            if (Shop != null && stalls.Limbs(busy.Id) is { } limbs)
            {
                _path.Add((clock, limbs.Left, limbs.Right, limbs.Head));
                if (_path.FindLast(p => clock - p.At is >= 0.1 and < 0.2) is { At: > 0 } then)
                {
                    float took = (float)(clock - then.At), hand = MathF.Max(limbs.Left.DistanceTo(then.Left), limbs.Right.DistanceTo(then.Right)) / took, head = limbs.Head.DistanceTo(then.Head) / took;
                    var (most, nods) = _speeds.GetValueOrDefault(when);
                    _speeds[when] = (MathF.Max(most, hand), MathF.Max(nods, head));
                }
            }
        }
        if (!_done && _script.MoveNext())
            return _script.Current with { Item2 = _yaw };
        _done = true;
        return (default, _yaw, default);
    }

    private IEnumerable<(Vector2, float, Buttons)> Wait(int ticks)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, 0f, Buttons.None);
    }

    private IEnumerable<(Vector2, float, Buttons)> Until(Func<bool> so, string what, float seconds)
    {
        for (int i = 0; i < seconds * 30 && !so(); i++)
            yield return (Vector2.Zero, 0f, Buttons.None);
        Check(so(), $"waited in vain until {what} (the screen says \"{prompt()}\", {Coins} coins, {string.Join(" ", _dealt)})");
    }

    private RemoteCreature? Trader => session.Creatures.Values.Where(c => c.Kind == CreatureKind.Trader && (_with == 0 ? c.Frame == 0 : c.Id == _with)).MinBy(c => NVector3.Distance(There(c), Me));
    private NVector3 There(RemoteCreature c) => c.PositionAt(_tick, session.Terrain!);
    private ShopView? Shop => _with == 0 ? session.Shops.Values.FirstOrDefault(s => s.Frame == 0) : session.Shops.GetValueOrDefault(_with);
    private NVector3? Face => Trader is { } c ? There(c) + new NVector3(0f, 1.2f, 0f) : null;

    /// <summary>To a road where no new players arrive.</summary>
    private IEnumerable<(Vector2, float, Buttons)> ToRoad()
    {
        var (land, start) = (session.Terrain!.Land, session.Terrain.Land.Starts[0]);
        for (int r = 150; r < 500; r += 3)
            for (int i = 0; i < 180; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 180);
                (int x, int z) = ((int)(start.X + r * cos), (int)(start.Z + r * sin));
                if (!land.IsRoad(x, z) || !float.IsNaN(land.WaterAt(x, z, out _)))
                    continue;
                session.Teleport(x, z);
                foreach (var s in Wait(45)) yield return s;
                yield break;
            }
        Check(false, "no road");
    }

    private IEnumerable<(Vector2, float, Buttons)> Meet(float upTo)
    {
        session.Summon(CreatureKind.Trader);
        foreach (var s in Until(() => Trader is { } near && NVector3.Distance(There(near), Me) < 60f, "a trader comes", 6)) yield return s;
        if (Trader == null)
            yield break;
        _looks = () => Face;
        float Left() => Trader is { } c ? NVector3.Distance(There(c), Me) : 0f;
        for (int i = 0; i < 30 * 30 && Left() > upTo; i++)
        {
            if (Left() < 8f)
                Shoot("party");
            yield return (new Vector2(0, 1), 0f, Buttons.None);
        }
        Check(Left() <= upTo + 0.3f, $"is still {Left():0.0} m from the trader");
    }

    private IEnumerable<(Vector2, float, Buttons)> Give(string id, int count)
    {
        var kind = session.Data.Find(id)!;
        int before = session.Pack.CountOf(kind.Index);
        for (int left = count; left > 0; left -= kind.Stack)
            session.GiveItem(kind.Index, Math.Min(left, kind.Stack));
        foreach (var s in Until(() => session.Pack.CountOf(kind.Index) >= before + count, $"they have {count} {id}", 5)) yield return s;
    }

    private int SlotOf(string id) => session.Pack.Slots.ToList().FindIndex(s => !s.Empty && session.Data.Items[s.Item].Id == id);

    /// <summary>Presses E as soon as the screen says what that would do.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Press(string says, bool other = false, float seconds = 8f)
    {
        foreach (var s in Until(() => prompt().Contains(says), $"the screen says \"{says}\"", seconds)) yield return s;
        foreach (var s in Wait(12)) yield return s;
        if (prompt().Contains(says))
            (other ? stalls.Other : stalls.Act)?.Invoke();
        foreach (var s in Wait(8)) yield return s;
    }

    /// <summary>Walks to a place beside the stand, looking at it.</summary>
    private IEnumerable<(Vector2, float, Buttons)> StandAt(NVector3 local)
    {
        for (int i = 0; i < 200 && Shop is { } shop && shop.At(local) - Me is var to && new NVector3(to.X, 0f, to.Z) is var flat && flat.Length() > 0.35f; i++)
        {
            float way = MathF.Atan2(-flat.X, -flat.Z) - _yaw;
            yield return (new Vector2(-MathF.Sin(way), MathF.Cos(way)) * MathF.Min(1f, 0.35f + flat.Length() * 0.4f), 0f, Buttons.None);
        }
    }

    /// <summary>Buys, takes on work and sells.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Deals(string kind)
    {
        var sort = Shop!.Kind;
        bool rug = Shop.Rug;
        // Buys something they can pay for
        if (Shop.Lots.Where(l => l.Cost <= Coins).Select(l => (ShopLot?)l).FirstOrDefault() is { } lot)
        {
            var at = ShopShape.LotAt(sort, lot.Place) + new NVector3(0f, 0.08f, 0f);
            _looks = () => sort == ShopKind.Hands ? Holds(0.24f) : Shop?.At(at);
            foreach (var s in Until(() => prompt().Contains("E: buy"), "they could buy it", 6)) yield return s;
            foreach (var s in Wait(15)) yield return s;
            Shoot($"{kind}-price");
            int before = Coins;
            foreach (var s in Press("E: buy")) yield return s;
            foreach (var s in Until(() => Coins < before, "they bought it", 4)) yield return s;
        }
        else
            _notes.Add("NOTHING THEY COULD PAY FOR");
        // Work, by arrow. Whoever holds out one thing at a time has to be asked for more until it comes up.
        for (int i = 0; i < 25 && sort == ShopKind.Hands && Shop!.Notes.Count == 0; i++)
        {
            var before = Shop.Lots.FirstOrDefault().Item;
            _looks = () => Holds(0.24f);
            foreach (var s in Press("X: see what else", other: true)) yield return s;
            foreach (var s in Until(() => Shop!.Notes.Count > 0 || Shop.Lots.Count > 0 && Shop.Lots[0].Item != before, "they show something else", 10)) yield return s;
            foreach (var s in Wait(25)) yield return s;
        }
        if (Shop!.Notes.Count > 0)
        {
            _looks = () => sort == ShopKind.Hands ? Holds(0.24f) : Shop?.At(ShopShape.NoteAt(sort, 0));
            foreach (var s in Press("E: stick an arrow")) yield return s;
            foreach (var s in Until(() => session.Jobs.Count == 1, "they took on work", 4)) yield return s;
            foreach (var s in Wait(12)) yield return s;
            Shoot($"{kind}-note");
            Check(trade.Reminder(0f) != "", "nothing reminds them of it");
            if (sort != ShopKind.Hands)
            {
                foreach (var s in Press("X: pull", other: true)) yield return s;
                foreach (var s in Until(() => session.Jobs.Count == 0, "they gave it up", 4)) yield return s;
            }
        }
        // Sells, first takes it back
        _looks = () => sort == ShopKind.Hands ? Holds(-0.24f) : rug ? Face - new NVector3(0f, 0.25f, 0f) : Shop?.At(ShopShape.OfferAt(sort));
        foreach (var s in Press(rug || sort == ShopKind.Hands ? "E: offer them" : "E: put down", seconds: 25)) yield return s;
        foreach (var s in Until(() => prompt().Contains("E: sell"), "they name a price", 12)) yield return s;
        foreach (var s in Wait(20)) yield return s;
        Shoot($"{kind}-offer");
        foreach (var s in Press("X: take it back", other: true)) yield return s;
        foreach (var s in Until(() => Shop?.Offer == null, "they have it back", 4)) yield return s;
        foreach (var s in Press(rug || sort == ShopKind.Hands ? "E: offer them" : "E: put down", seconds: 25)) yield return s;
        int had = Coins;
        foreach (var s in Press("E: sell", seconds: 12)) yield return s;
        foreach (var s in Until(() => Coins > had, "they sold it", 4)) yield return s;
        Check(SlotOf("fang") < 0, "they still have what they sold");
        _looks = () => Face;
        foreach (var s in Until(() => Shop is { Bought.Empty: true } done && (sort == ShopKind.Hands || !done.Carries.Empty), "it is carried away", 6)) yield return s;
        foreach (var s in Wait(10)) yield return s;
        Shoot($"{kind}-away");
        foreach (var s in Wait(120)) yield return s;
    }

    /// <summary>What a trader without a table has in one of their hands.</summary>
    /// <param name="aside">How far that is to the side, seen from the front.</param>
    private NVector3? Holds(float aside)
    {
        if (Trader is not { } c)
            return null;
        if (aside != 0f && stalls.HeldOut(c.Id, aside < 0f) is { } it)
            return session.Frames.At(session.Predicted.Frame, session.FrameTick(_clock)).ToLocal(new NVector3(it.X, it.Y, it.Z));
        float yaw = c.Trail.LegAt(_tick).Facing;
        // Their left is on the right of whoever stands before them.
        return There(c) + new NVector3(-MathF.Sin(yaw) * 0.5f - MathF.Cos(yaw) * aside, 1.1f, -MathF.Cos(yaw) * 0.5f + MathF.Sin(yaw) * aside);
    }

    /// <summary>To an island where someone sells things that way.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Islander(ShopKind sort)
    {
        foreach (var s in Wait(30)) yield return s;
        foreach (var s in Give("coin", 150)) yield return s;
        foreach (var s in Give("fang", 6)) yield return s;
        foreach (var s in Give("arrow", 5)) yield return s;
        session.Hold(Math.Max(0, SlotOf("fang")));
        foreach (var island in session.Frames.All.ToList())
        {
            if (IslandShape.Of(island.ShapeSeed, island.Radius).Town is not { } town || !Folks.Settled(town.Folk) || town.Folk is IslandFolk.Haughty or IslandFolk.Shy or IslandFolk.Haunted or IslandFolk.Treacherous
                || town.Stands.Where(t => t.Floor != null == (sort == ShopKind.Stall)).Select(t => (Stand?)t).FirstOrDefault() is not { } stand)
                continue;
            var front = stand.At + new System.Numerics.Vector2(MathF.Sin(stand.Yaw), MathF.Cos(stand.Yaw)) * 3.4f;
            var at = island.PositionAt(session.FrameTick(_clock));
            session.Teleport(at.X + front.X, at.Z + front.Y);
            for (int i = 0; i < 240 && !session.Shops.Values.Any(s => s.Kind == sort); i++)
                yield return (Vector2.Zero, 0f, Buttons.None);
            if (session.Shops.Values.FirstOrDefault(s => s.Kind == sort) is not { Pose: { } pose } shop)
                continue;
            _with = shop.Trader;
            _notes.Add($"on {town.Theme}, {town.Folk}");
            var before = pose.Position + NVector3.Transform(new NVector3(0.2f, 0f, 3.2f), pose.Rotation);
            at = island.PositionAt(session.FrameTick(_clock));
            session.Teleport(at.X + before.X, at.Z + before.Z);
            foreach (var s in Wait(60)) yield return s;
            _looks = () => sort == ShopKind.Hands ? Holds(0f) : Shop?.At(new NVector3(0f, 1.05f, 0f));
            string kind = sort == ShopKind.Stall ? "counter" : "hands";
            if (sort == ShopKind.Stall)
            {
                foreach (var s in Wait(45)) yield return s;
                Shoot("counter-full");
                Check(Shop?.Lots.Count >= 4, $"only {Shop?.Lots.Count} things lie there");
                Check(session.Objects.Values.All(o => o.Kind != ObjectKind.Camp || o.Frame == 0), "they put up something");
            }
            foreach (var s in StandAt(new NVector3(0.2f, 0f, sort == ShopKind.Stall ? 1.6f : 1.3f))) yield return s;
            if (sort == ShopKind.Hands)
                foreach (var s in Until(() => Shop?.Lots.Count > 0 || Shop?.Notes.Count > 0, "they hold something out", 12)) yield return s;
            foreach (var s in Wait(45)) yield return s;
            Shoot($"{kind}-near");
            _notes.Add($"{string.Join(", ", Shop!.Lots.Select(l => $"{l.Item.Count} {session.Data.Items[l.Item.Item].Id} for {l.Cost}"))}; {Shop.Notes.Count} notes, purse {Shop.Purse}");
            foreach (var s in Deals(kind)) yield return s;
            foreach (var s in Wait(60)) yield return s;
            yield break;
        }
        Check(false, $"nobody sells like that on any of {session.Frames.All.Count()} islands");
    }

    private IEnumerable<(Vector2, float, Buttons)> Customer()
    {
        foreach (var s in Wait(30)) yield return s;
        foreach (var s in ToRoad()) yield return s;
        foreach (var s in Give("coin", 60)) yield return s;
        foreach (var s in Give("fang", 6)) yield return s;
        foreach (var s in Give("arrow", 5)) yield return s;
        session.Hold(Math.Max(0, SlotOf("fang")));
        foreach (var s in Meet(2.6f)) yield return s;
        // They walk on, so it can take a moment until they are in view.
        foreach (var s in Until(() => prompt().Contains("E: trade"), "they could trade", 5)) yield return s;
        foreach (var s in Wait(20)) yield return s;
        session.Talk(Trader?.Id ?? 0);
        foreach (var s in Until(() => Shop?.Pose != null, "they stop", 8)) yield return s;
        if (Shop is not { } first)
            yield break;
        bool rug = first.Rug;
        string kind = (_kneels = rug) ? "rug" : "stand";
        // From a little aside, to see all of it
        _looks = () => Shop?.At(new NVector3(0f, rug ? 0.35f : 1.05f, -0.2f));
        foreach (var s in StandAt(new NVector3(0.5f, 0f, rug ? 2.0f : 2.1f))) yield return s;
        foreach (var s in Until(() => Shop?.Phase == ShopPhase.Open, "it is open", 60)) yield return s;
        Shoot($"{kind}-up");
        int most = Math.Min(4, ShopShape.Room(first.Kind));
        // Follows them with the eyes
        _looks = () => Shop?.Lots.Count >= 2 ? Shop.At(new NVector3(0f, rug ? 0.35f : 1.05f, -0.2f)) : Face;
        for (int i = 0; i < 30 * 60 && Shop is { } now && now.Lots.Count < most; i++)
        {
            if (!now.Carries.Empty && i % 30 == 20)
                Shoot($"{kind}-carries");
            yield return (Vector2.Zero, 0f, Buttons.None);
        }
        Check(Shop?.Lots.Count >= most, $"only {Shop?.Lots.Count} things lie there");
        foreach (var s in Wait(20)) yield return s;
        Shoot($"{kind}-full");
        _notes.Add($"{kind}: {string.Join(", ", Shop!.Lots.Select(l => $"{l.Item.Count} {session.Data.Items[l.Item.Item].Id} for {l.Cost}"))}; {Shop.Notes.Count} notes, purse {Shop.Purse}");
        foreach (var s in StandAt(new NVector3(0.2f, 0f, rug ? 1.7f : 1.45f))) yield return s;

        foreach (var s in Deals(kind)) yield return s;
        // Leaves, and looks back
        _looks = null;
        _pitch = -0.1f;
        for (int i = 0; i < 30 * 9 && Shop is { Pose: { } pose } && NVector3.Distance(pose.Position, Me) < 13f; i++)
        {
            var off = Me - pose.Position;
            _yaw = Mathf.LerpAngle(_yaw, MathF.Atan2(-off.X, -off.Z), 0.2f);
            yield return (new Vector2(0, 1), 0f, Buttons.None);
        }
        _looks = () => Shop?.At(new NVector3(0f, 1f, 0f)) ?? Face;
        // Once they have begun to pack up, they go on with that, even if someone watches from closer by.
        foreach (var s in Until(() => Shop is not { Phase: not ShopPhase.Folds }, "they begin to pack up", 25)) yield return s;
        foreach (var s in StandAt(new NVector3(rug ? 1.2f : 0.6f, 0f, rug ? 2.6f : 3.2f))) yield return s;
        foreach (var s in Until(() => Shop == null, "they have packed up", 75)) yield return s;
        foreach (var s in Wait(90)) yield return s;
        Check(session.Objects.Values.All(o => o.Kind != ObjectKind.Camp), "something of theirs is left");
    }

    private IEnumerable<(Vector2, float, Buttons)> Night()
    {
        foreach (var s in Wait(30)) yield return s;
        foreach (var s in ToRoad()) yield return s;
        foreach (var s in Meet(9f)) yield return s;
        RemoteObject? The(ObjectKind kind) => session.Objects.Values.Where(o => o.Kind == kind && NVector3.Distance(o.Latest.Position, Me) < 45f).MinBy(o => NVector3.Distance(o.Latest.Position, Me));
        // Follows them to where they will sleep
        for (int i = 0; i < 30 * 60 && The(ObjectKind.Camp) == null; i++)
            yield return (new Vector2(0, Face is { } them && NVector3.Distance(them, Me) > 7.5f ? 1 : 0), 0f, Buttons.None);
        Check(The(ObjectKind.Camp) != null, "nobody pitches a tent");
        foreach (var s in Wait(100)) yield return s;
        Shoot("tent");
        foreach (var s in Until(() => The(ObjectKind.Campfire) != null, "a fire burns", 30)) yield return s;
        if (The(ObjectKind.Campfire) is not { } fire)
            yield break;
        _looks = () => fire.Latest.Position + new NVector3(0f, 0.7f, 0f);
        // Closer, but not so close that the guard minds
        if (The(ObjectKind.Camp) is not { Latest: var tent })
            yield break;
        var before = tent.Position + NVector3.Transform(new NVector3(1.4f, 0f, 8.2f), tent.Rotation);
        for (int i = 0; i < 400 && before - Me is var to && new NVector3(to.X, 0f, to.Z) is var flat && flat.Length() > 0.5f; i++)
        {
            float way = MathF.Atan2(-flat.X, -flat.Z) - _yaw;
            yield return (new Vector2(-MathF.Sin(way), MathF.Cos(way)), 0f, Buttons.None);
        }
        foreach (var s in Wait(240)) yield return s;
        Shoot("evening");
        foreach (var s in Until(() => Trader is { } c && c.Trail.LegAt(_tick).Stance == Stance.Sleeps, "the trader sleeps", 100)) yield return s;
        foreach (var s in Wait(150)) yield return s;
        Shoot("night");
        foreach (var s in Wait(150)) yield return s;
    }

    public bool Observe(double tick, NVector3 local, ushort frame)
    {
        _tick = tick - SimConfig.InterpolationTicks;
        return _done;
    }

    public int Report()
    {
        if (_speeds.Count > 0)
            GD.Print($"[shop] fastest hands off and head in m/s: {string.Join(", ", _speeds.Select(m => $"{m.Key} {m.Value.Hand:0.0}/{m.Value.Head:0.0}"))}");
        if (_misses.Count > 0)
        {
            GD.Print($"[shop] hands off by cm: {string.Join(", ", _moments.Select(m => $"{m.Key} {m.Value.Sum / m.Value.Count * 100f:0}{(m.Value.Sum / m.Value.Count > 0.06f ? $" ({m.Value.Way / m.Value.Count * 100f:0})" : "")}"))}");
            _misses.Sort();
            _notes.Add($"hands on things for {_misses.Count / 30f:0.0} s, off by {_misses[_misses.Count / 2] * 100f:0} cm in the middle, {_misses[_misses.Count * 9 / 10] * 100f:0} cm at the ninth tenth");
            // On their knees they have to stretch further.
            Check(_misses[_misses.Count / 2] < (_kneels ? 0.13f : 0.05f), "their hands are not on what they move");
        }
        foreach (string p in _problems)
            GD.Print($"[shop] {role} PROBLEM: {p}");
        GD.Print($"[shop] RESULT role={role} problems={_problems.Count} corrections={session.Corrections} {string.Join("; ", _notes)}");
        return _problems.Count == 0 ? 0 : 1;
    }
}
