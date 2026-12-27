using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The puzzles on cloud islands, and the vaults that they open.</summary>
public sealed partial class GameServer
{
    /// <summary>One touch from someone must follow another by at least this.</summary>
    private const uint TouchTicks = SimConfig.TickRate / 5;
    /// <summary>Tablets have numbers from here on.</summary>
    public const int FirstTablet = ClientSession.FirstTablet;

    /// <summary>For how long fire and water stay in someone's hands.</summary>
    private const uint CarryTicks = 20 * SimConfig.TickRate;
    /// <summary>A bolt of fire that lands this close to the middle of a bowl goes into it.</summary>
    private const float KindleReach = 0.95f;

    /// <summary>Lets runes go dark again a moment after a mistake, and opens vaults once balls have come to rest.</summary>
    private void UpdatePuzzles()
    {
        foreach (var island in Islands?.All.Values.ToList() ?? [])
            if (island.Puzzle.Update(CurrentTick))
                PuzzleChanged(island.Id);
        foreach (var p in _players.Values)
            if (p.Carries.What != Element.None && (CurrentTick >= p.Carries.Until || p.State.Frame != p.Carries.Island))
                Carry(p, Element.None);
    }

    /// <summary>Someone did something to a puzzle.</summary>
    private void PuzzleChanged(ushort id)
    {
        Islands!.Changed = true;
        var island = Islands.Refresh(id);
        Frames.Set(island.Frame);
        // That also says whether the door is open, or people would still walk into it.
        WritePuzzle(island);
        SendNear(id);
    }

    private void WritePuzzle(WorldIslands.Island island)
    {
        _writer.Begin(MessageType.IslandPuzzle).UInt16(island.Id);
        _writer.Bool(island.Puzzle.Wrong);
        _writer.Bool(island.Frame.Open);
        _writer.Byte((byte)island.Puzzle.State.Length);
        foreach (byte s in island.Puzzle.State)
            _writer.Byte(s);
        foreach (var move in island.Puzzle.Moves)
        {
            _writer.Byte(move.From);
            _writer.UInt32(move.Start);
            _writer.UInt32(move.Still);
        }
    }

    private void Carry(ServerPlayer p, Element what)
    {
        p.Carries = (what, p.State.Frame, CurrentTick + CarryTicks);
        _writer.Begin(MessageType.Carries).Byte((byte)what);
        _writer.UInt32(p.Carries.Until);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Balls push whoever is in their way ahead of them, and nobody is inside of one when it comes to rest.</summary>
    private void RollBalls()
    {
        foreach (var island in Islands?.All.Values ?? [])
            for (int i = 0; i < island.Puzzle.Moves.Length; i++)
            {
                var move = island.Puzzle.Moves[i];
                if (CurrentTick > move.Still || move.Still == 0)
                    continue;
                byte cell = island.Puzzle.State[i];
                bool rolls = IslandShape.Rolls(cell, move);
                Vector3 ball = island.Shape.BallAt(cell, move, CurrentTick).At, way = rolls ? Vector3.Normalize((ball - island.Shape.CellAt(IslandShape.CellOf(move.From))) with { Y = 0f }) : default;
                _inTheWay.Clear();
                _grid.Query(island.Frame.PositionAt(CurrentTick) + ball, IslandShape.BallRadius + 2f, _inTheWay);
                foreach (uint id in _inTheWay)
                {
                    const float room = IslandShape.BallRadius + Locomotion.CapsuleRadius + 0.05f;
                    if (!TryPerson(id, out var p) || p.State.Frame != island.Id || p.State.Position.Y - ball.Y is > IslandShape.BallRadius or < -Locomotion.CapsuleHeight - IslandShape.BallRadius)
                        continue;
                    Vector3 away = (p.State.Position - ball) with { Y = 0f };
                    float far = away.Length();
                    if (far >= room)
                        continue;
                    if (rolls && CurrentTick < move.Still)
                    {
                        if (CurrentTick < p.NextCrushTick || Vector3.Dot(away, way) < 0f)
                            continue;
                        p.NextCrushTick = CurrentTick + CrushEveryTicks;
                        // To the side they are on, so that it doesn't run into them again.
                        Vector3 aside = new(way.Z, 0f, -way.X);
                        KnockDown(p, way * 2.5f + aside * (Vector3.Dot(away, aside) >= 0f ? 5f : -5f) + new Vector3(0f, 2.5f, 0f));
                    }
                    else if (CurrentTick == move.Still)
                    {
                        away = far > 0.05f ? away / far : rolls ? way : Vector3.UnitX;
                        p.State.Position = ball with { Y = p.State.Position.Y } + away * room;
                        p.World = island.Frame.PositionAt(CurrentTick) + p.State.Position;
                        // Or its owner would wake up where the ball is now.
                        if (p.Asleep)
                            Changed(p);
                    }
                }
            }
    }

    /// <summary>Looks who stands on the plates of islands where only voices help, and tells them which rune comes next.</summary>
    private void ListenToPlates()
    {
        if (CurrentTick % 3 != 0)
            return;
        foreach (var island in Islands?.All.Values.ToList() ?? [])
        {
            if (island.Puzzle is not VoicePuzzle { Solved: false } puzzle)
                continue;
            bool changed = false;
            for (int i = 0; i < island.Shape.Plates.Count; i++)
                changed |= puzzle.Hold(i, _players.Values.Any(p => PlateOf(p) == i && p.State.Frame == island.Id));
            if (changed)
                PuzzleChanged(island.Id);
        }
        foreach (var p in _players.Values)
        {
            int plate = PlateOf(p);
            var says = plate >= 0 && Islands!.All[p.State.Frame].Puzzle is VoicePuzzle puzzle ? puzzle.Tells(plate) : default;
            (ushort, Whisper, Rune) now = says.Says == Whisper.Nothing ? default : (p.State.Frame, says.Says, says.Rune);
            if (now == p.Heeds)
                continue;
            p.Heeds = now;
            _writer.Begin(MessageType.Whisper).UInt16(now.Item1);
            _writer.Byte((byte)now.Item2);
            _writer.Byte((byte)now.Item3);
            Send(p.Peer, Delivery.Reliable);
        }
    }

    /// <summary>The plate that someone stands on, or -1.</summary>
    private int PlateOf(ServerPlayer p)
    {
        if (p.State.Frame == 0 || !p.State.Grounded || IslandOf(p) is not { Puzzle: PuzzleKind.Voices } shape)
            return -1;
        for (int i = 0; i < shape.Plates.Count; i++)
            if (p.State.Position - shape.Plates[i].At is var to && MathF.Abs(to.Y) < 1f && new Vector2(to.X, to.Z).Length() <= IslandShape.PlateRadius)
                return i;
        return -1;
    }

    /// <summary>A bolt of fire came down somewhere. That does the same to a bowl as fire that someone carries there.</summary>
    private void Kindle(Vector3 place, double tick)
    {
        foreach (var island in Islands?.All.Values.ToList() ?? [])
        {
            if (island.Shape.Puzzle != PuzzleKind.Elements)
                continue;
            Vector3 at = place - island.Frame.PositionAt(tick);
            for (int i = 0; i < island.Shape.StateCount; i++)
                if (Vector3.Distance(at, island.Shape.Stones[i].At + new Vector3(0f, IslandShape.BowlSize.Y * 0.7f, 0f)) <= KindleReach)
                {
                    if (island.Puzzle.Touch(i, CurrentTick, with: Element.Fire))
                        PuzzleChanged(island.Id);
                    return;
                }
        }
    }

    private bool OnTouch(ServerPlayer p, ref PacketReader r)
    {
        ushort on = r.UInt16();
        int index = r.Byte();
        if (!r.Complete)
            return false;
        bool tablet = index >= FirstTablet;
        index -= tablet ? FirstTablet : 0;
        if (on == 0 || on != p.State.Frame || CurrentTick < p.NextTouchTick || Islands?.All.GetValueOrDefault(on) is not { } island
            || (tablet ? island.Shape.Tablets : island.Shape.Stones) is var stones && index >= stones.Count)
            return true;
        // They look at its top, as nobody can see into the middle of a stone.
        Vector3 top = tablet ? stones[index].At + new Vector3(0f, IslandShape.TabletSize.Y + 0.15f, 0f)
            : island.Shape.PlaceOf(index, island.Puzzle.State) + new Vector3(0f, island.Shape.SizeOf(index).Y + 0.15f, 0f);
        if (Vector3.Distance(top, p.State.Position + new Vector3(0f, 0.9f, 0f)) > PickUpReach || !Sees(p, p.World - p.State.Position + top))
            return true;
        p.NextTouchTick = CurrentTick + TouchTicks;
        if (tablet)
        {
            var says = island.Puzzle.Read(index).ToList();
            _writer.Begin(MessageType.Tablet).UInt16(on);
            _writer.Byte((byte)says.Count);
            foreach (var (place, rune) in says)
            {
                _writer.Byte(place);
                _writer.Byte((byte)rune);
            }
            Send(p.Peer, Delivery.Reliable);
            return true;
        }
        if (island.Shape.Gives(index) is not Element.None and var gives)
        {
            if (!island.Puzzle.Solved)
                Carry(p, gives);
            return true;
        }
        if (!island.Puzzle.Touch(index, CurrentTick, p.State.Position, p.Carries.What))
            return true;
        if (p.Carries.What != Element.None)
            Carry(p, Element.None);
        p.LeftAMark = true;
        PuzzleChanged(on);
        return true;
    }
}
