using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Making and repairing things. Materials are only used up at the moment something is finished, within one tick, so
/// stopping halfway or a crash never costs anything.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>How far in front of its maker a bench or fire appears.</summary>
    private const float BenchAhead = 1.5f;

    internal sealed class Making
    {
        /// <summary>Null when cooking or repairing.</summary>
        public Recipe? Recipe;
        /// <summary>The ingredients of a meal, or null, and the fire it is cooked or made on, or 0.</summary>
        public ItemKind[]? Pot;
        public uint Fire;
        /// <summary>The tool being repaired.</summary>
        public int Slot;
        public ItemStack Tool;
        /// <summary>How the gun in that slot is loaded, or null.</summary>
        public GunLoad? Gun;
        /// <summary>The cannon being loaded, or 0.</summary>
        public uint Cannon;
        /// <summary>The cannon on a ship being loaded, or 0.</summary>
        public uint ShipCannon;
        /// <summary>The workbench it is made at, or 0.</summary>
        public uint Bench;
        public int Left, Ticks;
        public uint Since;
    }

    // --- What a player knows --------------------------------------------------------------------

    /// <summary>Dishes are saved among the items someone knows, as "dish:" and their id.</summary>
    private const string DishMark = "dish:";

    private void LoadKnown(ServerPlayer p, PlayerRecord? record)
    {
        p.SavedKnown = record?.Known ?? [];
        // Something that no longer exists reveals nothing, but stays in the save in case it returns.
        foreach (string id in p.SavedKnown)
            if (_options.Data.Find(id) is { } kind)
                p.Known.Add(kind.Index);
            else if (id.StartsWith(DishMark, StringComparison.Ordinal) && _options.Data.Cooking?.Dishes.FirstOrDefault(d => d.Id == id[DishMark.Length..]) is { } dish)
                p.Dishes.Add(dish.Index);
        foreach (var stack in p.Pack.Slots)
            if (!stack.Empty)
                Learn(p, stack.Item);
        p.KnownToSend = true;
    }

    private void Learn(ServerPlayer p, ushort item)
    {
        if (!p.Known.Add(item))
            return;
        p.SavedKnown = [.. p.SavedKnown, _options.Data.Items[item].Id];
        p.KnownToSend = p.LeftAMark = true;
    }

    private void SendKnown(ServerPlayer p)
    {
        p.KnownToSend = false;
        _writer.Begin(MessageType.Known).VarUInt((uint)p.Known.Count);
        foreach (ushort item in p.Known)
            _writer.VarUInt(item);
        _writer.VarUInt((uint)p.Dishes.Count);
        foreach (byte dish in p.Dishes)
            _writer.Byte(dish);
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Requests -------------------------------------------------------------------------------

    /// <summary>Looking for a bench costs a little, so nobody may ask in every packet.</summary>
    private bool MayCraft(ServerPlayer p)
    {
        if (CurrentTick < p.NextCraftTick)
            return false;
        p.NextCraftTick = CurrentTick + 3;
        return true;
    }

    private bool OnCraft(ServerPlayer p, ref PacketReader r)
    {
        ushort index = r.UInt16();
        int count = r.Byte();
        if (!r.Complete || index >= _options.Data.Recipes.Count || count is 0 or > Crafting.MostAtOnce)
            return false;
        var recipe = _options.Data.Recipes[index];
        if (p.Making is { } now)
        {
            // More of the same is added on. Anything else has to wait until this is done or stopped.
            if (now.Recipe == recipe)
            {
                now.Left = Math.Min(Crafting.MostAtOnce, now.Left + count);
                SendMaking(p);
            }
            return true;
        }
        if (!recipe.KnownTo(p.Known) || !MayCraft(p))
            return true;
        Begin(p, new Making { Recipe = recipe, Left = count, Ticks = recipe.Ticks, Since = CurrentTick, Bench = recipe.AtBench ? BenchNear(p) : 0, Fire = recipe.AtFire ? FireNear(p) : 0 });
        return true;
    }

    private bool OnRepair(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        if (!r.Complete)
            return false;
        if (p.Making != null || !Holds(p, slot, item) || !MayCraft(p))
            return true;
        var tool = p.Pack.All[slot];
        if (Crafting.RepairCost(_options.Data, tool).Count > 0)
            Begin(p, new Making { Slot = slot, Tool = tool, Left = 1, Ticks = Crafting.RepairTicks, Since = CurrentTick, Bench = BenchNear(p) });
        return true;
    }

    /// <summary>Which slots the ingredients are in doesn't matter. They are only used up at the end.</summary>
    private bool OnCook(ServerPlayer p, ref PacketReader r)
    {
        uint fire = r.UInt32();
        int times = r.Byte(), size = r.Byte();
        if (_options.Data.Cooking is not { } rules || times is 0 or > Crafting.MostAtOnce || size == 0 || size > rules.Most)
            return false;
        var pot = new ItemKind[size];
        for (int i = 0; i < size; i++)
            if (r.UInt16() is var item && item < _options.Data.Items.Count && _options.Data.Items[item].Edible)
                pot[i] = _options.Data.Items[item];
            else
                return false;
        if (!r.Complete)
            return false;
        Array.Sort(pot, (a, b) => a.Index.CompareTo(b.Index));
        if (p.Making is { } now)
        {
            if (now.Pot?.SequenceEqual(pot) == true)
            {
                now.Left = Math.Min(Crafting.MostAtOnce, now.Left + times);
                SendMaking(p);
            }
            return true;
        }
        if (_options.Data.Living == null || !MayCraft(p))
            return true;
        if (Objects?.PoseOf(fire) is not { } pose || !Sees(p, pose.Position + FireShape.Seen))
            fire = 0;
        Begin(p, new Making { Pot = pot, Fire = fire, Left = times, Ticks = rules.Ticks, Since = CurrentTick });
        return true;
    }

    private bool OnStopMaking(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        StopMaking(p);
        return true;
    }

    private void Begin(ServerPlayer p, Making making)
    {
        p.Making = making;
        if (Obstacle(p, making) is not CraftProblem.None and var early)
            StopMaking(p, early);
        else if (Shortage(p, making) is not CraftProblem.None and var problem)
            StopMaking(p, problem);
        else
            SendMaking(p);
    }

    private void StopMaking(ServerPlayer p, CraftProblem problem = CraftProblem.None)
    {
        if (p.Making == null)
            return;
        p.Making = null;
        SendMaking(p, problem);
    }

    private void SendMaking(ServerPlayer p, CraftProblem problem = CraftProblem.None)
    {
        var m = p.Making;
        _writer.Begin(MessageType.Making).VarUInt(m?.Recipe is { } recipe ? recipe.Index + 1u : 0u);
        _writer.VarUInt(m == null ? 0u : m.Recipe?.Makes.Index ?? (m.Pot != null ? _options.Data.Cooking!.Makes.Index : m.Gun?.Ball.Index ?? (m.Cannon != 0 || m.ShipCannon != 0 ? _options.Data.Cannon!.Ball.Index : m.Tool.Item)));
        _writer.VarUInt((uint)(m?.Left ?? 0));
        _writer.VarUInt((uint)(m?.Ticks ?? 0));
        _writer.VarUInt(m == null ? 0 : CurrentTick - m.Since);
        _writer.Byte((byte)problem);
        Send(p.Peer, Delivery.Reliable);
    }

    // --- Whether it can go on -------------------------------------------------------------------

    private uint BenchNear(ServerPlayer p) => p.State.Frame != 0 || Objects == null ? 0
        : Objects.Closest(ObjectKind.Bench, p.World, BenchShape.Reach + BenchShape.Width, pose => BenchShape.InReach(pose, p.World, 0.5f) && Sees(p, pose.Position + new Vector3(0f, 1f, 0f)));

    private uint FireNear(ServerPlayer p) =>
        Objects?.Closest(ObjectKind.Campfire, p.World, FireShape.Reach + FireShape.Width, burning: true, suits: pose => FireShape.InReach(pose, p.World, 0.5f) && Sees(p, pose.Position + FireShape.Seen)) ?? 0;

    /// <summary>Whatever makes it impossible right now. Cheap enough to check in every tick.</summary>
    private CraftProblem Obstacle(ServerPlayer p, Making m)
    {
        if (m.Pot != null || m.Recipe?.AtFire == true)
            return Objects?.BurnsFor(m.Fire) is not > 0 || !FireShape.InReach(Objects.PoseOf(m.Fire)!.Value, p.World, 0.5f) ? CraftProblem.NoFire
                : p.State.Swimming || p.State.Climbing || p.State.Burden != Burden.None ? CraftProblem.HandsFull : CraftProblem.None;
        if (m.Cannon != 0)
            return !NearCannon(p, m.Cannon) || Objects!.IsMoving(m.Cannon) || !CanLift(p) || Objects.CannonLoad(m.Cannon) is { Count: > 0 } ? CraftProblem.Interrupted : CraftProblem.None;
        if (m.ShipCannon != 0)
            return CannonBeside(p, m.ShipCannon) is not (_, { Open: false }) ? CraftProblem.Interrupted : CraftProblem.None;
        if (m.Gun != null)
            return p.State.Swimming || p.State.Climbing || p.State.Burden is not (Burden.None or Burden.Flyer) || p.State.Buck > 0 ? CraftProblem.HandsFull : p.Hand != m.Slot || p.Pack.All[m.Slot] != m.Tool ? CraftProblem.Interrupted : CraftProblem.None;
        if ((m.Recipe == null || m.Recipe.AtBench) && (m.Bench == 0 || Objects?.FormOf(m.Bench)?.Kind != ObjectKind.Bench
            || p.State.Frame != 0 || !BenchShape.InReach(Objects.PoseOf(m.Bench)!.Value, p.World, 0.5f)))
            return CraftProblem.NoBench;
        // What is on the shoulder may be just what is needed.
        // And whoever makes several large things in a row has the first of them there.
        bool useful = p.State.Burden == Burden.Shoulder && m.Recipe is { } r
            && (r.Makes is { Large: true, Stands: null } || r.Needs.Any(n => n.Kind.Index == p.Shoulder.Item));
        if (p.State.Swimming || p.State.Climbing || (p.State.Burden != Burden.None && !useful))
            return CraftProblem.HandsFull;
        if (m.Recipe == null && (m.Slot >= p.Pack.All.Count || p.Pack.All[m.Slot] != m.Tool))
            return CraftProblem.Materials;
        return CraftProblem.None;
    }

    private IReadOnlyList<(ItemKind Kind, int Count)> CostOf(Making m) => m.Pot != null ? [.. m.Pot.GroupBy(i => i).Select(g => (g.Key, g.Count()))] 
        : m.Gun?.Needs ?? (m.Cannon != 0 || m.ShipCannon != 0 ? _options.Data.Cannon!.Needs : null) ?? m.Recipe?.Needs ?? Crafting.RepairCost(_options.Data, m.Tool);

    private CraftProblem Shortage(ServerPlayer p, Making m)
    {
        foreach (var (kind, count) in CostOf(m))
            if ((kind.Large ? LargeSupply(p, m.Bench, kind.Index).Sum(s => s.Count) : p.Pack.CountOf(kind.Index)) < count)
                return CraftProblem.Materials;
        if (m.Pot != null)
            return p.Pack.RoomFor(Cooked(m.Pot)) == 1 || RoomFor(1) ? CraftProblem.None : CraftProblem.NoRoom;
        if (m.Recipe is not { } recipe)
            return CraftProblem.None;
        // Whatever can't be held is put down, which needs a place to do so. Nothing large can be made on an island but a fire, and nothing that has
        // to stand somewhere on a ship.
        if (Objects == null || p.State.Frame != 0 && (FrameTable.IsShip(p.State.Frame) ? recipe.Makes.Stands != null : recipe.Makes is { Large: true, Stands: not ObjectKind.Campfire }))
            return recipe.Makes.Large || p.Pack.RoomFor(new ItemStack(recipe.Makes.Index, (ushort)recipe.Count)) < recipe.Count ? CraftProblem.NoRoom : CraftProblem.None;
        // A full world only stops what would add to it.
        bool adds = recipe.Makes.Stands != null
            || (recipe.Makes.Large && p.State.Burden != Burden.None && CartWithRoom(p, m.Bench) == 0)
            || (!recipe.Makes.Large && p.Pack.RoomFor(new ItemStack(recipe.Makes.Index, (ushort)recipe.Count)) < recipe.Count);
        if ((adds && !RoomFor(1)) || (recipe.Makes.Stands is { } stands && SpotFor(p, stands) == null))
            return CraftProblem.NoRoom;
        return CraftProblem.None;
    }

    /// <summary>
    /// Where something large can be taken from while working at a bench: id 0 is the shoulder, and the rest are logs and
    /// loaded carts nearby.
    /// </summary>
    private List<(uint Id, int Count)> LargeSupply(ServerPlayer p, uint bench, ushort item)
    {
        var all = new List<(uint, int)>();
        if (!p.Shoulder.Empty && p.Shoulder.Item == item)
            all.Add((0, 1));
        if (Objects?.PoseOf(bench) is { } at)
            foreach (uint id in Objects.LyingNear(at.Position, Crafting.SupplyReach))
                if (_collision.WallBetween(at.Position + new Vector3(0f, 1f, 0f), Objects.PoseOf(id)!.Value.Position + new Vector3(0f, 0.3f, 0f)))
                    continue;
                else if (Objects.CargoOf(id) is { } cargo)
                    all.Add((id, cargo.Where(c => c.Item == item).Sum(c => c.Count)));
                else if (Liftable(id) is { Empty: false } large && large.Item == item)
                    all.Add((id, 1));
        return all;
    }

    // --- Finishing ------------------------------------------------------------------------------

    /// <summary>Moves a player's work on by one tick.</summary>
    private void KeepMaking(ServerPlayer p)
    {
        if (p.Making is not { } m)
            return;
        if (Obstacle(p, m) is not CraftProblem.None and var obstacle)
        {
            StopMaking(p, obstacle);
            return;
        }
        if (CurrentTick - m.Since < m.Ticks)
            return;
        // Things may have been dropped or taken since it began.
        if (Shortage(p, m) is not CraftProblem.None and var shortage)
        {
            StopMaking(p, shortage);
            return;
        }
        Finish(p, m);
        m.Since = CurrentTick;
        if (--m.Left == 0)
            StopMaking(p);
        // Say so now, rather than after waiting for nothing.
        else if (Shortage(p, m) is not CraftProblem.None and var next)
            StopMaking(p, next);
        else
            SendMaking(p);
    }

    private void Finish(ServerPlayer p, Making m)
    {
        // Found before anything is used up, because it must not fail afterwards.
        var spot = m.Recipe?.Makes.Stands is { } stands ? SpotFor(p, stands) : null;
        foreach (var (kind, count) in CostOf(m))
            if (kind.Large)
                TakeLarge(p, m.Bench, kind.Index, count);
            else
                p.Pack.Spend(kind.Index, count);
        if (m.Pot != null)
            Serve(p, m.Pot);
        else if (m.Gun is { } gun)
            p.Pack.Change(m.Slot, gun.Into);
        else if (m.Cannon != 0)
            Objects!.SetCargo(m.Cannon, [new ItemStack(_options.Data.Cannon!.Ball.Index, 1)]);
        else if (m.ShipCannon != 0)
            LoadBroadside(m.ShipCannon, true);
        else if (m.Recipe is not { } recipe)
            p.Pack.Mend(m.Slot);
        else
            Hand(p, recipe, spot, m.Bench);
        Objects?.Touch(m.Bench);
        PackChanged(p);
    }

    private ItemStack Cooked(ItemKind[] pot) => new(_options.Data.Cooking!.Makes.Index, 1, Meal: _options.Data.Cooking.Cook(pot));

    private void Serve(ServerPlayer p, ItemKind[] pot)
    {
        var meal = Cooked(pot);
        if (_options.Data.DishOf(meal) is { } dish && p.Dishes.Add(dish.Index))
        {
            p.SavedKnown = [.. p.SavedKnown, DishMark + dish.Id];
            p.KnownToSend = p.LeftAMark = true;
        }
        GiveOrDrop(p, meal);
    }

    private void Hand(ServerPlayer p, Recipe recipe, ObjectPose? spot, uint bench)
    {
        var made = GameData.New(recipe.Makes, recipe.Count);
        Learn(p, made.Item);
        if (recipe.Makes.Stands is { } stands)
        {
            uint id = p.State.Frame != 0 ? Objects!.AddAboard(p.State.Frame, Frames.At(p.State.Frame, CurrentTick).ToLocal(spot!.Value), new ObjectForm(stands))
                : Objects!.Add(spot!.Value, resting: false, new ObjectForm(stands));
            if (stands == ObjectKind.Campfire)
                Objects.SetBurning(id, _options.Data.Fires!.StartSeconds);
            return;
        }
        if (recipe.Makes.Large)
        {
            // A cart is the easiest to work into. After that the first can be carried, and any more are set down.
            if (CartWithRoom(p, bench) is not 0 and var cart)
                PutInCart(cart, made);
            else if (p.State.Burden == Burden.None)
                Shoulder(p, made, Objects!.NewId());
            else
                SetDown(p, made);
            return;
        }
        GiveOrDrop(p, made);
    }

    /// <summary>What doesn't fit in the pack falls at their feet.</summary>
    private void GiveOrDrop(ServerPlayer p, ItemStack made)
    {
        int left = made.Count - p.Pack.Add(made);
        if (left == 0)
            return;
        (float sin, float cos) = MathF.SinCos(FacingOf(p));
        Leave(p.State.Frame, p.World + new Vector3(0f, 0.9f, 0f), [made with { Count = (ushort)left }], new Vector3(-sin, 1f, -cos));
    }

    /// <summary>The nearest cart beside a bench that can take one more, or 0.</summary>
    private uint CartWithRoom(ServerPlayer p, uint bench)
    {
        if (Objects?.PoseOf(bench) is not { } at)
            return 0;
        foreach (uint id in Objects.LyingNear(at.Position, Crafting.SupplyReach))
            if (Objects.CargoOf(id) is { } cargo && cargo.Sum(c => c.Count) < HoldsOf(id) && SeesPart(p, id))
                return id;
        return 0;
    }

    private void TakeLarge(ServerPlayer p, uint bench, ushort item, int count)
    {
        foreach (var (id, there) in LargeSupply(p, bench, item))
        {
            int take = Math.Min(count, there);
            if (take == 0)
                continue;
            count -= take;
            if (id == 0)
            {
                Objects!.Forget(p.ShoulderId);
                p.Shoulder = default;
                p.State.LetGo();
            }
            else if (Objects!.CargoOf(id) is { } cargo)
            {
                var rest = new List<ItemStack>();
                foreach (var stack in cargo)
                {
                    int gone = stack.Item == item ? Math.Min(take, stack.Count) : 0;
                    take -= gone;
                    if (stack.Count > gone)
                        rest.Add(stack with { Count = (ushort)(stack.Count - gone) });
                }
                Objects.SetCargo(id, [.. rest]);
            }
            else
            {
                Objects.Remove(id);
            }
        }
    }

    // --- Where it goes --------------------------------------------------------------------------

    /// <summary>A clear, fairly level place beside someone, preferably in front of them. Null if there is none.</summary>
    private ObjectPose? SpotFor(ServerPlayer p, ObjectKind kind)
    {
        if (kind == ObjectKind.Boat)
            return SpotForBoat(p);
        for (int i = 0; i < 4; i++)
        {
            float yaw = FacingOf(p) + i switch { 0 => 0f, 1 => MathF.PI / 2f, 2 => -MathF.PI / 2f, _ => MathF.PI };
            (float sin, float cos) = MathF.SinCos(yaw);
            Vector3 forward = new(-sin, 0f, -cos), side = new(cos, 0f, -sin);
            var (ahead, clear, half) = new ObjectForm(kind).Wheeled
                ? (CartShape.Longest, CartShape.Longest + CartShape.Length / 2f - Locomotion.CapsuleRadius, CartShape.Width / 2f - Locomotion.CapsuleRadius)
                : (BenchAhead, BenchAhead, new ObjectForm(kind).Length / 2f - Locomotion.CapsuleRadius);
            if (LevelGround(p.World, forward, side, ahead, clear, half) is not { } ground)
                continue;
            var at = (p.World + forward * ahead) with { Y = ground };
            var pose = new ObjectForm(kind).Wheeled ? CartShape.Pose(at, p.World) : new ObjectPose(at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));
            float From(Vector3 point) => new ObjectForm(kind).DistanceOutside(pose, point);
            // Nobody may be shut in: not by standing where it goes, and not by a bench in the way into a cellar or across a tunnel.
            if (kind == ObjectKind.Bench && _terrain?.Map.Inside(at + new Vector3(0f, 0.3f, 0f)) is { } spot && (spot.Cellar.Natural || !spot.Cell.InRoom))
                continue;
            if (People.Any(o => o != p && Vector3.DistanceSquared(o.World, at) < 25f && MathF.Min(From(o.World + new Vector3(0f, 0.9f, 0f)), From(o.World + new Vector3(0f, 0.3f, 0f))) < 0.5f)
                || (!new ObjectForm(kind).Wheeled && _terrain?.Map.NearCellarEntrance(at, new ObjectForm(kind).Length / 2f + 0.8f) == true)
                || Objects!.WoodNear(at, 3f, (point, radius) => From(point) < radius))
                continue;
            return pose;
        }
        return null;
    }

    /// <summary>Tries the way with a person's own shape: somewhat up, ahead, and down onto the ground.</summary>
    private float? LevelGround(Vector3 feet, Vector3 forward, Vector3 side, float ahead, float clear, float half)
    {
        const float lift = 0.6f;
        Vector3 up = new(0f, lift, 0f);
        if (_collision.Sweep(feet, up, out _))
            return null;
        float lowest = float.MaxValue, highest = float.MinValue, middle = 0f;
        for (int i = -1; i <= 1; i++)
        {
            Vector3 start = feet + up, aside = side * (half * i);
            if (i != 0 && _collision.Sweep(start, aside, out _))
                return null;
            start += aside;
            if (_collision.Sweep(start, forward * clear, out _))
                return null;
            start += forward * ahead;
            if (!_collision.Sweep(start, new Vector3(0f, -2f * lift, 0f), out var floor) || floor.Normal.Y < 0.8f)
                return null;
            float height = start.Y + floor.Travel.Y;
            (lowest, highest) = (MathF.Min(lowest, height), MathF.Max(highest, height));
            if (i == 0)
                middle = height;
            if (_collision.WaterAt(start with { Y = height }, out _) > height + 0.3f)
                return null;
        }
        return highest - lowest < 0.5f ? middle : null;
    }
}
