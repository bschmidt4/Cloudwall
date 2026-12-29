using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Parts of ships that were found: what figureheads do for the ship they hang on, which pirates have some, and the wrecks on islands. Whoever is
/// at the helm wakes a figurehead. How long it rests goes with the thing itself, so taking it down and hanging it up again doesn't help.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>How much of every hit still gets through to a ship that is warded.</summary>
    private const float WardLeaves = 0.25f;
    private const float LungeSpeed = 1.7f, LungePush = 14f, LeapSpeed = 9f, LeapPush = 12f;
    private const float ShoutSpeed = 13f;
    /// <summary>For how long nobody on a ship that was shouted at gets a cannon loaded.</summary>
    private const uint ShoutTicks = 2 * SimConfig.TickRate, Deafened = 8 * SimConfig.TickRate;
    private const uint BreathEvery = 7;
    /// <summary>What each of its flames does to people, and to a ship.</summary>
    private const float BreathHurts = 25f, BreathBurns = 330f;
    /// <summary>How far away others still see and hear one.</summary>
    private const float FigureSeen = 500f;

    /// <summary>When each one can wake again.</summary>
    private readonly Dictionary<Find, uint> _figureRests = [];

    private bool Does(Ship ship, ShipDeed deed) => ship.Under == deed && CurrentTick < ship.UnderUntil;
    /// <summary>Whether no pirate finds a ship, as it is in the fog of its figurehead.</summary>
    private bool Hidden(Ship ship) => Does(ship, ShipDeed.Cloak);

    private static Piece? FigureOf(Ship ship) => ship.Home.Pieces.FirstOrDefault(p => p.Shape == PieceShape.Figurehead);

    private bool OnWakeFigure(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        if (p.State.Burden != Burden.Helm || !_ships.TryGetValue(p.State.Frame, out var ship) || HelmsmanOf(ship) != p || !MayHaul(p))
            return true;
        if (FigureOf(ship) is not { Kind: { Item.Part: { Wakes: true } part } kind })
            return true;
        if (RestOf(kind.Find) is > 0f and var rests)
        {
            new FigureInfo(ship.Id, part.Deed, part.Might, default, 0f, rests).Write(_writer.Begin(MessageType.FigureWoke));
            Send(p.Peer, Delivery.Reliable);
            return true;
        }
        // Nobody can be hurt there, so nobody could stop them either.
        if (part.Deed is ShipDeed.Breath or ShipDeed.Shout or ShipDeed.Thunder && _options.Data.Combat is { } combat && InPeace(p, combat))
        {
            RefuseNowAndThen(p, BuildProblem.NearArrivals);
            return true;
        }
        Wake(ship, part, kind.Find, p);
        return true;
    }

    /// <summary>For how many seconds one still rests.</summary>
    private float RestOf(in Find figure) => _figureRests.TryGetValue(figure, out uint from) && from > CurrentTick ? (from - CurrentTick) / (float)SimConfig.TickRate : 0f;

    /// <summary>A figurehead does what it can.</summary>
    /// <param name="by">Who woke it, or null for pirates.</param>
    /// <returns>Whether there was anything to do it to.</returns>
    private bool Wake(Ship ship, PartKind part, in Find figure, ServerPlayer? by)
    {
        Vector3 here = Under(ship).Middle, at = here;
        var target = part.Deed == ShipDeed.Thunder ? Nearest(ship, part.Reach, by) : null;
        if (part.Deed == ShipDeed.Thunder && target == null)
        {
            if (by != null)
            {
                // Then it has not woken either.
                new FigureInfo(ship.Id, part.Deed, part.Might, default, 0f, 0f).Write(_writer.Begin(MessageType.FigureWoke));
                Send(by.Peer, Delivery.Reliable);
            }
            return false;
        }
        foreach (var (old, from) in _figureRests.ToList())
            if (from <= CurrentTick)
                _figureRests.Remove(old);
        _figureRests[figure] = CurrentTick + (uint)(part.Rest * SimConfig.TickRate);
        (ship.Under, ship.Might, ship.UnderUntil, ship.WokenBy) = (part.Deed, part.Might, CurrentTick + (uint)(part.Seconds * SimConfig.TickRate), by);
        switch (part.Deed)
        {
            case ShipDeed.Cloak:
                foreach (var raider in _pirates.Values.Where(r => r.PreyShip == ship.Id && !r.Rival).ToList())
                    GiveUp(raider, ship.UnderUntil - CurrentTick);
                break;
            case ShipDeed.Lunge or ShipDeed.Leap when ship.Tied >= 0:
                Untie(ship, CurrentTick + ShipHelm.Lead);
                break;
            case ShipDeed.Shout:
                foreach (var other in _ships.Values)
                    if (other != ship && other.Tied < 0 && Under(other).Middle is var there && Vector3.Distance(there, here) is var far && far < part.Reach)
                    {
                        other.Shoved = Vector3.Normalize((there - here) with { Y = 0f } + new Vector3(0.01f, 0f, 0f)) * (ShoutSpeed * (1f - 0.5f * far / part.Reach));
                        other.ShovedUntil = CurrentTick + ShoutTicks;
                        if (_pirates.TryGetValue(other.Id, out var deaf))
                            foreach (uint gun in deaf.Loaded.Keys.ToList())
                                deaf.Loaded[gun] = Math.Max(deaf.Loaded[gun], CurrentTick) + Deafened;
                        foreach (var p in People.Where(p => p.State.Frame == other.Id && p.Making?.ShipCannon != 0).ToList())
                            StopMaking(p);
                        if (by != null)
                            Provoke(other.Id, by);
                    }
                break;
            case ShipDeed.Mend:
                foreach (var piece in ship.Home.Pieces)
                    if (_pieceInfo[piece.Id] is { Worn: > 0.0 } info)
                    {
                        info.Worn *= Math.Max(0.0, 1.0 - 0.5 * part.Might);
                        _unsavedPieces.Add(piece.Id);
                    }
                ship.Changed();
                break;
            case ShipDeed.Thunder:
                at = Struck(target!, part, by);
                break;
        }
        new FigureInfo(ship.Id, part.Deed, part.Might, at, MathF.Max(part.Seconds, 0.1f), part.Rest).Write(_writer.Begin(MessageType.FigureWoke));
        foreach (var other in _byPeer.Values)
            if (other.Ships.Contains(ship.Id) && Vector3.Distance(other.World, here) < FigureSeen)
                Send(other.Peer, Delivery.Reliable);
        return true;
    }

    /// <summary>The ship that lightning goes to: the nearest one that is not a friend's, those with someone in them first.</summary>
    private Ship? Nearest(Ship from, float reach, ServerPlayer? by)
    {
        Vector3 here = Under(from).Middle;
        ushort prey = by == null ? _pirates.GetValueOrDefault(from.Id)?.PreyShip ?? 0 : (ushort)0;
        return _ships.Values.Where(s => s != from && !s.Moored && s.Owner != WreckOwner && (by == null ? s.Id == prey : s.Owner != from.Owner && !Allowed(by, s.Owner)) && Vector3.Distance(Under(s).Middle, here) < reach
                && !(_options.Data.Combat is { } combat && _terrain?.Map.Land.Starts.Any(p => Under(s).Middle is var at && new Vector2(p.X - at.X, p.Z - at.Z).Length() < combat.Peace) == true))
            .OrderBy(s => s.Owner == PrizeOwner).ThenBy(s => Vector3.Distance(Under(s).Middle, here)).FirstOrDefault();
    }

    /// <summary>Lightning goes into the highest part of a ship, and on into two more. Returns where it struck.</summary>
    private Vector3 Struck(Ship ship, PartKind part, ServerPlayer? by)
    {
        var high = ship.Home.Pieces.OrderByDescending(p => ship.Home.MiddleOf(p).Y + Random.Shared.NextSingle()).Take(6).ToList();
        Vector3 at = Under(ship).ToWorld(ship.Home.MiddleOf(high[0]));
        if (_options.Data.Raiding is { } rules)
        {
            // That of pirates does less, as their cannonballs do: a balloon should not be gone at once.
            float harm = 0.55f * part.Might * rules.Wood * rules.Ships * (by == null ? rules.PiratesOnShips / rules.CannonsOnShips : 1f);
            foreach (var piece in high.Take(1).Concat(high.Skip(1).OrderBy(_ => Random.Shared.Next()).Take(2)).ToList())
                if (ship.Hull.Find(piece.Id) is var (building, still))
                    Damage(building, still, piece == high[0] ? harm : harm * 0.5f, rules, by?.Id ?? 0);
        }
        if (by != null)
            Provoke(ship.Id, by);
        else
            HitPrey(ship.Id);
        return at;
    }

    /// <summary>What a figurehead that is awake does to how its ship flies, and to whatever is ahead of it.</summary>
    private void Woken(Ship ship, ShipRules rules, ref float speed, ref float climbs)
    {
        bool lunges = Does(ship, ShipDeed.Lunge), leaps = Does(ship, ShipDeed.Leap);
        ship.Limits = lunges ? Swift : leaps ? Springy : CurrentTick < ship.ShovedUntil ? Shaken : Usual;
        if (lunges)
            speed = MathF.Max(speed, rules.TopSpeed * LungeSpeed * MathF.Sqrt(ship.Might));
        else if (leaps)
            climbs = LeapSpeed * MathF.Sqrt(ship.Might);
        if (!Does(ship, ShipDeed.Breath) || (CurrentTick + ship.Id) % BreathEvery != 0 || FigureOf(ship) is not { } figure || _options.Data.ShipCannon is not { } cannon)
            return;
        var on = Under(ship);
        // From its mouth, a little to all sides
        float Off() => (Random.Shared.NextSingle() - 0.5f) * 0.22f;
        Vector3 from = on.ToWorld(ship.Home.MiddleOf(figure) + new Vector3(0f, 0.2f, -1.2f)), way = on.Out(Vector3.Normalize(new Vector3(Off(), 0.1f + Off() / 2f, -1f)));
        Launch(ship.WokenBy, 0, ArrowFlight.Launch(CurrentTick, from, way * 42f + on.VelocityAt(from)), new Shot(cannon.Ball, BreathHurts, ShotLook.Fire, Breaks: BreathBurns * ship.Might, OnlyShips: true));
    }

    private static readonly ShipLimits Usual = new(), Swift = new(Faster: LungePush), Springy = new(Climb: LeapPush), Shaken = new(Faster: 9f, Slower: 9f, Sideways: 12f);

    // --- Pirates with something better ----------------------------------------------------------

    /// <summary>How often a crew has a figurehead, and how often each other part of the ship that could be a found one is.</summary>
    private const float FiguresOfPirates = 0.45f, PartsOfPirates = 0.12f;

    /// <summary>The same ship, but now and then with something on it that they found themselves. Whoever beats them can have it.</summary>
    public static List<(PieceKind Kind, Place At)> WithFinds(GameData data, IEnumerable<(PieceKind Kind, Place At)> plan, ref Dice dice)
    {
        var all = plan.ToList();
        if (data.Finds == null)
            return all;
        var style = Craftwork.Any(true, ref dice);
        for (int i = 0; i < all.Count; i++)
            if (data.Pieces.FirstOrDefault(k => k.Item.Found && k.Like == all[i].Kind) is { } better && dice.Between(0f, 1f) < PartsOfPirates)
                all[i] = (Rolled(data, better, style, ref dice), all[i].At);
        if (data.Pieces.FirstOrDefault(k => k.Shape == PieceShape.Figurehead) is { } figure && dice.Between(0f, 1f) < FiguresOfPirates
            && all.Where(p => Prow.Is(p.Kind.Shape) && p.At.Turn == 0).OrderByDescending(p => p.At.Level).Select(p => ((PieceShape, Place)?)(p.Kind.Shape, p.At)).FirstOrDefault() is var (shape, at))
            all.Add((Rolled(data, figure, style, ref dice), at with { Turn = Prow.Wide(shape) - 1 }));
        return all;
    }

    private static PieceKind Rolled(GameData data, PieceKind kind, Craftwork style, ref Dice dice, FindGrade? grade = null) =>
        data.PieceOf(new ItemStack(kind.Item.Index, 1, Find: Find.Roll(kind.Item, grade ?? (dice.Next(9) == 0 ? FindGrade.Wonder : FindGrade.Relic), style, ref dice)))!;

    /// <summary>In a fight they wake their figurehead as soon as it is any use.</summary>
    /// <param name="holds">Whether they are tied to their prey, or on its deck.</param>
    private void WakeTheirs(Raider raider, Vector3 at, bool holds)
    {
        var ship = raider.Ship;
        if (FigureOf(ship) is not { Kind: { Item.Part: { Wakes: true } part } kind } || RestOf(kind.Find) > 0f || Random.Shared.Next(4) != 0)
            return;
        var on = Under(ship);
        Vector3 to = on.ToLocal(at);
        float far = to.Length();
        bool ahead = to.Z < 0f && MathF.Abs(to.X) < -to.Z * 0.3f && MathF.Abs(to.Y) < -to.Z * 0.3f, hit = ship.HitTick != 0 && CurrentTick - ship.HitTick < 3 * SimConfig.TickRate;
        if (part.Deed switch
        {
            ShipDeed.Breath => !holds && ahead && far < 60f, ShipDeed.Shout => !holds && far < part.Reach * 0.6f, ShipDeed.Thunder => !holds && far < part.Reach * 0.9f,
            ShipDeed.Ward or ShipDeed.Leap => hit, ShipDeed.Lunge => !holds && (raider.Flees || far > FiresAt), ShipDeed.Cloak => raider.Flees,
            ShipDeed.Mend => ship.Home.Pieces.Average(p => _pieceInfo[p.Id].Worn) > 0.12, _ => false,
        })
            Wake(ship, part, kind.Find, null);
    }

    // --- Wrecks ---------------------------------------------------------------------------------

    /// <summary>Puts what is left of a ship on some islands. One part of it is still good.</summary>
    private void SettleWreck(WorldIslands.Island island)
    {
        var dice = Dice.Secret(island.Secret, 21);
        if (_options.Data.Ships == null || _options.Data.Finds == null || _options.Data.Islands is not { } land || dice.Between(0f, 1f) >= land.Wrecks || SpotForWreck(island.Shape, ref dice) is not var (at, yaw))
            return;
        AddWreck(island, at, yaw, ref dice);
    }

    /// <summary>For checks: a wreck on this island, wherever there is room for one. Null if there is none.</summary>
    public Ship? AddWreck(ushort on)
    {
        var dice = new Dice((uint)Random.Shared.Next());
        return Islands?.All.GetValueOrDefault(on) is { } island && SpotForWreck(island.Shape, ref dice) is var (at, yaw) ? AddWreck(island, at, yaw, ref dice) : null;
    }

    private Ship AddWreck(WorldIslands.Island island, Vector3 at, float yaw, ref Dice dice)
    {
        var ship = Launch(PlanWreck(_options.Data, island.Shape.Far, Craftwork.Of(island.Frame.ShapeSeed, island.Shape.Far), ref dice), at, yaw, WreckOwner, island.Id);
        foreach (var piece in ship.Home.Pieces)
            if (!piece.Kind.Find.Made)
                _pieceInfo[piece.Id].Worn = dice.Between(0.45f, 0.85f);
        _collision.PlaceFrames(Frames, CurrentTick);
        return ship;
    }

    /// <summary>What is left of a small ship: some of its deck, one side, a mast without balloons, and one thing that somebody could still use.</summary>
    public static List<(PieceKind Kind, Place At)> PlanWreck(GameData data, bool far, Craftwork style, ref Dice dice)
    {
        var all = new List<(PieceKind Kind, Place At)>();
        void Add(string item, int x, int level, int z, int turn = 0)
        {
            if (data.PieceOf(data.Find(item)) is { } kind)
                all.Add((kind, new Place(x, level, z, turn)));
        }
        for (int z = -1; z <= 1; z++)
        {
            Add("keel", 0, 0, z);
            if (z < 1 || dice.Next(2) == 0)
                Add("wood_floor", 1, 0, z);
            if (dice.Next(3) > 0)
                Add(dice.Next(2) == 0 ? "wood_half_wall" : "wood_wall", 0, 0, z, 1);
            if (z < 1 && dice.Next(3) == 0)
                Add("wood_half_wall", 2, 0, z, 1);
        }
        Add("half_hull_2", 0, 0, -2);
        Add("wood_pillar", 1, 0, 1);
        var grade = far ? dice.Next(4) == 0 ? FindGrade.Wonder : FindGrade.Relic : dice.Next(5) == 0 ? FindGrade.Relic : FindGrade.Odd;
        var kinds = data.Pieces.Where(p => p.Item.Found).ToList();
        if (kinds.Count > 0)
        {
            var kind = Rolled(data, kinds[dice.Next(kinds.Count)], style, ref dice, grade);
            all.Add((kind, kind.Shape switch
            {
                PieceShape.Figurehead => new Place(0, 0, -2, 1), PieceShape.MastSail => new Place(1, 0, 1), PieceShape.Cannon => new Place(1, 0, -1, 3), PieceShape.Helm => new Place(0, 0, 0), _ => new Place(0, 0, 1),
            }));
        }
        return all;
    }

    /// <summary>An even place with nothing on it, large enough for a wreck, and which way that lies there.</summary>
    private static (Vector3 At, float Yaw)? SpotForWreck(IslandShape shape, ref Dice dice)
    {
        const float around = 7f;
        for (int tries = 0; tries < 120; tries++)
        {
            var at = dice.InDisc(shape.Radius * 0.8f);
            float yaw = dice.Between(0f, MathF.Tau), low = float.MaxValue, high = float.MinValue;
            if (!shape.Fertile(at, around) || shape.Covers(at, around) || shape.ByStream(at, around) || shape.Sites.Any(s => Vector2.Distance(at, new(s.At.X, s.At.Z)) < s.Radius + around)
                || shape.Hideout is var (camp, _) && Vector2.Distance(at, new(camp.X, camp.Z)) < 30f || shape.Chests.Any(c => Vector2.Distance(at, new(c.At.X, c.At.Z)) < around))
                continue;
            bool holds = true;
            (float sin, float cos) = MathF.SinCos(yaw);
            for (int x = -1; x <= 3 && holds; x++)
                for (int z = -4; z <= 3 && holds; z++)
                {
                    Vector2 off = new(x * 1.7f - 0.5f, z * 1.7f);
                    float ground = shape.GroundAt(at.X + off.X * cos + off.Y * sin, at.Y + off.Y * cos - off.X * sin);
                    holds = !float.IsNaN(ground);
                    (low, high) = (MathF.Min(low, ground), MathF.Max(high, ground));
                }
            if (holds && high - low < 1.6f)
                // Its keel has dug itself in, but nobody has to climb onto a hill to see the deck.
                return (new Vector3(at.X, MathF.Max(low + 0.5f, high + 0.12f), at.Y), yaw);
        }
        return null;
    }

    /// <summary>Beside the chest of a vault far out lies something too large for it, now and then.</summary>
    private void SettleHoard(WorldIslands.Island island)
    {
        const float often = 0.35f;
        var dice = Dice.Secret(island.Secret, 22);
        if (_options.Data.Finds == null || !island.Shape.Far || !island.Shape.HasVault || dice.Between(0f, 1f) >= often)
            return;
        var large = _options.Data.Pieces.Where(p => p.Item is { Found: true, Large: true }).ToList();
        if (large.Count == 0)
            return;
        var part = Rolled(_options.Data, large[dice.Next(large.Count)], Craftwork.Of(island.Frame.ShapeSeed, strange: true), ref dice).Item;
        var chest = island.Shape.VaultChest;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, chest.Yaw);
        Objects!.DropAboard(island.Id, new ObjectPose(chest.At + Vector3.Transform(new Vector3(1.7f, 0f, 0f), turn), turn), [new ItemStack(part.Index, 1, Find: part.Find)]);
    }
}
