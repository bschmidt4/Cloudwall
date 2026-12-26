using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Digging tunnels from cellars, and getting stone out of their walls.</summary>
public sealed partial class GameServer
{
    /// <summary>How often it is checked who is near their cellar.</summary>
    private const int IdleSeconds = 60;

    private readonly Dictionary<(uint Cellar, RockCell Cell), Work> _workedRock = [];
    private int _idleFor;

    /// <summary>Works on the rock in front of someone underground. Returns whether there was any.</summary>
    private bool SwingAtRock(ServerPlayer p, Vector3 forward, float nearer)
    {
        if (_options.Data is not { Tunnels: { } rules, Gathering: { } gathering } || p.Pack.KindIn(p.Hand) is not { Tool: ToolKind.Pick } tool
            || _terrain!.Map.RockInFront(p.World, forward, AttackReach) is not var (cellar, cell, face, distance) || distance > nearer)
            return false;
        if (cellar.Natural || rules.IsVein(cellar, cell))
            StrikeVein(p, cellar, cell, tool, rules, gathering);
        else
            StrikeBlock(p, cellar, cell, face, tool, rules, gathering);
        return true;
    }

    private void RefuseNowAndThen(ServerPlayer p, BuildProblem problem)
    {
        if (CurrentTick >= p.NextRefusal)
            Refuse(p, problem);
        p.NextRefusal = CurrentTick + 2 * SimConfig.TickRate;
    }

    private BuildProblem MayTunnel(ServerPlayer p, in Cellar cellar, RockCell cell, TunnelRules rules)
    {
        // Going by the map, because tunnels are far below whatever claims the land.
        var above = Tunnels.MiddleOf(cellar, cell) with { Y = cellar.Height };
        if (MayChange(p, above, out string? owner, ground: true) is not BuildProblem.None and var problem)
            return problem;
        // Where nobody else has a claim either, or tunnels could go on for ever.
        if (owner == null && (_terrain!.OwnerOf(cellar.Id) != null || cellar.DistanceTo(above.X, above.Z) > _options.Data.Building.ClaimReach))
            return BuildProblem.NotYours;
        if (_terrain!.Map.DugFrom(cellar.Id).Count >= rules.MostBlocks)
            return BuildProblem.TunnelsFull;
        return _terrain.Map.CanDig(cellar, cell) switch
        {
            RockProblem.TooThin => BuildProblem.TooThin,
            RockProblem.Blocked => BuildProblem.Blocked,
            RockProblem.BuiltAbove => BuildProblem.BuiltAbove,
            _ => TakeOver(p, cellar),
        };
    }

    /// <summary>
    /// Whoever works in a cellar that is nobody's makes it theirs. But if there is a house around it, it becomes part of that, or a
    /// stranger could claim the land below someone's feet. Call this last, because it changes something.
    /// </summary>
    private BuildProblem TakeOver(ServerPlayer p, in Cellar cellar)
    {
        if (_terrain!.OwnerOf(cellar.Id) != null)
            return BuildProblem.None;
        string heir = HouseAround(cellar) ?? p.Key;
        if (!Allowed(p, heir))
            return BuildProblem.Claimed;
        _terrain.SetOwner(cellar.Id, heir);
        return BuildProblem.None;
    }

    /// <summary>Who owns the built piece nearest to a cellar, if any is so close that the cellar's claim would reach it.</summary>
    private string? HouseAround(in Cellar cellar)
    {
        int reach = _options.Data.Building.ClaimReach;
        var middle = new Vector3((cellar.MinX + cellar.MaxX) / 2f, cellar.Height, (cellar.MinZ + cellar.MaxZ) / 2f);
        float half = new Vector2(cellar.MaxX - cellar.MinX, cellar.MaxZ - cellar.MinZ).Length() / 2f, nearest = reach;
        string? owner = null;
        foreach (var (building, piece, _) in Builds?.PiecesNear(middle, reach + half, flat: true) ?? [])
            foreach (var box in building.BoxesOf(piece))
            {
                var edge = new Vector3(Math.Clamp(box.Center.X, cellar.MinX, cellar.MaxX), box.Center.Y, Math.Clamp(box.Center.Z, cellar.MinZ, cellar.MaxZ));
                if (box.DistanceTo(edge) is var distance && (distance < nearest || (owner == null && distance <= nearest)))
                    (owner, nearest) = (_pieceInfo[piece.Id].Owner, distance);
            }
        return owner;
    }

    private void StrikeBlock(ServerPlayer p, in Cellar cellar, RockCell cell, Vector3 face, ItemKind tool, TunnelRules rules, GatherRules gathering)
    {
        if (MayTunnel(p, cellar, cell, rules) is not BuildProblem.None and var problem)
        {
            RefuseNowAndThen(p, problem);
            return;
        }
        if (!RoomFor(1))
        {
            RefuseNowAndThen(p, BuildProblem.Littered);
            return;
        }
        var work = Begin(_workedRock, (cellar.Id, cell), CurrentTick);
        work.Done += tool.Power;
        float progress = work.Done / rules.BlockHits;
        SendStruck(p, new StruckInfo(p.Id, null, 0, progress, null, false, (cellar.Id, cell)));
        WearTool(p);
        if (progress < 1f)
            return;
        _workedRock.Remove((cellar.Id, cell));
        p.LeftAMark = true;
        var changed = new List<RockCell> { cell };
        _terrain!.Dig(cellar.Id, cell);
        // Now the rock behind it can be seen.
        if (!cell.IsStairs)
            for (int side = 0; side < 4; side++)
                if (cell.Next(side) is var next && next.InRange && _terrain.Map.RockAt(cellar.Id, next) == null && rules.IsVein(cellar, next))
                {
                    _terrain.SetVein(cellar.Id, next, rules.VeinStones, Clock(), rules.VeinsIn(cellar));
                    changed.Add(next);
                }
        SendRock(cellar, changed);
        Objects!.WakeNear(Tunnels.MiddleOf(cellar, cell), 4f);
        if (rules.BlockStones > 0)
            Objects.Drop(face, [new ItemStack(gathering.Stone.Index, (ushort)rules.BlockStones)], default);
    }

    private void StrikeVein(ServerPlayer p, in Cellar cellar, RockCell cell, ItemKind tool, TunnelRules rules, GatherRules gathering)
    {
        // In a base, what is in the ground belongs to its people. A natural cave is everyone's, whatever is built above.
        if (!cellar.Natural)
        {
            var problem = MayChange(p, Tunnels.MiddleOf(cellar, cell) with { Y = cellar.Height }, out _, ground: true);
            if (problem == BuildProblem.None)
                problem = TakeOver(p, cellar);
            if (problem != BuildProblem.None)
            {
                RefuseNowAndThen(p, problem);
                return;
            }
        }
        var veins = rules.VeinsIn(cellar);
        double left = _terrain!.StonesIn(cellar.Id, cell, Clock(), veins);
        if (left < 1.0)
            return;
        var stone = new ItemStack(gathering.Stone.Index, 1);
        if (p.Pack.RoomFor(stone) < 1)
        {
            RefuseNowAndThen(p, BuildProblem.PackFull);
            return;
        }
        var work = Begin(_workedRock, (cellar.Id, cell), CurrentTick);
        work.Done += tool.Power;
        int stones = Math.Min((int)(work.Done / veins.Hits), (int)left);
        work.Done %= veins.Hits;
        SendStruck(p, new StruckInfo(p.Id, null, 0, 0f, null, false, (cellar.Id, cell)));
        WearTool(p);
        if (stones < 1)
            return;
        p.LeftAMark = true;
        stones = p.Pack.Add(stone with { Count = (ushort)stones });
        if (cellar.Natural && _options.Data.Minerals is { } minerals)
        {
            void Mine((ItemKind Item, float Chance) mineral)
            {
                for (int i = 0; i < stones; i++)
                    if (Random.Shared.NextSingle() < mineral.Chance)
                    {
                        GiveOrDrop(p, new ItemStack(mineral.Item.Index, 1));
                        Learn(p, mineral.Item.Index);
                    }
            }
            Mine(minerals.Cave);
            if (minerals.Caves.TryGetValue(_terrain.Map.Land.BiomeAt(cellar.MinX, cellar.MinZ), out var also))
                Mine(also);
        }
        PackChanged(p);
        if (_terrain.SetVein(cellar.Id, cell, left - stones, Clock(), veins))
            SendRock(cellar, [cell]);
    }

    /// <summary>Shows how veins fill up again.</summary>
    private void RefillVeins()
    {
        if (_terrain == null || _options.Data.Tunnels is not { } rules)
            return;
        foreach (var (cellar, cell) in _terrain.Refill(Clock(), rules))
            SendRock(cellar, [cell]);
    }

    private void SendRock(in Cellar cellar, IReadOnlyCollection<RockCell> cells)
    {
        WriteRock(cellar.Id, cells);
        SendToNear(new GroundRect(cellar.MinX, cellar.MinZ, cellar.MaxX, cellar.MaxZ));
    }

    private void WriteRock(uint cellar, IReadOnlyCollection<RockCell> cells)
    {
        _writer.Begin(MessageType.Rock).VarUInt(cellar);
        _writer.VarUInt((uint)cells.Count);
        foreach (var cell in cells)
        {
            _writer.Byte((byte)cell.X);
            _writer.Byte((byte)cell.Z);
            _writer.Byte(_terrain!.Map.RockAt(cellar, cell)?.Left is { } left ? (byte)(left + 1) : (byte)0);
        }
    }

    /// <summary>Once a second. A cellar that none of its people come near for weeks is nobody's any more, or it would keep the land for ever.</summary>
    private void LeaveCellars()
    {
        if (_terrain == null || _options.Data.Tunnels is not { } rules || ++_idleFor < IdleSeconds)
            return;
        _idleFor = 0;
        int reach = _options.Data.Building.ClaimReach;
        foreach (var cellar in _terrain.Map.Cellars)
            if (_terrain.OwnerOf(cellar.Id) is { } owner)
            {
                bool used = _players.Values.Any(p => p.State.Frame == 0 && cellar.DistanceTo(p.World.X, p.World.Z) <= reach && Allowed(p, owner));
                _terrain.Rest(cellar.Id, used ? 0 : IdleSeconds, (long)(rules.IdleDays * 86400.0));
            }
    }
}
