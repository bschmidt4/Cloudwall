using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The puzzles on cloud islands, and the vaults that they open.</summary>
public sealed partial class GameServer
{
    /// <summary>One touch from someone must follow another by at least this.</summary>
    private const uint TouchTicks = SimConfig.TickRate / 5;
    /// <summary>Tablets have numbers from here on.</summary>
    public const int FirstTablet = ClientSession.FirstTablet;

    /// <summary>Lets runes go dark again a moment after a mistake.</summary>
    private void UpdatePuzzles()
    {
        foreach (var island in Islands?.All.Values ?? [])
            if (island.Puzzle.Update(CurrentTick))
            {
                Islands!.Changed = true;
                TellPuzzle(island);
            }
    }

    private void SendPuzzles(int peer)
    {
        foreach (var island in Islands?.All.Values ?? [])
        {
            WritePuzzle(island);
            Send(peer, Delivery.Reliable);
        }
    }

    private void TellPuzzle(WorldIslands.Island island)
    {
        WritePuzzle(island);
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
    }

    private void WritePuzzle(WorldIslands.Island island)
    {
        _writer.Begin(MessageType.IslandPuzzle).UInt16(island.Id);
        _writer.Bool(island.Puzzle.Wrong);
        _writer.Byte((byte)island.Puzzle.State.Length);
        foreach (byte s in island.Puzzle.State)
            _writer.Byte(s);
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
        Vector3 top = stones[index].At + new Vector3(0f, island.Shape.HeightOf(tablet) + 0.15f, 0f);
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
        if (!island.Puzzle.Touch(index, CurrentTick))
            return true;
        Islands.Changed = p.LeftAMark = true;
        TellPuzzle(island);
        if (!island.Puzzle.Solved)
            return true;
        // Everyone needs to know, or they would still walk into the door.
        Frames.Set(Islands.Open(on).Frame);
        WriteFrames();
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
        return true;
    }
}
