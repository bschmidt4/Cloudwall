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
    /// Leaves things behind. They fall, and roll until they come to rest. Off the edge of an island they are lost to the void.
    /// </summary>
    /// <param name="lies">How they are turned at first, if that matters.</param>
    /// <returns>The object they are in now, or 0.</returns>
    internal uint Leave(ushort frame, Vector3 at, ItemStack[] contents, Vector3 velocity, Quaternion? lies = null)
    {
        if (frame == 0)
            return OntoShip(at, velocity) is { } meets ? LetFall(meets.Ship, meets.At, contents) : Objects!.Drop(at, contents, velocity, lies);
        if (!_collision.Ray(at, at - new Vector3(0f, LongestDrop, 0f), out var ground, out ushort ship))
            return 0;
        // Nothing falls there, so whether it lands in a pot has to be known beforehand.
        if (contents is [var one] && Objects!.PotAt(ground) is not 0 and var fire)
        {
            var left = IntoPot(fire, one);
            if (left.Count == 0)
                return 0;
            contents = [left];
        }
        // What misses the deck of a ship may still land on something below it.
        if ((frame = Frames.FrameOf(ground, ship, frame, CurrentTick)) == 0)
            return Objects!.Drop(ground + new Vector3(0f, DropShape.Height, 0f), contents, default);
        var under = Frames.At(frame, CurrentTick);
        return Objects!.ThrowAboard(frame, under.ToLocal(at), contents, under.In(velocity), lies is { } turned ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, -under.Yaw) * turned : null);
    }

    /// <summary>Everything bursts out of whoever died there and flies apart, each thing for itself.</summary>
    /// <returns>The objects that all of it is in now.</returns>
    private uint[] Burst(ushort frame, Vector3 at, IReadOnlyList<ItemStack> things)
    {
        if (things.Count == 0 || Objects == null)
            return [];
        // The world is full, so all of it stays together.
        if (!RoomFor(things.Count))
            return [.. things.Chunk(GameData.MaxSlots).Select(some => Leave(frame, at, some, default)).Where(id => id != 0)];
        var all = new List<uint>();
        // On islands and ships it is not far to the edge.
        float first = Random.Shared.NextSingle() * MathF.Tau, force = frame == 0 ? 1f : 0.55f;
        var middle = Frames.At(frame, CurrentTick).Middle;
        for (int i = 0; i < things.Count; i++)
        {
            (float sin, float cos) = MathF.SinCos(first + i * 2.4f);
            float far = 0.2f + 0.35f * MathF.Sqrt((i + 0.5f) / things.Count), speed = (0.8f + 1.8f * Random.Shared.NextSingle()) * force;
            var from = at + new Vector3(sin * far, 0.1f * (i % 4), cos * far);
            if (_collision.WallBetween(at, from) || ShapeOf(frame) is { } shape && float.IsNaN(shape.GroundAt(from.X - middle.X, from.Z - middle.Z)))
                from = at;
            if (Leave(frame, from, [things[i]], new Vector3(sin * speed, 2f + 1.6f * Random.Shared.NextSingle(), cos * speed)) is not 0 and var id)
                all.Add(id);
        }
        return [.. all.Where(id => Objects.ContentsOf(id) != null)];
    }

    /// <summary>
    /// Where something that is thrown from the land or in the air meets a ship first, or null. Loose things fall through ships, so it has to be known
    /// beforehand. From higher up a ship is somewhere else by the time that it would land.
    /// </summary>
    private (ushort Ship, Vector3 At)? OntoShip(Vector3 at, Vector3 velocity)
    {
        const float step = 0.1f, seconds = 2f, gravity = 15.7f, near = 80f;
        if (!_ships.Values.Any(s => Vector3.Distance(Under(s).Middle, at) < near))
            return null;
        for (float t = 0f; t < seconds; t += step)
        {
            Vector3 next = at + velocity * step;
            if (next != at && _collision.Ray(at, next, out var hit, out ushort ship))
                // From just before it, or what hits the side of a hull would end up inside of it.
                return ship == 0 ? null : (ship, hit - Vector3.Normalize(next - at) * 0.1f);
            (at, velocity) = (next, velocity - new Vector3(0f, gravity * step, 0f));
        }
        return null;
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
            bool fresh = !island.Stocked;
            var looks = Dice.Secret(island.Secret, 21);
            void Put(ChestSpot chest, ItemStack[] contents) =>
                Objects.AddAboard(island.Id, new ObjectPose(chest.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, chest.Yaw)), ChestFor(ChestLook.PlaceOf(island.Shape), contents, ref looks), contents);
            if (!island.Stocked)
            {
                island.Stocked = island.Arranged = true;
                var dice = Dice.Secret(island.Secret, 2);
                var style = Craftwork.Of(island.Frame.ShapeSeed, island.Shape.Far);
                foreach (var chest in island.Shape.Chests)
                    Put(chest, _options.Data.Treasure?.ForRuin(island.Shape.Far, ref dice, style) ?? []);
                SettleWreck(island);
                SettleHoard(island);
            }
            if (!island.Arranged)
            {
                island.Arranged = true;
                Rearrange(island);
            }
            if (!island.Vaulted)
            {
                island.Vaulted = true;
                var dice = Dice.Secret(island.Secret, 3);
                if (island.Shape.HasVault)
                    Put(island.Shape.VaultChest, _options.Data.Treasure?.ForVault(island.Shape.Far, island.Shape.Puzzle == PuzzleKind.Voices, ref dice, Craftwork.Of(island.Frame.ShapeSeed, island.Shape.Far)) ?? []);
            }
            LockChests(island);
            DressChests(island);
            if (fresh)
                HideMimics(island);
        }
    }

    /// <summary>
    /// Towns change a little from one version of the game to the next. Chests that were saved before that go to where they belong now, with whatever
    /// is still in them. Otherwise they could stand inside of a wall.
    /// </summary>
    private void Rearrange(WorldIslands.Island island)
    {
        const float same = 0.2f;
        if (island.Shape.Town == null)
            return;
        var astray = Objects!.Aboard(island.Id).Where(id => Objects.FormOf(id)?.Kind == ObjectKind.Cache && !Objects.IsProp(id)).Order().ToList();
        var free = new List<ChestSpot>();
        foreach (var spot in island.Shape.Chests)
            if (astray.FindIndex(id => Vector3.Distance(Objects.PlaceAboard(id), spot.At) < same) is >= 0 and var i)
                astray.RemoveAt(i);
            else
                free.Add(spot);
        foreach (uint id in astray)
        {
            if (free.Count == 0)
                return;
            var spot = free.MinBy(f => Vector3.Distance(f.At, Objects.PlaceAboard(id)));
            free.Remove(spot);
            Objects.Move(id, island.Id, new ObjectPose(spot.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, spot.Yaw)));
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
        SendNear(island.Id);
        PackChanged(p);
    }

    /// <summary>The top of the leafy tree above someone, or null.</summary>
    private float? CrownOver(ServerPlayer p) => p.State.Frame == 0 ? _terrain?.Map.Flora.CrownOver(p.World) : IslandOf(p)?.CrownOver(p.State.Position);
}
