using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Pirates who pull another ship beside theirs and swing over onto its deck. Some always stay behind, and they come back once nobody is left to fight.</summary>
public sealed partial class GameServer
{
    /// <summary>Two ships that are this close lie side by side, and people can get across.</summary>
    private const float Alongside = RopeGap + 1.4f;
    /// <summary>They use their cannons for so many seconds, at least and at most, before they shoot a bolt.</summary>
    private const int HarpoonFrom = 40, HarpoonTo = 42;
    /// <summary>How long between two bolts.</summary>
    private const uint HarpoonEvery = 10 * SimConfig.TickRate, HarpoonLoads = 12 * SimConfig.TickRate;
    /// <summary>They bother with it only if this many of them are left, and at most so many go over.</summary>
    private const int EnoughToBoard = 4, MostBoard = 5;
    /// <summary>How long they look around on a ship where nobody is left, and how long after everyone went away they are gone.</summary>
    private const uint LooksAround = 8 * SimConfig.TickRate, LeftAlone = 60 * SimConfig.TickRate;
    /// <summary>How long it takes a crew to get rid of someone else's rope, and how long they leave their own alone after they went over for nothing.</summary>
    private const uint HacksFor = 15 * SimConfig.TickRate, Foiled = 60 * SimConfig.TickRate;
    private const float BoltMiss = 0.6f;

    /// <summary>Some of a crew on someone else's ship.</summary>
    /// <param name="of">Null if their own ship is gone or no longer theirs.</param>
    private sealed class Boarders(Raider? of, Ship on, WorldCreatures.Band band)
    {
        public readonly Raider? Of = of;
        public readonly Ship On = on;
        public readonly WorldCreatures.Band Band = band;
        /// <summary>Since when there has been nobody to fight, and since when nobody is anywhere near.</summary>
        public uint DoneSince, AloneSince;
    }

    private readonly List<Boarders> _boarders = [];

    private IEnumerable<Boarders> SentBy(Raider raider) => _boarders.Where(b => b.Of == raider && b.Band.Members.Count > 0);

    /// <summary>Everyone of a crew who is alive, on whichever ship.</summary>
    private int Alive(Raider raider) => raider.Crew.Members.Count + SentBy(raider).Sum(b => b.Band.Members.Count);

    /// <summary>Whether they would like to be close enough to someone for a bolt.</summary>
    private bool WantsToBoard(Raider raider) => raider is { PreyShip: not 0, Rival: false, Flees: false } && _options.Data.Ballista != null && CurrentTick >= raider.NextHarpoon
        && raider.Crew.Members.Count >= EnoughToBoard && raider.Stations.Guns.Any(g => raider.Ship.Hull.Find(g.Gun)?.Piece.Shape == PieceShape.Ballista) && !RopesOn(raider.Ship).Any();

    /// <summary>For tests: what a crew is up to.</summary>
    public string HowIs(Ship ship) => !_pirates.TryGetValue(ship.Id, out var raider) ? "beaten"
        : $"after {raider.PreyShip}, {(raider.Flees ? "fleeing" : "fighting")}, {raider.Crew.Members.Count} of {raider.Full} left, next bolt in {(long)raider.NextHarpoon - CurrentTick} ticks, side {raider.Side}, bolts at {string.Join(" and ", raider.Stations.Guns.Where(g => ship.Hull.Find(g.Gun)?.Piece.Shape == PieceShape.Ballista).Select(g => raider.Crew.Members.Any(c => c.Home == g.At && c.AtPost(CurrentTick)) ? "a manned one" : "an empty one"))}";

    /// <summary>Shoots a bolt at the nearest part of the hull of whoever they are after.</summary>
    private void Harpoon(Raider raider, Ship theirs)
    {
        if (!WantsToBoard(raider))
            return;
        var rules = _options.Data.Ballista!;
        var ship = raider.Ship;
        Placed on = Under(ship), there = Under(theirs);
        foreach (var (id, post, _, _) in raider.Stations.Guns)
        {
            if (ship.Hull.Find(id)?.Piece is not { Shape: PieceShape.Ballista } gun || _ropes.ContainsKey(id) || CurrentTick < raider.Loaded.GetValueOrDefault(id) || !raider.Crew.Members.Any(c => c.Home == post && c.AtPost(CurrentTick)))
                continue;
            if (!gun.Open)
                LoadBroadside(id, true);
            Vector3 middle = ShipCannon.Middle(ship.Home, gun), from = on.ToWorld(middle);
            // Not at the very edge of anything, or half of them would miss.
            var target = theirs.Home.Pieces.Where(p => PieceForm.IsLow(p.Shape) || p.Shape is PieceShape.Wall or PieceShape.Window or PieceShape.Keel or PieceShape.Floor || Prow.Is(p.Shape))
                .Select(p => there.ToWorld(theirs.Home.MiddleOf(p))).OrderBy(p => Vector3.Distance(p, from)).Take(4).ToList();
            if (target.Count == 0)
                return;
            var at = target[Random.Shared.Next(target.Count)];
            if (Vector3.Distance(at, from) > rules.Length * 0.85f)
                continue;
            var (yaw, pitch) = rules.Aims.Towards(middle, on.ToLocal(at), on.In(on.VelocityAt(from) - there.VelocityAt(at)));
            var (turned, up) = rules.Aims.Aim(ShipCannon.Straight(gun), yaw, pitch);
            if (MathF.Abs(MathF.IEEERemainder(turned - yaw, MathF.Tau)) > OnTarget || MathF.Abs(up - pitch) > OnTarget)
                continue;
            const float miss = BoltMiss * MathF.PI / 180f;
            Vector3 way = CannonRules.Way(yaw + (Random.Shared.NextSingle() * 2f - 1f) * miss, pitch + (Random.Shared.NextSingle() * 2f - 1f) * miss);
            if (ShipCannon.Blocked(ship.Home, gun, way))
                continue;
            LoadBroadside(id, false);
            raider.Loaded[id] = CurrentTick + HarpoonLoads;
            raider.NextHarpoon = CurrentTick + HarpoonEvery;
            from = on.ToWorld(middle + way * ShipCannon.Muzzle);
            LetFly(null, ship, gun, from, on.Out(way) * rules.Aims.Speed + on.VelocityAt(from));
            return;
        }
    }

    /// <summary>Whether a rope holds them to the ship they are after, whoever shot it.</summary>
    private bool HoldsPrey(Raider raider) => raider.PreyShip != 0 && RopesOn(raider.Ship).Any(r => r.Other(raider.Ship)!.Id == raider.PreyShip);

    /// <summary>Call once a second for a crew that a rope holds to someone.</summary>
    private void GoAboard(Raider raider, Ship theirs)
    {
        if (raider.Flees || CurrentTick < raider.StaysHome || SentBy(raider).Any() || raider.Crew.Members.Count < EnoughToBoard || GapBetween(raider.Ship, theirs) > Alongside)
        {
            raider.Beside = 0;
            return;
        }
        // They gather for a moment, so that everyone sees it coming.
        if (++raider.Beside < 3)
            return;
        raider.Beside = 0;
        // The one at the helm stays, and those with bows shoot from where they are.
        var helm = raider.Stations.Helm?.At;
        var go = raider.Crew.Members.Where(c => c.Home != helm && c.Rules.Attack!.Range <= 0f && c.Mood is WorldCreatures.Mood.Calm).Take(Math.Min(MostBoard, raider.Crew.Members.Count - 2)).ToList();
        var places = LandingsOn(theirs, Under(raider.Ship).Middle, go.Count);
        if (go.Count < 2 || places.Count < 2)
            return;
        if (!_herds.TryGetValue(theirs.Id, out var herd))
            herd = OpenHerd(theirs);
        herd.NewPlan();
        var band = herd.Man([], CurrentTick, raider.Crew.Strength ?? 1f);
        foreach (var (c, at) in go.Zip(places))
        {
            _herds[raider.Ship.Id].Dispatch(c, CurrentTick);
            herd.Recruit(band, c.Rules, at, 0f, CurrentTick, c.Strength, c.Health, Stance.Drops, c.Look, c.Number);
        }
        _boarders.Add(new Boarders(raider, theirs, band));
    }

    /// <summary>Free places on the highest decks of a ship, those nearest to someone first.</summary>
    private List<Vector2> LandingsOn(Ship ship, Vector3 from, int count)
    {
        var deck = new Deck(ship.Home);
        Vector3 near = Under(ship).ToLocal(from);
        var taken = _players.Values.Where(p => p.State.Frame == ship.Id).Select(p => new Vector2(p.State.Position.X, p.State.Position.Z)).ToList();
        var all = new List<Vector2>();
        foreach (var (x, z) in ship.Home.Pieces.Where(p => p.Shape is PieceShape.Keel or PieceShape.Floor).Select(p => (p.At.X, p.At.Z)).Distinct())
            foreach (float beside in new[] { 0f, -0.8f, 0.8f })
                if (new Vector2(x * PieceForm.Grid, z * PieceForm.Grid + beside) is var at && deck.GroundAt(at.X, at.Y) is var ground && ground % PieceForm.Grid == 0f && !deck.Covers(at, 0.5f))
                    all.Add(at);
        var places = new List<Vector2>();
        foreach (var at in all.OrderBy(a => Vector2.Distance(a, new Vector2(near.X, near.Z))))
            if (places.Count < count && !places.Concat(taken).Any(p => Vector2.Distance(p, at) < 0.9f))
                places.Add(at);
        return places;
    }

    /// <summary>Call once a second: those who have nobody left to fight go back over the rope, and those who can't are gone once nobody is near.</summary>
    private void UpdateBoarders()
    {
        foreach (var some in _boarders.ToList())
        {
            if (some.Band.Members.Count == 0 || _ships.GetValueOrDefault(some.On.Id) != some.On || !_herds.TryGetValue(some.On.Id, out var herd))
            {
                _boarders.Remove(some);
                continue;
            }
            var of = some.Of is { } home && _pirates.GetValueOrDefault(home.Ship.Id) == home ? home : null;
            bool near = of != null && RopesOn(of.Ship).Any(r => r.Other(of.Ship) == some.On) && GapBetween(of.Ship, some.On) < Alongside + 1f;
            var there = _players.Values.Where(p => p.State.Frame == some.On.Id && !p.Asleep).ToList();
            // Someone may hide where none of them gets to. They don't stand around for that.
            bool done = of?.Flees == true || there.All(p => some.Band.IsShunned(p.Id, CurrentTick));
            some.DoneSince = !done ? 0 : some.DoneSince == 0 ? CurrentTick : some.DoneSince;
            Vector3 at = Under(some.On).Middle;
            some.AloneSince = _players.Values.Any(p => Vector3.Distance(p.World, at) < 150f) ? 0 : some.AloneSince == 0 ? CurrentTick : some.AloneSince;
            bool back = near && done && (of!.Flees || CurrentTick - some.DoneSince > LooksAround);
            if (!back && !(some.AloneSince != 0 && CurrentTick - some.AloneSince > LeftAlone))
                continue;
            _boarders.Remove(some);
            var places = back ? LandingsOn(of!.Ship, at, some.Band.Members.Count) : [];
            foreach (var c in some.Band.Members.ToList())
            {
                herd.Dispatch(c, CurrentTick);
                if (places.Count == 0)
                    continue;
                _herds[of!.Ship.Id].Recruit(of.Crew, c.Rules, places[0], 0f, CurrentTick, c.Strength, c.Health, Stance.Drops, c.Look, c.Number);
                places.RemoveAt(0);
            }
            if (!back || there.Count == 0)
                continue;
            // Then they shoot that one out of there.
            foreach (uint rope in RopesOn(of!.Ship).Where(r => r.From == of.Ship).Select(r => r.Gun.Id).ToList())
                Cut(rope);
            of.NextHarpoon = of.StaysHome = CurrentTick + Foiled;
        }
    }
}
