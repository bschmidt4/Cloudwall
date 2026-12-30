using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Flutes that people play. Everyone who sees them hears that, and people on islands dance to it.</summary>
public sealed partial class GameServer
{
    private static bool OnPlayNote(ServerPlayer p, ref PacketReader r)
    {
        byte note = r.Byte();
        if (!r.Complete || note > Flute.Notes)
            return false;
        // The latest counts, however many arrive at once, so nobody can flood others and none is stuck.
        p.NoteWish = note;
        return true;
    }

    /// <summary>Every tick.</summary>
    private void UpdateNote(ServerPlayer p)
    {
        if (p.Note == 0 && p.NoteWish == 0)
            return;
        bool may = p.Pack.KindIn(p.Hand) is { Flute: true } && Flute.Allows(p.State);
        // It stops for good, until they begin again.
        bool ends = p.NoteWish != 0 && !may;
        if (ends)
            p.NoteWish = 0;
        if (p.Note != 0)
            p.LastNoteTick = CurrentTick;
        if (p.NoteWish != p.Note && (p.NoteWish == 0 || CurrentTick >= p.NextNoteTick))
        {
            if (p.NoteWish != 0)
                p.Tune = CurrentTick - p.LastNoteTick > Flute.LingersTicks ? 1 : p.Tune + 1;
            (p.Note, p.NextNoteTick) = (p.NoteWish, CurrentTick + Flute.EveryTicks);
            ShowNote(p);
        }
        if (ends)
        {
            _writer.Begin(MessageType.NotePlayed).VarUInt(p.Id);
            _writer.Byte(0);
            Send(p.Peer, Delivery.Reliable);
        }
        if (p.Note != 0 && p.Tune >= Flute.Tune && CurrentTick % 15 == 0)
            (p.State.Frame == 0 ? Creatures : HerdOn(p.State.Frame))?.Enchant(new Vector2(p.State.Position.X, p.State.Position.Z), CurrentTick);
    }

    private void ShowNote(ServerPlayer p)
    {
        WriteNote(p);
        foreach (var other in _byPeer.Values)
            if (other.Visible.ContainsKey(p.Id))
                Send(other.Peer, Delivery.Reliable);
    }

    private void WriteNote(ServerPlayer p)
    {
        _writer.Begin(MessageType.NotePlayed).VarUInt(p.Id);
        _writer.Byte(p.Note);
    }
}
