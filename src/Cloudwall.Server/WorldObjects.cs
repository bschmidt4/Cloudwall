using System.Numerics;
using System.Runtime.InteropServices;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>What the physics did to one object in the last step.</summary>
/// <param name="Carried">Whether it floats in a current.</param>
/// <param name="Velocity">How it really moves. The pose can also change because it was lifted out of raised ground.</param>
/// <param name="Turning">The axis it turns around, as long as how fast, in radians a second.</param>
public readonly record struct ObjectReport(uint Id, ObjectPose Pose, float Speed, float Spin, bool Carried = false, Vector3 Velocity = default, Vector3 Turning = default);

/// <summary>Moves loose objects around. The engine provides the real one, tests a simple one.</summary>
public interface IObjectPhysics
{
    /// <summary>Resting objects are solid to players and cost nothing until something disturbs them.</summary>
    /// <param name="lump">How large and heavy it is, if it was dropped.</param>
    void Add(uint id, ObjectForm form, in Lump lump, in ObjectPose pose, bool resting);
    void Remove(uint id);
    /// <summary>Lets an object react again, such as after the ground below it changed.</summary>
    void Wake(uint id);
    /// <summary>Adds to an object's movement.</summary>
    void Push(uint id, Vector3 velocity, Vector3 spin);
    /// <summary>Players pass through moving objects, because each computer sees those at a slightly different moment.</summary>
    void SetMoving(uint id);
    void SetResting(uint id, in ObjectPose pose);
    /// <summary>Sets a cart down on whatever is below it, and reports where that is.</summary>
    void Park(uint id, in ObjectPose pose);
    /// <summary>Lists every object that isn't asleep.</summary>
    void Collect(List<ObjectReport> reports);
}

/// <summary>
/// Loose objects. Lying ones are sent once, exactly. Only moving ones are sent repeatedly, in their own
/// packets so they never take room from players.
/// </summary>
public sealed partial class WorldObjects
{
    private const float Enter = 100f, Leave = 120f;
    /// <summary>Arriving in a busy place spreads the news over a few seconds, nearest first.</summary>
    private const int MaxEnterAtOnce = 150;
    private const int MaxMoverBytes = 600, BytesPerMover = 5 + 6 + 4;
    /// <summary>A nudge smaller than this isn't worth telling anyone about.</summary>
    private const float NudgeDistance = 0.03f, NudgeTurn = 0.9998f;
    private const float RestSpeed = 0.12f, RestSpin = 0.4f;
    private const int RestTicks = 15;
    /// <summary>Wedged objects can shake on the spot, so the physics calls them fast although they go nowhere.</summary>
    private const int StillRestTicks = 30;
    private const float ShakeDistance = 0.08f, ShakeTurn = 0.9986f;
    /// <summary>
    /// Something afloat that keeps getting this much further is being carried down a river, and must not stop. On land
    /// a log can creep down a gentle slope for ever, so there it is stopped.
    /// </summary>
    private const float TravelDistance = 0.3f;
    /// <summary>Counts as moving, but the physics stopped mentioning it: it fell asleep by itself.</summary>
    private const int SilentTicks = 4;

    private sealed class Item(uint id, ObjectForm form, ObjectPose pose, ItemStack[] contents)
    {
        public readonly uint Id = id;
        public readonly ObjectForm Form = form;
        public ObjectKind Kind => Form.Kind;
        public ItemStack[] Contents = contents;
        /// <summary>When it disappears, or 0 for never.</summary>
        public uint EndTick;
        /// <summary>Where it is in the world.</summary>
        public ObjectPose Pose = pose;
        /// <summary>The cloud island it lies on, or 0, and its place there. The physics doesn't know such things. See <see cref="Tumble"/>.</summary>
        public ushort Frame;
        public ObjectPose Local;
        /// <summary>How it moved at the <see cref="LastReport"/>.</summary>
        public Vector3 Velocity, Turning;
        /// <summary>It was in the air when the server stopped, and its island may not be solid yet.</summary>
        public bool Waits;
        /// <summary>Until when a fire has wood, in seconds since 1970.</summary>
        public long Burns;
        /// <summary>Whose animal it is, and how it is doing, if it is one that flies.</summary>
        public string Owner = "";
        public float Health;
        /// <summary>For how many seconds nobody has touched it while the server was running. Not for fires and dropped things.</summary>
        public int Idle;
        public bool Moving;
        /// <summary>For a fire with a pot: for how many seconds the next drink of water has been boiling away, and what everyone was told that it looks like.</summary>
        public float Boiled;
        public PotView? Shown;
        /// <summary>For how many seconds raw food that lies around has been beside a fire.</summary>
        public int Roast;
        /// <summary>Someone who isn't a player put it there, and takes it away again. It is never saved, never moves and never falls apart.</summary>
        public bool Prop;
        /// <summary>A chest that stays shut for now.</summary>
        public bool Guarded;
        /// <summary>A chest that is opening right now.</summary>
        public ChestOpening? Opening;
        /// <summary>A cart that someone is pulling. It goes where they do, and the physics leaves it alone.</summary>
        public bool Pulled;
        public uint LastReport;
        /// <summary>Where it was when it last got anywhere, and when that was.</summary>
        public Vector3 Reached = pose.Position;
        public uint ReachedTick;
        public int SlowTicks;
        /// <summary>How often it was tipped over since it began to move, as it had come to stand on its edge.</summary>
        public int Tipped;
        /// <summary>Where it was when it last really went somewhere, and for how long it has stayed there.</summary>
        public ObjectPose Anchor = pose;
        public int StillTicks;
        private uint _restingTurn;

        /// <summary>Rounds the pose to what clients will receive, so that everyone has exactly the same one.</summary>
        public void Round()
        {
            _restingTurn = PackedRotation.Pack((Frame != 0 ? Local : Pose).Rotation);
            if (Frame != 0)
                Local = Local with { Rotation = PackedRotation.Unpack(_restingTurn) };
            else
                Pose = Pose with { Rotation = PackedRotation.Unpack(_restingTurn) };
        }

        public void Write(PacketWriter w) => (Frame != 0 ? Local : Pose).Write(w, Moving ? PackedRotation.Pack((Frame != 0 ? Local : Pose).Rotation) : _restingTurn);
    }

    internal sealed class Viewer
    {
        /// <summary>Objects this client knows about, with how overdue each one's next update is.</summary>
        public readonly Dictionary<uint, float> Known = [];
    }

    private readonly IObjectPhysics _physics;
    private readonly float _voidHeight;
    private readonly GameData _data;
    private readonly HashSet<uint> _unsaved = [];
    private readonly List<uint> _unsavedGone = [];
    private readonly Dictionary<uint, Item> _items = [];
    private readonly HashSet<uint> _moving = [];
    private readonly InterestGrid _grid = new();
    private readonly FrameTable _frames;
    /// <summary>Everything that lies on a cloud island.</summary>
    private readonly HashSet<uint> _aboard = [];
    private readonly List<ObjectReport> _reports = [];
    private readonly List<uint> _found = [], _ended = [];
    private readonly List<(float Order, Item Item)> _sorted = [];
    private readonly List<uint> _rested = [], _removed = [], _added = [];
    private readonly Func<long> _clock;
    /// <summary>Carts whose load changed, and fires that were given wood. Each is news only once per tick.</summary>
    private readonly HashSet<uint> _loaded = [];
    private uint _nextId = 1, _tick;

    /// <summary>Raised when something is given another number, as it moved or something was taken from it: the old one, and the new one or 0 if nothing is left.</summary>
    internal event Action<uint, uint>? Became;

    public WorldObjects(IObjectPhysics physics, float voidHeight, GameData data, WorldChanges? saved, Func<long>? clock = null, FrameTable? frames = null, uint tick = 0)
    {
        _frames = frames ?? new FrameTable();
        _tick = tick;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _physics = physics;
        _voidHeight = voidHeight;
        _data = data;
        foreach (var o in saved?.Objects ?? [])
        {
            _nextId = o.Id;
            ItemStack[] contents = [.. o.Contents.Select(s => s.ToStack(data))];
            // Its island may have left just before the server stopped. A server that runs without islands leaves everything on them as it is.
            if (!_frames.Has(o.Island))
            {
                _nextId++;
                if (_frames.All.Count > 0 || saved!.Islands?.Any(i => i.Id == o.Island) != true)
                    _unsavedGone.Add(o.Id);
                continue;
            }
            uint id = o.Island != 0 ? AddAboard(o.Island, o.Pose, o.Form, contents) : Add(o.Pose, o.Resting, o.Form, contents);
            if (o.Island != 0 && !o.Resting)
            {
                Loosen(id);
                _items[id].Waits = true;
            }
            if (o.Form.Kind == ObjectKind.Campfire)
                _items[id].Burns = o.Burns;
            else
                _items[id].Idle = (int)o.Burns;
            _items[id].Health = o.Health;
            Name(id, o.Owner);
        }
        _unsaved.Clear();
        _added.Clear();
    }

    /// <summary>Something solid is no longer where it was, given that place and its reach.</summary>
    public event Action<Vector3, float>? LeftFrom;

    private void Leaves(Item item)
    {
        if (item.Kind != ObjectKind.Drop)
            LeftFrom?.Invoke(item.Pose.Position, item.Form.Reach);
    }

    public int Count => _items.Count;
    public int MovingCount => _moving.Count;
    public IEnumerable<uint> Ids => _items.Keys;
    public ObjectPose? PoseOf(uint id) => _items.TryGetValue(id, out var item) ? item.Pose : null;
    public ObjectForm? FormOf(uint id) => _items.TryGetValue(id, out var item) ? item.Form : null;
    public bool IsMoving(uint id) => _moving.Contains(id) || _tumbling.Contains(id);

    /// <param name="form">A log, if not given.</param>
    public uint Add(ObjectPose pose, bool resting, ObjectForm? form = null, ItemStack[]? contents = null)
    {
        var item = new Item(_nextId++, form ?? ObjectForm.Log, pose, contents ?? []) { LastReport = _tick };
        if (resting)
            item.Round();
        Include(item);
        _physics.Add(item.Id, item.Form, LumpOf(item), item.Pose, resting);
        if (!resting)
            StartMoving(item);
        return item.Id;
    }

    private void Include(Item item)
    {
        if (item.Kind == ObjectKind.Drop)
            item.EndTick = _tick + (item.Contents.Any(c => _data.Items[c.Item].Large) ? (uint)_data.LargeDropHours * 60 : (uint)_data.DropMinutes) * 60 * SimConfig.TickRate;
        _items[item.Id] = item;
        if (item.Kind == ObjectKind.Flyer)
            _flyers.Add(item.Id);
        if (item.Kind == ObjectKind.Campfire)
            _fires.Add(item.Id);
        if (!item.Prop)
            _unsaved.Add(item.Id);
        _added.Add(item.Id);
        _grid.Set(item.Id, item.Pose.Position);
    }

    /// <summary>Puts something there that only exists while it is needed.</summary>
    /// <param name="guarded">Whether nobody can take anything out of it yet.</param>
    /// <param name="frame">The island it stands on, from which its place is measured, or 0.</param>
    public uint AddProp(ObjectPose pose, ObjectForm form, ItemStack[]? contents = null, bool guarded = false, ushort frame = 0)
    {
        if (frame != 0)
        {
            uint id = AddAboard(frame, pose, form, contents);
            (_items[id].Prop, _items[id].Guarded, _items[id].LastReport) = (true, guarded, _tick);
            _unsaved.Remove(id);
            return id;
        }
        var item = new Item(_nextId++, form, pose, contents ?? []) { Prop = true, Guarded = guarded, LastReport = _tick };
        item.Round();
        Include(item);
        _physics.Add(item.Id, form, LumpOf(item), item.Pose, resting: true);
        return item.Id;
    }

    // --- Animals that fly -----------------------------------------------------------------------

    private readonly HashSet<uint> _flyers = [];
    /// <summary>All campfires. There are few of them, while a search around a place goes through everything in a wide area.</summary>
    private readonly HashSet<uint> _fires = [];
    /// <summary>Tame ones that wait for their owners.</summary>
    public IEnumerable<uint> Flyers => _flyers;

    /// <param name="local">Its place, measured from the island if there is one.</param>
    /// <param name="holds">Whether it holds on to something, such as the top of a tree, rather than settling on whatever is below.</param>
    public uint AddFlyer(ushort island, ObjectPose local, FlyerKind kind, string owner, float health, bool holds = false)
    {
        uint id = island != 0 ? AddAboard(island, local, kind.Form) : Add(local, resting: holds, kind.Form);
        (_items[id].Owner, _items[id].Health) = (owner, health);
        return id;
    }

    public (string Owner, float Health) FlyerOf(uint id) => _items.TryGetValue(id, out var item) ? (item.Owner, item.Health) : ("", 0f);

    internal void SetHealth(uint id, float health)
    {
        _items[id].Health = health;
        _unsaved.Add(id);
    }

    public bool IsProp(uint id) => _items.TryGetValue(id, out var item) && item.Prop;
    public bool IsGuarded(uint id) => _items.TryGetValue(id, out var item) && item.Guarded;

    /// <summary>What everyone can see of a chest. One with nothing but strange fruits in it stands open.</summary>
    private CacheState StateOf(Item item) => item.Form.Look.Shape == ChestShape.Remains || item.Contents.Length == 0 && item.Opening == null ? CacheState.Empty : item.Guarded ? CacheState.Guarded : item.Opening != null ? CacheState.Opening
        : item.Contents.All(s => _data.KindOf(s).Fruit) ? CacheState.Offers : CacheState.Full;
    public CacheState? ChestOf(uint id) => _items.TryGetValue(id, out var item) && item.Kind == ObjectKind.Cache ? StateOf(item) : null;

    private ItemStack FruitIn(Item item) => item.Contents.FirstOrDefault(s => _data.KindOf(s).Fruit);

    private void WriteChest(PacketWriter w, Item item)
    {
        var state = StateOf(item);
        w.Byte((byte)state);
        if (state is CacheState.Opening or CacheState.Offers)
            FruitIn(item).Write(w);
        if (item.Opening is not { } opening || state != CacheState.Opening)
            return;
        w.VarUInt(Math.Max(_tick, opening.Tick) - opening.Tick);
        w.VarUInt(opening.By);
        w.Byte((byte)opening.Light);
        w.Byte((byte)MathF.Round(opening.Wide * 100f));
        w.Single(opening.Turn);
        WriteCargo(w, opening.Flies);
    }

    /// <summary>Someone touches a chest, and it begins to open. Returns its new number.</summary>
    internal uint OpenChest(uint id, ChestOpening opening)
    {
        uint now = SetContents(id, _items[id].Contents);
        _items[now].Opening = opening;
        return now;
    }

    /// <summary>Opens a chest for everyone. Returns its new number.</summary>
    internal uint Unlock(uint id)
    {
        var old = _items[id];
        Remove(id);
        return AddProp(old.Frame != 0 ? old.Local : old.Pose, old.Form, old.Contents, frame: old.Frame);
    }

    /// <summary>Chests on islands that aren't chests, and the bones where such a one sat. See GameServer.Mimics.cs.</summary>
    internal IReadOnlyCollection<uint> Biters => _biters;
    private readonly HashSet<uint> _biters = [];

    /// <summary>Whose it is, if anyone's.</summary>
    internal string? OwnerOf(uint id) => _items.TryGetValue(id, out var item) ? item.Owner : null;

    /// <summary>Its place, measured from what it is on.</summary>
    internal ObjectPose LocalOf(uint id) => _items[id] is { Frame: not 0 } item ? item.Local : _items[id].Pose;

    private void Name(uint id, string owner)
    {
        var item = _items[id];
        item.Owner = owner;
        if (item.Kind == ObjectKind.Cache && owner.StartsWith(GameServer.Biter, StringComparison.Ordinal))
            _biters.Add(id);
        else
            _biters.Remove(id);
        if (!item.Prop)
            _unsaved.Add(id);
    }

    /// <summary>Changes what a chest looks like, and what is in it if that is given. Returns its new number.</summary>
    internal uint Dress(uint id, ChestLook look, string? owner = null, ItemStack[]? contents = null)
    {
        var old = _items[id];
        Remove(id);
        uint now = old.Prop || old.Frame == 0 ? AddProp(old.Frame != 0 ? old.Local : old.Pose, ObjectForm.CacheOf(look), contents ?? old.Contents, old.Guarded, old.Frame) : AddAboard(old.Frame, old.Local, ObjectForm.CacheOf(look), contents ?? old.Contents);
        _items[now].Guarded = old.Guarded;
        Name(now, owner ?? old.Owner);
        Became?.Invoke(id, now);
        return now;
    }

    /// <summary>Lets nobody take anything out of a chest on an island, or lets them again.</summary>
    /// <returns>Its new number.</returns>
    internal uint Lock(uint id, bool guarded)
    {
        var old = _items[id];
        Remove(id);
        uint now = AddAboard(old.Frame, old.Local, old.Form, old.Contents);
        _items[now].Guarded = guarded;
        Name(now, old.Owner);
        return now;
    }

    // --- On cloud islands -----------------------------------------------------------------------

    /// <summary>Puts something on an island, where it stays until someone takes it or the island leaves.</summary>
    /// <param name="local">Its place, measured from the island.</param>
    public uint AddAboard(ushort island, ObjectPose local, ObjectForm form, ItemStack[]? contents = null)
    {
        var item = new Item(_nextId++, form, default, contents ?? []) { Frame = island, Local = local };
        item.Round();
        item.Pose = item.Anchor = _frames.At(island, _tick).ToWorld(item.Local);
        item.Reached = item.Pose.Position;
        _aboard.Add(item.Id);
        Include(item);
        return item.Id;
    }

    /// <summary>Leaves items on the ground of an island, on a pile of the same kind if there is one.</summary>
    /// <param name="local">The place on the ground below them.</param>
    /// <returns>Where they are now.</returns>
    public uint DropAboard(ushort island, ObjectPose local, ItemStack[] contents) =>
        JoinPile(AddAboard(island, local with { Position = local.Position + new Vector3(0f, Lying.Of(contents, _data).Size.Y / 2f, 0f) }, ObjectForm.Drop, contents));

    /// <summary>The island something lies on, or 0.</summary>
    public ushort FrameOf(uint id) => _items.TryGetValue(id, out var item) ? item.Frame : (ushort)0;

    /// <summary>Where something lies, measured from the island or ship that it is on.</summary>
    internal Vector3 PlaceAboard(uint id) => _items[id].Local.Position;

    /// <summary>Everything on an island is gone with it.</summary>
    internal void LoseAboard(ushort island)
    {
        foreach (uint id in _aboard.Where(id => _items[id].Frame == island).ToList())
            Remove(id);
    }

    /// <summary>Everything on an island or ship.</summary>
    internal List<uint> Aboard(ushort frame) => [.. _aboard.Where(id => _items[id].Frame == frame)];

    /// <summary>Puts something somewhere else, where it goes on as it is. Returns its new number.</summary>
    /// <param name="frame">0 for the land, where it falls.</param>
    internal uint Move(uint id, ushort frame, ObjectPose local)
    {
        var old = _items[id];
        Remove(id);
        uint next = frame != 0 ? AddAboard(frame, local, old.Form, old.Contents) : Add(local, resting: false, old.Form, old.Contents);
        var item = _items[next];
        GoOn(old, item);
        (item.EndTick, item.Burns, item.Owner, item.Health, item.Idle, item.Boiled, item.Shown) = (old.EndTick, old.Burns, old.Owner, old.Health, old.Idle, old.Boiled, old.Shown);
        if (item is { Kind: ObjectKind.Campfire, Contents.Length: > 0 })
            _pots.Add(next);
        Became?.Invoke(id, next);
        return next;
    }

    /// <summary>What is on an island moves along with it.</summary>
    private void Drift()
    {
        Tumble();
        foreach (uint id in _aboard)
        {
            var item = _items[id];
            item.Pose = _frames.At(item.Frame, _tick).ToWorld(item.Local);
            _grid.Set(id, item.Pose.Position);
        }
    }

    /// <summary>Something else in place of another. A new object, so that nobody can act on what used to be in it.</summary>
    private uint Replace(Item old, ItemStack[] contents)
    {
        uint id = old.Prop ? AddProp(old.Frame != 0 ? old.Local : old.Pose, old.Form, contents, old.Guarded, old.Frame) : old.Frame != 0 ? AddAboard(old.Frame, old.Local, old.Form, contents) : Add(old.Pose, !old.Moving, old.Form, contents);
        GoOn(old, _items[id]);
        return id;
    }

    public void Remove(uint id)
    {
        if (!_items.Remove(id, out var item))
            return;
        _moving.Remove(id);
        _tumbling.Remove(id);
        _flyers.Remove(id);
        _fires.Remove(id);
        _pots.Remove(id);
        _biters.Remove(id);
        // It may have come to rest in this very tick.
        _rested.Remove(id);
        _grid.Remove(id);
        _removed.Add(id);
        _unsaved.Remove(id);
        if (!item.Prop)
            _unsavedGone.Add(id);
        if (_aboard.Remove(id))
            return;
        _physics.Remove(id);
        Leaves(item);
        // Anything that was leaning on it should fall.
        WakeAround(item.Pose.Position, item.Form.Reach + LogShape.Length);
    }

    /// <summary>Things of the same kind that land this close together become one pile.</summary>
    private const float PileDistance = 1f;

    /// <summary>Lets items fall to the ground.</summary>
    public uint Drop(Vector3 at, ItemStack[] contents, Vector3 velocity, Quaternion? lies = null)
    {
        uint id = Add(new ObjectPose(at, lies ?? Tossed(velocity)), resting: false, ObjectForm.Drop, contents);
        Push(id, velocity, SpinOf(velocity));
        return id;
    }

    /// <summary>
    /// Adds something that just landed to a pile of the same kind. The pile stays where it lies, so that nobody can
    /// move other people's things by throwing something at them.
    /// </summary>
    private uint JoinPile(uint id)
    {
        if (!_items.TryGetValue(id, out var landed) || landed.Contents is not [{ Wear: 0 } stack] || _data.Items[stack.Item] is not { Uses: 0, Large: false, Toy: false })
            return id;
        Item? pile = null;
        foreach (var other in Near(landed.Pose.Position, PileDistance))
            if (other != landed && !other.Moving && other.Kind == ObjectKind.Drop && other.Frame == landed.Frame && other.Contents is [var there] && there.Same(stack)
                && there.Count + stack.Count <= GameData.MaxStack)
            {
                pile = other;
                break;
            }
        if (pile == null)
            return id;
        Remove(id);
        Remove(pile.Id);
        uint both = Replace(pile, [stack with { Count = (ushort)(pile.Contents[0].Count + stack.Count) }]);
        _items[both].EndTick = Math.Max(landed.EndTick, pile.EndTick);
        Became?.Invoke(id, both);
        Became?.Invoke(pile.Id, both);
        return both;
    }

    /// <summary>What is in a pile, a bag or the chest of a ruin, or null if there is no such thing.</summary>
    public IReadOnlyList<ItemStack>? ContentsOf(uint id) =>
        _items.TryGetValue(id, out var item) && item.Kind is ObjectKind.Drop or ObjectKind.Cache && !IsToy(item) ? item.Contents : null;

    /// <summary>Whether it only falls to see how it comes to lie. Such things are nobody's, and not worth saving.</summary>
    private bool IsToy(Item item) => item is { Kind: ObjectKind.Drop, Contents: [var only] } && _data.Items[only.Item].Toy;

    /// <summary>How something moves, as it is seen from what it is on.</summary>
    internal Vector3 VelocityOf(uint id) => _items.TryGetValue(id, out var item) ? item.Velocity : default;

    /// <summary>Throws something with a turn and a spin of its own.</summary>
    /// <param name="velocity">In the world, like <paramref name="at"/> and <paramref name="spin"/>.</param>
    internal uint Cast(ushort frame, Vector3 at, ItemStack[] contents, Vector3 velocity, Quaternion turn, Vector3 spin)
    {
        if (frame == 0)
        {
            uint thrown = Add(new ObjectPose(at, turn), resting: false, ObjectForm.Drop, contents);
            Push(thrown, velocity, spin);
            return thrown;
        }
        var on = _frames.At(frame, _tick);
        uint id = AddAboard(frame, new ObjectPose(on.ToLocal(at), turn), ObjectForm.Drop, contents);
        Loosen(id);
        (_items[id].Velocity, _items[id].Turning) = (on.In(velocity - on.VelocityAt(at)), on.In(spin));
        return id;
    }

    /// <summary>Changes what is left of a pile. An empty one disappears, but an empty chest stays. Returns its new number, or 0 if it is gone.</summary>
    public uint SetContents(uint id, ItemStack[] contents)
    {
        var old = _items[id];
        Remove(id);
        if (contents.Length == 0 && old.Kind != ObjectKind.Cache)
        {
            Became?.Invoke(id, 0);
            return 0;
        }
        uint rest = Replace(old, contents);
        _items[rest].EndTick = old.EndTick;
        Became?.Invoke(id, rest);
        return rest;
    }

    /// <summary>Adds everything unsaved to the next save.</summary>
    internal void Collect(WorldChanges changes)
    {
        // Moving things are saved where they are now, and carry on from there.
        _unsaved.UnionWith(_moving);
        _unsaved.UnionWith(_tumbling);
        foreach (uint id in _unsaved)
        {
            var item = _items[id];
            if (IsToy(item) || item.Prop)
                continue;
            changes.Objects.Add(new SavedObject(id, item.Form, item.Frame != 0 ? item.Local : item.Pose, !item.Moving, SavedStack.From(item.Contents, _data),
                item.Kind == ObjectKind.Campfire ? item.Burns : item.Idle, item.Frame, item.Owner, item.Health));
        }
        changes.GoneObjects.AddRange(_unsavedGone);
        _unsaved.Clear();
        _unsavedGone.Clear();
    }

    // --- Fires ----------------------------------------------------------------------------------

    /// <summary>How long a fire still has wood, or null if there is no such fire.</summary>
    public int? BurnsFor(uint id) => _items.TryGetValue(id, out var item) && item.Kind == ObjectKind.Campfire ? SecondsLeft(item) : null;

    // Never more than one can hold, in case the clock was set back.
    private int SecondsLeft(Item fire) => (int)Math.Clamp(fire.Burns - _clock(), 0, _data.Fires?.MostSeconds ?? 0);

    /// <summary>Where fires burn near a place.</summary>
    internal IEnumerable<Vector3> BurningNear(Vector3 at, float reach)
    {
        foreach (uint id in _fires)
            if (_items[id] is var fire && Vector3.DistanceSquared(fire.Pose.Position, at) <= reach * reach && SecondsLeft(fire) > 0)
                yield return fire.Pose.Position;
    }

    /// <summary>Raw food that has lain beside a fire or in flames for long enough. Call once a second.</summary>
    /// <param name="grass">Whether any grass burns.</param>
    internal List<(uint Id, ItemStack Stack)> Roasting(float reach, bool grass, Func<Vector3, bool> inFlames)
    {
        var ready = new List<(uint, ItemStack)>();
        // By squares as wide as the reach, so that much food and many fires cost little.
        (int, int) Square(Vector3 at) => ((int)MathF.Floor(at.X / reach), (int)MathF.Floor(at.Z / reach));
        var burning = _fires.Select(id => _items[id]).Where(f => SecondsLeft(f) > 0).ToLookup(f => Square(f.Pose.Position), f => f.Pose.Position);
        if (burning.Count == 0 && !grass)
            return ready;
        bool Beside(Vector3 at)
        {
            var (x, z) = Square(at);
            for (int i = 0; i < 9; i++)
                foreach (var fire in burning[(x + i % 3 - 1, z + i / 3 - 1)])
                    if (Vector3.DistanceSquared(fire, at) <= reach * reach)
                        return true;
            return false;
        }
        foreach (var item in _items.Values)
        {
            if (item is not { Kind: ObjectKind.Drop, Moving: false, Contents: [var stack] } || stack.Meal != default || _data.Items[stack.Item].Cook == null)
                continue;
            if (!inFlames(item.Pose.Position) && !Beside(item.Pose.Position))
                item.Roast = 0;
            // A big pile takes longer.
            else if (++item.Roast >= Math.Min(RoastSeconds + 2 * stack.Count, 60))
                ready.Add((item.Id, stack));
        }
        return ready;
    }

    private const int RoastSeconds = 10;

    internal void SetBurning(uint id, int seconds)
    {
        _items[id].Burns = _clock() + seconds;
        if (!_items[id].Prop)
            _unsaved.Add(id);
        _loaded.Add(id);
    }

    /// <summary>How far away the nearest burning fire is, or null if there is none.</summary>
    /// <param name="open">Whether nothing is between them and a fire at some place.</param>
    internal float? NearestFire(Vector3 at, float reach, Func<Vector3, bool> open)
    {
        float? nearest = null;
        foreach (var item in Near(at, reach))
            if (item.Kind == ObjectKind.Campfire && SecondsLeft(item) > 0 && Vector3.Distance(item.Pose.Position, at) is var distance && !(distance >= nearest)
                && open(item.Pose.Position))
                nearest = distance;
        return nearest;
    }

    // --- Carts and shoulders --------------------------------------------------------------------

    /// <summary>What is in a cart or boat, or null if there is no such thing.</summary>
    public IReadOnlyList<ItemStack>? CargoOf(uint id) =>
        _items.TryGetValue(id, out var item) && item.Form.Carries ? item.Contents : null;

    /// <summary>The ball in a cannon, if it is loaded, or null if there is no such cannon.</summary>
    public IReadOnlyList<ItemStack>? CannonLoad(uint id) =>
        _items.TryGetValue(id, out var item) && item.Kind == ObjectKind.Cannon ? item.Contents : null;

    internal void SetCargo(uint id, ItemStack[] cargo)
    {
        _items[id].Idle = 0;
        _items[id].Contents = cargo;
        _unsaved.Add(id);
        _loaded.Add(id);
    }

    /// <summary>An id for something that only saves know about.</summary>
    internal uint NewId() => _nextId++;

    /// <summary>Removes something from saves that isn't in the world.</summary>
    internal void Forget(uint id) => _unsavedGone.Add(id);

    internal void StartPull(uint id)
    {
        var cart = _items[id];
        cart.Pulled = true;
        StartMoving(cart);
        // Anything lying on it should fall.
        WakeAround(cart.Pose.Position, CartShape.Length);
    }

    internal void MovePulled(uint id, in ObjectPose pose)
    {
        _items[id].Pose = pose;
        _grid.Set(id, pose.Position);
    }

    /// <summary>Leaves a cart where it is. The physics lowers its shafts to the ground, and then it rests.</summary>
    internal void StopPull(uint id)
    {
        var cart = _items[id];
        cart.Pulled = false;
        cart.LastReport = _tick;
        _physics.Park(id, cart.Pose);
    }

    /// <summary>Lets everything that was dropped around a place fly there.</summary>
    internal void Draw(ushort frame, Vector3 at, float reach)
    {
        if (frame != 0)
            return;
        foreach (var item in Near(at, reach).Where(i => i.Kind == ObjectKind.Drop && i.Frame == 0 && !i.Prop).ToList())
            if ((at - item.Pose.Position) is var to && to.Length() > 1.2f)
                // So fast that they fall down about there
                Push(item.Id, new Vector3(to.X * 1.4f, 5f + MathF.Max(0f, to.Y) * 1.2f, to.Z * 1.4f), new Vector3(to.Z, 0f, -to.X) * 0.5f);
    }

    public void Push(uint id, Vector3 velocity, Vector3 spin)
    {
        if (!_items.TryGetValue(id, out var item) || item.Frame != 0)
            return;
        item.SlowTicks = item.StillTicks = 0;
        _physics.Push(id, velocity, spin);
    }

    /// <summary>Lets objects on changed ground settle again.</summary>
    internal void WakeOn(in GroundRect r)
    {
        var middle = new Vector3((r.MinX + r.MaxX) / 2f, 0f, (r.MinZ + r.MaxZ) / 2f);
        WakeAround(middle, new Vector2(r.MaxX - r.MinX, r.MaxZ - r.MinZ).Length() / 2f + LogShape.Length / 2f, flat: true);
    }

    /// <summary>Lifts whatever lies or stands on ground or in a house that rose. It settles there again by itself.</summary>
    /// <param name="height">How high something is now that was at a place.</param>
    internal void Lift(in GroundRect r, Func<Vector3, float> height)
    {
        var middle = new Vector3((r.MinX + r.MaxX) / 2f, 0f, (r.MinZ + r.MaxZ) / 2f);
        foreach (var item in Near(middle, new Vector2(r.MaxX - r.MinX, r.MaxZ - r.MinZ).Length() / 2f + 1f, flat: true).ToList())
        {
            if (item.Frame != 0 || item.Pulled || !(height(item.Pose.Position) is var y && y > item.Pose.Position.Y + 0.001f))
                continue;
            if (!item.Moving)
                StartMoving(item);
            item.Pose = item.Pose with { Position = item.Pose.Position with { Y = y } };
            _grid.Set(item.Id, item.Pose.Position);
            _physics.SetResting(item.Id, item.Pose);
            _physics.SetMoving(item.Id);
            item.SlowTicks = item.StillTicks = 0;
            _physics.Wake(item.Id);
        }
    }

    /// <summary>Whether nothing lies or stands this close to a point, on the map.</summary>
    /// <param name="above">Whatever is lower than this doesn't count.</param>
    internal bool IsClear(Vector3 at, float reach, float above = float.MinValue)
    {
        foreach (var item in Near(at, reach + ObjectForm.LongestReach, flat: true))
            if (item.Form.Nearest(item.Pose, at).Y > above && new Vector2(item.Form.Nearest(item.Pose, at).X - at.X, item.Form.Nearest(item.Pose, at).Z - at.Z).Length() < reach + item.Form.Radius)
                return false;
        return true;
    }

    /// <summary>Lets objects settle again after something that may have held them up is gone.</summary>
    internal void WakeNear(Vector3 at, float radius) => WakeAround(at, radius);

    /// <summary>Wakes everything of which any part could be this close.</summary>
    private void WakeAround(Vector3 at, float radius, bool flat = false)
    {
        foreach (var item in Near(at, radius + ObjectForm.LongestReach, flat))
        {
            Vector3 to = item.Pose.Position - at;
            if (flat)
                to.Y = 0f;
            // Logs that move are simulated anyway. A cart that was just let go is only set down once, so it must hear of this.
            if (item.Prop || item.Frame != 0 || (item.Moving && (!item.Form.Stands || item.Pulled)) || to.Length() > radius + item.Form.Reach)
                continue;
            item.SlowTicks = item.StillTicks = 0;
            _physics.Wake(item.Id);
        }
    }

    private IEnumerable<Item> Near(Vector3 at, float radius, bool flat = false)
    {
        _found.Clear();
        _grid.Query(at, radius, _found);
        foreach (uint id in _found)
        {
            Vector3 to = _items[id].Pose.Position - at;
            if (flat)
                to.Y = 0f;
            if (to.LengthSquared() < radius * radius)
                yield return _items[id];
        }
    }

    /// <summary>The nearest thing of a kind that lies still and suits, or 0.</summary>
    internal uint Closest(ObjectKind kind, Vector3 at, float radius, Func<ObjectPose, bool> suits, bool burning = false)
    {
        uint best = 0;
        float nearest = float.MaxValue;
        foreach (var item in Near(at, radius))
            if (item.Kind == kind && !item.Moving && Vector3.DistanceSquared(item.Pose.Position, at) is var distance && distance < nearest && (!burning || BurnsFor(item.Id) > 0) && suits(item.Pose))
                (best, nearest) = (item.Id, distance);
        return best;
    }

    /// <summary>Whether something that can be moved is at a point.</summary>
    internal bool LooseAt(Vector3 at)
    {
        foreach (var item in Near(at, ObjectForm.LongestReach + 1f))
            if (item.Form.Holds(item.Pose, at))
                return true;
        return false;
    }

    /// <summary>Whether any point along a log or trunk is somewhere, given each point and how thick the wood is there.</summary>
    internal bool WoodNear(Vector3 at, float radius, Func<Vector3, float, bool> touches)
    {
        foreach (var item in Near(at, radius + ObjectForm.LongestReach))
        {
            if (!item.Form.IsWood)
                continue;
            Vector3 along = Vector3.Transform(Vector3.UnitY, item.Pose.Rotation) * item.Form.HalfAxis;
            for (int i = -8; i <= 8; i++)
                if (touches(item.Pose.Position + along * (i / 8f), item.Form.Radius))
                    return true;
        }
        return false;
    }

    /// <summary>Whether something solid is in the way of someone who would stand here.</summary>
    internal bool Blocks(Vector3 feet)
    {
        const float radius = Locomotion.CapsuleRadius;
        foreach (var item in Near(feet, ObjectForm.LongestReach + Locomotion.CapsuleHeight))
            if (item.Form is { Stands: true, Rideable: false } || item.Form.IsWood)
                for (float up = radius; up < Locomotion.CapsuleHeight; up += (Locomotion.CapsuleHeight - 2f * radius) / 3f)
                    if (feet + new Vector3(0f, up, 0f) is var point
                        && (item.Form.Stands ? item.Form.DistanceOutside(item.Pose, point) : item.Form.DistanceTo(item.Pose, point) - item.Form.Radius) < radius - 0.05f)
                        return true;
        return false;
    }

    /// <summary>Whether a cart, bench or fire stands on some ground.</summary>
    internal bool StandsOn(in GroundRect r)
    {
        var middle = new Vector3((r.MinX + r.MaxX) / 2f, 0f, (r.MinZ + r.MaxZ) / 2f);
        foreach (var item in Near(middle, new Vector2(r.MaxX - r.MinX, r.MaxZ - r.MinZ).Length() / 2f + 1f, flat: true))
            if (item.Form.Stands && item.Pose.Position is var p && p.X > r.MinX - 1f && p.X < r.MaxX + 1f && p.Z > r.MinZ - 1f && p.Z < r.MaxZ + 1f)
                return true;
        return false;
    }

    /// <summary>Whether a cart, bench or fire stands where something is to be built.</summary>
    internal bool StandsIn(IReadOnlyList<SolidBox> boxes)
    {
        const float step = 0.3f;
        foreach (var item in Near(boxes[0].Center, 6f))
        {
            if (!item.Form.Stands)
                continue;
            foreach (var box in boxes)
            {
                Vector3 half = Vector3.Max(box.Size / 2f - new Vector3(0.05f), Vector3.Zero);
                int nx = (int)MathF.Ceiling(2f * half.X / step), ny = (int)MathF.Ceiling(2f * half.Y / step), nz = (int)MathF.Ceiling(2f * half.Z / step);
                for (int x = 0; x <= nx; x++)
                    for (int y = 0; y <= ny; y++)
                        for (int z = 0; z <= nz; z++)
                        {
                            var part = new Vector3(nx == 0 ? 0.5f : (float)x / nx, ny == 0 ? 0.5f : (float)y / ny, nz == 0 ? 0.5f : (float)z / nz);
                            Vector3 point = box.Center + Vector3.Transform((part * 2f - Vector3.One) * half, box.Turn);
                            if (item.Form.DistanceOutside(item.Pose, point) < 0.02f)
                                return true;
                        }
            }
        }
        return false;
    }

    /// <summary>Everything that lies still with its middle this close, nearest first.</summary>
    internal List<uint> LyingNear(Vector3 at, float radius) =>
        [.. Near(at, radius).Where(i => !i.Moving).OrderBy(i => Vector3.DistanceSquared(i.Pose.Position, at)).ThenBy(i => i.Id).Select(i => i.Id)];

    /// <summary>The nearest log or trunk in front of someone, with how far it is.</summary>
    /// <param name="sees">Whether nothing hides a point from them.</param>
    internal (uint Id, float Distance)? InFront(Vector3 feet, Vector3 forward, float reach, Func<Vector3, bool> sees)
    {
        Item? best = null;
        float nearest = reach;
        foreach (var item in Near(feet, reach + ObjectForm.LongestReach + 1f))
        {
            if (!item.Form.IsWood)
                continue;
            if (item.Form.InFront(item.Pose, feet, forward) is { } distance && distance < nearest
                && sees(item.Form.Nearest(item.Pose, feet + new Vector3(0f, 0.8f, 0f)) + new Vector3(0f, 0.1f, 0f)))
                (best, nearest) = (item, distance);
        }
        return best == null ? null : (best.Id, nearest);
    }

    /// <summary>Rolls a log away from someone who hit it.</summary>
    internal void Roll(uint id, Vector3 forward) =>
        Push(id, forward * 3.5f + new Vector3(0f, 1f, 0f), Vector3.Cross(Vector3.UnitY, forward) * 5f);

    // --- Moving and coming to rest ---------------------------------------------------------------

    private void StartMoving(Item item)
    {
        Leaves(item);
        item.Moving = true;
        item.ReachedTick = item.LastReport = _tick;
        item.Reached = item.Pose.Position;
        item.SlowTicks = item.StillTicks = item.Tipped = 0;
        _moving.Add(item.Id);
        _physics.SetMoving(item.Id);
    }

    /// <summary>Lets something rest that has stopped, unless it stands as it never could.</summary>
    private void Settle(Item item)
    {
        if (!item.Moving || item.Tipped >= MostTips || Topple(item) is not { } spin)
        {
            Rest(item);
            return;
        }
        (item.Tipped, item.SlowTicks, item.StillTicks, item.LastReport) = (item.Tipped + 1, 0, 0, _tick);
        _physics.Push(item.Id, new Vector3(0f, 1.3f, 0f), spin);
    }

    private void Rest(Item item)
    {
        // The tick counts are kept. Logs in a pile wake each other, so one that has already settled must be able to go
        // straight back to sleep, or they would take turns keeping the pile awake for ever.
        if (item.Moving)
        {
            item.Moving = false;
            item.Idle = 0;
            item.Round();
            _moving.Remove(item.Id);
            _rested.Add(item.Id);
            if (!item.Prop)
                _unsaved.Add(item.Id);
        }
        _physics.SetResting(item.Id, item.Pose);
    }

    private static bool SamePlace(in ObjectPose a, in ObjectPose b, float distance, float turn) =>
        Vector3.DistanceSquared(a.Position, b.Position) < distance * distance && MathF.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) > turn;

    /// <summary>Takes in the last physics step. Call once per tick, before sending anything.</summary>
    internal void Update(uint tick)
    {
        _tick = tick;
        _rested.Clear();
        Drift();
        Simmer();
        _reports.Clear();
        _ended.Clear();
        _physics.Collect(_reports);
        foreach (var report in _reports)
        {
            if (!_items.TryGetValue(report.Id, out var item) || item.Pulled)
                continue;
            item.LastReport = tick;
            if (item.Form.Stands && !item.Moving && SamePlace(report.Pose, item.Pose, NudgeDistance, NudgeTurn))
            {
                // Too small a change to tell anyone, so it must be exactly where they think it is.
                _physics.SetResting(item.Id, item.Pose);
                continue;
            }
            if (!item.Moving && !SamePlace(report.Pose, item.Pose, NudgeDistance, NudgeTurn))
            {
                StartMoving(item);
                // Whatever leaned on it gets a fresh chance to fall.
                WakeAround(item.Pose.Position, item.Form.Reach);
            }
            if (report.Carried && Vector3.DistanceSquared(report.Pose.Position, item.Reached) > TravelDistance * TravelDistance)
                (item.Reached, item.ReachedTick) = (report.Pose.Position, tick);
            // Something still wobbling after a long time without getting anywhere is stuck, so be less and less picky.
            // Balls would roll down a gentle slope for ever, which grass doesn't let them.
            float patience = item.Moving ? 1f + (tick - item.ReachedTick) / ((item.Contents is [{ Count: 1 } one] && _data.KindOf(one).Rolls ? 1.2f : 6f) * SimConfig.TickRate) : 1f;
            item.SlowTicks = report.Speed < RestSpeed * patience && report.Spin < RestSpin * patience ? item.SlowTicks + 1 : 0;
            item.StillTicks++;
            if (!SamePlace(report.Pose, item.Anchor, ShakeDistance, ShakeTurn))
                (item.Anchor, item.StillTicks) = (report.Pose, 0);
            if (item.Moving)
            {
                // Nothing can be nowhere, and a world with such a thing in it could not be saved.
                if (!float.IsFinite(report.Pose.Position.LengthSquared()) || !float.IsFinite(report.Pose.Rotation.LengthSquared()))
                {
                    _ended.Add(item.Id);
                    continue;
                }
                (item.Velocity, item.Turning) = (report.Velocity, report.Turning);
                item.Pose = report.Pose;
                _grid.Set(item.Id, item.Pose.Position);
                if (item.Pose.Position.Y < _voidHeight)
                {
                    _ended.Add(item.Id);
                    continue;
                }
            }
            if (item.SlowTicks >= RestTicks || item.StillTicks >= StillRestTicks)
                Settle(item);
        }
        foreach (uint id in _ended)
            Remove(id);
        _ended.Clear();
        foreach (uint id in _moving)
            if (!_items[id].Pulled && tick - _items[id].LastReport > SilentTicks)
                _ended.Add(id);
        foreach (uint id in _ended)
            Settle(_items[id]);
        _ended.Clear();
        foreach (uint id in _rested)
            if (_items[id] is { Kind: ObjectKind.Drop, Frame: 0 })
                _ended.Add(id);
        foreach (uint id in _ended)
            // One that came to rest at the same moment may have joined a pile already.
            if (!_items.TryGetValue(id, out var fallen))
                continue;
            // Dropped by someone who flew above an island
            else if (fallen.Pose is var at && _frames.IslandFor(at.Position, 0, tick) is not 0 and var island)
            {
                ItemStack[] contents = fallen.Contents;
                Remove(id);
                Became?.Invoke(id, JoinPile(AddAboard(island, _frames.At(island, tick).ToLocal(at), ObjectForm.Drop, contents)));
            }
            else
                JoinPile(id);
        if (tick % (10 * SimConfig.TickRate) != 0)
            return;
        _ended.Clear();
        foreach (var item in _items.Values)
            // What is left of a fire disappears as long after it went out as dropped things do.
            if ((item.EndTick != 0 && tick >= item.EndTick) || (item is { Kind: ObjectKind.Campfire, Prop: false } && _clock() - item.Burns >= _data.DropMinutes * 60L))
                _ended.Add(item.Id);
        foreach (uint id in _ended.ToArray())
            TakeApart(id);
        Rot();
    }

    private const int RotSeconds = 10, SaveIdleEvery = 60;
    private readonly List<Item> _rotten = [];

    /// <summary>Someone used it, so it stays.</summary>
    internal void Touch(uint id)
    {
        if (_items.TryGetValue(id, out var item))
            item.Idle = 0;
    }

    /// <summary>
    /// What nobody touches for many days falls apart, or the world would fill up with forgotten logs and carts. Goes by how
    /// long the server runs, like the wear of buildings. A cart takes its load with it. Call every <see cref="RotSeconds"/>.
    /// </summary>
    private void Rot()
    {
        foreach (uint id in _flyers)
            if (_items[id] is { } resting && resting.Health < resting.Form.Flyer.Health && _data.Flyers is { } flyers)
            {
                resting.Health = MathF.Min(resting.Form.Flyer.Health, resting.Health + flyers.HealPerMinute * RotSeconds / 60f);
                _unsaved.Add(id);
            }
        foreach (var item in _items.Values)
        {
            // A tame flying animal waits for its owner however long they are away.
            if (item.Moving || item.Prop || item.Frame != 0 && !item.Form.IsWood || item.Kind is ObjectKind.Drop or ObjectKind.Campfire or ObjectKind.Flyer)
                continue;
            item.Idle += RotSeconds;
            if (item.Idle >= (item.Form.IsWood ? _data.LogDays : _data.StandDays) * 86400L)
                _rotten.Add(item);
            // Now and then is enough, and not for all of them at once.
            else if ((item.Idle / RotSeconds + item.Id) % SaveIdleEvery == 0)
                _unsaved.Add(item.Id);
        }
        foreach (var item in _rotten)
            Remove(item.Id);
        _rotten.Clear();
    }

    /// <summary>Logs and trunks that moved in this tick, and how.</summary>
    internal IEnumerable<RollingLog> RollingWood()
    {
        foreach (uint id in _moving)
            if (_items[id] is { Form.IsWood: true } item && item.LastReport == _tick)
                yield return new(item.Form, item.Pose, item.Velocity, item.Turning);
    }

    // --- Telling clients ------------------------------------------------------------------------

    /// <summary>Tells one client about anything nearby that came to rest, disappeared or appeared this tick.</summary>
    internal void SendChanges(Viewer viewer, Vector3 at, PacketWriter w, Action<Delivery> send)
    {
        int count = 0;
        foreach (uint id in _rested)
            count += viewer.Known.ContainsKey(id) ? 1 : 0;
        if (count > 0)
        {
            w.Begin(MessageType.ObjectsRest).UInt32(_tick);
            w.VarUInt((uint)count);
            foreach (uint id in _rested)
            {
                if (!viewer.Known.ContainsKey(id))
                    continue;
                w.VarUInt(id);
                // It may have been struck again, but never within the same update.
                _items[id].Write(w);
            }
            send(Delivery.Reliable);
        }
        _ended.Clear();
        foreach (uint id in _removed)
            if (viewer.Known.Remove(id))
                _ended.Add(id);
        SendLeave(w, send);
        foreach (uint id in _loaded)
        {
            if (!viewer.Known.ContainsKey(id) || !_items.TryGetValue(id, out var cart))
                continue;
            if (cart.Kind == ObjectKind.Campfire)
            {
                w.Begin(MessageType.Fire).UInt32(_tick);
                w.VarUInt(id);
                w.VarUInt((uint)SecondsLeft(cart));
                PotView.Write(w, cart.Shown);
                send(Delivery.Reliable);
                continue;
            }
            w.Begin(MessageType.Cargo).VarUInt(id);
            WriteCargo(w, cart.Contents);
            send(Delivery.Reliable);
        }
        // At once, so that there is no gap between a tree disappearing and its trunk falling.
        _sorted.Clear();
        foreach (uint id in _added)
            if (_items.TryGetValue(id, out var item) && Vector3.DistanceSquared(item.Pose.Position, at) is var distance and < Enter * Enter
                && !viewer.Known.ContainsKey(id))
                _sorted.Add((distance, item));
        SendEnter(viewer, w, send);
    }

    /// <summary>Call after every client has had <see cref="SendChanges"/>.</summary>
    internal void ChangesSent()
    {
        _removed.Clear();
        _added.Clear();
        _loaded.Clear();
    }

    private static void WriteCargo(PacketWriter w, ItemStack[] cargo)
    {
        w.Byte((byte)cargo.Length);
        foreach (var stack in cargo)
            stack.Write(w);
    }

    private void SendLeave(PacketWriter w, Action<Delivery> send)
    {
        if (_ended.Count == 0)
            return;
        w.Begin(MessageType.ObjectsLeave).VarUInt((uint)_ended.Count);
        foreach (uint id in _ended)
            w.VarUInt(id);
        send(Delivery.Reliable);
    }

    internal void UpdateInterest(Viewer viewer, Vector3 at, PacketWriter w, Action<Delivery> send)
    {
        _ended.Clear();
        foreach (uint id in viewer.Known.Keys)
            if (!_items.TryGetValue(id, out var known) || Vector3.DistanceSquared(known.Pose.Position, at) > Leave * Leave)
                _ended.Add(id);
        foreach (uint id in _ended)
            viewer.Known.Remove(id);
        SendLeave(w, send);

        _sorted.Clear();
        _found.Clear();
        _grid.Query(at, Enter, _found);
        foreach (uint id in _found)
        {
            if (viewer.Known.ContainsKey(id))
                continue;
            var item = _items[id];
            float distance = Vector3.DistanceSquared(item.Pose.Position, at);
            if (distance < Enter * Enter)
                _sorted.Add((distance, item));
        }
        SendEnter(viewer, w, send);
    }

    /// <summary>Introduces the nearest of what is in the list.</summary>
    private void SendEnter(Viewer viewer, PacketWriter w, Action<Delivery> send)
    {
        if (_sorted.Count == 0)
            return;
        _sorted.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        int count = Math.Min(_sorted.Count, MaxEnterAtOnce);
        w.Begin(MessageType.ObjectsEnter).UInt32(_tick);
        w.VarUInt((uint)count);
        for (int i = 0; i < count; i++)
        {
            var item = _sorted[i].Item;
            viewer.Known[item.Id] = 0f;
            w.VarUInt(item.Id);
            item.Form.Write(w);
            w.Bool(!item.Moving);
            w.VarUInt(item.Frame);
            item.Write(w);
            if (item.Kind == ObjectKind.Drop)
                (item.Contents is [var only] ? only : default).Write(w);
            else if (item.Form.HasCargo)
                WriteCargo(w, item.Contents);
            else if (item.Kind == ObjectKind.Campfire)
            {
                w.VarUInt((uint)SecondsLeft(item) << 1 | (item.Prop ? 1u : 0u));
                PotView.Write(w, item.Shown);
            }
            // What is in it is a surprise.
            else if (item.Kind == ObjectKind.Cache)
                WriteChest(w, item);
        }
        send(Delivery.Reliable);
    }

    /// <summary>Sends as many moving objects as fit, the most overdue first.</summary>
    internal void SendMovers(Viewer viewer, Vector3 at, PacketWriter w, Action<Delivery> send)
    {
        _sorted.Clear();
        foreach (uint id in _moving.Concat(_tumbling))
        {
            ref float overdue = ref CollectionsMarshal.GetValueRefOrNullRef(viewer.Known, id);
            if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref overdue))
                continue;
            var item = _items[id];
            float distance = Vector3.DistanceSquared(item.Pose.Position, at);
            overdue += distance < 40f * 40f ? 1f : 0.5f;
            if (overdue >= 1f)
                _sorted.Add((overdue, item));
        }
        if (_sorted.Count == 0)
            return;
        _sorted.Sort(static (a, b) => b.Order.CompareTo(a.Order));
        int count = Math.Min(_sorted.Count, MaxMoverBytes / BytesPerMover);
        w.Begin(MessageType.ObjectsMove).UInt32(_tick);
        w.Vector3(at);
        w.Byte((byte)count);
        for (int i = 0; i < count; i++)
        {
            var item = _sorted[i].Item;
            viewer.Known[item.Id] = 0f;
            w.VarUInt(item.Id);
            SnapshotCodec.WriteOffset(w, item.Pose.Position - at);
            w.UInt32(PackedRotation.Pack(item.Pose.Rotation));
        }
        send(Delivery.Unreliable);
    }
}
