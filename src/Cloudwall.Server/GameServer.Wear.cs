using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Buildings wear while the server runs, and crumble in the end unless someone repairs them.</summary>
public sealed partial class GameServer
{
    /// <summary>About how many pieces are looked at in each second. With 60,000, each has its turn every two minutes.</summary>
    private const int WornAtOnce = 500;
    /// <summary>Wear is only saved in steps this large, or every piece would be written again and again.</summary>
    private const double WearStep = 0.01;

    private readonly Queue<uint> _toWear = new();
    /// <summary>Even less than a step is saved after this many seconds, or buildings on a server that is often restarted would last forever.</summary>
    private const long SaveWearAfter = 1800;

    /// <summary>For how many seconds this server has been running. The clock can jump, such as when the computer was asleep.</summary>
    private long _wearTime;
    private long? _wearClock;
    /// <summary>Longer than this between two looks at the clock, and the server was not really running. Tests let time pass faster.</summary>
    internal long LongestSecond { get; set; } = 60;
    /// <summary>Until when the wear of each building has been worked out, and when all of it was last saved.</summary>
    private readonly Dictionary<uint, (long Until, long Saved)> _wornUntil = [];
    /// <summary>How many pieces each player has.</summary>
    private readonly Dictionary<string, int> _owned = [];

    private void AddInfo(uint piece, PieceInfo info)
    {
        _pieceInfo[piece] = info;
        info.Since = _wearTime;
        // A ship doesn't make a house dearer to keep.
        if (!info.OnShip)
            _owned[info.Owner] = _owned.GetValueOrDefault(info.Owner) + 1;
    }

    /// <summary>Once a second.</summary>
    private void WearDown()
    {
        if (_options.Data.Wear is not { } rules || Builds == null)
            return;
        long clock = Clock();
        _wearTime += Math.Clamp(clock - (_wearClock ?? clock), 0, LongestSecond);
        _wearClock = clock;
        if (_toWear.Count == 0)
            foreach (uint id in Builds.Buildings.Keys)
                _toWear.Enqueue(id);
        for (int left = WornAtOnce; left > 0 && _toWear.TryDequeue(out uint id);)
            if (Builds.Buildings.TryGetValue(id, out var building))
            {
                left -= building.Pieces.Count;
                WearDown(building, rules);
            }
    }

    /// <summary>Brings the wear of everything up to date and has all of it saved, before the server stops.</summary>
    private void FinishWear()
    {
        if (_options.Data.Wear is not { } rules || Builds == null)
            return;
        foreach (var building in Builds.Buildings.Values.ToList())
        {
            WearDown(building, rules);
            SaveWear(building);
        }
    }

    private void SaveWear(Building building)
    {
        foreach (var piece in building.Pieces)
            if (_pieceInfo[piece.Id] is var info && info.Worn > info.SavedWorn)
                _unsavedPieces.Add(piece.Id);
    }

    private void WearDown(Building building, WearRules rules)
    {
        var (since, saved) = _wornUntil.GetValueOrDefault(building.Id);
        if (_wearTime <= since)
            return;
        bool save = _wearTime - saved >= SaveWearAfter;
        _wornUntil[building.Id] = (_wearTime, save ? _wearTime : saved);
        var bare = building.BareFoundations();
        var region = _terrain!.Map.Land.BiomeAt((int)MathF.Floor(building.Middle.X), (int)MathF.Floor(building.Middle.Z));
        List<uint>? crumbled = null;
        foreach (var piece in building.Pieces)
        {
            var info = _pieceInfo[piece.Id];
            // Some are younger than the last look at the building.
            long seconds = _wearTime - Math.Max(since, info.Since);
            if (seconds <= 0 || Underground(building.MiddleOf(piece)))
                continue;
            info.Worn += seconds / rules.Seconds(piece.Kind.Material, building.Roofed(piece), bare.Contains(piece), region);
            if (info.Worn >= 1.0)
                (crumbled ??= []).Add(piece.Id);
            else if (info.Worn - info.SavedWorn >= WearStep)
                _unsavedPieces.Add(piece.Id);
        }
        foreach (uint id in crumbled ?? [])
            // It may have fallen with another one.
            if (Builds!.Find(id) is var (_, piece))
                Crumble(building, piece);
        if (save)
            SaveWear(building);
    }

    /// <summary>Nothing is left of a piece that has worn out, except what was in it and what it held up.</summary>
    private void Crumble(Building building, Piece piece)
    {
        var ship = ShipOf(building);
        Vector3 middle = Under(ship).ToWorld(building.MiddleOf(piece));
        var fallen = (ship?.Hull ?? Builds!).Remove(piece.Id);
        if (ship != null)
            _collision.PlaceFrames(Frames, CurrentTick);
        if (Objects != null)
        {
            if (_pieceInfo[piece.Id].Chest is { Empty: false } chest)
                LetFall(ship?.Id ?? 0, middle, chest.Clear());
            // What was found comes off in one piece.
            if (piece.Kind.Find.Made)
                LetFall(ship?.Id ?? 0, middle, [piece.Stack]);
            var small = new Dictionary<ItemKind, int>();
            Drop(FallenFrom(building, fallen), small);
            Unload([piece, .. fallen], small);
            DropMaterials(small, middle, ship?.Id ?? 0);
        }
        PiecesAreGone(building, [piece, .. fallen]);
    }

    /// <summary>Whether someone could work on a built piece with a hammer.</summary>
    private BuildProblem MayMend(ServerPlayer p, Building building, Piece piece) =>
        p.State.Burden != Burden.None ? BuildProblem.HandsFull : !HoldsHammer(p) ? BuildProblem.NeedsHammer
        : AwayFrom(p, building, piece) > BuildingMap.Reach ? BuildProblem.TooFar
        : !MayRepair(p, piece) ? BuildProblem.Private : BuildProblem.None;

    /// <summary>Whoever is on a ship can help to save it.</summary>
    private bool MayRepair(ServerPlayer p, Piece piece) => Allowed(p, _pieceInfo[piece.Id].Owner) || FindPiece(piece.Id)?.Ship is { } ship && ship.Id == p.State.Frame;

    private List<(ItemKind Kind, int Count)> MendCost(Piece piece, WearRules rules) =>
        _pieceInfo[piece.Id] is var info ? rules.Cost(piece.Kind.Plain is { } plain ? _options.Data.RecipeFor(plain.Item) : null, info.Worn, info.OnShip ? FindPiece(piece.Id)!.Value.Building.Pieces.Count : _owned[info.Owner]) : [];

    /// <summary>One blow makes a piece like new, for some of what it is made of.</summary>
    private bool OnMend(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        if (!r.Complete)
            return false;
        if (_options.Data.Wear is not { } rules || FindPiece(id) is not var (_, building, piece, _) || p.State.Swimming || p.State.Climbing || !MayHaul(p)
            || CurrentTick < p.NextMendTick)
            return true;
        if (MayMend(p, building, piece) is not BuildProblem.None and var problem)
        {
            Refuse(p, problem);
            return true;
        }
        if (_pieceInfo[id] is var info && info.Worn >= WearRules.Least)
        {
            if (JustHit(piece))
            {
                Refuse(p, BuildProblem.JustHit);
                return true;
            }
            var cost = MendCost(piece, rules);
            if (cost.Exists(c => p.Pack.CountOf(c.Kind.Index) < c.Count))
            {
                Refuse(p, BuildProblem.Materials);
                return true;
            }
            p.NextMendTick = CurrentTick + WearRules.MendTicks;
            foreach (var (kind, count) in cost)
                p.Pack.Spend(kind.Index, count);
            info.Worn = 0.0;
            ShipOf(building)?.Changed();
            _unsavedPieces.Add(id);
            // Also tells the player that their pack has changed.
            WearTool(p);
            PackChanged(p);
        }
        TellCondition(p, piece, rules);
        return true;
    }

    /// <summary>Tells a player how worn the piece is that they look at. That is no secret, because it can be seen.</summary>
    private bool OnInspect(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        if (!r.Complete)
            return false;
        if (_options.Data.Wear is { } rules && CurrentTick >= p.NextInspectTick && FindPiece(id) is var (_, building, piece, ship)
            && AwayFrom(p, building, piece) <= BuildingMap.Reach + 1f)
        {
            p.NextInspectTick = CurrentTick + 3;
            TellCondition(p, piece, rules, FreeToTake(piece, ship));
        }
        return true;
    }

    private void TellCondition(ServerPlayer p, Piece piece, WearRules rules, bool free = false)
    {
        double worn = _pieceInfo[piece.Id].Worn;
        _writer.Begin(MessageType.Condition).VarUInt(piece.Id);
        _writer.Byte((byte)Math.Clamp(worn * 100.0, 0.0, 99.0));
        _writer.Bool(free || Allowed(p, _pieceInfo[piece.Id].Owner));
        var cost = worn >= WearRules.Least && MayRepair(p, piece) ? MendCost(piece, rules) : [];
        _writer.Byte((byte)cost.Count);
        foreach (var (kind, count) in cost)
        {
            _writer.UInt16(kind.Index);
            _writer.UInt16((ushort)count);
        }
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>For tests: makes a piece as good as new.</summary>
    internal void MendPiece(uint piece) => _pieceInfo[piece].Worn = 0.0;

    /// <summary>For tests: how worn a piece is, from 0 to 1.</summary>
    internal double WornOf(uint piece) => _pieceInfo[piece].Worn;
}
