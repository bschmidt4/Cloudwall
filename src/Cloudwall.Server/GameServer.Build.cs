using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Building: placing and taking down pieces, who may do so, doors, chests and telling everyone nearby.</summary>
public sealed partial class GameServer
{
    private const float BuildingEnter = 180f, BuildingLeave = 220f;
    /// <summary>Joining beside a large base spreads the news over a few moments.</summary>
    private const int MaxPiecesAtOnce = 1500, PiecesPerMessage = 400;
    private const int MaxPieces = 60_000;
    private const float UseReach = 4f;

    /// <summary>What only the server knows about a piece.</summary>
    private sealed class PieceInfo(string owner, long placed)
    {
        /// <summary>The key of the player it belongs to.</summary>
        public readonly string Owner = owner;
        /// <summary>When it was built, in seconds since 1970.</summary>
        public readonly long Placed = placed;
        public Pack? Chest;
        /// <summary>From when on it wears, in seconds that this server has been running.</summary>
        public long Since;
        /// <summary>From 0 when new to 1 when it crumbles, and the same as it was last saved.</summary>
        public double Worn, SavedWorn;
        /// <summary>For a bed, the key of whoever wakes up there.</summary>
        public string Sleeper = "";
        /// <summary>When someone last damaged it, or 0.</summary>
        public uint HitTick;
        public bool OnShip { get; init; }
        /// <summary>For an engine, for how many more seconds what it was last given burns.</summary>
        public double Burns;
    }

    private readonly Dictionary<uint, PieceInfo> _pieceInfo = [];
    /// <summary>What nothing holds up any more since the rules changed, until it can be dropped.</summary>
    private List<Fallen> _fallenOnLoad = [];
    /// <param name="At">Where in the world it was.</param>
    /// <param name="Ship">The ship it was a part of, or 0.</param>
    private readonly record struct Fallen(Vector3 At, PieceKind Kind, PieceInfo Info, ushort Ship = 0);

    /// <summary>A built piece, wherever it is.</summary>
    /// <param name="Map">Everything it could hold up, or be held up by.</param>
    /// <param name="Ship">The ship it is a part of, or null.</param>
    private readonly record struct Built(BuildingMap Map, Building Building, Piece Piece, Ship? Ship);

    private Built? FindPiece(uint id)
    {
        if (Builds?.Find(id) is var (house, wall))
            return new Built(Builds, house, wall, null);
        foreach (var ship in _ships.Values)
            if (ship.Hull.Find(id) is var (building, piece))
                return new Built(ship.Hull, building, piece, ship);
        return null;
    }

    private Ship? ShipOf(Building building) => _ships.Values.FirstOrDefault(s => s.Home == building);
    /// <summary>Where the grid of a building is in the world.</summary>
    private Placed Under(Ship? ship) => ship == null ? default : Frames.At(ship.Id, CurrentTick);

    /// <summary>What fell from a building, and where.</summary>
    private IEnumerable<Fallen> FallenFrom(Building building, IEnumerable<Piece> pieces)
    {
        var ship = ShipOf(building);
        var on = Under(ship);
        return pieces.Select(f => new Fallen(on.ToWorld(building.MiddleOf(f)), f.Kind, _pieceInfo[f.Id], ship?.Id ?? 0));
    }

    /// <summary>How many pieces fell when this world was opened, because the rules are stricter than when they were built.</summary>
    public int FellOnLoad { get; private set; }
    private readonly HashSet<uint> _unsavedPieces = [], _unsavedBuildings = [];
    private readonly List<uint> _gonePieces = [], _goneBuildings = [];
    private uint _nextPiece = 1, _nextBuilding = 1;

    /// <summary>Everything built, or null on worlds without land.</summary>
    public BuildingMap? Builds { get; }

    /// <summary>Seconds since 1970. Tests replace it.</summary>
    public Func<long> Clock { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private BuildingMap LoadBuildings(WorldChanges? saved)
    {
        var map = new BuildingMap(_options.Data.Building);
        foreach (var b in saved?.Buildings ?? [])
        {
            map.Open(b.Id, b.Origin, b.Yaw);
            _nextBuilding = Math.Max(_nextBuilding, b.Id + 1);
        }
        var ofShips = PiecesOfShips(saved);
        foreach (var s in saved?.Pieces ?? [])
            if (!ofShips.Contains(s.Building))
                LoadPiece(map, s, onShip: false);
        DropWeak(map, null);
        return map;
    }

    /// <summary>Which saved buildings are ships.</summary>
    private static HashSet<uint> PiecesOfShips(WorldChanges? saved) => [.. saved?.Ships?.Select(s => s.Building) ?? []];

    /// <summary>What a piece is saved as: the id of its item, and for a find what makes it different.</summary>
    private static string SavedAs(PieceKind kind) => kind.Find.Made ? $"{kind.Item.Id}#{kind.Find.ToText()}" : kind.Item.Id;

    private PieceKind? SavedKind(string text)
    {
        string[] parts = text.Split('#');
        if (_options.Data.Find(parts[0]) is not { } item)
            return null;
        try
        {
            return _options.Data.PieceOf(new ItemStack(item.Index, 1, Find: parts.Length > 1 ? Find.Parse(parts[1]) : default));
        }
        catch (FormatException)
        {
            throw new InvalidDataException($"A built {item.Name} in this world is damaged.");
        }
    }

    private void LoadPiece(BuildingMap map, SavedPiece s, bool onShip)
    {
        var kind = SavedKind(s.Item)
            ?? throw new InvalidDataException($"This world contains a built \"{s.Item}\", which is not in pieces.json. Put it back to open this world.");
        if (!map.Buildings.TryGetValue(s.Building, out var building) || !s.At.InRange
            || !map.Add(building, new Piece(s.Id, kind, s.At) { Open = s.Open, Shallow = s.Shallow }))
            throw new InvalidDataException($"Saved piece {s.Id} is damaged.");
        var info = new PieceInfo(s.Owner, s.Placed) { Worn = s.Worn, SavedWorn = s.Worn, Sleeper = s.Sleeper, OnShip = onShip, Burns = s.Burns };
        if (s.Sleeper != "")
            _beds[s.Sleeper] = s.Id;
        AddInfo(s.Id, info);
        info.Chest = InsideOf(kind, s.Chest.Select(c => c.Slot + 1).DefaultIfEmpty().Max());
        if (info.Chest != null)
            foreach (var stack in s.Chest)
                info.Chest.Restore(stack.Slot, stack.ToStack(_options.Data));
        _nextPiece = Math.Max(_nextPiece, s.Id + 1);
    }

    /// <summary>Takes away what nothing holds up. Only once everything is there, because pieces can be held up by ones that were built later.</summary>
    private void DropWeak(BuildingMap map, Ship? ship)
    {
        var on = Under(ship);
        foreach (var (building, weak) in map.Buildings.Values.SelectMany(b => b.Pieces.Where(p => p.Strength <= 0).Select(p => (b, p))).ToList())
        {
            if (map.Find(weak.Id) == null)
                continue;
            foreach (var gone in map.Remove(weak.Id).Prepend(weak))
            {
                _fallenOnLoad.Add(new Fallen(on.ToWorld(building.MiddleOf(gone)), gone.Kind, _pieceInfo[gone.Id], ship?.Id ?? 0));
                ForgetPiece(gone.Id);
            }
            if (building.Pieces.Count == 0 && ship == null)
                _goneBuildings.Add(building.Id);
        }
        FellOnLoad = _fallenOnLoad.Count;
    }

    private void ForgetPiece(uint id)
    {
        if (_pieceInfo.Remove(id, out var info))
        {
            if (!info.OnShip && --_owned[info.Owner] == 0)
                _owned.Remove(info.Owner);
            ForgetBed(info);
        }
        _unsavedPieces.Remove(id);
        _gonePieces.Add(id);
    }

    /// <summary>Call once there is a place for loose things.</summary>
    private void DropFallenOnLoad()
    {
        if (Objects == null || _fallenOnLoad.Count == 0)
            return;
        var small = new Dictionary<ItemKind, int>();
        Drop(_fallenOnLoad, small);
        DropMaterials(small, _fallenOnLoad[0].At, _fallenOnLoad[0].Ship);
        _fallenOnLoad = [];
    }

    /// <summary>Turns pieces that fell into things on the ground, and adds the materials of older ones to the rest.</summary>
    private void Drop(IEnumerable<Fallen> fallen, Dictionary<ItemKind, int> small)
    {
        foreach (var (at, kind, info, ship) in fallen)
        {
            if (info.Chest is { Empty: false } chest)
                LetFall(ship, at, chest.Clear());
            // What was found never breaks, and nobody could make another.
            if (kind.Find.Made)
                LetFall(ship, at, [new ItemStack(kind.Item.Index, 1, Find: kind.Find)]);
            // Nothing is lost if there is no room for more things, but it comes in one pile.
            else if (IsFresh(info) && RoomFor(small.Count + 8))
                LetFall(ship, at, [new ItemStack(kind.Item.Index, 1)]);
            else
                AddHalf(small, kind, info);
        }
    }

    private void DropMaterials(Dictionary<ItemKind, int> small, Vector3 at, ushort ship = 0)
    {
        foreach (var (kind, count) in small)
            for (int left = count; left > 0; left -= GameData.MaxStack)
                LetFall(ship, at, [new ItemStack(kind.Index, (ushort)Math.Min(left, GameData.MaxStack))]);
    }

    /// <summary>How many kinds of fuel fit into an engine.</summary>
    private const int EngineSlots = 4;

    /// <summary>What a piece can hold, or null if nothing.</summary>
    /// <param name="atLeast">How many slots it needs for what is in it already.</param>
    private Pack? InsideOf(PieceKind kind, int atLeast = 0) => kind.Shape switch
    {
        PieceShape.Chest => NewChest(atLeast),
        PieceShape.Engine => new Pack(_options.Data, Math.Max(atLeast, EngineSlots), chest: true),
        _ => null,
    };

    private Pack NewChest(int atLeast = 0) => new(_options.Data, Math.Max(atLeast, _options.Data.Building.ChestSlots), chest: true);

    private void SaveBuildings(WorldChanges changes)
    {
        foreach (uint id in _unsavedBuildings)
            if (Builds?.Buildings.TryGetValue(id, out var b) == true)
                changes.Buildings.Add(new SavedBuilding(id, b.Origin, b.Yaw));
        foreach (uint id in _unsavedPieces)
            if (FindPiece(id) is var (_, building, piece, _) && _pieceInfo[id] is var info)
            {
                info.SavedWorn = info.Worn;
                changes.Pieces.Add(new SavedPiece(id, building.Id, SavedAs(piece.Kind), piece.At, piece.Open, piece.Shallow, info.Owner, info.Placed,
                    info.Chest == null ? [] : SavedStack.From(info.Chest.Slots, _options.Data), info.Worn, info.Sleeper, info.Burns));
            }
        changes.GonePieces.AddRange(_gonePieces);
        changes.GoneBuildings.AddRange(_goneBuildings);
        _unsavedBuildings.Clear();
        _unsavedPieces.Clear();
        _gonePieces.Clear();
        _goneBuildings.Clear();
    }

    // --- Who may do what ------------------------------------------------------------------------

    private static Vector3 Eyes(ServerPlayer p) => p.World + new Vector3(0f, Drinking.EyeHeight, 0f);

    /// <summary>Whether no built wall is between someone and a point.</summary>
    private bool Sees(ServerPlayer p, Vector3 at) => !_collision.WallBetween(Eyes(p), at);

    private bool Allowed(ServerPlayer p, string owner) => Allowed(p.Key, owner);

    /// <summary>
    /// Whether someone may open a door, look into a chest or take a helm. On ships anyone may, or nobody could ever rob or take one, but not on one
    /// that is moored in a base.
    /// </summary>
    private bool MayUse(ServerPlayer p, uint piece) => _pieceInfo[piece] is var info && (Allowed(p, info.Owner) || info.OnShip && FindPiece(piece)?.Ship is { Moored: false });

    /// <summary>How far someone's eyes are from a built piece, on a ship too.</summary>
    private float AwayFrom(ServerPlayer p, Building building, Piece piece)
    {
        Vector3 eyes = Under(ShipOf(building)).ToLocal(Eyes(p));
        return building.BoxesOf(piece).Min(b => b.DistanceTo(eyes));
    }

    /// <summary>How far from ground that is being raised nobody can change any, as cellars need some around them.</summary>
    private const float Risky = 6f;

    /// <summary>Whether someone may build or dig here. If so, says whose claim it is, or null if it is nobody's yet.</summary>
    /// <param name="ground">For digging, where a base far above or below counts too.</param>
    private BuildProblem MayChange(ServerPlayer p, Vector3 at, out string? owner, bool ground = false)
    {
        owner = null;
        if (_terrain == null || Builds == null)
            return BuildProblem.None;
        int reach = _options.Data.Building.ClaimReach;
        float nearest = float.MaxValue;
        foreach (var (_, piece, distance) in Builds.PiecesNear(at, reach, ground))
        {
            string whose = _pieceInfo[piece.Id].Owner;
            if (!Allowed(p, whose))
                return BuildProblem.Claimed;
            if (distance < nearest)
                (owner, nearest) = (whose, distance);
        }
        // A cellar belongs to whoever dug it, or strangers could shut them in.
        foreach (var cellar in _terrain.Map.Cellars)
        {
            if (cellar.DistanceTo(at.X, at.Z) is var distance && distance > reach || _terrain.OwnerOf(cellar.Id) is not { } whose)
                continue;
            if (!Allowed(p, whose))
                return BuildProblem.Claimed;
            if (distance < nearest)
                (owner, nearest) = (whose, distance);
        }
        // Last, because what stands in a claim is private even here.
        int clear = _options.BuildAnywhere ? 0 : _options.Data.Building.StartClear;
        foreach (var start in _terrain.Map.Land.Starts)
            if (new Vector2(start.X - at.X, start.Z - at.Z).LengthSquared() < clear * clear)
                return BuildProblem.NearStart;
        if (_options.Data.Tunnels is { } tunnels && _terrain.Map.NearCave(at.X, at.Z, tunnels.CaveClear))
            return BuildProblem.NearCave;
        // It is put back in every step to how it was, and risen by some more.
        if (_raisings.Exists(r => !r.Land.Touched.Empty && r.Land.Touched is var all && at.X > all.MinX - Risky && at.X < all.MaxX + Risky && at.Z > all.MinZ - Risky && at.Z < all.MaxZ + Risky))
            return BuildProblem.Moves;
        return BuildProblem.None;
    }

    private void Refuse(ServerPlayer p, BuildProblem problem)
    {
        _writer.Begin(MessageType.Refused).Byte((byte)problem);
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Placing --------------------------------------------------------------------------------

    private bool OnPlace(ServerPlayer p, ref PacketReader r)
    {
        uint into = r.VarUInt();
        int how = r.Byte(), turn = how & 3 | how >> 4 << 2;
        var place = Place.Read(ref r, turn);
        var origin = into == 0 ? r.Vector3() : default;
        float yaw = into == 0 ? r.Single() : 0f;
        // Made of what is in the pack, instead of carried here
        int made = (how & 4) != 0 ? r.Byte() : -1;
        if (!r.Complete || how > 63 || made >= _options.Data.Pieces.Count || !place.InRange || !(origin.Length() < 1e6f) || !(MathF.Abs(yaw) < 10f))
            return false;
        if (made >= 0)
        {
            if (Builds != null && _terrain != null && MayHaul(p) && TryMake(p, _options.Data.Pieces[made], into, place, origin, yaw) is not BuildProblem.None and var not)
                Refuse(p, not);
            return true;
        }
        // Something small goes from the hand straight to where it belongs.
        bool small = (how & 8) != 0;
        if (Builds == null || _terrain == null || _options.Data.PieceOf(small ? p.Pack.Slots[p.Hand] : p.Shoulder) is not { } kind || small && kind.Item.Large || small && p.State is not { Burden: Burden.None, Swimming: false, Climbing: false } || !MayHaul(p))
            return true;
        var ship = into == 0 ? null : _ships.Values.FirstOrDefault(s => s.Home.Id == into);
        if (ship != null || into == 0 && kind.Shape == PieceShape.Keel)
        {
            if ((ship != null ? TryPlace(p, ship, kind, place) : TryBegin(p, kind, origin, yaw)) is not BuildProblem.None and var wrong)
                Refuse(p, wrong);
            return true;
        }
        if (kind.Shape == PieceShape.Hatch)
        {
            if (TryCellar(p, origin) is not BuildProblem.None and var refused)
                Refuse(p, refused);
            else
                Pay(p, kind, null);
            return true;
        }
        var site = new Site(into, place, origin, yaw);
        // It may have just been taken down.
        if (!Builds.TryOpen(site, out var building))
            return true;
        if (TryPlace(p, building, kind, place) is not BuildProblem.None and var problem)
            Refuse(p, problem);
        return true;
    }

    /// <summary>Makes a piece right where it goes.</summary>
    /// <param name="into">The ship or house, or 0 to begin one.</param>
    private BuildProblem TryMake(ServerPlayer p, PieceKind kind, uint into, Place place, Vector3 origin, float yaw)
    {
        if (p.State is not { Burden: Burden.None, Swimming: false, Climbing: false })
            return BuildProblem.HandsFull;
        if (_options.Data.RecipeFor(kind.Item) is not { } recipe || recipe.Needs.Any(n => p.Pack.CountOf(n.Kind.Index) < n.Count))
            return BuildProblem.Materials;
        if (into == 0 && kind.Shape == PieceShape.Keel)
            return TryBegin(p, kind, origin, yaw, recipe);
        if (into == 0 && kind.Shape == PieceShape.Hatch)
        {
            if (TryCellar(p, origin) is not BuildProblem.None and var refused)
                return refused;
            Pay(p, kind, recipe);
            return BuildProblem.None;
        }
        if (_ships.Values.FirstOrDefault(s => s.Home.Id == into) is not { } ship)
            // It may be gone since.
            return Builds!.TryOpen(new Site(into, place, origin, yaw), out var building) ? TryPlace(p, building, kind, place, recipe) : BuildProblem.None;
        // Or a new wall would stand there as soon as a ball has broken the last one.
        return JustHit(ship) ? BuildProblem.JustHit : TryPlace(p, ship, kind, place, recipe);
    }

    /// <summary>Takes away what a new piece was made of.</summary>
    /// <param name="from">Null if they carried it.</param>
    private void Pay(ServerPlayer p, PieceKind kind, Recipe? from)
    {
        if (from == null)
        {
            if (!p.Shoulder.Empty)
                UseUpShoulder(p);
            else if (!p.God)
            {
                p.Pack.Take(p.Hand, 1);
                PackChanged(p);
            }
            return;
        }
        foreach (var (need, count) in from.Needs)
            p.Pack.Spend(need.Index, count);
        Learn(p, kind.Item.Index);
        PackChanged(p);
    }

    /// <summary>Puts up a whole building at once, for load tests. Pieces that nothing would hold up are left out.</summary>
    public void AddBuilding(Vector3 origin, float yaw, IEnumerable<(PieceKind Kind, Place At)> pieces, string owner)
    {
        var building = Builds!.Open(_nextBuilding++, origin, yaw);
        _unsavedBuildings.Add(building.Id);
        foreach (var (kind, at) in pieces)
        {
            if (building.Fits(kind, at) != BuildProblem.None)
                continue;
            var piece = new Piece(_nextPiece++, kind, at);
            AddInfo(piece.Id, new PieceInfo(owner, Clock()) { Chest = InsideOf(kind) });
            Builds.Add(building, piece);
            _unsavedPieces.Add(piece.Id);
            ClearPlantsAround(building.MiddleOf(kind.Shape, at));
        }
    }

    private void UseUpShoulder(ServerPlayer p)
    {
        // They go on building with it.
        if (p.God)
            return;
        Objects!.Forget(p.ShoulderId);
        p.Shoulder = default;
        p.State.LetGo();
        p.LeftAMark = true;
    }

    private BuildProblem TryPlace(ServerPlayer p, Building building, PieceKind kind, Place place, Recipe? from = null)
    {
        Vector3 middle = building.MiddleOf(kind.Shape, place);
        // A little more than the client allows, because the player may have moved since.
        if (Vector3.Distance(middle, Eyes(p)) > BuildingMap.Reach + 1f)
            return BuildProblem.TooFar;
        if (Builds!.Count >= MaxPieces)
            return BuildProblem.Full;
        if (MayChange(p, middle, out string? owner) is not BuildProblem.None and var problem)
            return problem;
        // Or whoever has a pack full of walls could close every hole in a raid as soon as it is there.
        if (JustBroken(middle))
            return BuildProblem.JustHit;
        if (BuildingMap.Check(building, kind, place, _terrain!.Map, out bool shallow) is not BuildProblem.None and var wrong)
            return wrong;
        var boxes = building.BoxesOf(kind.Shape, place, open: false, shallow);
        if (Builds.OverlapsAnother(building, kind.Shape, place, shallow) || Shipyard.Meets(kind.Shape, boxes, _ships.Values.Select(s => (s.Hull, Under(s)))))
            return BuildProblem.Taken;
        if (!HasRoom(kind.Shape, boxes, middle, out var lifted))
            return BuildProblem.Blocked;
        if (building.Id == 0)
        {
            building = Builds.Open(_nextBuilding++, building.Origin, building.Yaw);
            _unsavedBuildings.Add(building.Id);
        }
        string whose = OwnerOf(owner, p);
        // A bed goes with the floor, or whoever was sent away would still wake up in the middle of the house.
        if (kind.Shape == PieceShape.Bed && building.StrengthFor(kind, place).Support is { } floor)
            whose = _pieceInfo[floor.Id].Owner;
        var piece = new Piece(_nextPiece++, kind, place) { Shallow = shallow };
        AddInfo(piece.Id, new PieceInfo(whose, Clock()) { Chest = InsideOf(kind) });
        Builds.Add(building, piece);
        _unsavedPieces.Add(piece.Id);
        if (kind.Shape == PieceShape.Bed && !_beds.ContainsKey(p.Key))
            Claim(p, piece.Id);
        StepUp(lifted, middle.Y);
        Pay(p, kind, from);
        if (!p.Buildings.Contains(building.Id))
            SendBuilding(p, building);
        _writer.Begin(MessageType.PieceBuilt).VarUInt(building.Id);
        piece.Write(_writer);
        SendToViewers(building);
        // Whatever lies there has to get out of the way.
        Objects?.WakeNear(middle, 3f);
        ClearPlantsAround(middle);
        return BuildProblem.None;
    }

    /// <summary>Whether nobody and nothing is in the way of a new piece.</summary>
    /// <param name="boxes">Its solid parts in the world.</param>
    /// <param name="lifted">Whose feet are in a new floor. They can step up onto it.</param>
    private bool HasRoom(PieceShape shape, SolidBox[] boxes, Vector3 middle, out List<ServerPlayer> lifted)
    {
        bool slab = shape is PieceShape.Foundation or PieceShape.Floor or PieceShape.Keel;
        lifted = [];
        foreach (var other in People)
        {
            if (Vector3.DistanceSquared(other.World, middle) > 36f || !BuildingMap.Touches(boxes, other.World))
                continue;
            if (!slab || other.World.Y < middle.Y - 0.7f)
                return false;
            lifted.Add(other);
        }
        return Objects?.StandsIn(boxes) != true;
    }

    private void StepUp(List<ServerPlayer> lifted, float floor)
    {
        foreach (var other in lifted)
        {
            other.World.Y = floor + 0.01f;
            other.State.Position.Y = Frames.At(other.State.Frame, CurrentTick).ToLocal(other.World).Y;
            if (other.Asleep)
                Changed(other);
        }
    }

    /// <summary>
    /// Whose something new is. A friend who was allowed to help builds for whoever owns the place, but in a clan everyone keeps what they built, or
    /// being sent away would take a house from whoever built it beside the leader's.
    /// </summary>
    /// <param name="near">Who owns what is nearest to it, if anyone.</param>
    private string OwnerOf(string? near, ServerPlayer builder) => near == null || _book.SameClan(near, builder.Key) ? builder.Key : near;

    /// <summary>Digs a cellar with its stairs starting at a spot.</summary>
    private BuildProblem TryCellar(ServerPlayer p, Vector3 at)
    {
        at = OnGround(at);
        // Written this way round so that no ground at all also counts as too far.
        if (!(Vector3.Distance(at, p.World) <= TerrainMap.DigReach + 1f))
            return BuildProblem.TooFar;
        var area = new Cellar(0, (int)MathF.Round(at.X), (int)MathF.Round(at.Z), 0f);
        string? owner = null;
        // The corners too, because the room reaches further than one claim.
        foreach (var spot in new[] { at, new Vector3(area.MinX, at.Y, area.MinZ), new Vector3(area.MaxX, at.Y, area.MinZ), new Vector3(area.MinX, at.Y, area.MaxZ), new Vector3(area.MaxX, at.Y, area.MaxZ) })
        {
            if (MayChange(p, spot, out string? whose, ground: true) is not BuildProblem.None and var problem)
                return problem;
            owner ??= whose;
        }
        // It goes with the house, even among members. Nobody can break or fill one, so another's could keep the owner from building there for good.
        return PlaceCellar(p, at, owner ?? p.Key) ? BuildProblem.None : BuildProblem.Uneven;
    }

    // --- Taking down ----------------------------------------------------------------------------

    private bool HoldsHammer(ServerPlayer p) => p.State.Burden == Burden.None && p.Pack.KindIn(p.Hand)?.Tool == ToolKind.Hammer;

    private bool OnTakeDown(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        bool apart = r.Bool();
        if (!r.Complete)
            return false;
        if (FindPiece(id) is not { } built || p.State.Swimming || p.State.Climbing || !MayHaul(p))
            return true;
        if (TryTakeDown(p, built, apart) is not BuildProblem.None and var problem)
            Refuse(p, problem);
        return true;
    }

    /// <param name="apart">Whether they want what a piece of a ship was made of, and not the piece.</param>
    private BuildProblem TryTakeDown(ServerPlayer p, in Built built, bool apart)
    {
        var (map, building, piece, ship) = built;
        // Whatever was found can't be had as materials.
        bool found = piece.Kind.Find.Made;
        apart &= ship != null && !found;
        if (p.State.Burden != Burden.None)
            return BuildProblem.HandsFull;
        if (!apart && !HoldsHammer(p))
            return BuildProblem.NeedsHammer;
        if (AwayFrom(p, building, piece) > (apart ? BuildingMap.ShipReach : BuildingMap.Reach))
            return BuildProblem.TooFar;
        // Whatever is good on a ship that nobody has any more is there for the taking.
        if (!Allowed(p, _pieceInfo[piece.Id].Owner) && !FreeToTake(piece, ship))
            return BuildProblem.Private;
        // All of the ship hangs from it.
        if (ship != null && piece is { Shape: PieceShape.Keel, At: { X: 0, Z: 0 } } && building.Pieces.Count > 1)
            return BuildProblem.FirstKeel;
        if (_pieceInfo[piece.Id].Chest is { Empty: false })
            return BuildProblem.NotEmpty;
        // Or a new one could take its place in the middle of a raid. The same goes for whatever would fall with it, such as a door with its doorway.
        if (JustHit(piece) || building.HeldUpBy(piece).Any(JustHit))
            return BuildProblem.JustHit;
        var fallen = map.Remove(piece.Id);
        if (ship != null)
            _collision.PlaceFrames(Frames, CurrentTick);
        if (!apart)
            WearTool(p);
        var small = new Dictionary<ItemKind, int>();
        if (apart)
            GiveBack(p, piece.Kind, _pieceInfo[piece.Id], small);
        else if (found && piece.Kind.Item.Large)
            Shoulder(p, piece.Stack, Objects!.NewId());
        else if (found || IsFresh(_pieceInfo[piece.Id]))
        {
            // If there is room for it
            if (p.Pack.Add(piece.Stack) == 0)
                LetFall(ship?.Id ?? 0, p.World + new Vector3(0f, 1f, 0f), [piece.Stack]);
            PackChanged(p);
        }
        else
            AddHalf(small, piece.Kind, _pieceInfo[piece.Id]);
        Drop(FallenFrom(building, fallen), small);
        Unload([piece, .. fallen], small);
        DropMaterials(small, p.World + new Vector3(0f, 1f, 0f), FrameTable.IsShip(p.State.Frame) ? p.State.Frame : (ushort)0);
        PiecesAreGone(building, [piece, .. fallen]);
        return BuildProblem.None;
    }

    private static bool FreeToTake(Piece piece, Ship? ship) => piece.Kind.Find.Made && ship?.Owner is PrizeOwner or WreckOwner;

    /// <summary>What a piece was made of goes back into the pack: all of it if it is new, and else half.</summary>
    /// <param name="rest">Gets what doesn't fit in.</param>
    private void GiveBack(ServerPlayer p, PieceKind piece, PieceInfo info, Dictionary<ItemKind, int> rest)
    {
        // For them it cost nothing.
        if (p.God)
            return;
        var back = new Dictionary<ItemKind, int>();
        if (IsFresh(info))
            foreach (var (kind, count) in _options.Data.RecipeFor(piece.Item)?.Needs ?? [])
                back[kind] = count;
        else
            AddHalf(back, piece, info);
        foreach (var (kind, count) in back)
            if (count - p.Pack.Add(new ItemStack(kind.Index, (ushort)count)) is > 0 and var left)
                rest[kind] = rest.GetValueOrDefault(kind) + left;
        PackChanged(p);
    }

    /// <summary>Forgets pieces that no longer stand, and tells everyone who saw them.</summary>
    private void PiecesAreGone(Building building, List<Piece> all)
    {
        _writer.Begin(MessageType.PiecesGone).VarUInt((uint)all.Count);
        foreach (var gone in all)
        {
            _writer.VarUInt(gone.Id);
            ForgetPiece(gone.Id);
        }
        SendToViewers(building);
        if (ShipOf(building) is { } ship)
        {
            PiecesAreGone(ship, all);
            return;
        }
        foreach (var gone in all)
        {
            Objects?.WakeNear(building.MiddleOf(gone), 3f);
            Unsettle(building.MiddleOf(gone), 3f);
        }
        if (building.Pieces.Count == 0)
        {
            _goneBuildings.Add(building.Id);
            _wornUntil.Remove(building.Id);
            foreach (var other in _byPeer.Values)
                other.Buildings.Remove(building.Id);
        }
    }

    /// <summary>Whether it comes back whole. Not once it is damaged, or taking it down and building it again would repair it.</summary>
    private bool IsFresh(PieceInfo piece) => piece.Worn < WearRules.Least && Clock() - piece.Placed < _options.Data.Building.FullRefundMinutes * 60L;

    /// <summary>Half of the materials of a piece, but never whole logs. Less if it is worn, or taking it down would be a cheap way to repair it.</summary>
    private void AddHalf(Dictionary<ItemKind, int> to, PieceKind piece, PieceInfo info)
    {
        foreach (var (kind, count) in _options.Data.RecipeFor(piece.Item)?.Needs ?? [])
            if (WearRules.Back(count, info.Worn) is > 0 and var back && !kind.Large)
                to[kind] = to.GetValueOrDefault(kind) + back;
    }

    /// <summary>Takes down a workbench, which then can be carried somewhere else.</summary>
    private bool OnTakeBench(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        // Nobody can carry the camp of others away.
        if (Objects?.IsProp(id) == true)
            return true;
        if (Objects?.BurnsFor(id) != null)
        {
            TakeFireApart(p, id);
            return true;
        }
        if (Objects?.FormOf(id)?.Kind != ObjectKind.Bench || Objects.IsMoving(id) || p.State.Frame != 0 || p.State.Swimming || p.State.Climbing
            || _options.Data.Items.FirstOrDefault(i => i.Stands == ObjectKind.Bench) is not { } bench || !MayHaul(p))
            return true;
        var pose = Objects.PoseOf(id)!.Value;
        // Anyone may move a bench, unless it stands in someone's claim. Near the start points too, or it could be in the way for good.
        var problem = p.State.Burden != Burden.None ? BuildProblem.HandsFull : !HoldsHammer(p) ? BuildProblem.NeedsHammer
            : !BenchShape.InReach(pose, p.World, 0.5f) || !Sees(p, pose.Position + new Vector3(0f, 0.8f, 0f)) ? BuildProblem.TooFar : MayChange(p, pose.Position, out _);
        if (problem is not BuildProblem.None and not BuildProblem.NearStart and not BuildProblem.NearCave)
        {
            Refuse(p, problem == BuildProblem.Claimed ? BuildProblem.Private : problem);
            return true;
        }
        Objects.Remove(id);
        WearTool(p);
        TakeAlong(p, new ItemStack(bench.Index, 1), id);
        return true;
    }

    /// <summary>
    /// Takes a campfire apart, under the same rules as moving a bench. Nothing of it is left but the pot that stood on it. Without this, a stranger could
    /// keep a fire going where someone wants to build.
    /// </summary>
    private void TakeFireApart(ServerPlayer p, uint id)
    {
        if (Objects!.IsMoving(id) || p.State.Swimming || p.State.Climbing || !MayHaul(p))
            return;
        var pose = Objects.PoseOf(id)!.Value;
        var problem = p.State.Burden != Burden.None ? BuildProblem.HandsFull : !HoldsHammer(p) ? BuildProblem.NeedsHammer
            : !FireShape.InReach(pose, p.World, 0.5f) || !Sees(p, pose.Position + FireShape.Seen) ? BuildProblem.TooFar : MayChange(p, pose.Position, out _);
        if (problem is not BuildProblem.None and not BuildProblem.NearStart and not BuildProblem.NearCave)
        {
            Refuse(p, problem == BuildProblem.Claimed ? BuildProblem.Private : problem);
            return;
        }
        Objects.TakeApart(id);
        WearTool(p);
    }

    // --- Doors and chests -----------------------------------------------------------------------

    private bool OnUsePiece(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        if (!r.Complete)
            return false;
        if (FindPiece(id) is not var (map, building, piece, ship) || piece.Shape is not (PieceShape.Door or PieceShape.Chest or PieceShape.Bed or PieceShape.Engine or PieceShape.Helm or PieceShape.Post) || !MayHaul(p))
            return true;
        if (AwayFrom(p, building, piece) > UseReach || p.State.Burden.Mounted() && piece.Shape != PieceShape.Door)
            return true;
        if (!MayUse(p, id))
        {
            Refuse(p, BuildProblem.Private);
            return true;
        }
        if (piece.Shape == PieceShape.Helm)
        {
            if (ship != null && TakeHelm(p, ship, piece) is not BuildProblem.None and var wrong)
                Refuse(p, wrong);
            return true;
        }
        if (piece.Shape == PieceShape.Post)
        {
            TellSpots(p);
            return true;
        }
        var on = Under(ship);
        if (piece.Shape is PieceShape.Chest or PieceShape.Engine)
        {
            if (ship != null && _pirates.ContainsKey(ship.Id))
            {
                Refuse(p, BuildProblem.Crewed);
                return true;
            }
            if (Sees(p, on.ToWorld(building.MiddleOf(piece))))
                (p.Chest, p.ChestToSend) = (id, true);
            return true;
        }
        if (piece.Shape == PieceShape.Bed)
        {
            if (Sees(p, building.MiddleOf(piece)))
                UseBed(p, id);
            return true;
        }
        var after = building.BoxesOf(piece.Shape, piece.At, !piece.Open).Select(b => on.ToWorld(b)).ToList();
        if (_players.Values.Any(o => Vector3.DistanceSquared(o.World, after[0].Center) < 16f && BuildingMap.Touches(after, o.World)))
        {
            Refuse(p, BuildProblem.Blocked);
            return true;
        }
        map.SetOpen(id, !piece.Open);
        _unsavedPieces.Add(id);
        _writer.Begin(MessageType.PieceOpen).VarUInt(id);
        _writer.Bool(piece.Open);
        SendToViewers(building);
        return true;
    }

    private bool OnCloseChest(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        p.Chest = 0;
        // Always answered, because news about the chest may still be on its way and would open it again.
        _writer.Begin(MessageType.Chest).VarUInt(0);
        Send(p.Peer, Delivery.Reliable);
        return true;
    }

    /// <summary>Moves things between the pack and the open chest, or within the chest.</summary>
    private bool OnMoveInChest(ServerPlayer p, ref PacketReader r)
    {
        bool fromChest = r.Bool();
        int from = r.Byte();
        bool toChest = r.Bool();
        int to = r.Byte();
        ushort item = r.UInt16(), count = r.UInt16();
        if (!r.Complete || !(fromChest || toChest))
            return false;
        if (p.Chest == 0 || !_pieceInfo.TryGetValue(p.Chest, out var info) || info.Chest is not { } chest)
            return true;
        Pack source = fromChest ? chest : p.Pack, target = toChest ? chest : p.Pack;
        LetGoOfRope(p, fromChest ? -1 : from, toChest ? -1 : to);
        // Someone else may have been quicker, so show how things are.
        p.ChestToSend = p.PackToSend = true;
        // What would go the other way because its place is taken has to burn too.
        if (FindPiece(p.Chest)?.Piece.Shape == PieceShape.Engine && fromChest != toChest
            && (toChest ? source : target) is var pack && (toChest ? from : to) is var slot && slot < pack.All.Count && pack.All[slot] is { Empty: false } goes
            && (toChest || goes.Item != item) && _options.Data.Items[goes.Item].BurnSeconds == 0)
        {
            Refuse(p, BuildProblem.OnlyFuel);
            return true;
        }
        if (from >= source.All.Count || source.All[from] is not { Empty: false } stack || stack.Item != item || !Pack.Transfer(source, from, target, to, count))
            return true;
        if (!fromChest || !toChest)
            PackChanged(p);
        _unsavedPieces.Add(p.Chest);
        ShowChest(p.Chest);
        return true;
    }

    /// <summary>Shows everyone who looks into a chest what is in it now.</summary>
    private void ShowChest(uint chest)
    {
        foreach (var other in _players.Values)
            other.ChestToSend |= other.Chest == chest;
    }

    /// <summary>Keeps the open chest up to date, and closes it once it is gone or out of reach.</summary>
    private void UpdateChest(ServerPlayer p)
    {
        if (p.Chest == 0)
            return;
        bool there = FindPiece(p.Chest) is var (_, building, piece, _) && MayUse(p, p.Chest) && AwayFrom(p, building, piece) <= UseReach + 0.5f;
        if (there && !p.ChestToSend)
            return;
        p.ChestToSend = false;
        _writer.Begin(MessageType.Chest).VarUInt(there ? p.Chest : 0);
        if (there)
            _pieceInfo[p.Chest].Chest!.Write(_writer);
        else
            p.Chest = 0;
        Send(p.Peer, Delivery.Reliable);
    }

    // --- People ---------------------------------------------------------------------------------

    private bool OnAllow(ServerPlayer p, ref PacketReader r)
    {
        string name = r.String(SimConfig.MaxNameLength * 4);
        bool allow = r.Bool();
        if (!r.Complete)
            return false;
        string key = PlayerRecord.KeyOf(name);
        if (_book.HaveMet(p.Key, key))
            _book.Allow(p.Key, key, allow);
        if (!Allowed(key, p.Key))
            TakeBedFrom(key, p.Key);
        p.PeopleToSend = true;
        return true;
    }

    /// <summary>Everyone a player has met, and whether they may build and open doors here.</summary>
    private void SendPeople(ServerPlayer p)
    {
        p.PeopleToSend = false;
        var met = _book.MetBy(p.Key);
        _writer.Begin(MessageType.People).VarUInt((uint)met.Count);
        foreach (string key in met)
        {
            _writer.String(_book.Find(key)?.Name ?? _byPeer.Values.FirstOrDefault(o => o.Key == key)?.Name ?? key);
            _writer.Bool(_book.Allows(p.Key, key));
        }
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Telling clients ------------------------------------------------------------------------

    /// <summary>Sends what was just written to everyone who knows a building.</summary>
    private void SendToViewers(Building building)
    {
        var ship = ShipOf(building);
        foreach (var p in _byPeer.Values)
            if (ship != null ? p.Ships.Contains(ship.Id) : p.Buildings.Contains(building.Id))
                Send(p.Peer, Delivery.Reliable);
    }

    private void SendBuilding(ServerPlayer p, Building building)
    {
        p.Buildings.Add(building.Id);
        foreach (var some in building.Pieces.Chunk(PiecesPerMessage))
        {
            _writer.Begin(MessageType.BuildingEnter).VarUInt(building.Id);
            _writer.Vector3(building.Origin);
            _writer.Single(building.Yaw);
            _writer.VarUInt((uint)some.Length);
            foreach (var piece in some)
                piece.Write(_writer);
            Send(p.Peer, Delivery.Reliable);
        }
    }

    private void UpdateBuildings(ServerPlayer p)
    {
        if (Builds == null)
            return;
        p.Buildings.RemoveWhere(id =>
        {
            if (Builds.Buildings.TryGetValue(id, out var b) && Flat(b) < BuildingLeave)
                return false;
            _writer.Begin(MessageType.BuildingLeave).VarUInt(id);
            Send(p.Peer, Delivery.Reliable);
            return true;
        });
        int sent = 0;
        // The nearest first, or someone could run into a wall they don't know about.
        foreach (var building in Builds.Near(p.World, BuildingEnter).Where(b => !p.Buildings.Contains(b.Id)).OrderBy(Flat).ToList())
        {
            if (sent > 0 && sent + building.Pieces.Count > MaxPiecesAtOnce)
                break;
            SendBuilding(p, building);
            sent += building.Pieces.Count;
        }

        float Flat(Building b) => new Vector2(b.Middle.X - p.World.X, b.Middle.Z - p.World.Z).Length() - b.Reach;
    }
}
