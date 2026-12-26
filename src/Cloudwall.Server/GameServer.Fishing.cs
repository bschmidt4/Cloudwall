using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Fishing. Nobody is told when or what will bite before it does.</summary>
public sealed partial class GameServer
{
    private bool HoldsRod(ServerPlayer p) => Fishing.CanFish(p.State) && p.Pack.KindIn(p.Hand)?.Tool == ToolKind.Rod;

    private bool OnCast(ServerPlayer p, ref PacketReader r)
    {
        float x = r.Single(), z = r.Single();
        if (!r.Complete)
            return false;
        if (_options.Data.Fishing is not { } rules || _terrain == null || p.Line.State != LineState.None || CurrentTick < p.NextCastTick || !HoldsRod(p)
            || Fishing.FloatAt(_terrain.Map, p.State, x, z, _collision, extra: 1f) is not { } at)
            return true;
        p.NextCastTick = CurrentTick + SimConfig.TickRate / 2;
        p.CastFrom = p.World;
        StopMaking(p);
        Wait(p, at, rules);
        return true;
    }

    private bool OnReel(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        // The rod may have been put away a moment ago.
        if (p.Line.State == LineState.Bite && HoldsRod(p) && _options.Data.Fishing is { } rules && _terrain != null)
        {
            bool night = _options.Data.Living is { } living && DayTime.Daylight(DayTime.At(DaySeconds, living.DayMinutes)) < 0.5f;
            if (rules.Pick(Fishing.IsRiver(_terrain.Map.Land, p.Line.Float), night, Random.Shared.NextSingle()) is { } caught)
                Land(p, caught.Item);
        }
        EndLine(p);
        return true;
    }

    private void Land(ServerPlayer p, ItemKind kind)
    {
        // The rod first. If it breaks, that makes room for the fish.
        WearTool(p);
        var fish = GameData.New(kind, 1);
        if (p.Pack.Add(fish) > 0)
            PackChanged(p);
        else
            Objects?.Drop(p.World + new Vector3(0f, 0.9f, 0f), [fish], default);
        _writer.Begin(MessageType.Caught).UInt16(kind.Index);
        Send(p.Peer, Delivery.Reliable);
    }

    private void Wait(ServerPlayer p, Vector3 at, FishRules rules)
    {
        p.LineUntil = CurrentTick + Seconds(rules.ShortestWait + Random.Shared.NextSingle() * (rules.LongestWait - rules.ShortestWait));
        SetLine(p, new FishingLine(LineState.Waiting, at));
    }

    private static uint Seconds(float seconds) => (uint)Math.Max(1f, seconds * SimConfig.TickRate);

    /// <summary>Every tick.</summary>
    private void UpdateLine(ServerPlayer p)
    {
        if (p.Line.State == LineState.None || _options.Data.Fishing is not { } rules)
            return;
        if (!HoldsRod(p) || p.Making != null || Vector3.Distance(p.World, p.CastFrom) > Fishing.Slack)
            EndLine(p);
        else if (CurrentTick < p.LineUntil)
            return;
        else if (p.Line.State == LineState.Waiting)
        {
            p.LineUntil = CurrentTick + Seconds(rules.BiteSeconds);
            SetLine(p, p.Line with { State = LineState.Bite });
        }
        else
        {
            // Too late, but there are more fish.
            Wait(p, p.Line.Float, rules);
        }
    }

    private void EndLine(ServerPlayer p)
    {
        if (p.Line.State != LineState.None)
            SetLine(p, default);
    }

    private void SetLine(ServerPlayer p, FishingLine line)
    {
        p.Line = line;
        WriteLine(p);
        Send(p.Peer, Delivery.Reliable);
        foreach (var other in _players.Values)
            if (other.Visible.ContainsKey(p.Id))
                Send(other.Peer, Delivery.Reliable);
    }

    private void WriteLine(ServerPlayer p)
    {
        _writer.Begin(MessageType.Fishing).VarUInt(p.Id);
        _writer.Byte((byte)p.Line.State);
        if (p.Line.State != LineState.None)
            _writer.Vector3(p.Line.Float);
    }
}
