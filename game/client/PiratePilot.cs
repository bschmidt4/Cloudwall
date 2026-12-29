using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks sky pirates. "smuggler" is on a ship full of loot. Pirates come and shoot at it, and once they are close the smuggler gets aboard theirs, beats
/// the crew, takes what is in their chest and flies off with the ship. "lodger" looks at one of their hideouts on an island and runs into a tent.
/// </summary>
public sealed class PiratePilot : IPilot
{
    private const int Second = 30;
    private readonly ClientSession _session;
    private readonly Func<string> _prompt, _news;
    private readonly BeastFighter _fighter;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<PirateNews> _told = [];
    private readonly IEnumerator<(Vector2 Move, float Yaw, Buttons Buttons)> _script;
    private int _step, _shots, _struck, _slain, _deaths;
    private bool _done;
    private double _clock;

    public PiratePilot(ClientSession session, string role, Func<string> prompt, Func<string> news)
    {
        (_session, _prompt, _news, _fighter) = (session, prompt, news, new BeastFighter(session));
        session.Shot += (_, cannon) => _shots += cannon ? 1 : 0;
        session.PieceStruck += (_, _, _, _) => _struck++;
        session.CreatureGone += (_, killed) => _slain += killed ? 1 : 0;
        session.PiratesTold += (news, _) => _told.Add(news);
        session.BuildRefused += why => _notes.Add($"was refused: {why} at {session.Predicted.Position}");
        session.Died += (cause, _) =>
        {
            _deaths++;
            _notes.Add($"died of {cause}");
        };
        _script = (role == "lodger" ? Visit() : Play()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.05f;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        (Picture, _clock) = (null, clock);
        if (!_done && ++_step > 105 * Second)
        {
            _problems.Add("took too long");
            _done = true;
        }
        if (!_done && _script.MoveNext())
            return _script.Current;
        _done = true;
        return default;
    }

    private void Check(bool ok, string problem)
    {
        if (!ok)
            _problems.Add(problem);
    }

    private ShipFrame? Ship(ushort id) => _session.Frames.Ship(id);
    private Placed At(ShipFrame ship) => ship.PlacedAt(_session.FrameTick(_clock), _session.Frames);
    private static IEnumerable<Piece> PiecesOf(ShipFrame ship) => ship.Hull?.Buildings.Values.SelectMany(b => b.Pieces) ?? [];
    private ShipFrame? Theirs => _session.Frames.Ships.FirstOrDefault(s => s.Pirates && s.Hull != null);
    /// <summary>The yaw that looks at a place in the world.</summary>
    private float Toward(NVector3 at) => (at - _session.Here) is var to ? MathF.Atan2(-to.X, -to.Z) : 0f;

    private IEnumerable<(Vector2, float, Buttons)> Until(Func<bool> done, string what, float seconds, Func<float>? look = null)
    {
        for (int i = 0; i < seconds * Second && !done(); i++)
            yield return (default, look?.Invoke() ?? _session.Predicted.Facing, Buttons.None);
        Check(done(), $"waited in vain until {what}. The prompt was \"{_prompt()}\"");
    }

    private IEnumerable<(Vector2, float, Buttons)> Wait(int ticks, Func<float>? look = null)
    {
        for (int i = 0; i < ticks; i++)
            yield return (default, look?.Invoke() ?? _session.Predicted.Facing, Buttons.None);
    }

    /// <summary>Gets onto a ship.</summary>
    private IEnumerable<(Vector2, float, Buttons)> Board(Func<ShipFrame?> which, NVector3 spot)
    {
        for (int i = 0; i < 12 && (which() is not { } ship || _session.Predicted.Frame != ship.Id); i++)
        {
            if (which() is { } there)
            {
                var at = At(there);
                // It flies on until the server hears of it.
                var to = at.ToWorld(spot) + at.Speed * 0.15f;
                _session.Teleport(to.X, to.Z);
            }
            foreach (var s in Wait(30)) yield return s;
        }
        Check(which() is { } on && _session.Predicted.Frame == on.Id, "never got aboard");
    }

    private IEnumerable<(Vector2, float, Buttons)> Walk(NVector2 to, float near, float seconds)
    {
        NVector2 Off() => to - new NVector2(_session.Predicted.Position.X, _session.Predicted.Position.Z);
        for (int i = 0; i < seconds * Second && Off().Length() > near && Ship(_session.Predicted.Frame) is { } ship; i++)
            yield return (new Vector2(i / 20 % 4 == 3 ? 0.8f : 0f, 1f), At(ship).FacingOut(MathF.Atan2(-Off().X, -Off().Y)), Buttons.None);
        Check(Off().Length() <= near, $"is still {Off().Length():0.0} m from {to}");
    }

    /// <summary>The nearest stairs that lead to the deck that someone is on, or away from the own one.</summary>
    private (Vector2, float, Buttons) Climb(ShipFrame ship, NVector3 to)
    {
        var me = _session.Predicted.Position;
        var way = PiecesOf(ship).Where(p => p.Shape == PieceShape.Stairs).Select(p =>
        {
            (float sin, float cos) = MathF.SinCos(p.At.Turn * MathF.PI / 2f);
            NVector3 middle = new(p.At.X * 3f, p.At.Level * 3f, p.At.Z * 3f), down = new(sin, 0f, cos);
            return (Low: middle + down * 2.2f, High: middle - down * 2.2f + new NVector3(0f, 3f, 0f));
        }).SelectMany(s => new[] { (From: s.Low, To: s.High), (From: s.High, To: s.Low) }).Where(s => MathF.Sign(s.To.Y - s.From.Y) == MathF.Sign(to.Y - me.Y))
            .Append((From: to, To: to)).MinBy(s => NVector3.Distance(s.From, me) + NVector3.Distance(s.To, to));
        bool on = NVector2.Distance(new(me.X, me.Z), new(way.From.X, way.From.Z)) < 0.7f || MathF.Abs(MathF.IEEERemainder(me.Y, 3f)) > 0.25f;
        var off = (on ? way.To : way.From) - me;
        return (new Vector2(_step / 30 % 5 == 4 ? 0.6f : 0f, 1f), At(ship).FacingOut(MathF.Atan2(-off.X, -off.Z)), Buttons.None);
    }

    /// <summary>The way to the chest and the way to the helm on a brig, from the deck between its raised ends.</summary>
    private static IEnumerable<NVector2> Down(ShipFrame ship) => [new(1.5f, 2.5f), new(0f, 3.4f), new(0f, 6f), new(0f, 11.4f)];
    private static IEnumerable<NVector2> Up(ShipFrame ship) => [new(0f, 6f), new(0f, 3.4f), new(0.4f, 1.9f), new(1.2f, 0.4f), new(2.3f, 0.8f), new(2.7f, 2.2f), new(2.7f, 6f), new(0f, 9.1f)];

    private IEnumerable<(Vector2, float, Buttons)> Visit()
    {
        MovingFrame? island = null;
        foreach (var s in Until(() => (island ??= _session.Frames.All.FirstOrDefault(f => new IslandShape(f.ShapeSeed, f.Radius).Hideout != null)) != null, "there is a hideout", 10)) yield return s;
        if (island == null)
            yield break;
        var shape = new IslandShape(island.ShapeSeed, island.Radius);
        var (middle, turn) = shape.Hideout!.Value;
        var front = middle + new NVector3(MathF.Sin(turn), 0f, MathF.Cos(turn)) * 17f;
        for (int i = 0; i < 6 && _session.Predicted.Frame != island.Id; i++)
        {
            var at = island.PositionAt(_session.FrameTick(_clock)) + front;
            _session.Teleport(at.X, at.Z);
            foreach (var s in Wait(30)) yield return s;
        }
        Check(_session.Predicted.Frame == island.Id, "never got to the island");
        float To(NVector3 local) => (local - _session.Predicted.Position) is var to ? MathF.Atan2(-to.X, -to.Z) : 0f;
        foreach (var s in Until(() => _told.Contains(PirateNews.Hideout), "someone says who lives here", 5, () => To(middle))) yield return s;
        int things = _session.Objects.Values.Count(o => o.Frame == island.Id && o.Kind is ObjectKind.Camp or ObjectKind.Campfire or ObjectKind.Cache);
        int people = _session.Creatures.Values.Count(c => c.Kind is CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief);
        Check(things >= shape.CampThings().Count(), $"only {things} things stand there");
        Check(people >= 9, $"only {people} pirates are there");
        Picture = "pirates-hideout";
        yield return (default, To(middle), Buttons.None);
        // Into the side of the nearest tent, for as long as they live
        var tent = shape.Camp.Where(b => b.Size.Y > 1f && b.Size.X > 1.5f).MinBy(b => NVector3.Distance(b.Center, _session.Predicted.Position));
        float nearest = float.MaxValue;
        for (int i = 0; i < 7 * Second && _deaths == 0; i++)
        {
            nearest = MathF.Min(nearest, tent.DistanceTo(_session.Predicted.Position + new NVector3(0f, 0.6f, 0f)));
            yield return (new Vector2(0f, 1f), To(tent.Center), Buttons.None);
        }
        Check(nearest > 0.1f, $"walked into a tent, {nearest:0.00} m");
        _notes.Add($"{things} things, {people} pirates, {nearest:0.00} m from a tent, {_deaths} deaths");
    }

    private IEnumerable<(Vector2, float, Buttons)> Play()
    {
        var data = _session.Data;
        foreach (var s in Until(() => _session.Terrain != null, "there is a land", 5)) yield return s;
        // Where the server says that the other ship is, seen from the first place where people arrive
        var start = _session.Terrain!.Land.Starts[0];
        var away = NVector3.Normalize(new NVector3(start.X, 0f, start.Z));
        var home = away * (_session.Terrain.Land.EdgeRadius(away.X, away.Z) + 420f);
        foreach (string id in new[] { "iron_spear", "iron_vest", "iron_cap" })
            _session.GiveItem(data.Find(id)!.Index, 1);
        _session.GiveItem(data.Find("sky_iron")!.Index, 10);
        foreach (var s in Wait(20)) yield return s;
        foreach (string id in new[] { "iron_vest", "iron_cap" })
        {
            _session.Wear(_session.Pack.Slots.ToList().FindIndex(s => !s.Empty && data.Items[s.Item].Id == id));
            foreach (var s in Wait(10)) yield return s;
        }
        _session.Hold(_session.Pack.Slots.ToList().FindIndex(s => !s.Empty && data.Items[s.Item].Id == "iron_spear"));
        // Not known yet, so right to where it hangs.
        for (int i = 0; i < 8 && _session.Predicted.Frame == 0; i++)
        {
            var spot = Ship(_session.Frames.Ships.FirstOrDefault(s => !s.Pirates)?.Id ?? 0) is { } mine ? At(mine).ToWorld(new NVector3(3f, 0f, 3.4f)) : home + new NVector3(1f, 0f, 1f);
            _session.Teleport(spot.X, spot.Z);
            foreach (var s in Wait(30)) yield return s;
        }
        Check(_session.Predicted.Frame != 0, "never got aboard the ship with the loot");

        foreach (var s in Until(() => _told.Contains(PirateNews.Hunts), "pirates hunt it", 20)) yield return s;
        foreach (var s in Until(() => Theirs != null && _news().Contains("Pirates after you: "), $"the screen says where they are, not \"{_news()}\"", 5)) yield return s;
        Func<float> watch = () => Theirs is { } ship ? Toward(At(ship).Middle) : 0f;
        foreach (var s in Until(() => _struck > 0, "they hit something", 60, watch)) yield return s;
        Picture = "pirates-beside";
        yield return (default, watch(), Buttons.None);
        _notes.Add($"{_shots} shots until the first hit after {_step / Second} s, {(Theirs is { } near ? NVector3.Distance(At(near).Middle, _session.Here) : 0f):0} m away");
        foreach (var s in Wait(5, watch)) yield return s;

        // Between the cannons, with everyone around.
        foreach (var s in Board(() => Theirs, new NVector3(1.5f, 0f, 1.4f))) yield return s;
        if (Theirs is not { } prize || _session.Predicted.Frame != prize.Id)
            yield break;
        Picture = "pirates-aboard";
        yield return (default, At(prize).FacingOut(MathF.PI), Buttons.None);
        int quiet = 0, stuck = 0;
        var lately = _session.Predicted.Position;
        for (int i = 0; i < 40 * Second && quiet < 20 && _session.Predicted.Frame == prize.Id; i++)
        {
            quiet = _told.Contains(PirateNews.Beaten) ? quiet + 1 : 0;
            var play = _fighter.Decide(_clock);
            if (i == 3 * Second)
                Picture = "pirates-fight";
            if (i % (5 * Second) == 0)
                GD.Print($"[pirates]   at {_session.Predicted.Position}, foe {_fighter.Foe?.Id}, crew: " + string.Join(", ", _session.Creatures.Values.Select(c => $"{c.Kind} {c.Id} on {c.Trail.LegAt(_session.ViewTick(_clock)).Stance} {c.PositionAt(_session.ViewTick(_clock), _session.Terrain)}")));
            var mine = _session.Predicted.Position;
            if (i % Second == 0)
            {
                // Beside the stairs, below someone who stays up there: back into the open, and from there again.
                if (_fighter.Foe is { } above && MathF.Abs(above.PositionAt(_session.ViewTick(_clock), _session.Terrain).Y - mine.Y) > 1f && NVector3.Distance(mine, lately) < 0.1f)
                    stuck = Second;
                lately = mine;
            }
            // Whoever is thrown against the mast and still pushes on climbs up it, and falls from there.
            if (_session.Predicted.Climbing)
            {
                yield return (default, At(prize).FacingOut(play.Yaw), Buttons.Drop);
                continue;
            }
            if (stuck-- > 0)
            {
                yield return (new Vector2(0f, stuck > Second / 2 ? -1f : 0.4f), At(prize).FacingOut(MathF.Atan2(mine.X - 1.5f, mine.Z - 1.4f) + (stuck > Second / 2 ? _step / Second : 0)), Buttons.None);
                continue;
            }
            if (mine.Y < 1f && mine.Z is < -2.6f or > 2.6f || _fighter.Foe is { } climber && mine.Y < 1f && climber.PositionAt(_session.ViewTick(_clock), _session.Terrain).Y is > 0.3f and < 2.7f && new NVector2(mine.X - 1.5f, mine.Z - 1.4f).Length() > 0.6f)
            {
                // Nobody can fight someone on the stairs from below or behind them. In the open they come down.
                // Around the stairs first, out of the corner behind them
                var open = mine.Z < -2.6f && mine.X < 2.4f ? new NVector2(3.1f, mine.Z) : mine.Z > 2.6f && mine.X > 0.9f ? new NVector2(0.3f, mine.Z) : new NVector2(1.5f, 1.4f);
                yield return (new Vector2(i / 20 % 4 == 3 ? 0.8f : 0f, 1f), At(prize).FacingOut(MathF.Atan2(mine.X - open.X, mine.Z - open.Y)), Buttons.None);
                continue;
            }
            if (_fighter.Foe is { } foe && foe.PositionAt(_session.ViewTick(_clock), _session.Terrain) is var there && MathF.Abs(there.Y - _session.Predicted.Position.Y) > 1f)
            {
                // Up or down the stairs to whoever stays on another deck
                yield return Climb(prize, there);
                continue;
            }
            // It thinks as if the deck stood still and had no end.
            (float sin, float cos) = MathF.SinCos(play.Yaw);
            var next = _session.Predicted.Position + new NVector3(cos * play.X - sin * play.Y, 0f, -sin * play.X - cos * play.Y) * 1.2f;
            bool falls = prize.Hull?.Buildings.Values.FirstOrDefault() is not { } hull || float.IsNaN(Decks.TopAt(hull, next.X, next.Z));
            yield return (falls ? default : new Vector2(play.X, play.Y), At(prize).FacingOut(play.Yaw), play.Buttons);
        }
        Check(_told.Contains(PirateNews.Beaten), $"they are not beaten, {_slain} are dead");
        Check(_session.HuntedBy == 0, "is still hunted");
        _notes.Add($"{_slain} slain, {_deaths} deaths, {_session.Vitals?.Health:0} health left");

        // Their chest is below the deck at the stern, behind a door beside the stairs, and the helm above it.
        var chest = PiecesOf(prize).First(p => p.Shape == PieceShape.Chest);
        foreach (var at in Down(prize)) foreach (var s in Walk(at, 0.7f, 8)) yield return s;
        _session.UsePiece(chest.Id);
        foreach (var s in Until(() => _session.Chest is { } open && open.Slots.Any(c => !c.Empty), "their chest opens and there is something in it", 5)) yield return s;
        _notes.Add($"{_session.Chest?.Slots.Count(c => !c.Empty)} stacks in the chest");
        _session.CloseChest();
        foreach (var at in Up(prize)) foreach (var s in Walk(at, 0.45f, 8)) yield return s;
        // The server is a moment behind, and has to see it stand there.
        foreach (var s in Wait(15)) yield return s;
        _session.UsePiece(PiecesOf(prize).First(p => p.Shape == PieceShape.Helm).Id);
        foreach (var s in Until(() => _session.Predicted.Burden == Burden.Helm, "they have the helm", 4)) yield return s;
        for (int i = 0; i < 6 * Second; i++)
            yield return (new Vector2(0f, 1f), 0f, Buttons.None);
        Check(At(prize).Speed.Length() > 1.5f, $"the ship flies only {At(prize).Speed.Length():0.0} m/s");
        Picture = "pirates-prize";
        yield return default;
        yield return default;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[pirates] PROBLEM: {problem}");
        GD.Print($"[pirates] RESULT problems={_problems.Count} seconds={_step / Second}: {string.Join(", ", _notes)}; told {string.Join(" ", _told)}");
        return _problems.Count == 0 && _done ? 0 : 1;
    }
}
