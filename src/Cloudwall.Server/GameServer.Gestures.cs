using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>What people say to each other without words. It changes nothing by itself, but people on islands see it, see WorldCreatures.Manners.cs.</summary>
public sealed partial class GameServer
{
    private bool OnGesture(ServerPlayer p, ref PacketReader r)
    {
        var gesture = (Gesture)r.Byte();
        if (!r.Complete || !Enum.IsDefined(gesture))
            return false;
        if (gesture == Gesture.None)
        {
            EndGesture(p);
            return true;
        }
        // A little sooner than their own game lets them, as messages don't arrive evenly.
        if (CurrentTick < p.NextGestureTick || !Gestures.Allows(p.State))
            return true;
        p.NextGestureTick = CurrentTick + Gestures.RestTicks * 2 / 3;
        EndLine(p);
        (p.Gesture, p.GestureSince) = (gesture, CurrentTick);
        ShowGesture(p);
        return true;
    }

    /// <summary>Every tick.</summary>
    private void UpdateGesture(ServerPlayer p)
    {
        if (p.Gesture != Gesture.None && (!Gestures.Allows(p.State) || p.Gesture.Ticks() is > 0 and var ticks && CurrentTick - p.GestureSince >= ticks))
            EndGesture(p);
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
