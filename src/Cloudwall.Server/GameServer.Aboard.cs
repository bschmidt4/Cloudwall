using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>What people do on cloud islands: leaving things behind, picking plants, and the chests in the ruins.</summary>
public sealed partial class GameServer
{
    /// <summary>What falls further than this from an island has missed it.</summary>
    private const float LongestDrop = 200f;

    /// <summary>The shape of the island someone is on, or null on land.</summary>
    private IslandShape? IslandOf(ServerPlayer p) => ShapeOf(p.State.Frame);

    private IslandShape? ShapeOf(ushort frame) => frame != 0 && Islands?.All.GetValueOrDefault(frame) is { } island ? island.Shape : null;

    /// <summary>
    /// Leaves things behind. On land they fall. On an island they lie on the ground below at once, because nothing rolls or slides there,
    /// or are lost to the void where there is none.
    /// </summary>
    private void Leave(ushort frame, Vector3 at, ItemStack[] contents, Vector3 velocity)
    {
        if (frame == 0)
            Objects!.Drop(at, contents, velocity);
        else if (_collision.Ray(at, at - new Vector3(0f, LongestDrop, 0f), out var ground))
            Objects!.DropAboard(frame, new ObjectPose(ground + new Vector3(0f, DropShape.Height / 2f, 0f) - Frames.PositionAt(frame, CurrentTick),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, Random.Shared.NextSingle() * MathF.Tau)), contents);
    }

    /// <summary>Fills the chests of islands that are new, and lets animals live on them.</summary>
    private void Settle()
    {
        if (Islands == null)
            return;
        foreach (var island in Islands.All.Values)
        {
            SettleHerd(island);
            if (Objects == null)
                continue;
            void Put(ChestSpot chest, ItemStack[] contents) =>
                Objects.AddAboard(island.Id, new ObjectPose(chest.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, chest.Yaw)), ObjectForm.Cache, contents);
            if (!island.Stocked)
            {
                island.Stocked = true;
                var dice = Dice.Secret(island.Secret, 2);
                foreach (var chest in island.Shape.Chests)
                    Put(chest, _options.Data.Treasure?.Ruins.Fill(ref dice) ?? []);
            }
            if (!island.Vaulted)
            {
                island.Vaulted = true;
                var dice = Dice.Secret(island.Secret, 3);
                Put(island.Shape.VaultChest, _options.Data.Treasure is { } treasure ? [.. treasure.Vault.Fill(ref dice), .. treasure.Essences.Fill(ref dice)] : []);
            }
        }
    }

    private void SendPicked(int peer)
    {
        foreach (var island in Islands?.All.Values ?? [])
            if (island.Gone != default)
            {
                WritePicked(island);
                Send(peer, Delivery.Reliable);
            }
    }

    private void WritePicked(WorldIslands.Island island)
    {
        _writer.Begin(MessageType.IslandGone).UInt16(island.Id);
        _writer.UInt64(island.Gone.Finds);
        _writer.UInt64(island.Gone.Plants);
    }

    /// <summary>Picks something up that lies or grows on the player's island. It never comes back.</summary>
    private void GatherAboard(ServerPlayer p, PropId id)
    {
        // Someone else may have been quicker.
        if (id.Island != p.State.Frame || Islands?.All.GetValueOrDefault(id.Island) is not { } island || island.Gone.Has(id.Index) || island.Shape.SmallAt(id.Index, _options.Data.Wild) is not { } find
            || !(Vector3.Distance(find.Position, p.State.Position + new Vector3(0f, 0.9f, 0f)) <= PickUpReach)
            || !Sees(p, p.World - p.State.Position + find.Position + new Vector3(0f, 0.3f, 0f))
            || _options.Data.YieldOf(find.Kind) is not { } gives || p.Pack.RoomFor(gives) < gives.Count)
            return;
        p.Pack.Add(gives);
        island.Gone = island.Gone.With(id.Index);
        Islands.Changed = p.LeftAMark = true;
        WritePicked(island);
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
        PackChanged(p);
    }

    /// <summary>The top of the leafy tree above someone, or null.</summary>
    private float? CrownOver(ServerPlayer p) => p.State.Frame == 0 ? _terrain?.Map.Flora.CrownOver(p.World) : IslandOf(p)?.CrownOver(p.State.Position);
}
