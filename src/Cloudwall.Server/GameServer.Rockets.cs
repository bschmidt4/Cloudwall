using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Rockets that burst into stars. They hurt nobody. But everyone sees them, and people on islands are pleased.</summary>
public sealed partial class GameServer
{
    private readonly List<(uint Bursts, uint By, ushort Frame, Vector3 At)> _rockets = [];

    private bool OnLightRocket(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        if (p.State is not { Burden: Burden.None, Swimming: false, Climbing: false, Down: 0 } || !p.State.Grounded || !Holds(p, slot, item) || !_options.Data.Items[item].Rocket)
            return true;
        if (_rockets.Count(o => o.By == p.Id) >= Rocket.Most)
        {
            Refuse(p, BuildProblem.Littered);
            return true;
        }
        // Beside them if there is a wall ahead
        var at = p.State.Position + new Vector3(-MathF.Sin(p.State.Facing), 0f, -MathF.Cos(p.State.Facing)) * Rocket.Ahead;
        var on = Frames.At(p.State.Frame, CurrentTick);
        if (!Sees(p, on.ToWorld(at + new Vector3(0f, 0.6f, 0f))))
            at = p.State.Position;
        var world = on.ToWorld(at);
        if (Underground(p.World) || _collision.WallBetween(world + new Vector3(0f, 0.6f, 0f), world + new Vector3(0f, Rocket.Sky, 0f)))
        {
            Refuse(p, BuildProblem.NeedsSky);
            return true;
        }
        p.Pack.UseUp(slot);
        PackChanged(p);
        var rocket = new Rocket((uint)Random.Shared.Next());
        _rockets.Add((CurrentTick + Rocket.FuseTicks + Rocket.FlightTicks, p.Id, p.State.Frame, at));
        _writer.Begin(MessageType.RocketLit).UInt16(item);
        _writer.UInt16(p.State.Frame);
        _writer.Vector3(at);
        // Some see it from further away than the ship it stands on.
        _writer.Vector3(world);
        _writer.VarUInt(Rocket.FuseTicks);
        _writer.UInt32(rocket.Seed);
        SendAround(world, Rocket.Seen);
        return true;
    }

    /// <summary>Call once per tick.</summary>
    private void BurstRockets()
    {
        for (int i = _rockets.Count - 1; i >= 0; i--)
            if (CurrentTick >= _rockets[i].Bursts)
            {
                var (_, _, frame, at) = _rockets[i];
                _rockets.RemoveAt(i);
                (frame == 0 ? Creatures : HerdOn(frame))?.Delight(new Vector2(at.X, at.Z), CurrentTick);
            }
    }
}
