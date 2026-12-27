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
/// has to be at its posts for that, so whoever boards one stops it. Once all of them are dead the ship is nobody's: anyone may loot it and fly
/// it, until it is left alone.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>In place of a player's key: a ship with its crew, and one that lost it. No key looks like that.</summary>
    internal const string PirateOwner = "#pirates", PrizeOwner = "#prize";
    /// <summary>A crew cares about people this near to its ship.</summary>
    private const float CrewSees = 70f;
    /// <summary>They stay this far from the cliffs, so nobody is hunted at home, and stay on their side of where ships can't go.</summary>
    private const float FromCliffs = 110f, FromEnd = 300f;
    /// <summary>They turn up at least and at most this far from someone, but never where anybody could see it.</summary>
    private const float ComesFrom = ShipLost + 30f, ComesTo = 1700f;
    /// <summary>How far they fire, and the least they must be able to turn a cannon to hit.</summary>
    private const float FiresAt = 120f, OnTarget = 0.01f;
    private const int ThinksEvery = 5;
    /// <summary>The first of their posts are the helm and the two cannons.</summary>
    private const int KeyPosts = 3;
    private const float KeepsFuel = 5;

    private sealed class Raider(Ship ship, WorldCreatures.Band crew, uint now)
    {
        public readonly Ship Ship = ship;
        public readonly WorldCreatures.Band Crew = crew;
        /// <summary>What they do with the ship.</summary>
        public int Rudder, Height;
        public float Throttle;
        /// <summary>The ship they are after, or else the player who rides through the air, or 0.</summary>
        public ushort PreyShip;
        public uint PreyRider;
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
        /// <summary>When someone was last near.</summary>
        public uint LastSeen = now;
        public bool Hunts => PreyShip != 0 || PreyRider != 0;
    }

    private readonly SortedDictionary<ushort, Raider> _pirates = [];
    /// <summary>The camps of pirates on islands.</summary>
    private readonly Dictionary<ushort, WorldCreatures.Band> _hideouts = [];
    /// <summary>Who knows by now that there is a hideout on an island.</summary>
    private readonly HashSet<(uint Player, ushort Island)> _welcomed = [];
    /// <summary>When the next ship may come, or 0 while nobody has been in the sky for a while.</summary>
    private uint _piratesFrom;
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
        foreach (var ship in _ships.Values.Where(s => s.Owner == PirateOwner && !_pirates.ContainsKey(s.Id)).ToList())
            // From before the server was started again. Those who lived then are not remembered, so all of them are back.
            Man(ship, rules);
        foreach (var raider in _pirates.Values.ToList())
        {
            if (_players.Values.Any(p => Vector3.Distance(p.World, Under(raider.Ship).Middle) < ShipLost))
                raider.LastSeen = CurrentTick;
            else if (CurrentTick - raider.LastSeen > (_players.Values.Any(InTheSky) ? 600 : 60) * SimConfig.TickRate)
                Scrap(raider.Ship);
        }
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
        if (CurrentTick >= _piratesFrom && _pirates.Count < Math.Max(1, up / rules.Each) && (CurrentTick / SimConfig.TickRate) % 3 == 0)
            Appear(rules);
    }

    /// <summary>Takes a ship out of the world that nobody sees.</summary>
    private void Scrap(Ship ship) => LoseShip(ship, DeathCause.Lost);

    /// <summary>A ship comes from somewhere out of sight.</summary>
    private void Appear(PirateRules rules)
    {
        var up = _players.Values.Where(InTheSky).ToList();
        var near = up[Random.Shared.Next(up.Count)].World;
        var (low, high) = Cliffs;
        for (int tries = 0; tries < 12; tries++)
        {
            (float sin, float cos) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
            float far = _options.Pirates == true ? 220f : ComesFrom + (ComesTo - ComesFrom) * Random.Shared.NextSingle();
            var at = new Vector3(near.X + sin * far, Math.Clamp(near.Y + 40f * (Random.Shared.NextSingle() - 0.5f), low - Deepest / 2f, high + Highest / 2f), near.Z + cos * far);
            if (FromLand(at) is < FromCliffs * 1.5f or > Furthest - FromEnd || _options.Pirates != true && _players.Values.Any(p => Vector3.Distance(p.World, at) < ComesFrom)
                || IslandBeside(at, 60f, CurrentTick) != null || _ships.Values.Any(s => Vector3.Distance(Under(s).Middle, at) < 80f))
                continue;
            if (AddPirates(at, Captain.HeadingTo(new Vector2(near.X - at.X, near.Z - at.Z))) != null)
                return;
        }
    }

    /// <summary>Puts a pirate ship with its crew there. Null where there can be none.</summary>
    public Ship? AddPirates(Vector3 at, float yaw)
    {
        if (PirateRules is not { } rules || PirateShip.Plan(_options.Data) is not { } plan)
            return null;
        var ship = Launch(plan, at, yaw, PirateOwner);
        ship.Afloat = true;
        var dice = new Dice((uint)Random.Shared.Next());
        if (ship.Home.Pieces.FirstOrDefault(p => p.Shape == PieceShape.Chest) is { } chest)
            foreach (var stack in rules.Loot.Fill(ref dice))
                _pieceInfo[chest.Id].Chest!.Add(stack);
        Man(ship, rules);
        return ship;
    }

    private void Man(Ship ship, PirateRules rules)
    {
        var herd = _herds[ship.Id] = new WorldCreatures(_terrain!.Map, _options.Data.Animals!, (a, b) => _collision.WallBetween(Under(ship).ToWorld(a), Under(ship).ToWorld(b)),
            ids: () => _nextCreature++, frame: ship.Id, deck: new Deck(ship)) { Shields = (a, b) => InTheWay(Under(ship).ToWorld(a), Under(ship).ToWorld(b)) };
        Follow(herd);
        // The strongest has the helm, and those with bows stand where they see most.
        var bandits = Bandits!;
        List<CreatureRules> crew = [.. Enumerable.Repeat(bandits.Chief, rules.Crew.Chiefs), .. Enumerable.Repeat(bandits.Bandit, rules.Crew.Bandits)];
        var archer = bandits.Archer with { Alarm = MathF.Max(bandits.Archer.Alarm, BowsReach), Attack = bandits.Archer.Attack! with { Range = MathF.Max(bandits.Archer.Attack!.Range, BowsReach) } };
        crew.InsertRange(Math.Min(3, crew.Count), Enumerable.Repeat(archer, rules.Crew.Archers));
        var band = herd.Man([.. crew.Zip(PirateShip.Posts, (kind, post) => (kind, post.At, post.Faces))], CurrentTick, rules.Strength);
        for (int i = 0; i < Math.Min(KeyPosts, band.Members.Count); i++)
            WorldCreatures.Post(band.Members[i], PirateShip.Posts[i].At, PirateShip.Posts[i].Faces, works: true);
        _pirates[ship.Id] = new Raider(ship, band, CurrentTick);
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
        (ship.Owner, ship.Throttle, ship.Empty) = (PrizeOwner, 0f, 0);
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

    private bool Huntable(Raider raider, Ship ship, float within) => ship.Owner != PirateOwner && !ship.Moored && _players.Values.Any(p => p.State.Frame == ship.Id)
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

    private void Hunt(Raider raider, ushort ship, uint rider) => (raider.PreyShip, raider.PreyRider, raider.LastHit, raider.LostSince, raider.AimsAt) = (ship, rider, CurrentTick, 0, 0);

    /// <param name="shuns">For how long they leave them alone.</param>
    private void GiveUp(Raider raider, uint shuns)
    {
        if (shuns > 0)
            raider.Shuns[raider.PreyShip != 0 ? raider.PreyShip : Shunned(raider.PreyRider)] = CurrentTick + shuns;
        (raider.PreyShip, raider.PreyRider, raider.Goal) = (0, 0, null);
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
        if (!raider.Hunts || (raider.PreyShip != from || raider.PreyRider != rider) && CurrentTick - raider.LastHit > 30 * SimConfig.TickRate)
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
        bool second = CurrentTick / ThinksEvery % (SimConfig.TickRate / ThinksEvery) == 0;
        if (second)
        {
            FillPosts(raider);
            Refuel(ship);
            if (!raider.Hunts)
                Look(raider, rules);
        }
        var me = ship.Frame.Last.PlacedAt(CurrentTick + ShipHelm.Lead, Frames);
        bool boarded = _players.Values.Any(p => p.State.Frame == ship.Id);
        (Vector3 At, Vector3 Speed)? prey = null;
        if (raider.PreyShip != 0 && _ships.TryGetValue(raider.PreyShip, out var theirs) && Huntable(raider, theirs, rules.Sees * 1.3f))
            (prey, _) = ((TargetOn(raider, theirs), Under(theirs).Speed), second && Warn(raider, p => p.State.Frame == theirs.Id));
        else if (raider.PreyRider != 0 && _players.TryGetValue(raider.PreyRider, out var rider) && Huntable(raider, rider, rules.Sees * 1.3f))
            (prey, _) = ((rider.World, rider.State.Velocity), second && Warn(raider, p => p == rider));
        // Whoever is aboard keeps them busy, even if their own ship is empty now. That is not giving up.
        if (boarded)
            raider.LastHit = CurrentTick;
        else if (raider.Hunts && prey != null && CurrentTick - raider.LastHit > (uint)(rules.ChaseMinutes * 60f * SimConfig.TickRate))
        {
            GiveUp(raider, Shuns);
            prey = null;
        }
        if (prey != null || boarded || !raider.Hunts)
            raider.LostSince = 0;
        else if (raider.LostSince == 0)
            // Someone who only touches down for a moment doesn't get away with it.
            raider.LostSince = CurrentTick;
        else if (CurrentTick - raider.LostSince > StillLooks)
            GiveUp(raider, ShunsLost);
        if (second)
            ForgetWhoLeft(raider);
        if (prey is { } target)
            FireAt(raider, target.At, target.Speed, rules);

        bool steers = raider.Crew.Members.Any(c => c.Home == PirateShip.AtHelm && c.AtPost(CurrentTick));
        if (boarded || !steers || ship.Helm == null)
        {
            (raider.Rudder, raider.Height, raider.Throttle) = (0, 0, 0f);
            return;
        }
        var course = prey is { } it ? Captain.Beside(me, raider.PreyShip != 0 ? Under(_ships[raider.PreyShip]).Middle : it.At, it.Speed, rules.Range) : Captain.To(me, Roam(raider, me));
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
            (raider.Height, raider.Throttle) = (1, (ship.Blocked & Ways.Level) != 0 ? -0.3f : raider.Throttle);
    }

    /// <summary>They aim at what makes a ship fly: a balloon, a sail or an engine, and at the hull if none is left.</summary>
    private Vector3 TargetOn(Raider raider, Ship ship)
    {
        if (ship.Home.Pieces.FirstOrDefault(p => p.Id == raider.AimsAt) is not { } piece)
        {
            var parts = ship.Home.Pieces.Where(p => p.Shape is PieceShape.Balloon or PieceShape.Sail or PieceShape.Engine).ToList();
            piece = parts.Count > 0 ? parts[Random.Shared.Next(parts.Count)] : ship.Home.Pieces.First();
            raider.AimsAt = piece.Id;
        }
        return Under(ship).ToWorld(ship.Home.MiddleOf(piece.Shape, piece.At));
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

    /// <summary>The helm and the cannons come first. If someone there is dead, one with less to do goes.</summary>
    private static void FillPosts(Raider raider)
    {
        var all = raider.Crew.Members;
        for (int i = 0; i < Math.Min(KeyPosts, all.Count); i++)
        {
            var (at, faces) = PirateShip.Posts[i];
            if (all.Any(c => c.Home == at))
                continue;
            // From the least important post.
            var spare = all.MaxBy(c => PirateShip.Posts.ToList().FindIndex(p => p.At == c.Home) is var post && post < 0 ? int.MaxValue : post);
            WorldCreatures.Post(spare!, at, faces, works: true);
        }
    }

    private void FireAt(Raider raider, Vector3 at, Vector3 moving, PirateRules rules)
    {
        var ship = raider.Ship;
        var on = Under(ship);
        if (Vector3.Distance(at, on.Middle) > FiresAt + 30f)
            return;
        // As light as this, a ball goes as they mean it to.
        var cannon = _options.Data.ShipCannon!;
        foreach (var gun in ship.Home.Pieces.Where(p => p.Shape == PieceShape.Cannon).ToList())
        {
            var post = ship.Home.MiddleOf(gun.Shape, gun.At).X > 0f ? PirateShip.RightGun : PirateShip.LeftGun;
            if (!raider.Crew.Members.Any(c => c.Home == post.At && c.AtPost(CurrentTick)))
                continue;
            if (!raider.Loaded.TryGetValue(gun.Id, out uint ready))
                raider.Loaded[gun.Id] = ready = CurrentTick + (gun.Open ? 0 : (uint)(rules.LoadSeconds * SimConfig.TickRate));
            if (CurrentTick < ready)
                continue;
            if (!gun.Open)
                LoadBroadside(gun.Id, true);
            Vector3 middle = ShipCannon.Middle(ship.Home, gun), from = on.ToWorld(middle);
            if (Vector3.Distance(from, at) > FiresAt)
                continue;
            var (yaw, pitch) = cannon.Towards(middle, on.ToLocal(at), on.In(on.VelocityAt(from) - moving));
            var (can, up) = cannon.Aim(ShipCannon.Straight(gun), yaw, pitch);
            if (MathF.Abs(MathF.IEEERemainder(can - yaw, MathF.Tau)) > OnTarget || MathF.Abs(up - pitch) > OnTarget)
                continue;
            float miss = rules.Miss * MathF.PI / 180f;
            Vector3 way = CannonRules.Way(yaw + (Random.Shared.NextSingle() * 2f - 1f) * miss, pitch + (Random.Shared.NextSingle() * 2f - 1f) * miss / 2f);
            if (ShipCannon.Blocked(ship.Home, gun, way))
                continue;
            from = on.ToWorld(middle + way * ShipCannon.Muzzle);
            LoadBroadside(gun.Id, false);
            raider.AimsAt = 0;
            raider.Loaded[gun.Id] = CurrentTick + (uint)(rules.LoadSeconds * SimConfig.TickRate);
            Launch(null, 0, ArrowFlight.Launch(CurrentTick, from, on.Out(way) * cannon.Speed + on.VelocityAt(from)), new Shot(cannon.Ball, cannon.Damage, ShotLook.Cannonball, Breaks: cannon.Damage, OnlyShips: true));
            TellShot(from, CannonHeard, cannon: true, except: null);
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
            uint id = Objects.AddProp(pose, form, chest ? rules.HideoutLoot.Fill(ref dice) : null, guarded: chest, frame: island.Id);
            its.Things.Add(id);
            if (chest)
                its.Chest = id;
            else if (form.Kind == ObjectKind.Campfire)
                its.Fire = id;
        }
        Stoke(band, its);
    }
}
