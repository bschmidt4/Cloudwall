using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Sky pirates. Their ships are ships like any other, and obey the same rules: only what turns the wheel and fires the cannons is different. A crew
/// has to be at its posts for that. They circle whoever they hunt, fire a whole side at once, and turn the other one to them now and then. Whoever
/// boards them has the whole crew against them, as nobody stays at the cannons then. Once all of them are dead the ship is nobody's: anyone may
/// loot it and fly it, until it is left alone.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>In place of a player's key: a ship with its crew, and one that lost it. No key looks like that.</summary>
    internal const string PirateOwner = "#pirates", PrizeOwner = "#prize";
    /// <summary>The same for one that crashed into an island long ago.</summary>
    internal const string WreckOwner = "#wreck";
    /// <summary>A crew cares about people this near to its ship.</summary>
    private const float CrewSees = 70f;
    /// <summary>They stay this far from the cliffs, so nobody is hunted at home, and stay on their side of where ships can't go.</summary>
    private const float FromCliffs = 110f, FromEnd = 300f;
    /// <summary>They turn up at least and at most this far from someone, but never where anybody could see it.</summary>
    private const float ComesFrom = ShipLost + 30f, ComesTo = 1700f;
    /// <summary>How far they fire, and the least they must be able to turn a cannon to hit.</summary>
    private const float FiresAt = 120f, OnTarget = 0.01f;
    private const int ThinksEvery = 5;
    /// <summary>For how long they turn one side to someone at least and at most, and how soon a cannon has to be loaded to wait for it.</summary>
    private const uint SideTicks = 14 * SimConfig.TickRate, LongTicks = 35 * SimConfig.TickRate, SoonLoaded = 3 * SimConfig.TickRate;
    /// <summary>How long those who are loaded wait for the others, and how long a whole side takes to fire, one cannon after another.</summary>
    private const uint VolleyWaits = 2 * SimConfig.TickRate, VolleyTicks = 2 * SimConfig.TickRate;
    /// <summary>How near another crew has to come for a fight between them, also while they hunt someone else.</summary>
    private const float RivalsNear = 170f, RivalsClose = 60f;
    /// <summary>How fast they go around someone.</summary>
    private const float OrbitPace = 7f;
    /// <summary>They give up a fight once their balloons lift hardly more than the ship weighs.</summary>
    private const float BarelyFlies = 1.03f;
    private const float KeepsFuel = 5;

    private sealed class Raider(Ship ship, WorldCreatures.Band crew, uint now)
    {
        public readonly Ship Ship = ship;
        public readonly WorldCreatures.Band Crew = crew;
        /// <summary>Those that fly together, or null for one that is alone.</summary>
        public Fleet? Fleet;
        /// <summary>What they do with the ship.</summary>
        public int Rudder, Height;
        public float Throttle;
        /// <summary>The ship they are after, or else the player who rides through the air, or 0.</summary>
        public ushort PreyShip;
        public uint PreyRider;
        /// <summary>Whether that ship is one of other pirates.</summary>
        public bool Rival;
        /// <summary>When they may shoot the next bolt with a rope, and for how many seconds they have been beside someone.</summary>
        public uint NextHarpoon;
        /// <summary>Until when nobody goes over any more, as the last time was for nothing.</summary>
        public uint StaysHome;
        public int Beside;
        /// <summary>When they last hit it, or began to hunt it.</summary>
        public uint LastHit;
        /// <summary>Since when they can't get at it, or 0.</summary>
        public uint LostSince;
        /// <summary>What they were after and gave up, until when they leave it alone.</summary>
        public readonly Dictionary<uint, uint> Shuns = [];
        /// <summary>Everyone who was told that they are hunted.</summary>
        public readonly HashSet<uint> Told = [];
        public Vector3? Goal;
        public uint GoalUntil;
        /// <summary>When each cannon is loaded again.</summary>
        public readonly Dictionary<uint, uint> Loaded = [];
        /// <summary>Which piece of the other ship they aim at, until they have fired.</summary>
        public uint AimsAt;
        public readonly Stations Stations = new(ship.Home);
        /// <summary>How many they were at first.</summary>
        public readonly int Full = crew.Members.Count;
        /// <summary>Which side they turn to someone, 1 for the right and -1 for the left, and since when.</summary>
        public int Side;
        public uint SideSince;
        /// <summary>From how far away they fire now, compared with what they like best, and when they think of another.</summary>
        public float Reach = 1f;
        public uint NextReach;
        /// <summary>How much higher than the other they fly, to be hit less, and until when.</summary>
        public float Dodge;
        public uint DodgeUntil;
        /// <summary>Since when some cannon could fire, or 0, and until when they fire one after another.</summary>
        public uint ReadySince, VolleyUntil;
        /// <summary>How far off they fire, compared with the most. They get better with every shot at the same ship.</summary>
        public float Spread = FirstShots;
        public bool Flees;
        /// <summary>When someone was last near.</summary>
        public uint LastSeen = now;
        public bool Hunts => PreyShip != 0 || PreyRider != 0;
        public const float FirstShots = 1.5f, BestShots = 0.7f;
        public WorldCreatures.Creature? Helmsman => Stations.Helm is { } helm ? Crew.Members.FirstOrDefault(c => c.Home == helm.At) : null;
    }

    private readonly SortedDictionary<ushort, Raider> _pirates = [];
    /// <summary>The camps of pirates on islands.</summary>
    private readonly Dictionary<ushort, WorldCreatures.Band> _hideouts = [];
    /// <summary>Who knows by now that there is a hideout on an island.</summary>
    private readonly HashSet<(uint Player, ushort Island)> _welcomed = [];
    /// <summary>When the next ship may come, or 0 while nobody has been in the sky for a while.</summary>
    private uint _piratesFrom;
    /// <summary>When a second ship comes to where one already is, or 0, and how often that happens.</summary>
    private uint _rivalsAt;
    private const float RivalsCome = 0.4f;
    /// <summary>When someone was last up there.</summary>
    private uint _skyUsed;
    /// <summary>Whoever was away from the sky for this long has some calm minutes again.</summary>
    private const uint SkyForgets = 5 * 60 * SimConfig.TickRate;
    /// <summary>More ships without a crew than this aren't kept. Those that have been alone for longest go first.</summary>
    private const int MostPrizes = 10;
    /// <summary>How long they still look for someone they can't get at any more, and for how long they then leave them alone. The other is for when they gave up.</summary>
    private const uint StillLooks = 6 * SimConfig.TickRate, ShunsLost = 60 * SimConfig.TickRate, Shuns = 10 * 60 * SimConfig.TickRate;
    /// <summary>With a bow they reach a ship that flies beside theirs.</summary>
    private const float BowsReach = 60f;

    private PirateRules? PirateRules => _options.Tame || _options.Pirates == false || Creatures == null || _terrain == null || _options.Data.Ships == null || _options.Data.ShipCannon == null ? null : Bandits?.Pirates;
    private static bool IsPirate(Ship ship) => ship.Owner is PirateOwner or PrizeOwner;

    /// <summary>Whether no player owns it.</summary>
    private static bool IsNobodys(Ship ship) => ship.Owner is PirateOwner or PrizeOwner or WreckOwner;

    /// <summary>For tests and checks: the ships that have a crew.</summary>
    internal IEnumerable<ushort> PirateShips => _pirates.Keys;
    internal ushort PreyOf(ushort pirates) => _pirates.GetValueOrDefault(pirates)?.PreyShip ?? 0;
    internal void Anger(ushort pirates, uint player) => Provoke(pirates, _players[player]);
    internal WorldCreatures.Band? HideoutOn(ushort island) => _hideouts.GetValueOrDefault(island);

    // --- Coming and going -----------------------------------------------------------------------

    private static bool IsAwake(ServerPlayer p) => !p.Asleep;

    /// <summary>Whether someone is up there: on a ship or an island, or on a mount beyond the cliffs.</summary>
    private bool InTheSky(ServerPlayer p) => FrameTable.IsShip(p.State.Frame) || p.State is { Frame: 0, Burden: Burden.Flyer, Grounded: false } ? FromLand(p.World) > 0f : p.State.Frame != 0;

    /// <summary>How far a place is from the cliffs, or less than 0 over land.</summary>
    private float FromLand(Vector3 at)
    {
        float far = new Vector2(at.X, at.Z).Length();
        return far < 1f ? -_terrain!.Map.Land.Radius : far - _terrain!.Map.Land.EdgeRadius(at.X / far, at.Z / far);
    }

    private void UpdatePirates()
    {
        if (_ships.Count == 0 && _players.Count == 0 || PirateRules is not { } rules)
            return;
        foreach (var raider in _pirates.Values.ToList())
            if ((CurrentTick + raider.Ship.Id) % ThinksEvery == 0)
                Think(raider, rules);
        if (CurrentTick % SimConfig.TickRate != 0)
            return;
        // From before the server was started again. Those who lived then are not remembered, so all of them are back.
        var back = _ships.Values.Where(s => s.Owner == PirateOwner && !_pirates.ContainsKey(s.Id)).ToList();
        foreach (var ship in back)
            Man(ship, rules);
        if (back.Count > 1)
            Regroup([.. back.Select(s => _pirates[s.Id])]);
        foreach (var raider in _pirates.Values.ToList())
        {
            if (_players.Values.Any(p => Vector3.Distance(p.World, Under(raider.Ship).Middle) < ShipLost))
                raider.LastSeen = CurrentTick;
            else if (CurrentTick - raider.LastSeen > (_players.Values.Any(InTheSky) ? 600 : 60) * SimConfig.TickRate && !_sleepers.Values.Any(p => p.State.Frame == raider.Ship.Id))
                Scrap(raider.Ship);
        }
        UpdateBoarders();
        var prizes = _ships.Values.Where(s => s.Owner == PrizeOwner).OrderByDescending(s => s.Empty).ToList();
        for (int i = 0; i < prizes.Count; i++)
            // Who only lives nearby doesn't keep it, or everyone would have a harbor full of them.
            if ((prizes[i].Empty > Forsaken || i < prizes.Count - MostPrizes) && !People.Any(p => p.State.Frame == prizes[i].Id))
                Scrap(prizes[i]);
        foreach (var p in _players.Values)
            if (!p.Asleep && _hideouts.TryGetValue(p.State.Frame, out var camp) && camp.Members.Count > 0 && _welcomed.Add((p.Id, p.State.Frame)))
                Tell(p, PirateNews.Hideout, 0);
        int up = _players.Values.Count(InTheSky);
        if (up == 0)
        {
            if (CurrentTick - _skyUsed > SkyForgets && CurrentTick >= _piratesFrom)
                _piratesFrom = 0;
            return;
        }
        _skyUsed = CurrentTick;
        if (_piratesFrom == 0)
            _piratesFrom = CurrentTick + (_options.Pirates == true ? 2 * SimConfig.TickRate : Math.Max(1, (uint)(rules.CalmMinutes * 60f * SimConfig.TickRate)));
        if (CurrentTick >= _piratesFrom && PirateGroups < Math.Max(1, up / rules.Each) && (CurrentTick / SimConfig.TickRate) % 3 == 0)
        {
            Appear(rules);
            // Now and then others are after the same loot.
            _rivalsAt = _options.Pirates != true && PirateGroups == 1 && Random.Shared.NextSingle() < RivalsCome ? CurrentTick + (uint)Random.Shared.Next(60, 240) * SimConfig.TickRate : 0;
        }
        else if (_rivalsAt != 0 && CurrentTick >= _rivalsAt)
        {
            if (PirateGroups != 1 || Appear(rules))
                _rivalsAt = 0;
        }
    }

    /// <summary>Takes a ship out of the world that nobody sees.</summary>
    private void Scrap(Ship ship) => LoseShip(ship, DeathCause.Lost);

    /// <summary>The next ship, or several that fly together. Thinking one up takes longer than a tick, so that happens beside everything else.</summary>
    private Task<List<List<(PieceKind Kind, Place At)>>>? _drawn;

    /// <summary>A ship comes from somewhere out of sight.</summary>
    /// <returns>Whether it is not still being thought up.</returns>
    private bool Appear(PirateRules rules)
    {
        var up = _players.Values.Where(InTheSky).ToList();
        if (_drawn == null)
        {
            string[] names = _options.Pirates == true ? ["brig"] : PirateFleet.PickAll(up.Count, Random.Shared);
            List<List<(PieceKind, Place)>> All() => [.. names.Select(n => PirateFleet.PiecesOf(n, _options.Data))];
            _drawn = _options.Pirates == true ? Task.FromResult(All()) : Task.Run(All);
        }
        if (!_drawn.IsCompleted)
            return false;
        var near = up[Random.Shared.Next(up.Count)].World;
        var (low, high) = Cliffs;
        for (int tries = 0; tries < 12; tries++)
        {
            (float sin, float cos) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
            float far = _options.Pirates == true ? 220f : ComesFrom + (ComesTo - ComesFrom) * Random.Shared.NextSingle();
            var at = new Vector3(near.X + sin * far, Math.Clamp(near.Y + 40f * (Random.Shared.NextSingle() - 0.5f), low - Deepest / 2f, high + Highest / 2f), near.Z + cos * far);
            if (FromLand(at) is < FromCliffs * 1.5f or > Furthest - FromEnd || _options.Pirates != true && _players.Values.Any(p => Vector3.Distance(p.World, at) < ComesFrom)
                || Captain.HeadingTo(new Vector2(near.X - at.X, near.Z - at.Z)) is var yaw && !RoomForFleet(at, yaw, _drawn.Result.Count, 60f))
                continue;
            if (AddFleet(at, yaw, _drawn.Result) != null)
            {
                _drawn = null;
                break;
            }
        }
        return true;
    }

    /// <summary>Puts a pirate ship with its crew there. Null where there can be none.</summary>
    /// <param name="name">One of <see cref="PirateFleet.Names"/>, or one like <see cref="PirateFleet.New"/> makes.</param>
    public Ship? AddPirates(Vector3 at, float yaw, string name = "brig") => AddPirates(at, yaw, PirateFleet.PiecesOf(name, _options.Data));

    private Ship? AddPirates(Vector3 at, float yaw, List<(PieceKind Kind, Place At)> pieces)
    {
        if (PirateRules is not { } rules)
            return null;
        var dice = new Dice((uint)Random.Shared.Next());
        var ship = Launch(WithFinds(_options.Data, pieces, ref dice), at, yaw, PirateOwner);
        ship.Afloat = true;
        if (ship.Home.Pieces.FirstOrDefault(p => p.Shape == PieceShape.Chest) is { } chest)
            // A larger ship has robbed more people.
            for (int i = ship.Home.Pieces.Count(p => p.Shape == PieceShape.Cannon) > 2 ? 2 : 1; i > 0; i--)
                foreach (var stack in rules.Loot.Fill(ref dice, strange: true))
                    _pieceInfo[chest.Id].Chest!.Add(stack);
        Man(ship, rules);
        return ship;
    }

    private WorldCreatures OpenHerd(Ship ship)
    {
        var herd = _herds[ship.Id] = new WorldCreatures(_terrain!.Map, _options.Data.Animals!, (a, b) => _collision.WallBetween(Under(ship).ToWorld(a), Under(ship).ToWorld(b)),
            ids: () => _nextCreature++, frame: ship.Id, deck: new Deck(ship.Home)) { Shields = (a, b) => InTheWay(Under(ship).ToWorld(a), Under(ship).ToWorld(b)) };
        Follow(herd);
        return herd;
    }

    private void Man(Ship ship, PirateRules rules)
    {
        var herd = OpenHerd(ship);
        var bandits = Bandits!;
        var stations = new Stations(ship.Home);
        // A larger ship has more of them: two for every pair of cannons beyond the first.
        int Guns(PieceShape shape) => stations.Guns.Count(g => ship.Hull.Find(g.Gun)?.Piece.Shape == shape);
        int more = Math.Max(0, Guns(PieceShape.Cannon) / 2 - 1), boards = Guns(PieceShape.Ballista) > 0 ? 1 : 0;
        List<CreatureRules> crew = [.. Enumerable.Repeat(bandits.Chief, rules.Crew.Chiefs), .. Enumerable.Repeat(bandits.Bandit, rules.Crew.Bandits + more + boards)];
        var archer = bandits.Archer with { Alarm = MathF.Max(bandits.Archer.Alarm, BowsReach), Attack = bandits.Archer.Attack! with { Range = MathF.Max(bandits.Archer.Attack!.Range, BowsReach) } };
        // The strongest has the helm, the others the cannons, and those with bows stand where they see most.
        List<(Vector2 At, float Faces)> posts = [.. stations.Guns.OrderBy(g => ship.Hull.Find(g.Gun)?.Piece.Shape == PieceShape.Ballista ? 1 : 0).Where((_, i) => i < crew.Count - (stations.Helm != null ? 1 : 0)).Select(g => (g.At, g.Faces)), .. stations.Lookouts];
        if (stations.Helm is { } helm)
            posts.Insert(0, helm);
        var lookouts = stations.Lookouts.Take(rules.Crew.Archers + more).ToList();
        posts.RemoveAll(lookouts.Contains);
        var band = herd.Man([.. crew.Zip(posts, (kind, post) => (kind, post.At, post.Faces)), .. lookouts.Select(post => (archer, post.At, post.Faces))], CurrentTick, rules.Strength);
        _pirates[ship.Id] = new Raider(ship, band, CurrentTick);
        FillPosts(_pirates[ship.Id], 0);
        herd.Beaten += _ => Beaten(ship);
        Refuel(ship);
        // Some of the deck may have been shot away before a restart.
        herd.DropOff(CurrentTick);
    }

    /// <summary>They have as much charcoal as they need.</summary>
    private void Refuel(Ship ship)
    {
        if (_options.Data.Find("charcoal") is not { } coal)
            return;
        foreach (var engine in ship.Engines)
            if (_pieceInfo[engine.Id].Chest is { } fire && Fuel(fire) == null)
                Fill(engine.Id, new ItemStack(coal.Index, (ushort)KeepsFuel));
    }

    /// <summary>Nobody of its crew is alive any more, so whoever wants it may take it.</summary>
    private void Beaten(Ship ship)
    {
        if (!_pirates.Remove(ship.Id, out var raider))
            return;
        LeaveFleet(raider, beaten: true);
        (ship.Owner, ship.Throttle, ship.Empty) = (PrizeOwner, 0f, 0);
        ship.Wheel.Straighten();
        _piratesFrom = NextPirates();
        Vector3 at = Under(ship).Middle;
        foreach (var p in _players.Values)
            if (raider.Told.Contains(p.Id) || Vector3.Distance(p.World, at) < 150f)
                Tell(p, PirateNews.Beaten, ship.Id);
    }

    private uint NextPirates() => CurrentTick + Math.Max(1, (uint)((PirateRules?.ReturnMinutes ?? 1f) * 60f * SimConfig.TickRate));

    /// <summary>A ship is gone.</summary>
    /// <param name="beaten">Whether it was lost, and didn't just go away.</param>
    private void ForgetPirates(Ship ship, bool beaten)
    {
        LoseHerd(ship.Id);
        if (_pirates.Remove(ship.Id, out var raider))
        {
            LeaveFleet(raider, beaten);
            if (beaten)
                _piratesFrom = NextPirates();
            Tell(raider, beaten ? PirateNews.Beaten : PirateNews.GaveUp);
        }
        foreach (var other in _pirates.Values)
            if (other.PreyShip == ship.Id)
                GiveUp(other, shuns: 0);
    }

    private void Tell(ServerPlayer p, PirateNews news, ushort ship)
    {
        _writer.Begin(MessageType.PirateNews).Byte((byte)news);
        _writer.UInt16(ship);
        Send(p.Peer, Delivery.Reliable);
    }

    private void Tell(Raider raider, PirateNews news)
    {
        foreach (var p in _players.Values)
            if (raider.Told.Contains(p.Id))
                Tell(p, news, raider.Ship.Id);
        raider.Told.Clear();
    }

    // --- Whom they are after --------------------------------------------------------------------

    /// <summary>What someone would have to pay a trader for all of this.</summary>
    private float WorthOf(IEnumerable<ItemStack> all) => all.Sum(s => s.Empty ? 0f : _options.Data.KindOf(s).Value * s.Count);

    private float WorthOf(Ship ship) => WorthOf(ship.Home.Pieces.Where(p => p.Shape == PieceShape.Chest).SelectMany(p => _pieceInfo[p.Id].Chest!.Slots))
        + _players.Values.Where(p => p.State.Frame == ship.Id).Sum(p => WorthOf(p.Pack.Slots));

    /// <summary>Whether they would go this far for something.</summary>
    private bool Dares(Raider raider, Vector3 at, float within) => Vector3.Distance(Under(raider.Ship).Middle, at) < within && FromLand(at) is > FromCliffs and < Furthest;

    private bool Huntable(Raider raider, Ship ship, float within) => ship.Owner is not (PirateOwner or WreckOwner) && !ship.Moored && !Hidden(ship) && _players.Values.Any(p => p.State.Frame == ship.Id)
        && Dares(raider, Under(ship).Middle, within);

    private bool Huntable(Raider raider, ServerPlayer p, float within) => p.State is { Burden: Burden.Flyer, Grounded: false, Frame: 0 } && Dares(raider, p.World, within);

    /// <summary>Looks for the nearest one worth it.</summary>
    private void Look(Raider raider, PirateRules rules)
    {
        foreach (uint old in raider.Shuns.Where(s => CurrentTick >= s.Value).Select(s => s.Key).ToList())
            raider.Shuns.Remove(old);
        Vector3 here = Under(raider.Ship).Middle;
        var ship = _ships.Values.Where(s => !raider.Shuns.ContainsKey(s.Id) && Huntable(raider, s, rules.Sees) && WorthOf(s) >= rules.Worth).MinBy(s => Vector3.Distance(Under(s).Middle, here));
        var rider = ship != null ? null : _players.Values.Where(p => !raider.Shuns.ContainsKey(Shunned(p.Id)) && Huntable(raider, p, rules.Sees) && WorthOf(p.Pack.Slots) >= rules.Worth).MinBy(p => Vector3.Distance(p.World, here));
        if (ship != null || rider != null)
            Hunt(raider, ship?.Id ?? 0, rider?.Id ?? 0);
    }

    /// <summary>Ships and players in one list.</summary>
    private static uint Shunned(uint player) => player + 0x10000;

    private void Hunt(Raider raider, ushort ship, uint rider)
    {
        (raider.PreyShip, raider.PreyRider, raider.LastHit, raider.LostSince, raider.AimsAt) = (ship, rider, CurrentTick, 0, 0);
        (raider.Side, raider.Spread, raider.ReadySince, raider.VolleyUntil) = (0, Raider.FirstShots, 0, 0);
        (raider.Rival, raider.NextHarpoon, raider.Beside) = (_pirates.ContainsKey(ship), CurrentTick + (uint)Random.Shared.Next(HarpoonFrom, HarpoonTo) * SimConfig.TickRate, 0);
        CallMates(raider);
    }

    /// <summary>Whether a ship is one of other pirates, who are no friends either, unless they fly together.</summary>
    private bool IsRival(Raider raider, Ship ship, float within) => ship != raider.Ship && _pirates.TryGetValue(ship.Id, out var other) && (other.Fleet == null || other.Fleet != raider.Fleet) && Dares(raider, Under(ship).Middle, within);

    /// <summary>Two crews that come too close to each other fight it out.</summary>
    private void MindRivals(Raider raider)
    {
        if (raider.Flees || raider.Rival || _boarders.Any(b => b.Of == raider) || RopesOn(raider.Ship).Any()
            || raider.Hunts && CurrentTick - raider.LastHit < 5 * SimConfig.TickRate)
            return;
        Vector3 here = Under(raider.Ship).Middle;
        var rival = _ships.Values.Where(s => !raider.Shuns.ContainsKey(s.Id) && IsRival(raider, s, raider.Hunts ? RivalsClose : RivalsNear)).MinBy(s => Vector3.Distance(Under(s).Middle, here));
        if (rival == null)
            return;
        Tell(raider, PirateNews.GaveUp);
        Hunt(raider, rival.Id, 0);
        // The others notice, unless they are in a fight already.
        if (_pirates[rival.Id] is { Flees: false, Rival: false } other && (!other.Hunts || CurrentTick - other.LastHit > 5 * SimConfig.TickRate) && !RopesOn(rival).Any())
        {
            Tell(other, PirateNews.GaveUp);
            other.Shuns.Remove(raider.Ship.Id);
            Hunt(other, raider.Ship.Id, 0);
        }
    }

    /// <param name="shuns">For how long they leave them alone.</param>
    private void GiveUp(Raider raider, uint shuns)
    {
        if (shuns > 0)
            raider.Shuns[raider.PreyShip != 0 ? raider.PreyShip : Shunned(raider.PreyRider)] = CurrentTick + shuns;
        (raider.PreyShip, raider.PreyRider, raider.Goal, raider.Flees, raider.Rival) = (0, 0, null, false, false);
        Tell(raider, PirateNews.GaveUp);
    }

    /// <summary>Someone hurt a crew or its ship. They go after whoever it was, with loot or without.</summary>
    private void Provoke(ushort ship, ServerPlayer by)
    {
        if (ship == 0 || !_pirates.TryGetValue(ship, out var raider) || by.State.Frame == ship || PirateRules is not { } rules)
            return;
        float within = rules.Sees * 1.3f;
        ushort from = _ships.TryGetValue(by.State.Frame, out var theirs) && Huntable(raider, theirs, within) ? theirs.Id : (ushort)0;
        uint rider = from == 0 && Huntable(raider, by, within) ? by.Id : 0;
        if (from == 0 && rider == 0)
            return;
        raider.Shuns.Remove(from != 0 ? from : Shunned(rider));
        // They turn to someone else who attacks them, unless they are just in the middle of a fight.
        if (!raider.Hunts || raider.Rival && CurrentTick - raider.LastHit > 5 * SimConfig.TickRate || (raider.PreyShip != from || raider.PreyRider != rider) && CurrentTick - raider.LastHit > 30 * SimConfig.TickRate)
            Hunt(raider, from, rider);
        else if (raider.PreyShip == from && raider.PreyRider == rider)
            // Whoever fights back is not left alone.
            raider.LastHit = CurrentTick;
    }

    /// <summary>One of their cannonballs hit a ship, or someone.</summary>
    private void HitPrey(ushort ship, uint person = 0)
    {
        foreach (var raider in _pirates.Values)
            if (ship != 0 && raider.PreyShip == ship || person != 0 && raider.PreyRider == person)
                raider.LastHit = CurrentTick;
    }

    // --- What they do ---------------------------------------------------------------------------

    private void Think(Raider raider, PirateRules rules)
    {
        var ship = raider.Ship;
        // The last of them may have been pulled off it, or died on someone else's ship.
        if (Alive(raider) == 0 && !_ropes.Values.Any(r => r.Caught?.Of == ship.Id))
        {
            Beaten(ship);
            return;
        }
        bool second = CurrentTick / ThinksEvery % (SimConfig.TickRate / ThinksEvery) == 0;
        if (second)
        {
            Refuel(ship);
            if (!raider.Hunts)
                Look(raider, rules);
            MindRivals(raider);
        }
        var me = ship.Frame.Last.PlacedAt(CurrentTick + ShipHelm.Lead, Frames);
        // Someone they can't get at, or haven't noticed yet, doesn't keep them from flying their ship.
        bool aboard = _players.Values.Any(p => p.State.Frame == ship.Id), boarded = aboard && raider.Crew.Members.Any(c => c.Mood != WorldCreatures.Mood.Calm && !raider.Crew.IsShunned(c.Prey, CurrentTick) && _players.GetValueOrDefault(c.Prey)?.State.Frame == ship.Id);
        (Vector3 At, Vector3 Speed)? prey = null;
        if (raider.PreyShip != 0 && _ships.TryGetValue(raider.PreyShip, out var theirs) && (raider.Rival ? IsRival(raider, theirs, rules.Sees) : Huntable(raider, theirs, rules.Sees * 1.3f)))
            (prey, _) = ((TargetOn(raider, theirs), Under(theirs).Speed), second && Warn(raider, p => p.State.Frame == theirs.Id));
        else if (raider.PreyRider != 0 && _players.TryGetValue(raider.PreyRider, out var rider) && Huntable(raider, rider, rules.Sees * 1.3f))
            (prey, _) = ((rider.World, rider.State.Velocity), second && Warn(raider, p => p == rider));
        bool holds = HoldsPrey(raider);
        if (prey != null && holds && second && !boarded && !raider.Rival)
            GoAboard(raider, _ships[raider.PreyShip]);
        bool away = SentBy(raider).Any(), helped = MatesHold(raider);
        if (second && !away && (raider.Flees || !raider.Hunts || raider.Crew.Members.Count < EnoughToBoard))
            // Nothing keeps them here any more, or they want to get away, or are too few to go over and use their cannons instead. They let go of their
            // own ropes at once, but have to hack through those of others, so whoever wants to come aboard has time for it.
            foreach (uint rope in RopesOn(ship).Where(r => r.From == ship || !aboard && raider.Crew.Members.Count > 0 && CurrentTick - r.HeldSince > HacksFor).Select(r => r.Gun.Id).ToList())
                Cut(rope);
        // Whoever is aboard keeps them busy, even if their own ship is empty now. That is not giving up.
        if (aboard || holds || away || helped)
            raider.LastHit = CurrentTick;
        else if (raider.Hunts && prey != null && CurrentTick - raider.LastHit > (uint)(rules.ChaseMinutes * 60f * SimConfig.TickRate))
        {
            GiveUp(raider, Shuns);
            prey = null;
        }
        if (prey != null || aboard || away || !raider.Hunts)
            raider.LostSince = 0;
        else if (raider.LostSince == 0)
            // Someone who only touches down for a moment doesn't get away with it.
            raider.LostSince = CurrentTick;
        else if (CurrentTick - raider.LostSince > StillLooks)
            GiveUp(raider, ShunsLost);
        if (second)
            ForgetWhoLeft(raider);
        if (boarded)
            // Nobody loads anything while there is someone to fight aboard.
            foreach (uint gun in raider.Loaded.Keys.ToList())
                raider.Loaded[gun] += ThinksEvery;
        var enemy = prey is null ? (Vector3?)null : raider.PreyShip != 0 ? Under(_ships[raider.PreyShip]).Middle : prey.Value.At;
        if (enemy is { } there)
            ChooseSide(raider, me, there);
        if (second && !boarded)
            FillPosts(raider, enemy is { } near && Vector3.Distance(near, me.Middle) < FiresAt * 1.7f ? raider.Side : 0);
        if (prey is { } target && !boarded)
        {
            // Nobody fires a cannon at a ship that some of them are on, or that they want to take.
            if ((!holds || CurrentTick < raider.StaysHome) && !away && !helped)
                FireAt(raider, target.At, target.Speed, rules);
            if (second)
                WakeTheirs(raider, target.At, holds || away || helped);
            if (raider.PreyShip != 0 && !helped)
                Harpoon(raider, _ships[raider.PreyShip]);
        }

        if (boarded || holds && !raider.Flees || raider.Helmsman?.AtPost(CurrentTick) != true || ship.Helm == null)
        {
            (raider.Rudder, raider.Height, raider.Throttle) = (0, 0, 0f);
            return;
        }
        if (second && enemy is { } winner && !raider.Flees && LosesFight(raider))
            raider.Flees = true;
        if (raider.Flees && enemy is { } hunter && Vector3.Distance(hunter, me.Middle) > FiresAt * 2.5f)
        {
            GiveUp(raider, Shuns);
            (prey, enemy) = (null, null);
        }
        var course = enemy is not { } at2 ? LeaderOf(raider) is { Hunts: false } leader ? Escort(raider, me, leader) : Lead(raider, Captain.To(me, Roam(raider, me))) : raider.Flees ? Captain.From(me, at2, at2.Y + 25f) : Attack(raider, me, at2, prey!.Value.Speed, rules);
        float heading = course.Heading;
        foreach (var island in Islands?.All.Values ?? [])
        {
            Vector3 at = island.Frame.PositionAt(CurrentTick + ShipHelm.Lead);
            if (me.Middle.Y - 5f < at.Y + island.Shape.Highest + 20f && me.Middle.Y + 15f > at.Y - island.Shape.Depth * 1.3f)
                heading = Captain.Around(me, heading, new Vector2(at.X, at.Z), island.Frame.Radius + 30f, 200f);
        }
        // The land is round enough. Seen from its middle, they turn along it.
        var out2 = Vector2.Normalize(new Vector2(me.Middle.X, me.Middle.Z));
        if (FromLand(me.Middle) < FromCliffs + 40f && Vector2.Dot(Captain.Ahead(heading), out2) < 0f)
            heading = Captain.HeadingTo(Captain.Ahead(heading) - out2 * Vector2.Dot(Captain.Ahead(heading), out2) + out2 * 0.5f);
        var shape = ship.Shape;
        var flies = _options.Data.Ships!;
        raider.Rudder = Captain.Rudder(me, heading, ship.Limits.Twist);
        raider.Height = Captain.Height(me.Middle.Y, course.Height, raider.Height);
        raider.Throttle = Captain.Throttle(course.Speed, flies.TopSpeed, (shape.Engines + shape.Sails * ship.Wind) / Math.Max(0.1f, (shape.Grams + ship.Cargo) / 1e6f));
        // Something else is in the way, such as another ship.
        if (ship.Blocked != Ways.None)
            (raider.Height, raider.Throttle) = InTheWay(raider, me) ?? (1, (ship.Blocked & Ways.Level) != 0 ? -0.3f : raider.Throttle);
    }

    /// <summary>How they fly while they fight: around whoever hangs in the air, and beside whoever flies away.</summary>
    private Course Attack(Raider raider, in Placed me, Vector3 enemy, Vector3 moving, PirateRules rules)
    {
        if (CurrentTick >= raider.NextReach)
        {
            // Now they come closer, and now they keep away.
            raider.Reach = 0.7f + 0.5f * Random.Shared.NextSingle();
            raider.NextReach = CurrentTick + (uint)Random.Shared.Next(12, 28) * SimConfig.TickRate;
        }
        if (raider.Ship.HitTick != 0 && CurrentTick - raider.Ship.HitTick < SimConfig.TickRate && CurrentTick >= raider.DodgeUntil)
        {
            // Hit, so they rise or sink out of the line of the next shot.
            raider.Dodge = (Random.Shared.Next(2) == 0 ? 1f : -1f) * (6f + 8f * Random.Shared.NextSingle());
            raider.DodgeUntil = CurrentTick + (uint)Random.Shared.Next(6, 12) * SimConfig.TickRate;
        }
        // Close enough for a rope
        var (closer, above) = InFormation(raider);
        bool boards = WantsToBoard(raider) && !MatesHold(raider);
        float range = boards ? MathF.Min(rules.Range * raider.Reach, _options.Data.Ballista!.Length * 0.5f) : rules.Range * raider.Reach * closer;
        var course = new Vector2(moving.X, moving.Z).Length() > 3f ? Captain.Beside(me, enemy, moving, range, raider.Side) : Captain.Orbit(me, enemy, moving, range, raider.Side, OrbitPace);
        return course with { Height = course.Height + (boards ? 0f : above) + (CurrentTick < raider.DodgeUntil ? raider.Dodge : 0f) };
    }

    /// <summary>Which side they turn to someone.</summary>
    private void ChooseSide(Raider raider, in Placed me, Vector3 enemy)
    {
        if (raider.Side == 0)
        {
            (raider.Side, raider.SideSince) = (Captain.SideOf(me, enemy), CurrentTick);
            return;
        }
        uint since = CurrentTick - raider.SideSince;
        if (since < SideTicks || CurrentTick < raider.VolleyUntil || Vector3.Distance(me.Middle, enemy) > FiresAt)
            return;
        // For how many ticks the first one on a side still loads
        uint Waits(int side) => raider.Stations.Guns.Where(g => g.Side == side && raider.Ship.Hull.Find(g.Gun)?.Piece.Shape == PieceShape.Cannon)
            .Select(g => raider.Loaded.TryGetValue(g.Gun, out uint ready) && ready > CurrentTick ? ready - CurrentTick : 0).DefaultIfEmpty(uint.MaxValue).Min();
        // Turning around takes longer than loading. So they only do it if nothing is left on this side, if the enemy is on the other one anyway, or after a while.
        uint here = Waits(raider.Side), other = Waits(-raider.Side);
        if (other != uint.MaxValue && (here == uint.MaxValue || here > SoonLoaded && (since > LongTicks || other < SoonLoaded && Captain.SideOf(me, enemy) != raider.Side)))
            (raider.Side, raider.SideSince, raider.ReadySince) = (-raider.Side, CurrentTick, 0);
    }

    /// <summary>Whether it is time to run: hardly anyone is left, or the ship will soon fall.</summary>
    private bool LosesFight(Raider raider)
    {
        var shape = raider.Ship.Shape;
        return Alive(raider) * 3 <= raider.Full || shape.LiftGrams < (shape.Grams + raider.Ship.Cargo) * BarelyFlies;
    }

    /// <summary>They aim at what makes a ship fly: a balloon, a sail or an engine, and at the hull if none is left. One that flies away has to be slowed down first, and now and then they go for cannons.</summary>
    private Vector3 TargetOn(Raider raider, Ship ship)
    {
        if (ship.Home.Pieces.FirstOrDefault(p => p.Id == raider.AimsAt) is not { } piece)
        {
            bool runs = Under(ship).Speed.Length() > 5f, guns = !runs && Random.Shared.Next(5) == 0;
            var parts = ship.Home.Pieces.Where(p => runs ? PieceForm.IsSail(p.Shape) || p.Shape == PieceShape.Engine : guns ? p.Shape == PieceShape.Cannon : p.Shape == PieceShape.Balloon).ToList();
            if (parts.Count == 0)
                parts = ship.Home.Pieces.Where(p => PieceForm.IsSail(p.Shape) || p.Shape is PieceShape.Balloon or PieceShape.Engine).ToList();
            piece = parts.Count > 0 ? parts[Random.Shared.Next(parts.Count)] : ship.Home.Pieces.First();
            raider.AimsAt = piece.Id;
        }
        return Under(ship).ToWorld(ship.Home.MiddleOf(piece));
    }

    /// <summary>Tells everyone who is hunted, and doesn't know it yet.</summary>
    private bool Warn(Raider raider, Func<ServerPlayer, bool> hunted)
    {
        foreach (var p in _players.Values)
            if (hunted(p) && raider.Told.Add(p.Id))
                Tell(p, PirateNews.Hunts, raider.Ship.Id);
        return true;
    }

    /// <summary>Tells those that they have nothing to fear any more who got off the ship that is hunted. Whoever is on their way to board the pirates is still in it.</summary>
    private void ForgetWhoLeft(Raider raider)
    {
        foreach (uint id in raider.Told.ToList())
            if (!_players.TryGetValue(id, out var p))
                raider.Told.Remove(id);
            else if (id != raider.PreyRider && (raider.PreyShip == 0 || p.State.Frame != raider.PreyShip) && p.State.Frame != raider.Ship.Id && Vector3.Distance(p.World, Under(raider.Ship).Middle) > 150f)
            {
                raider.Told.Remove(id);
                Tell(p, PirateNews.GaveUp, raider.Ship.Id);
            }
    }

    /// <summary>Somewhere to go while there is nobody to hunt: past their hideouts, or past where people are.</summary>
    private Vector3 Roam(Raider raider, in Placed me)
    {
        if (raider.Goal is { } going && CurrentTick < raider.GoalUntil && new Vector2(going.X - me.Middle.X, going.Z - me.Middle.Z).Length() > 60f)
            return going;
        Vector3 goal = me.Middle;
        var hideouts = Islands?.All.Values.Where(i => _hideouts.ContainsKey(i.Id)).Select(i => i.Frame.PositionAt(CurrentTick)).ToList() ?? [];
        var people = _players.Values.Where(InTheSky).Select(p => p.World).ToList();
        for (int tries = 0; tries < 20; tries++)
        {
            var around = people.Count > 0 && Random.Shared.Next(3) != 0 ? people[Random.Shared.Next(people.Count)] : hideouts.Count > 0 ? hideouts[Random.Shared.Next(hideouts.Count)] : me.Middle;
            (float sin, float cos) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
            float far = 150f + 400f * Random.Shared.NextSingle();
            goal = around + new Vector3(sin * far, 0f, cos * far);
            if (FromLand(goal) is > FromCliffs * 1.5f and < Furthest - FromEnd)
                break;
        }
        var (low, high) = Cliffs;
        goal.Y = Math.Clamp(goal.Y, low - Deepest / 2f, high + Highest / 2f);
        raider.GoalUntil = CurrentTick + 4 * 60 * SimConfig.TickRate;
        raider.Goal = goal;
        return goal;
    }

    /// <summary>
    /// Everyone goes where they are needed most: one to the helm, and the others to the cannons, those on the side of the enemy first. If someone falls,
    /// another one takes over.
    /// </summary>
    /// <param name="side">The side that is turned to an enemy, or 0 if there is none.</param>
    private void FillPosts(Raider raider, int side)
    {
        bool wantsRope = WantsToBoard(raider);
        // With nobody else left, those with bows stop shooting for that.
        bool bowsOnly = raider.Crew.Members.All(c => Bow(c) > 0f);
        var free = raider.Crew.Members.Where(c => c.Mood == WorldCreatures.Mood.Calm || bowsOnly && c.Mood == WorldCreatures.Mood.Hunting).ToList();
        void Send(Vector2 at, float faces, bool works, Func<WorldCreatures.Creature, float> cost)
        {
            if (free.Count == 0)
                return;
            var goes = free.MinBy(c => c.Home == at ? -1f : cost(c))!;
            free.Remove(goes);
            WorldCreatures.Post(goes, at, faces, works);
        }
        static float Bow(WorldCreatures.Creature c) => c.Rules.Attack!.Range > 0f ? 100f : 0f;
        float Way(WorldCreatures.Creature c, Vector2 at) => Vector2.Distance(c.Home, at) + Bow(c);

        if (raider.Stations.Helm is { } helm && raider.Ship.Helm != null)
            Send(helm.At, helm.Faces, true, c => Way(c, helm.At) + (c.Rules.Kind == CreatureKind.Chief ? 0f : 50f));
        var guns = raider.Stations.Guns.Where(g => raider.Ship.Hull.Find(g.Gun) != null).ToList();
        // Those who keep a bow in hand are only sent to a cannon if nobody else is left for the first two.
        int hands = Math.Max(free.Count(c => Bow(c) == 0f), Math.Min(2, free.Count));
        foreach (var gun in guns.OrderBy(g => side == 0 || g.Side == side ? 0 : 1).ThenBy(g => raider.Ship.Hull.Find(g.Gun)!.Value.Piece.Shape == PieceShape.Ballista ? wantsRope ? 0 : 2 : 1).ThenBy(g => raider.Loaded.GetValueOrDefault(g.Gun)).Take(hands).OrderBy(g => free.Exists(c => c.Home == g.At) ? 0 : 1).ToList())
            Send(gun.At, gun.Faces, true, c => Way(c, gun.At));
        foreach (var c in free.Where(c => c.Works).ToList())
        {
            c.Works = false;
            var places = raider.Stations.Lookouts.Where(l => !raider.Crew.Members.Any(o => o != c && o.Home == l.At)).ToList();
            if (places.Count > 0 && places.MinBy(l => Vector2.Distance(l.At, c.Home)) is var place)
                WorldCreatures.Post(c, place.At, place.Faces, works: false);
        }
    }

    /// <summary>Fires what is loaded and points at them, one cannon after another. Those who are ready wait a little for the others.</summary>
    private void FireAt(Raider raider, Vector3 at, Vector3 moving, PirateRules rules)
    {
        var ship = raider.Ship;
        var on = Under(ship);
        foreach (var (id, _, _, _) in raider.Stations.Guns)
            if (!raider.Loaded.ContainsKey(id) && ship.Hull.Find(id) is { } known)
                raider.Loaded[id] = CurrentTick + (known.Piece.Open ? 0 : (uint)(rules.LoadSeconds * SimConfig.TickRate));
        if (Vector3.Distance(at, on.Middle) > FiresAt + 30f)
            return;
        int side = Captain.SideOf(on, at), loads = 0;
        var can = new List<(Piece Gun, Vector3 Middle, float Yaw, float Pitch)>();
        foreach (var (id, post, _, its) in raider.Stations.Guns)
        {
            if (its == -side || ship.Hull.Find(id) is not { Piece: { Shape: PieceShape.Cannon } gun } || !raider.Crew.Members.Any(c => c.Home == post && c.AtPost(CurrentTick)))
                continue;
            if (CurrentTick < raider.Loaded[id])
            {
                loads += raider.Loaded[id] - CurrentTick < VolleyWaits ? 1 : 0;
                continue;
            }
            if (!gun.Open)
                LoadBroadside(gun.Id, true);
            Vector3 middle = ShipCannon.Middle(ship.Home, gun), from = on.ToWorld(middle);
            if (Vector3.Distance(from, at) > FiresAt || MateInTheWay(raider, from, at))
                continue;
            // As light as this, a ball goes as they mean it to.
            var cannon = _options.Data.GunOf(gun.Kind)!;
            var (yaw, pitch) = cannon.Towards(middle, on.ToLocal(at), on.In(on.VelocityAt(from) - moving));
            var (turned, up) = cannon.Aim(ShipCannon.Straight(gun), yaw, pitch);
            if (MathF.Abs(MathF.IEEERemainder(turned - yaw, MathF.Tau)) <= OnTarget && MathF.Abs(up - pitch) <= OnTarget)
                can.Add((gun, middle, yaw, pitch));
        }
        if (can.Count == 0)
        {
            raider.ReadySince = 0;
            return;
        }
        if (raider.ReadySince == 0)
            raider.ReadySince = CurrentTick;
        if (CurrentTick >= raider.VolleyUntil)
        {
            if (loads > 0 && CurrentTick - raider.ReadySince < VolleyWaits)
                return;
            raider.VolleyUntil = CurrentTick + VolleyTicks;
        }
        float miss = rules.Miss * raider.Spread * MathF.PI / 180f;
        foreach (var (gun, middle, yaw, pitch) in can)
        {
            Vector3 way = CannonRules.Way(yaw + (Random.Shared.NextSingle() * 2f - 1f) * miss, pitch + (Random.Shared.NextSingle() * 2f - 1f) * miss / 2f);
            if (ShipCannon.Blocked(ship.Home, gun, way))
                continue;
            Vector3 from = on.ToWorld(middle + way * ShipCannon.Muzzle);
            LoadBroadside(gun.Id, false);
            raider.AimsAt = 0;
            raider.Spread = MathF.Max(Raider.BestShots, raider.Spread * 0.9f);
            var cannon = _options.Data.GunOf(gun.Kind)!;
            raider.Loaded[gun.Id] = CurrentTick + (uint)(rules.LoadSeconds * (gun.Kind.Item.Part?.Loads ?? 1f) * SimConfig.TickRate);
            LetFly(null, ship, gun, from, on.Out(way) * cannon.Speed + on.VelocityAt(from));
            // The next one a moment later, along the whole side.
            return;
        }
    }

    // --- Their hideouts -------------------------------------------------------------------------

    /// <summary>Puts a camp with a chief on an island that has room for one. It is there for as long as the island, and after a restart as if nobody had come.</summary>
    private void SettleHideout(WorldIslands.Island island, WorldCreatures herd)
    {
        if (PirateRules is not { } rules || island.Shape.Hideout is not var (middle, turn))
            return;
        herd.Shields = (a, b) => Frames.At(island.Id, CurrentTick).Middle is var at && InTheWay(a + at, b + at);
        herd.Beaten += band =>
        {
            if (Objects != null && _campings.TryGetValue(band, out var camping) && camping.Chest != 0)
                Rename(camping, camping.Chest, Objects.Unlock(camping.Chest));
            foreach (var p in _players.Values)
                if (p.State.Frame == island.Id)
                    Tell(p, PirateNews.HideoutBeaten, 0);
        };
        var band = herd.Gather(WorldCreatures.BandKind.Camp, new Vector2(middle.X, middle.Z), turn, Bandits!.Of(rules.Hideout), CurrentTick, rules.Strength, IslandShape.HideoutSize, now: true);
        _hideouts[island.Id] = band;
        if (Objects == null)
            return;
        var its = _campings[band] = new Camping();
        var dice = Dice.Secret(island.Secret, 9);
        foreach (var (form, pose) in island.Shape.CampThings())
        {
            bool chest = form.Kind == ObjectKind.Cache;
            var loot = chest ? rules.HideoutLoot.Fill(ref dice, Craftwork.Of(island.Frame.ShapeSeed, strange: true)) : null;
            uint id = Objects.AddProp(pose, chest ? ChestFor(ChestPlace.Pirate, loot!, ref dice) : form, loot, guarded: chest, frame: island.Id);
            its.Things.Add(id);
            if (chest)
                its.Chest = id;
            else if (form.Kind == ObjectKind.Campfire)
                its.Fire = id;
        }
        Stoke(band, its);
    }
}
