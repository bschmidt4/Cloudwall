using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>What people say to each other without words. It changes nothing by itself, but people on islands see it, see WorldCreatures.Manners.cs.</summary>
public sealed partial class GameServer
{
    /// <summary>For how long someone who isn't ready for a gesture yet may still get there.</summary>
    private const uint WishTicks = SimConfig.TickRate;

    private bool OnGesture(ServerPlayer p, ref PacketReader r)
    {
        var gesture = (Gesture)r.Byte();
        if (!r.Complete || !Enum.IsDefined(gesture))
            return false;
        if (gesture == Gesture.None)
        {
            p.GestureWish = Gesture.None;
            EndGesture(p);
            return true;
        }
        // Their own game may be ahead by the last steps before they stood still.
        (p.GestureWish, p.WishedUntil) = (gesture, CurrentTick + WishTicks);
        return true;
    }

    /// <summary>Every tick.</summary>
    private void UpdateGesture(ServerPlayer p)
    {
        Begin(p);
        if (p.Gesture != Gesture.None && (!Gestures.Allows(p.State) || p.Gesture.Ticks() is > 0 and var ticks && CurrentTick - p.GestureSince >= ticks))
            EndGesture(p);
    }

    private void Begin(ServerPlayer p)
    {
        if (p.GestureWish == Gesture.None)
            return;
        // A little sooner than their own game lets them, as messages don't arrive evenly.
        if (CurrentTick >= p.NextGestureTick && Gestures.Allows(p.State))
        {
            p.NextGestureTick = CurrentTick + Gestures.RestTicks * 2 / 3;
            EndLine(p);
            (p.Gesture, p.GestureSince, p.GestureWish) = (p.GestureWish, CurrentTick, Gesture.None);
            ShowGesture(p);
        }
        else if (CurrentTick >= p.WishedUntil)
        {
            // Or they would see themselves do it, and nobody else would.
            p.GestureWish = p.Gesture = Gesture.None;
            ShowGesture(p);
            Send(p.Peer, Delivery.Reliable);
        }
    }

    /// <summary>Whoever is taken out of the world, or flies without a body, says and plays nothing more.</summary>
    private void FallSilent(ServerPlayer p)
    {
        p.GestureWish = Gesture.None;
        EndGesture(p, tell: true);
        p.NoteWish = 0;
        if (p.Note == 0)
            return;
        p.Note = 0;
        ShowNote(p);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <param name="tell">Whether they have to be told as well, because their own game can't know.</param>
    private void EndGesture(ServerPlayer p, bool tell = false)
    {
        if (p.Gesture == Gesture.None)
            return;
        p.Gesture = Gesture.None;
        ShowGesture(p);
        if (tell)
            Send(p.Peer, Delivery.Reliable);
    }

    private void ShowGesture(ServerPlayer p)
    {
        WriteGesture(p);
        foreach (var other in _byPeer.Values)
            if (other.Visible.ContainsKey(p.Id))
                Send(other.Peer, Delivery.Reliable);
    }

    private void WriteGesture(ServerPlayer p)
    {
        _writer.Begin(MessageType.Gestured).VarUInt(p.Id);
        _writer.Byte((byte)p.Gesture);
    }
}
