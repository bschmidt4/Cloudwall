using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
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
    internal sealed class Making
    {
        /// <summary>Null when repairing.</summary>
        public Recipe? Recipe;
        /// <summary>The fire it is made on, or 0.</summary>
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
        public CannonRules? Loads;
        /// <summary>The ballista whose rope is being cut, or 0.</summary>
        public uint Cuts;
        /// <summary>Whether they pull its bolt out of themselves instead.</summary>
        public bool Pulls;
        /// <summary>The workbench it is made at, or 0.</summary>
        public uint Bench;
        public int Left, Ticks;
        public uint Since;
    }

    // --- What a player knows --------------------------------------------------------------------

    private void LoadKnown(ServerPlayer p, PlayerRecord? record)
    {
        p.SavedKnown = record?.Known ?? [];
        // Something that no longer exists reveals nothing, but stays in the save in case it returns.
        foreach (string id in p.SavedKnown)
            if (_options.Data.Find(id) is { } kind)
                p.Known.Add(kind.Index);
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

    private bool OnStopMaking(ServerPlayer p, ref PacketReader r)
    {
        if (!r.Complete)
            return false;
        StopMaking(p);
        return true;
    }

    private void Begin(ServerPlayer p, Making making)
    {
        if (p.God)
            making.Ticks = 3;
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
        _writer.VarUInt(m == null ? 0u : m.Recipe?.Makes.Index ?? m.Gun?.Ball.Index ?? m.Loads?.Ball.Index ?? (m.Cannon != 0 ? _options.Data.Cannon!.Ball.Index : m.Cuts != 0 ? RopeOf : m.Tool.Item));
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
        if (m.Recipe?.AtFire == true && !p.God)
            return Objects?.BurnsFor(m.Fire) is not > 0 || !FireShape.InReach(Objects.PoseOf(m.Fire)!.Value, p.World, 0.5f) ? CraftProblem.NoFire
                : p.State.Swimming || p.State.Climbing || p.State.Burden != Burden.None ? CraftProblem.HandsFull : CraftProblem.None;
        if (m.Cannon != 0)
            return !NearCannon(p, m.Cannon) || Objects!.IsMoving(m.Cannon) || !CanLift(p) || Objects.CannonLoad(m.Cannon) is { Count: > 0 } ? CraftProblem.Interrupted : CraftProblem.None;
        if (m.ShipCannon != 0)
            return CannonBeside(p, m.ShipCannon) is not (_, { Open: false }) ? CraftProblem.Interrupted : CraftProblem.None;
        if (m.Cuts != 0)
            return !_ropes.TryGetValue(m.Cuts, out var rope) || rope.Arrow != 0 || !NearRope(p, rope, CannonSlack) || !CanLift(p) ? CraftProblem.Interrupted : CraftProblem.None;
        if (m.Gun != null)
            return p.State.Swimming || p.State.Climbing || p.State.Burden is not (Burden.None or Burden.Flyer) || p.State.Buck > 0 ? CraftProblem.HandsFull : p.Hand != m.Slot || p.Pack.All[m.Slot] != m.Tool ? CraftProblem.Interrupted : CraftProblem.None;
        if ((m.Recipe == null || m.Recipe.AtBench) && !p.God && (m.Bench == 0 || Objects?.FormOf(m.Bench)?.Kind != ObjectKind.Bench
            || p.State.Frame != 0 || !BenchShape.InReach(Objects.PoseOf(m.Bench)!.Value, p.World, 0.5f)))
            return CraftProblem.NoBench;
        // They need no hands, and what is made is set down if theirs are full.
        if (p.God && m.Recipe != null)
            return CraftProblem.None;
        // What is on the shoulder may be just what is needed.
        // And whoever makes several large things in a row has the first of them there.
        bool useful = p.State.Burden == Burden.Shoulder && m.Recipe is { } r
            && (r.Makes.Large || r.Needs.Any(n => n.Kind.Index == p.Shoulder.Item));
        if (p.State.Swimming || p.State.Climbing || (p.State.Burden != Burden.None && !useful))
            return CraftProblem.HandsFull;
        if (m.Recipe == null && (m.Slot >= p.Pack.All.Count || p.Pack.All[m.Slot] != m.Tool))
            return CraftProblem.Materials;
        return CraftProblem.None;
    }

    private IReadOnlyList<(ItemKind Kind, int Count)> CostOf(Making m) => m.Cuts != 0 ? [] : m.Gun?.Needs ?? m.Loads?.Needs ?? (m.Cannon != 0 ? _options.Data.Cannon!.Needs : null) ?? m.Recipe?.Needs ?? Crafting.RepairCost(_options.Data, m.Tool);

    private CraftProblem Shortage(ServerPlayer p, Making m)
    {
        foreach (var (kind, count) in CostOf(m))
            if (!p.God && (kind.Large ? LargeSupply(p, m.Bench, kind.Index).Sum(s => s.Count) : p.Pack.CountOf(kind.Index)) < count)
                return CraftProblem.Materials;
        if (m.Recipe is not { } recipe)
            return CraftProblem.None;
        // Whatever can't be held is put down, which needs a place to do so. Nothing large can be made on an island.
        if (Objects == null || p.State.Frame != 0 && !FrameTable.IsShip(p.State.Frame) && recipe.Makes.Large)
            return recipe.Makes.Large || p.Pack.RoomFor(new ItemStack(recipe.Makes.Index, (ushort)recipe.Count)) < recipe.Count ? CraftProblem.NoRoom : CraftProblem.None;
        // A full world only stops what would add to it.
        bool adds = (recipe.Makes.Large && p.State.Burden != Burden.None && CartWithRoom(p, m.Bench) == 0)
            || (!recipe.Makes.Large && p.Pack.RoomFor(new ItemStack(recipe.Makes.Index, (ushort)recipe.Count)) < recipe.Count);
        return adds && !RoomFor(1) ? CraftProblem.NoRoom : CraftProblem.None;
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

    /// <summary>What it takes to pull a bolt out of oneself. Nobody dies of that.</summary>
    private const float BoltHurts = 12f;

    private void Finish(ServerPlayer p, Making m)
    {
        var forged = Forged(p, m.Recipe);
        foreach (var (kind, count) in CostOf(m))
            if (p.God)
                break;
            else if (kind.Large)
                TakeLarge(p, m.Bench, kind.Index, count);
            else
                p.Pack.Spend(kind.Index, count);
        if (m.Gun is { } gun)
            p.Pack.Change(m.Slot, gun.Into);
        else if (m.Cannon != 0)
            Objects!.SetCargo(m.Cannon, [new ItemStack(_options.Data.Cannon!.Ball.Index, 1)]);
        else if (m.ShipCannon != 0)
            LoadBroadside(m.ShipCannon, true);
        else if (m.Cuts != 0)
        {
            Cut(m.Cuts);
            if (m.Pulls)
            {
                GiveOrDrop(p, new ItemStack((ushort)RopeOf, 1));
                Hurt(p, MathF.Min(BoltHurts, p.Vitals.Health - 1f), DeathCause.Slain);
            }
        }
        else if (m.Recipe is not { } recipe)
            p.Pack.Mend(m.Slot);
        else
            Hand(p, recipe, m.Bench, forged);
        Objects?.Touch(m.Bench);
        PackChanged(p);
    }

    private void Hand(ServerPlayer p, Recipe recipe, uint bench, Find forged)
    {
        var made = GameData.New(recipe.Makes, recipe.Count) with { Find = forged };
        Learn(p, made.Item);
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
    private ObjectPose? SpotFor(ServerPlayer p, ObjectForm form)
    {
        if (form.Rideable)
            return SpotForMount(p, form);
        foreach (float aside in (float[])[0f, MathF.PI / 2f, -MathF.PI / 2f, MathF.PI])
            if (Standing.Spot(_collision, p.World, form, FacingOf(p) + aside) is { } pose && !InTheWay(p, form, pose))
                return pose;
        return null;
    }

    /// <summary>Whether something that is set up there would be in anyone's way, or inside a log.</summary>
    private bool InTheWay(ServerPlayer p, ObjectForm form, ObjectPose pose)
    {
        var at = pose.Position;
        if (form.Rideable)
            return !Objects!.IsClear(at, 1.2f, at.Y - 1f);
        float From(Vector3 point) => form.DistanceOutside(pose, point);
        // Nobody may be shut in: not by standing where it goes, and not by a bench in the way into a cellar or across a tunnel.
        if (form.Kind == ObjectKind.Bench && _terrain?.Map.Inside(at + new Vector3(0f, 0.3f, 0f)) is { } spot && (spot.Cellar.Natural || !spot.Cell.InRoom))
            return true;
        return People.Any(o => Vector3.DistanceSquared(o.World, at) < 25f && MathF.Min(From(o.World + new Vector3(0f, 0.9f, 0f)), From(o.World + new Vector3(0f, 0.3f, 0f))) < (o == p ? 0.3f : 0.5f))
            || !form.Wheeled && _terrain?.Map.NearCellarEntrance(at, form.Length / 2f + 0.8f) == true || Objects!.WoodNear(at, 3f, (point, radius) => From(point) < radius);
    }

    /// <summary>Sets up what someone has in hand, such as a workbench, or what they make right there.</summary>
    private bool OnStandUp(ServerPlayer p, ref PacketReader r)
    {
        bool make = r.Bool();
        ushort item = r.UInt16();
        float yaw = r.Single(), ahead = r.Single(), turned = r.Single();
        if (!r.Complete || item >= _options.Data.Items.Count || !(MathF.Abs(yaw) < 100f && MathF.Abs(turned) < 100f && MathF.Abs(ahead) < 100f))
            return false;
        // They may have put it away since.
        if (!make && !Holds(p, p.Hand, item) || _options.Data.Items[item].Form is not { } form || Objects == null || !MayHaul(p))
            return true;
        if (TryStandUp(p, form, yaw, ahead, turned, make, make ? _options.Data.RecipeFor(_options.Data.Items[item]) : null) is not BuildProblem.None and var problem)
            Refuse(p, problem);
        return true;
    }

    private BuildProblem TryStandUp(ServerPlayer p, ObjectForm form, float yaw, float ahead, float turned, bool make, Recipe? from)
    {
        if (p.State is not { Burden: Burden.None, Swimming: false, Climbing: false })
            return BuildProblem.HandsFull;
        if (make && (from == null || from.Needs.Any(n => p.Pack.CountOf(n.Kind.Index) < n.Count)))
            return BuildProblem.Materials;
        // Only fires are good for anything on an island, and nothing may burn on a ship.
        if (p.State.Frame != 0 && (FrameTable.IsShip(p.State.Frame) || form.Kind != ObjectKind.Campfire))
            return BuildProblem.NotAboard;
        if (!RoomFor(1))
            return BuildProblem.Littered;
        if (!p.State.Grounded || Standing.Spot(_collision, p.World, form, yaw, ahead, turned) is not { } pose || InTheWay(p, form, pose))
            return BuildProblem.Blocked;
        uint id = p.State.Frame != 0 ? Objects!.AddAboard(p.State.Frame, Frames.At(p.State.Frame, CurrentTick).ToLocal(pose), form) : Objects!.Add(pose, resting: false, form);
        if (form.Kind == ObjectKind.Campfire)
            Objects.SetBurning(id, _options.Data.Fires!.StartSeconds);
        if (from != null)
        {
            foreach (var (need, count) in from.Needs)
                p.Pack.Spend(need.Index, count);
            Learn(p, from.Makes.Index);
        }
        else if (!p.God)
            p.Pack.Take(p.Hand, 1);
        PackChanged(p);
        p.LeftAMark = true;
        return BuildProblem.None;
    }
}
