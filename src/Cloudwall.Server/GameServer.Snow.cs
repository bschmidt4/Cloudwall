using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Snowballs. They hurt nobody and make nobody angry. People who live in the snow throw one back.</summary>
public sealed partial class GameServer
{
    /// <summary>Who is about to throw one back at whom, and when.</summary>
    private readonly List<(uint At, uint Thrower, uint Target)> _returns = [];
    /// <summary>How far they throw.</summary>
    private const float ThrowsBack = 28f;

    private bool OnFormSnow(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        if (_options.Data.Snowball is not { } kind || CurrentTick < p.NextSnowTick || p.Making != null || !Snowball.Fits(p.Pack, p.Hand) || !Snowball.CanForm(p.State, _collision, IslandOf(p)))
            return true;
        int had = p.Pack.Slots[p.Hand].Count, more = Math.Min(Snowball.Handful, kind.Stack - had);
        more = Math.Min(more, p.Pack.RoomFor(GameData.New(kind, more)));
        if (more <= 0)
            return true;
        p.NextSnowTick = CurrentTick + Snowball.Ticks - 3;
        // Into the hand, wherever else there is room
        p.Pack.Restore(p.Hand, GameData.New(kind, had + more));
        Learn(p, kind.Index);
        PackChanged(p);
        _writer.Begin(MessageType.SnowFormed).VarUInt(p.Id);
        foreach (var other in _byPeer.Values)
            if (other.Visible.ContainsKey(p.Id) && Vector3.Distance(other.World, p.World) < Snowball.Seen)
                Send(other.Peer, Delivery.Reliable);
        return true;
    }

    /// <summary>Melts what someone carries out of the snow. Call once per tick.</summary>
    private void Thaw(ServerPlayer p)
    {
        if ((CurrentTick + p.Id) % Snowball.MeltTicks != 0 || p.Pack.Endless || _options.Data.Snowball is not { } kind || RegionOf(p) == Biome.Mountains || p.Pack.CountOf(kind.Index) == 0)
            return;
        p.Pack.Spend(kind.Index, 1);
        PackChanged(p);
    }

    /// <summary>A snowball hits someone who lives there, or an animal.</summary>
    private void Pelt(ServerPlayer by, WorldCreatures.Creature c)
    {
        if (c.Party is not { } party || by.State.Frame != c.Frame)
            return;
        bool back = ShapeOf(c.Frame)?.Biome == Biome.Mountains && _options.Data.Snowball != null;
        if (HerdOf(c).Pelted(party, c, new Vector2(by.State.Position.X, by.State.Position.Z), CurrentTick, back) && back)
            _returns.Add((CurrentTick + WorldCreatures.FormsSnow, c.Id, by.Id));
    }

    /// <summary>Call once per tick.</summary>
    private void ThrowBack()
    {
        for (int i = _returns.Count - 1; i >= 0; i--)
        {
            var (when, thrower, target) = _returns[i];
            if (CurrentTick < when)
                continue;
            _returns.RemoveAt(i);
            if (CreatureOf(thrower) is not { } c || !_players.TryGetValue(target, out var p) || p.State.Frame != c.Frame || !HerdOf(c).ThrowsSnow(c, new Vector2(p.State.Position.X, p.State.Position.Z), CurrentTick))
                continue;
            Vector3 from = PlaceOf(c, CurrentTick, CurrentTick) + new Vector3(0f, 1.7f, 0f), to = p.World + new Vector3(0f, 1.1f, 0f);
            if (Vector3.Distance(from, to) > ThrowsBack)
                continue;
            // Now and then they miss.
            float Off() => (Random.Shared.NextSingle() - 0.5f) * Vector3.Distance(from, to) * 0.12f;
            // Both of them move along with the island, and so does the ball.
            var along = Frames.At(c.Frame, CurrentTick).VelocityAt(from);
            Launch(null, 0, ArrowFlight.Launch(CurrentTick - 1, from, Snowball.Lob(from, to + new Vector3(Off(), Off() * 0.5f, Off())) + along), new Shot(_options.Data.Snowball!, 0f, ShotLook.Snow, Orb: Snowball.Flies));
        }
    }
}
