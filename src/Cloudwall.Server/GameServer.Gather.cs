using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Tools in hand, felling trees, cutting logs, breaking boulders and picking up what lies around.</summary>
public sealed partial class GameServer
{
    /// <summary>Clients draw trees this many tiles away, so they must know which ones are gone.</summary>
    private const int PropRange = 12;
    private const uint WorkedTicks = GatherRules.ForgetMinutes * 60 * SimConfig.TickRate;
    /// <summary>How far away the hits on something can be seen.</summary>
    private const float StruckRange = 60f;
    /// <summary>How far to the side of the notch still counts.</summary>
    private const float NotchWidth = 22f * MathF.PI / 180f;
    /// <summary>Room for everything that one tree or boulder turns into.</summary>
    private const int MostPieces = 6;

    private sealed class Work
    {
        public float Done;
        public float? Notch;
        public uint LastTick;
    }

    private readonly Dictionary<PropId, Work> _workedProps = [];
    private readonly Dictionary<uint, Work> _workedObjects = [];

    // --- In hand --------------------------------------------------------------------------------

    private static (uint Hand, uint Shoulder, uint Head, uint Body, uint Arm, Ridden? Rides) HeldCode(ServerPlayer p)
    {
        static uint Code(in ItemStack stack) => stack.Empty ? 0u : stack.Item + 1u;
        return (p.Pack.KindIn(p.Hand) is { } held ? held.Index + 1u : 0u, Code(p.Shoulder), Code(p.Pack.Worn[0]), Code(p.Pack.Worn[1]), Code(p.Pack.Worn[2]), RiddenBy(p));
    }

    private bool OnHold(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        if (!r.Complete || slot >= Pack.HandSlots)
            return false;
        p.Hand = slot;
        return true;
    }

    /// <summary>
    /// Shows others what a player has in their hand and wears, if that changed. Called now and then rather than after each change, so
    /// that nobody can flood everyone nearby by switching quickly.
    /// </summary>
    private void ShowHeld(ServerPlayer p)
    {
        var held = HeldCode(p);
        if (held == p.ShownHeld)
            return;
        p.ShownHeld = held;
        _writer.Begin(MessageType.Held).VarUInt(p.Id);
        _writer.VarUInt(held.Hand);
        _writer.VarUInt(held.Shoulder);
        _writer.VarUInt(held.Head);
        _writer.VarUInt(held.Body);
        _writer.VarUInt(held.Arm);
        Ridden.Write(_writer, held.Rides);
        Send(p.Peer, Delivery.Reliable);
        foreach (var other in _players.Values)
            if (other.Visible.ContainsKey(p.Id))
                Send(other.Peer, Delivery.Reliable);
    }

    private void WearTool(ServerPlayer p) => WearOut(p, p.Hand);

    /// <summary>Uses something up a little that someone holds or wears.</summary>
    private void WearOut(ServerPlayer p, int slot)
    {
        if (p.Pack.All[slot] is not { Empty: false } stack || _options.Data.Items[stack.Item] is not { Uses: > 0 } tool)
            return;
        if (p.Pack.Use(slot))
        {
            _writer.Begin(MessageType.ToolBroke).UInt16(tool.Index);
            Send(p.Peer, Delivery.Reliable);
        }
        PackChanged(p);
    }

    // --- Swinging -------------------------------------------------------------------------------

    /// <summary>
    /// Works on whatever is nearest in front, if the tool in hand suits it. An axe cuts logs once they lie still, and anything
    /// else pushes them. An axe never does, or holding the button would knock away the logs it just cut.
    /// </summary>
    /// <param name="aim">From them to the person they aim at, if any. Then only what stands or lies between the two counts.</param>
    /// <returns>Whether there was any such thing.</returns>
    private bool Swing(ServerPlayer p, Vector3 forward, Vector3? aim)
    {
        float reach = aim?.Length() ?? AttackReach;
        var item = Objects?.InFront(p.World, forward, reach, at => Sees(p, at));
        var prop = _terrain?.Map.Flora.InFront(p.World, forward, reach);
        if (prop is { } hidden && !Sees(p, NearSide(hidden.Prop, p.World)))
            prop = null;
        if (aim is { } line)
        {
            if (prop is { } aside && Gap(line, p.World, at => aside.Prop.Position) > aside.Prop.Radius)
                prop = null;
            if (item is { } beside && Objects!.PoseOf(beside.Id) is { } pose && Objects.FormOf(beside.Id) is { } form
                && Gap(line, p.World, at => form.Nearest(pose, at)) > form.Radius)
                item = null;
        }
        if (SwingAtPiece(p, MathF.Min(prop?.Distance ?? float.MaxValue, item?.Distance ?? (aim != null ? reach : float.MaxValue))))
            return true;
        // Rock is behind anything that lies in front of it.
        if (SwingAtRock(p, forward, item?.Distance ?? reach))
            return true;
        if (item == null && prop == null)
            return false;
        var tool = p.Pack.KindIn(p.Hand);
        if (item is { } o && !(prop?.Distance < o.Distance))
        {
            if (tool is { Tool: ToolKind.Axe } && _options.Data.Gathering is { } rules)
            {
                if (!Objects!.IsMoving(o.Id))
                    Cut(p, o.Id, tool, rules);
                return true;
            }
            if (Objects!.FormOf(o.Id)?.Kind != ObjectKind.Log)
                return false;
            Objects.Roll(o.Id, forward);
            return true;
        }
        if (prop is var (id, target, _) && tool?.Tool == (target.IsTree ? ToolKind.Axe : ToolKind.Pick) && _options.Data.Gathering is { } gathering)
        {
            StrikeProp(p, id, target, forward, tool, gathering);
            return true;
        }
        return false;
    }

    /// <summary>How close a line over the ground comes to something, seen from above.</summary>
    /// <param name="nearest">The point of it that is closest to another.</param>
    private static float Gap(Vector3 line, Vector3 from, Func<Vector3, Vector3> nearest)
    {
        const int steps = 8;
        float least = float.MaxValue;
        for (int i = 0; i <= steps; i++)
        {
            Vector3 at = from + line * i / steps;
            least = MathF.Min(least, ((nearest(at) - at) with { Y = 0f }).Length());
        }
        return least;
    }

    /// <summary>Where a swing meets a tree or boulder.</summary>
    private static Vector3 NearSide(in Prop prop, Vector3 feet)
    {
        Vector3 away = (feet - prop.Position) with { Y = 0f };
        float far = away.Length();
        return prop.Position with { Y = feet.Y + 0.9f } + (far > prop.Radius ? away * (prop.Radius / far) : away);
    }

    private bool RoomFor(int more) => Objects != null && Objects.Count + more <= MaxLooseObjects;

    private static Work Begin<T>(Dictionary<T, Work> all, T id, uint tick) where T : notnull
    {
        if (!all.TryGetValue(id, out var work) || tick - work.LastTick > WorkedTicks)
            all[id] = work = new Work();
        work.LastTick = tick;
        return work;
    }

    private void ForgetOldWork()
    {
        foreach (var (id, work) in _workedProps)
            if (CurrentTick - work.LastTick > WorkedTicks)
                _workedProps.Remove(id);
        foreach (var (id, work) in _workedObjects)
            if (CurrentTick - work.LastTick > WorkedTicks || Objects?.FormOf(id) == null)
                _workedObjects.Remove(id);
        foreach (var (id, work) in _workedRock)
            if (CurrentTick - work.LastTick > WorkedTicks)
                _workedRock.Remove(id);
    }

    private void StrikeProp(ServerPlayer p, PropId id, in Prop target, Vector3 forward, ItemKind tool, GatherRules rules)
    {
        if (!RoomFor(MostPieces))
        {
            RefuseNowAndThen(p, BuildProblem.Littered);
            return;
        }
        var work = Begin(_workedProps, id, CurrentTick);
        float side = MathF.Atan2(p.World.X - target.Position.X, p.World.Z - target.Position.Z);
        bool onNotch = work.Notch is { } notch && MathF.Abs(MathF.IEEERemainder(side - notch, MathF.Tau)) < NotchWidth;
        work.Done += tool.Power * (onNotch ? rules.NotchCounts : 1);
        float progress = work.Done / rules.HitsFor(target);
        // The next one is a step to the left or right, so the quickest way is to keep moving around.
        float step = (35f + Random.Shared.NextSingle() * 30f) * MathF.PI / 180f;
        work.Notch = MathF.IEEERemainder(side + (Random.Shared.Next(2) == 0 ? step : -step), MathF.Tau);
        SendStruck(p, new StruckInfo(p.Id, id, 0, progress, progress < 1f ? work.Notch : null, onNotch));
        WearTool(p);
        if (progress < 1f)
            return;
        _workedProps.Remove(id);
        RemoveProp(id);
        // Whatever lay on it or leaned on it should fall.
        float half = target.IsTree ? Prop.TrunkHeight * target.Scale / 2f : 0f;
        Objects!.WakeNear(target.Position + new Vector3(0f, half, 0f), MathF.Max(half, target.Radius) + 0.5f);
        if (target.IsTree)
            Fell(target, forward);
        else
            Break(target, rules);
    }

    /// <summary>Turns a standing tree into a trunk that topples away from whoever felled it.</summary>
    private void Fell(in Prop tree, Vector3 forward)
    {
        const float spin = 0.4f;
        var form = ObjectForm.TrunkOf(tree);
        uint trunk = Objects!.Add(new ObjectPose(tree.Position + new Vector3(0f, form.Reach + 0.02f, 0f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, tree.Yaw)), resting: false, form);
        Objects.Push(trunk, forward * (spin * form.Reach), Vector3.Cross(Vector3.UnitY, forward) * spin);
    }

    private void Break(in Prop boulder, GatherRules rules)
    {
        int left = rules.StonesFrom(boulder);
        for (int i = 0; i < 3 && left > 0; i++)
        {
            int count = (left + 2 - i) / (3 - i);
            (float sin, float cos) = MathF.SinCos(boulder.Yaw + i * MathF.Tau / 3f);
            Objects!.Drop(boulder.Position + new Vector3(sin * 0.4f, 0.6f, cos * 0.4f), [new ItemStack(rules.Stone.Index, (ushort)count)],
                new Vector3(sin * 1.5f, 2f, cos * 1.5f));
            left -= count;
        }
        var region = _terrain!.Map.Land.BiomeAt((int)MathF.Floor(boulder.Position.X), (int)MathF.Floor(boulder.Position.Z));
        if (_options.Data.Minerals?.Boulders.TryGetValue(region, out var also) == true)
            foreach (var (item, least, most, chance) in also)
                if (Random.Shared.NextSingle() < chance)
                    Objects!.Drop(boulder.Position + new Vector3(0f, 0.9f, 0f), [new ItemStack(item.Index, (ushort)Random.Shared.Next(least, most + 1))], new Vector3(0f, 2f, 0f));
    }

    /// <summary>Cuts a trunk into logs, or a log into planks.</summary>
    private void Cut(ServerPlayer p, uint id, ItemKind tool, GatherRules rules)
    {
        var form = Objects!.FormOf(id)!.Value;
        // A log makes way for its planks, so even a full world can be cleared.
        if (form.Kind != ObjectKind.Log && !RoomFor(form.Logs + 2))
        {
            RefuseNowAndThen(p, BuildProblem.Littered);
            return;
        }
        Objects.Touch(id);
        var work = Begin(_workedObjects, id, CurrentTick);
        work.Done += tool.Power;
        float progress = work.Done / rules.HitsFor(form);
        SendStruck(p, new StruckInfo(p.Id, null, id, progress, null, false));
        WearTool(p);
        if (progress < 1f)
            return;
        _workedObjects.Remove(id);
        var pose = Objects.PoseOf(id)!.Value;
        Objects.Remove(id);
        if (form.Kind == ObjectKind.Log)
        {
            Objects.Drop(pose.Position + new Vector3(0f, 0.2f, 0f), [new ItemStack(rules.Plank.Index, (ushort)rules.PlanksPerLog)], default);
            return;
        }
        // Logs can't go in a pack, so making some counts as having held one.
        Learn(p, rules.Log.Index);
        Vector3 along = Vector3.Transform(Vector3.UnitY, pose.Rotation);
        for (int i = 0; i < form.Logs; i++)
            Objects.Add(pose with { Position = pose.Position + along * ((i - (form.Logs - 1) / 2f) * LogShape.Length) }, resting: false);
        // The branches come from the crown.
        Objects.Drop(pose.Position + along * (form.Reach - 1f) + new Vector3(0f, 0.7f, 0f),
            [new ItemStack(rules.Branch.Index, (ushort)rules.BranchesPerTree)], default);
        if (_options.Data.Forest is { SeedsPerTree: > 0 } forest && forest.Of(form.Tree) is { } seed)
            Objects.Drop(pose.Position + along * (form.Reach - 2.6f) + new Vector3(0f, 0.7f, 0f), [new ItemStack(seed.Item.Index, (ushort)forest.SeedsPerTree)], default);
    }

    private void SendStruck(ServerPlayer by, in StruckInfo struck)
    {
        _writer.Begin(MessageType.Struck);
        struck.Write(_writer);
        foreach (var p in _players.Values)
            if (p == by || (p.Visible.ContainsKey(by.Id) && Vector3.DistanceSquared(p.World, by.World) < StruckRange * StruckRange))
                Send(p.Peer, Delivery.Reliable);
    }

    // --- What is gone ---------------------------------------------------------------------------

    private bool OnGather(ServerPlayer p, ref PacketReader r)
    {
        var id = PropId.Read(ref r);
        if (!r.Complete || id.Index is < Prop.FirstFind or >= Prop.Spots)
            return false;
        if (id.Island != 0)
        {
            GatherAboard(p, id);
            return true;
        }
        var (x, z) = TerrainMap.TileOf((int)MathF.Floor(p.World.X), (int)MathF.Floor(p.World.Z));
        // Checked first, so that nobody can make the server work out distant tiles. Someone else may have been quicker.
        if (_terrain == null || p.State.Frame != 0
            || Math.Abs(id.TileX - x) > 1 || Math.Abs(id.TileZ - z) > 1 || _terrain.Map.Flora.Find(id) is not { } find)
            return true;
        // It lies on the ground as it is now, which may have been dug.
        Vector3 at = find.Position with { Y = _terrain.Map.StandingHeightAt(find.Position.X, find.Position.Z) };
        if (!(Vector3.Distance(at, p.World + new Vector3(0f, 0.9f, 0f)) <= PickUpReach) || !Sees(p, at + new Vector3(0f, 0.3f, 0f)))
            return true;
        // All or nothing, or what doesn't fit would be lost.
        if (_options.Data.YieldOf(find.Kind) is not { } gives || p.Pack.RoomFor(gives) < gives.Count)
            return true;
        p.Pack.Add(gives);
        if (find.IsPlant)
            PickPlant(id);
        else if (_options.Data.Forest != null)
            PickUntil(id, Clock() + BackAfter(id));
        else
            RemoveProp(id);
        PackChanged(p);
        return true;
    }

    private static bool InPropRange((int X, int Z) a, (int X, int Z) b) => Math.Abs(a.X - b.X) <= PropRange && Math.Abs(a.Z - b.Z) <= PropRange;

    private void RemoveProp(PropId id)
    {
        bool grewLater = _terrain!.Map.Flora.NewAt(id) != null;
        // Someone may sleep on a rock.
        if (_terrain.Map.Flora.At(id) is { Kind: PropKind.Rock } rock)
            Unsettle(rock.Position, rock.Radius + 0.5f);
        _terrain.Map.Flora.Remove(id);
        if (grewLater)
            TreeChanged(id);
        SendGone(id.Tile);
    }

    private void SendGone((int X, int Z) tile)
    {
        _writer.Begin(MessageType.PropsGone).VarUInt(1);
        WriteGone(tile);
        foreach (var p in _players.Values)
            if (p.PropsFrom is { } from && InPropRange(from, tile))
                Send(p.Peer, Delivery.Reliable);
    }

    // --- Plants ---------------------------------------------------------------------------------

    private const int RegrowEveryTicks = 10 * SimConfig.TickRate;

    private void PickPlant(PropId id) => PickUntil(id, Clock() + BackAfter(id));

    private void PickUntil(PropId id, long ready)
    {
        _terrain!.Pick(id, ready);
        SendGone(id.Tile);
    }

    /// <summary>Lets picked plants, branches and stones come back, except where someone has built since. Those try again later.</summary>
    private void Regrow()
    {
        if (_terrain == null || (_options.Data.Wild == null && _options.Data.Forest == null))
            return;
        long now = Clock();
        var changed = new HashSet<(int, int)>();
        foreach (var id in _terrain.Ripe(now, BackAfter))
            if (_terrain.Map.Flora.At(id) is { } plant && Covered(plant))
                _terrain.Pick(id, now + BackAfter(id));
            else
            {
                _terrain.Regrow(id);
                changed.Add(id.Tile);
            }
        foreach (var tile in changed)
            SendGone(tile);
    }

    /// <summary>Whether there is a floor or stairs where a plant grows, or no ground any more.</summary>
    private bool Covered(in Prop plant)
    {
        var map = _terrain!.Map;
        int x = (int)MathF.Round(plant.Position.X), z = (int)MathF.Round(plant.Position.Z);
        return map.BuiltAbove?.Invoke(x, z) == true || map.BuiltOver?.Invoke(x, z) == true || float.IsNaN(map.HeightAt(plant.Position.X, plant.Position.Z));
    }

    /// <summary>Clears away plants under something that was just built or dug, or they would stick out of the floor or float over the stairs.</summary>
    private void ClearPlants(in GroundRect r)
    {
        ClearCrops(r);
        ClearSeedlings(r);
        var (x0, z0) = TerrainMap.TileOf(r.MinX, r.MinZ);
        var (x1, z1) = TerrainMap.TileOf(r.MaxX, r.MaxZ);
        var flora = _terrain!.Map.Flora;
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                // Branches and stones only where the ground is gone.
                foreach (var find in flora.FindsIn((x, z)))
                    if (find.Position is var at && at.X >= r.MinX && at.X <= r.MaxX && at.Z >= r.MinZ && at.Z <= r.MaxZ && flora.Stands((x, z), find) && float.IsNaN(_terrain.Map.HeightAt(at.X, at.Z)))
                        PickPlant(new PropId((short)x, (short)z, find.Index));
                foreach (var plant in flora.PlantsIn((x, z)))
                    if (plant.Position is var at && at.X >= r.MinX && at.X <= r.MaxX && at.Z >= r.MinZ && at.Z <= r.MaxZ && flora.Stands((x, z), plant) && Covered(plant))
                        PickPlant(new PropId((short)x, (short)z, plant.Index));
            }
    }

    private void ClearPlantsAround(Vector3 piece) =>
        ClearPlants(new GroundRect((int)MathF.Floor(piece.X) - 4, (int)MathF.Floor(piece.Z) - 4, (int)MathF.Ceiling(piece.X) + 4, (int)MathF.Ceiling(piece.Z) + 4));

    /// <summary>Clears plants under everything that a saved world already had, because the rules may let more grow than before.</summary>
    private void ClearPlantsOnLoad()
    {
        if (_terrain == null || Builds == null || _options.Data.Wild == null)
            return;
        foreach (var building in Builds.Buildings.Values)
            foreach (var piece in building.Pieces)
                ClearPlantsAround(building.MiddleOf(piece.Shape, piece.At));
        foreach (var c in _terrain.Map.Cellars)
            ClearPlants(new GroundRect(c.MinX, c.MinZ, c.MaxX, c.MaxZ));
    }

    /// <summary>Everything about a tile that is no longer as it was when the world was made.</summary>
    private void WriteGone((int X, int Z) tile)
    {
        var gone = _terrain!.Map.Flora.GoneIn(tile);
        _writer.Int16((short)tile.X);
        _writer.Int16((short)tile.Z);
        _writer.UInt64(gone.Rooted);
        _writer.UInt64(gone.Finds);
        _writer.UInt64(gone.Plants);
        var trees = _terrain.Map.Flora.NewIn(tile);
        _writer.VarUInt((uint)trees.Count);
        foreach (var t in trees)
        {
            _writer.Byte(t.Index);
            _writer.Byte((byte)((int)t.Kind | (t.Grown ? 0x80 : 0)));
            _writer.Byte((byte)(t.Dx | t.Dz << 4));
            if (t.Grown)
                _writer.Single(t.Y);
        }
    }

    /// <summary>Tells a player what is missing from tiles that just came into range.</summary>
    private void UpdateProps(ServerPlayer p)
    {
        var now = TerrainMap.TileOf((int)MathF.Floor(p.World.X), (int)MathF.Floor(p.World.Z));
        if (p.PropsFrom == now)
            return;
        var before = p.PropsFrom;
        p.PropsFrom = now;
        var fresh = _terrain!.Map.Flora.ChangedTiles.Where(t => InPropRange(now, t) && !(before is { } old && InPropRange(old, t))).ToList();
        if (fresh.Count == 0)
            return;
        _writer.Begin(MessageType.PropsGone).VarUInt((uint)fresh.Count);
        foreach (var tile in fresh)
            WriteGone(tile);
        Send(p.Peer, Delivery.Reliable);
    }
}
