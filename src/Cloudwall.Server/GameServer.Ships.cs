using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>A ship that people built, or that a check needs.</summary>
public sealed class Ship(ShipFrame frame, Building home, string owner)
{
    public ShipFrame Frame { get; } = frame;
    public ushort Id => Frame.Id;
    /// <summary>All of its pieces, along its own axes.</summary>
    public Building Home { get; } = home;
    public BuildingMap Hull => Frame.Hull!;
    /// <summary>When someone last damaged any of it, or 0.</summary>
    public uint HitTick { get; set; }
    /// <summary>The key of the player it belongs to.</summary>
    public string Owner { get; internal set; } = owner;
    /// <summary>The island it is tied to, 0 for the land, or -1 for nothing.</summary>
    public int Tied { get; set; } = -1;
    /// <summary>For how many seconds nobody has been aboard.</summary>
    public double Empty { get; set; }
    public ShipLimits Limits { get; set; } = new();
    /// <summary>What it is meant to do from a tick on. Without this it goes on as it is.</summary>
    public Func<uint, ShipWish>? Steered { get; set; }

    /// <summary>How hard it is driven, from 1 for full ahead to less than 0 for backwards. Stays as it is when nobody is at the helm.</summary>
    public float Throttle { get; internal set; }
    /// <summary>What everything aboard weighs, in grams.</summary>
    public long Cargo { get; internal set; }

    /// <summary>What whoever is at the helm does, whether there is anyone, and whether they have to let go before the throttle moves on.</summary>
    internal (int Rudder, int Faster, int Height) Steers;
    /// <summary>Which way it turns, also when nobody holds it.</summary>
    internal ShipWheel Wheel;
    internal bool Manned, Notched;
    /// <summary>Whether it is too heavy to stay up, and whether there is anything near that it could be tied to.</summary>
    internal bool Sinks, Shore;
    /// <summary>For checks: whether it hangs in the air by itself, tied to nothing.</summary>
    public bool Afloat { get => Tied < 0; set => Tied = value ? -1 : 0; }
    /// <summary>Whether it is tied up at a post in its owner's base. Then it is as private and as tough as that.</summary>
    public bool Moored { get; internal set; }
    internal bool LookedForPost;
    internal Func<uint, double>? Worn;
    /// <summary>Which ways it can't go, and until when it only comes to a stop.</summary>
    internal GameServer.Ways Blocked;
    internal uint StopsAt;
    /// <summary>Whether one that is <see cref="Steered"/> for a check keeps clear of things too.</summary>
    public bool Careful { get; set; }
    private SolidBox[] _columns = [];
    /// <summary>What it runs into things with, along its own axes.</summary>
    internal SolidBox[] Columns { get { Count(); return _columns; } }
    /// <summary>What its figurehead does right now, how strongly, and until when.</summary>
    internal ShipDeed Under;
    internal float Might;
    internal uint UnderUntil;
    /// <summary>Who woke it. They may have let go of the wheel since. Null if pirates did.</summary>
    internal ServerPlayer? WokenBy;
    /// <summary>Which way another figurehead shoves it, and until when.</summary>
    internal Vector3 Shoved;
    internal uint ShovedUntil;
    internal byte Burning;
    internal float Wind;
    /// <summary>What everyone was last told, and when they may hear more.</summary>
    internal ShipState Shown;
    internal uint NextTold;

    private int _counted = -1;
    private ShipShape _shape;
    private Piece? _helm;
    private Piece[] _engines = [];
    internal ShipShape Shape { get { Count(); return _shape; } }
    internal Piece? Helm { get { Count(); return _helm; } }
    internal IReadOnlyList<Piece> Engines { get { Count(); return _engines; } }

    /// <summary>Called when a piece was built, damaged or repaired, or is gone.</summary>
    internal void Changed() => _counted = -1;

    private void Count()
    {
        if (_counted == Home.Pieces.Count)
            return;
        _counted = Home.Pieces.Count;
        _shape = ShipShape.Of(Home, Worn);
        _columns = HullColumns.Of(Home);
        _helm = Home.Pieces.FirstOrDefault(p => p.Shape == PieceShape.Helm);
        _engines = [.. Home.Pieces.Where(p => p.Shape == PieceShape.Engine).OrderBy(p => p.Id)];
    }

    internal ShipWish Wish;
    /// <summary>What it would do by itself, before any rope pulls at it.</summary>
    internal ShipWish Alone;
    /// <summary>What it decided lately, and when.</summary>
    internal readonly List<(ShipLeg Leg, uint At)> Told = [];
}

/// <summary>Ships: where they go, and who hears of it.</summary>
public sealed partial class GameServer
{
    /// <summary>Someone hears of ships this near, and no longer of those further away than the other. Not of all, or that would give away where people are.</summary>
    private const float ShipSeen = 800f, ShipLost = 900f;
    /// <summary>Each stretch is sent this many ticks after it was decided, as any packet may get lost, and the last one for sure after a second.</summary>
    private static readonly uint[] TellAgain = [0, 2, 4];
    private const uint TellSurely = SimConfig.TickRate;
    /// <summary>Whoever just hears of a ship also learns what it did in this time, because other people are shown a little in the past.</summary>
    private const uint ShipPast = 2 * SimConfig.TickRate;

    private readonly SortedDictionary<ushort, Ship> _ships = [];
    private ushort _nextShip = ShipFrame.FirstId;
    public IReadOnlyDictionary<ushort, Ship> Ships => _ships;

    /// <summary>Puts a ship into the world, whatever anyone could build.</summary>
    /// <param name="on">The island it lies on, from which its place is then measured, or 0.</param>
    public Ship Launch(IEnumerable<(PieceKind Kind, Place At)> pieces, Vector3 at, float yaw, string owner, ushort on = 0)
    {
        // Whoever left aboard one that is gone must not wake up on another. They come back to where people start.
        var remembered = _book.All.Select(r => r.Value.State.Frame).ToHashSet();
        while (_nextShip < ShipFrame.FirstId || _ships.ContainsKey(_nextShip) || remembered.Contains(_nextShip))
            _nextShip = _nextShip == ushort.MaxValue ? ShipFrame.FirstId : (ushort)(_nextShip + 1);
        var ship = Open(_nextShip, _nextBuilding++, owner, at, yaw, on);
        // Not again at once, as news of the last one may still be on its way.
        _nextShip = _nextShip == ushort.MaxValue ? ShipFrame.FirstId : (ushort)(_nextShip + 1);
        foreach (var (kind, place) in pieces)
            AddTo(ship, kind, place);
        // It stays there until someone flies it.
        ship.Tied = on;
        return ship;
    }

    private Ship Open(ushort id, uint building, string owner, Vector3 at, float yaw, ushort parent = 0)
    {
        var hull = new BuildingMap(_options.Data.Hulls);
        var ship = new Ship(new ShipFrame(id) { Hull = hull }, hull.Open(building, ShipFrame.Corner, 0f), owner);
        ship.Frame.Add(new ShipLeg(CurrentTick, parent, at, yaw, default, 0f, default, 0f, 0));
        ship.Worn = piece => _pieceInfo.GetValueOrDefault(piece)?.Worn ?? 0.0;
        hull.Added += (_, _) => ship.Changed();
        hull.Removed += (_, _) => ship.Changed();
        _ships[id] = ship;
        Frames.SetShip(ship.Frame);
        return ship;
    }

    private Piece AddTo(Ship ship, PieceKind kind, Place place)
    {
        var piece = new Piece(_nextPiece++, kind, place);
        AddInfo(piece.Id, new PieceInfo(ship.Owner, Clock()) { Chest = InsideOf(kind), OnShip = true });
        ship.Hull.Add(ship.Home, piece);
        _herds.GetValueOrDefault(ship.Id)?.NewPlan();
        _unsavedPieces.Add(piece.Id);
        return piece;
    }

    // --- Building one ---------------------------------------------------------------------------

    private IEnumerable<(BuildingMap, Placed)> AllBuilt(Ship? but) => _ships.Values.Where(s => s != but).Select(s => (s.Hull, Under(s))).Prepend((Builds!, default));

    /// <summary>Begins a new ship on the ground with its first keel.</summary>
    /// <param name="yaw">Which way its bow points.</param>
    /// <param name="from">What it is made of, or null if they carry it.</param>
    private BuildProblem TryBegin(ServerPlayer p, PieceKind kind, Vector3 at, float yaw, Recipe? from = null)
    {
        // Not the height they say, which may differ a little.
        if (Shipyard.Lay(_terrain!.Map, at, yaw, out var problem) is not { } on || problem != BuildProblem.None)
            return BuildProblem.Uneven;
        // A little more than the client allows, because the player may have moved since.
        if (Vector3.Distance(on.Middle, Eyes(p)) > BuildingMap.Reach + 1f)
            return BuildProblem.TooFar;
        if (MayChange(p, on.Middle, out _) is not BuildProblem.None and var not)
            return not;
        if (_options.Data.Ships is not { } rules || _ships.Values.Count(s => !IsNobodys(s)) >= rules.OnServer || _ships.Values.Count(s => s.Owner == p.Key) >= rules.Each)
            return BuildProblem.TooManyShips;
        var hull = Shipyard.Empty(_options.Data.Hulls);
        if (Shipyard.Check(hull, on, kind, default, _terrain.Map) is not BuildProblem.None and var wrong)
            return wrong;
        var boxes = Shipyard.BoxesOf(hull, on, kind.Shape, default);
        if (Shipyard.Meets(kind.Shape, boxes, AllBuilt(null)))
            return BuildProblem.Taken;
        if (!HasRoom(kind.Shape, boxes, on.Middle, out var lifted))
            return BuildProblem.Blocked;
        Launch([(kind, default)], on.Middle, on.Yaw, p.Key);
        Finished(p, on.Middle, lifted, kind, from);
        foreach (var other in _byPeer.Values)
            ShowShips(other);
        return BuildProblem.None;
    }

    /// <summary>Adds to a ship what someone carries, or makes out of what is in their pack.</summary>
    private BuildProblem TryPlace(ServerPlayer p, Ship ship, PieceKind kind, Place place, Recipe? from = null)
    {
        var on = Under(ship);
        Vector3 middle = on.ToWorld(ship.Home.MiddleOf(kind.Shape, place));
        if (Vector3.Distance(middle, Eyes(p)) > BuildingMap.ShipReach + 1f)
            return BuildProblem.TooFar;
        if (!Allowed(p, ship.Owner))
            return BuildProblem.Private;
        // Nobody can grow a ship into the base of someone else, or into the place where people arrive. High up it is in nobody's way.
        var may = _terrain!.Map.HeightAt(middle.X, middle.Z) < middle.Y - HighestRoof ? BuildProblem.None : MayChange(p, middle, out _);
        if (may is BuildProblem.Claimed or BuildProblem.NearStart)
            return may;
        if (Shipyard.Check(ship.Home, on, kind, place, _terrain!.Map) is not BuildProblem.None and var wrong)
            return wrong;
        var boxes = Shipyard.BoxesOf(ship.Home, on, kind.Shape, place);
        if (Shipyard.Meets(kind.Shape, boxes, AllBuilt(ship)))
            return BuildProblem.Taken;
        if (!HasRoom(kind.Shape, boxes, middle, out var lifted))
            return BuildProblem.Blocked;
        var piece = AddTo(ship, kind, place);
        Finished(p, middle, lifted, kind, from);
        _writer.Begin(MessageType.PieceBuilt).VarUInt(ship.Home.Id);
        piece.Write(_writer);
        SendToViewers(ship.Home);
        return BuildProblem.None;
    }

    /// <summary>Makes the ground treat ships that lie on it like houses: nothing grows into them, and nobody can bury them.</summary>
    private void ProtectShips(TerrainMap ground)
    {
        const float around = 1f, above = 3.5f;
        var built = ground.BuiltAbove;
        ground.BuiltAbove = (x, z) => built?.Invoke(x, z) == true || ShipAbove(x, z);

        bool ShipAbove(int x, int z)
        {
            foreach (var ship in _ships.Values)
            {
                var on = Under(ship);
                var (least, most) = ship.Frame.Box;
                Vector3 at = on.ToLocal(new Vector3(x, on.Middle.Y, z));
                if (at.X < least.X - around || at.X > most.X + around || at.Z < least.Z - around || at.Z > most.Z + around)
                    continue;
                float height = ground.HeightAt(x, z) - on.Middle.Y;
                foreach (var column in ship.Columns)
                    if (MathF.Abs(at.X - column.Center.X) < column.Size.X / 2f + around && MathF.Abs(at.Z - column.Center.Z) < column.Size.Z / 2f + around
                        && column.Center.Y - column.Size.Y / 2f - height < above && column.Center.Y + column.Size.Y / 2f > height)
                        return true;
            }
            return false;
        }
    }

    private void Finished(ServerPlayer p, Vector3 middle, List<ServerPlayer> lifted, PieceKind kind, Recipe? from)
    {
        _collision.PlaceFrames(Frames, CurrentTick);
        StepUp(lifted, middle.Y);
        Pay(p, kind, from);
        // Nothing grows through the deck of a ship on the ground.
        if (_terrain!.Map.HeightAt(middle.X, middle.Z) > middle.Y - PieceForm.Grid)
            ClearPlantsAround(middle);
    }

    /// <summary>Puts something large down on the deck, where someone lets go of it.</summary>
    private uint SetDownAboard(ServerPlayer p, Ship ship, ObjectForm form, ItemStack[] contents)
    {
        if (form.Kind == ObjectKind.Drop || DeckUnder(ship, p.World) is not { } deck)
        {
            LetFall(ship.Id, p.World, contents);
            return 0;
        }
        var pose = new ObjectPose(deck + new Vector3(0f, form.Radius, 0f), Quaternion.CreateFromYawPitchRoll(FacingOf(p), MathF.PI / 2f, 0f));
        return Objects!.AddAboard(ship.Id, Under(ship).ToLocal(pose), form, contents);
    }

    // --- Saving ---------------------------------------------------------------------------------

    /// <summary>The ships as they were last saved. While all of them lie still, there is nothing to save.</summary>
    private List<(ushort Id, int Tied, Vector3 At, float Yaw)> _savedShips = [];

    /// <summary>Where a ship is, measured from what it is tied to.</summary>
    private (ushort, int, Vector3, float) Mooring(Ship ship)
    {
        var at = ship.Frame.PlacedAt(CurrentTick, Frames);
        return (ship.Id, ship.Tied, ship.Tied > 0 ? at.Middle - Frames.At((ushort)ship.Tied, CurrentTick).Middle : at.Middle, at.Yaw);
    }

    private bool ShipsMoved() => !_ships.Values.Select(Mooring).SequenceEqual(_savedShips);

    private void SaveShips(WorldChanges changes)
    {
        if (_ships.Count == 0 && _savedShips.Count == 0)
            return;
        _savedShips = [.. _ships.Values.Select(Mooring)];
        changes.Ships = [.. _ships.Values.Select(s => (Ship: s, At: s.Frame.PlacedAt(CurrentTick, Frames)))
            .Select(s => new SavedShip(s.Ship.Id, s.Ship.Home.Id, s.Ship.Owner, s.At.Middle, s.At.Yaw, s.Ship.Tied, s.Ship.Empty))];
    }

    /// <summary>Call once the islands are there, and before anything that may be aboard.</summary>
    private void LoadShips(WorldChanges? saved)
    {
        if (saved?.Ships is not { } ships)
            return;
        var pieces = saved.Pieces.ToLookup(p => p.Building);
        foreach (var s in ships)
        {
            // What it was tied to may have left just before the server stopped.
            int tied = s.Tied > 0 && !Frames.Has((ushort)s.Tied) ? -1 : s.Tied;
            ushort parent = (ushort)Math.Max(tied, 0);
            var ship = Open(s.Id, s.Building, s.Owner, s.At - Frames.At(parent, CurrentTick).Middle, s.Yaw, parent);
            (ship.Tied, ship.Empty) = (tied, s.Empty);
            _nextBuilding = Math.Max(_nextBuilding, s.Building + 1);
            foreach (var piece in pieces[s.Building])
                LoadPiece(ship.Hull, piece, onShip: true);
            DropWeak(ship.Hull, ship);
            if (ship.Home.Pieces.Count > 0)
                continue;
            _ships.Remove(s.Id);
            Frames.RemoveShip(s.Id);
        }
        _savedShips = [.. ships.Select(s => (s.Id, s.Tied, s.At, s.Yaw))];
        // Whoever lies aboard needs a deck.
        _collision.PlaceFrames(Frames, CurrentTick);
    }

    // --- When parts of one are gone -------------------------------------------------------------

    /// <summary>Drops things. From a ship they fall on its deck, and what there is no deck under comes to lie on what is left of it.</summary>
    /// <param name="at">Where in the world they are.</param>
    /// <returns>The object they are in now.</returns>
    private uint LetFall(ushort ship, Vector3 at, ItemStack[] contents)
    {
        if (_ships.TryGetValue(ship, out var its) && DeckUnder(its, at) is { } deck)
            return Objects!.ThrowAboard(ship, Under(its).ToLocal(deck + new Vector3(0f, Math.Clamp(at.Y - deck.Y, 0.3f, 3f), 0f)), contents, new Vector3(Random.Shared.NextSingle() - 0.5f, 0.6f, Random.Shared.NextSingle() - 0.5f));
        return Objects!.Drop(at, contents, default);
    }

    /// <summary>The place on deck below a spot, or else the nearest floor. Null if there is none at all.</summary>
    private Vector3? DeckUnder(Ship ship, Vector3 at)
    {
        if (_collision.Ray(at + new Vector3(0f, 0.1f, 0f), at - new Vector3(0f, PieceForm.Grid * Place.MaxLevel, 0f), out var ground, out ushort found) && found == ship.Id)
            return ground;
        var on = Under(ship);
        Vector3 local = on.ToLocal(at);
        return ship.Home.Pieces.Where(p => p.Shape is PieceShape.Keel or PieceShape.Floor).Select(p => ship.Home.MiddleOf(p)).OrderBy(m => Vector3.DistanceSquared(m, local))
            .Select(m => (Vector3?)on.ToWorld(m)).FirstOrDefault();
    }

    /// <summary>Whoever and whatever lay on parts that are gone needs another place. Call once those are no longer solid.</summary>
    private void PiecesAreGone(Ship ship, List<Piece> all)
    {
        if (ship.Home.Pieces.Count == 0)
        {
            LoseShip(ship, null);
            return;
        }
        if (_herds.TryGetValue(ship.Id, out var crew))
        {
            crew.NewPlan();
            crew.DropOff(CurrentTick);
        }
        var on = Under(ship);
        var middles = all.Select(p => on.ToWorld(ship.Home.MiddleOf(p))).ToList();
        foreach (var middle in middles)
            Unsettle(middle, 3f);
        foreach (uint id in Objects?.Aboard(ship.Id) ?? [])
        {
            var pose = Objects!.PoseOf(id)!.Value;
            bool dropped = Objects.FormOf(id)!.Value.Kind == ObjectKind.Drop;
            if (!middles.Exists(m => Vector3.Distance(m, pose.Position) < PieceForm.Grid * 1.5f) || DeckUnder(ship, pose.Position + new Vector3(0f, 0.2f, 0f)) is not { } deck)
                continue;
            // Still above a deck, so it falls onto that by itself.
            if (dropped && new Vector2(deck.X - pose.Position.X, deck.Z - pose.Position.Z).Length() < 0.05f)
                Objects.Loosen(id);
            else if (Vector3.Distance(deck, pose.Position) > 0.3f)
                Objects.Move(id, ship.Id, on.ToLocal(pose with { Position = deck + new Vector3(0f, dropped ? Objects.LumpOf(id).Size.Y / 2f : 0f, 0f) }));
        }
    }

    /// <summary>A ship is no more.</summary>
    /// <param name="cause">What everyone aboard dies of, and then everything on it is lost too. If null, someone only took it apart.</param>
    private void LoseShip(Ship ship, DeathCause? cause)
    {
        var aboard = People.Where(p => p.State.Frame == ship.Id).ToList();
        List<Steed> flown = [];
        if (cause is { } how)
        {
            foreach (var p in aboard)
                Die(p, how);
            // Tame animals only sit there, and fly off in time. So do those that somebody sat on until now.
            flown = TakeOff(ship.Id);
            Objects?.LoseAboard(ship.Id);
            foreach (var piece in ship.Home.Pieces)
                ForgetPiece(piece.Id);
        }
        else
        {
            var on = Under(ship);
            foreach (var p in aboard)
            {
                p.State.Velocity = on.Out(p.State.Velocity) + on.VelocityAt(p.World);
                PutOn(p, 0, p.World, FacingOf(p));
                if (p.Asleep)
                    _unsettled[p.Id] = new Falling(CurrentTick + 1);
            }
            foreach (uint id in Objects?.Aboard(ship.Id) ?? [])
                Objects!.Move(id, 0, Objects.PoseOf(id)!.Value);
        }
        _ships.Remove(ship.Id);
        ForgetPirates(ship, beaten: cause != DeathCause.Lost);
        Frames.RemoveShip(ship.Id);
        _collision.PlaceFrames(Frames, CurrentTick);
        flown.ForEach(GoElsewhere);
        foreach (var p in _byPeer.Values)
            ShowShips(p);
    }

    /// <summary>For checks: puts something into a chest or an engine.</summary>
    public void Fill(uint piece, ItemStack stack)
    {
        _pieceInfo[piece].Chest!.Add(stack);
        _unsavedPieces.Add(piece);
    }

    /// <summary>For tests: what is in a chest or an engine.</summary>
    internal IReadOnlyList<ItemStack> InsideOf(uint piece) => _pieceInfo.TryGetValue(piece, out var info) && info.Chest is { } chest ? [.. chest.Slots] : [];

    /// <summary>For tests: a ship is lost with everything aboard.</summary>
    internal void Lose(Ship ship) => LoseShip(ship, DeathCause.Void);

    /// <summary>For tests: a piece breaks, and whatever it held up falls.</summary>
    internal void BreakPiece(uint id)
    {
        if (FindPiece(id) is var (_, building, piece, _))
            Crumble(building, piece);
    }

    /// <summary>For tests: strikes a piece this hard.</summary>
    internal void StrikePiece(uint id, float damage)
    {
        if (FindPiece(id) is var (_, building, piece, _))
            Damage(building, piece, damage, _options.Data.Raiding!);
    }

    // --- Where they go --------------------------------------------------------------------------

    private void UpdateShips()
    {
        if (_ships.Count == 0)
            return;
        uint head = CurrentTick + ShipHelm.Lead;
        UpdateRopes();
        foreach (var ship in _ships.Values)
        {
            ship.Told.RemoveAll(t => CurrentTick - t.At > TellSurely);
            // The ground pushes it up, see PushShips.
            if (_pushed.Contains(ship.Id))
            {
                ship.Wish = default;
                continue;
            }
            bool changed = false;
            var wish = ship.Steered != null ? ship.Steered(head) : _options.Data.Ships != null ? Fly(ship, out changed) : null;
            changed |= ship.Steered != null && wish != ship.Wish;
            var goes = ship.Alone = wish ?? default;
            if (wish != null && ship.Tied < 0)
                Tow(ship, ref goes, head);
            if (wish != null && ship.Tied < 0 && _terrain != null && (ship.Steered == null || ship.Careful) && KeepClear(ship, ref goes, ref changed, head) is { } stop)
            {
                Decide(ship, stop, CurrentTick);
                ship.Wish = goes;
                continue;
            }
            ship.Wish = goes;
            if (wish == null || head < ship.StopsAt || ShipHelm.Next(ship.Frame.Last, head, goes, changed, ship.Limits, Frames) is not { } leg)
                continue;
            Decide(ship, leg, CurrentTick);
        }
        LoseShips();
        foreach (var p in _byPeer.Values)
            TellShips(p);
        if (_options.Data.Ships != null)
            TellStates();
    }

    private void TellShips(ServerPlayer p)
    {
        Tell(Delivery.Unreliable, static (ship, told, now) => Array.IndexOf(TellAgain, now - told.At) >= 0);
        Tell(Delivery.Reliable, static (ship, told, now) => now - told.At == TellSurely && told.Leg == ship.Frame.Last);

        void Tell(Delivery how, Func<Ship, (ShipLeg Leg, uint At), uint, bool> due)
        {
            const int each = sizeof(ushort) + ShipLeg.Bytes;
            bool any = false;
            foreach (ushort id in p.Ships)
                foreach (var told in _ships.TryGetValue(id, out var ship) ? ship.Told : [])
                {
                    if (!due(ship!, told, CurrentTick))
                        continue;
                    if (any && _writer.Length + each > SimConfig.MaxDatagram)
                    {
                        Send(p.Peer, how);
                        any = false;
                    }
                    if (!any)
                        _writer.Begin(MessageType.ShipLegs);
                    any = true;
                    _writer.UInt16(id);
                    told.Leg.Write(_writer);
                }
            if (any)
                Send(p.Peer, how);
        }
    }

    /// <summary>Tells someone of ships that came near, and that others are far away. Always before they could step on one.</summary>
    private void ShowShips(ServerPlayer p)
    {
        foreach (ushort id in p.Ships.Where(id => !_ships.ContainsKey(id)).ToList())
            Forget(id);
        foreach (var ship in _ships.Values)
        {
            float far = Vector3.Distance(p.World, ship.Frame.PlacedAt(CurrentTick, Frames).Middle);
            if (far > ShipLost && p.Ships.Contains(ship.Id))
                Forget(ship.Id);
            else if (far <= ShipSeen && p.Ships.Add(ship.Id))
            {
                WriteShip(ship, p);
                Send(p.Peer, Delivery.Reliable);
                WriteState(ship);
                Send(p.Peer, Delivery.Reliable);
                foreach (var rope in _ropes.Values.Concat(_bolts).Where(r => r.From == ship && !r.Cut || r.To == ship))
                {
                    WriteRope(rope.Shown);
                    Send(p.Peer, Delivery.Reliable);
                }
            }
        }

        void Forget(ushort id)
        {
            p.Ships.Remove(id);
            _writer.Begin(MessageType.ShipLeave).UInt16(id);
            Send(p.Peer, Delivery.Reliable);
        }
    }

    private void WriteShip(Ship ship, ServerPlayer p)
    {
        _writer.Begin(MessageType.ShipEnter).UInt16(ship.Id);
        _writer.VarUInt(ship.Home.Id);
        _writer.Bool(Allowed(p, ship.Owner));
        _writer.Bool(IsPirate(ship));
        uint since = CurrentTick > ShipPast ? CurrentTick - ShipPast : 0;
        var legs = ship.Frame.Legs;
        int first = legs.Count - 1;
        while (first > 0 && legs[first].Start > since)
            first--;
        _writer.Byte((byte)(legs.Count - first));
        for (int i = first; i < legs.Count; i++)
            legs[i].Write(_writer);
        _writer.VarUInt((uint)ship.Home.Pieces.Count);
        foreach (var piece in ship.Home.Pieces)
            piece.Write(_writer);
    }

    /// <summary>The highest deck of a ship over or under this spot of the map, if there is one.</summary>
    private (ushort Ship, Vector3 At)? DeckAt(float x, float z)
    {
        foreach (var ship in _ships.Values)
        {
            var at = ship.Frame.PlacedAt(CurrentTick, Frames);
            var (least, most) = ship.Frame.Box;
            Vector3 top = new(x, at.Middle.Y + most.Y + 0.5f, z), local = at.ToLocal(top);
            if (local.X > least.X && local.X < most.X && local.Z > least.Z && local.Z < most.Z
                && _collision.Reaches(ship.Id, top, new Vector3(0f, least.Y - most.Y - 1f, 0f)) is { } down)
                return (ship.Id, top - new Vector3(0f, down, 0f));
        }
        return null;
    }
}
