using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Items;

/// <param name="Wear">How many uses are gone, for things that wear out.</param>
/// <param name="Meal">What each of them gives, for cooked meals.</param>
public readonly record struct ItemStack(ushort Item, ushort Count, ushort Wear = 0, Meal Meal = default)
{
    public bool Empty => Count == 0;

    /// <summary>Whether these can be told apart from others in no way but their number.</summary>
    public bool Same(in ItemStack other) => Item == other.Item && Wear == other.Wear && Meal == other.Meal;

    public void Write(PacketWriter w)
    {
        // Nearly nothing is a meal, so that costs no more than one bit.
        bool meal = !Empty && Meal != default;
        w.VarUInt(Count * 2u + (meal ? 1u : 0u));
        if (Empty)
            return;
        w.VarUInt(Item);
        w.VarUInt(Wear);
        if (!meal)
            return;
        w.Byte(Meal.Dish);
        w.Byte(Meal.Food);
        w.Byte(Meal.Water);
        w.Byte((byte)Meal.Effect);
        w.Byte(Meal.Minutes);
    }

    public static ItemStack Read(ref PacketReader r)
    {
        uint code = r.VarUInt();
        if ((ushort)(code / 2) is not (> 0 and var count))
            return default;
        var stack = new ItemStack((ushort)r.VarUInt(), count, (ushort)r.VarUInt());
        return code % 2 == 0 ? stack : stack with { Meal = new Meal(r.Byte(), r.Byte(), r.Byte(), (Effect)r.Byte(), r.Byte()) };
    }
}

/// <summary>
/// What a player carries. Nothing here creates or destroys items except <see cref="Add"/>,
/// <see cref="Take"/> and <see cref="Use"/>, and all say what happened.
/// </summary>
public sealed class Pack
{
    /// <summary>The first slots are the ones a player can hold in their hand.</summary>
    public const int HandSlots = 8;
    /// <summary>After the ordinary slots of a pack comes one for each place where something can be worn.</summary>
    public const int WornSlots = 3;

    private readonly GameData _data;
    private readonly ItemStack[] _slots;

    private readonly bool _chest;

    /// <param name="slots">More than the rules allow only if a saved pack already uses them.</param>
    /// <param name="chest">A chest has exactly this many slots, and no limit to its weight.</param>
    public Pack(GameData data, int slots = 0, bool chest = false)
    {
        _data = data;
        _chest = chest;
        int ordinary = chest ? slots : Math.Max(slots, data.Pack.Slots);
        _slots = new ItemStack[ordinary + (chest ? 0 : WornSlots)];
        Slots = new ArraySegment<ItemStack>(_slots, 0, ordinary);
        Worn = new ArraySegment<ItemStack>(_slots, ordinary, _slots.Length - ordinary);
    }

    private int MaxGrams => _chest ? int.MaxValue : _data.Pack.MaxGrams;

    /// <summary>The ordinary slots, where anything can go.</summary>
    public IReadOnlyList<ItemStack> Slots { get; }
    /// <summary>What is worn, in the order of <see cref="WornOn"/>. Being worn, it is not used to make anything.</summary>
    public IReadOnlyList<ItemStack> Worn { get; }
    /// <summary>Both: first the ordinary ones, then what is worn.</summary>
    public IReadOnlyList<ItemStack> All => _slots;
    /// <summary>The slot among <see cref="All"/> for something worn there.</summary>
    public int SlotFor(WornOn place) => Slots.Count + (int)place - 1;
    public int Grams { get; private set; }
    public bool Empty => Array.TrueForAll(_slots, s => s.Empty);

    /// <summary>How many percent slower this weight makes someone.</summary>
    public byte Slow
    {
        get
        {
            var rules = _data.Pack;
            long over = Math.Clamp(Grams - rules.ComfortGrams, 0, rules.MaxGrams - rules.ComfortGrams);
            return (byte)(over * rules.SlowestPercent / (rules.MaxGrams - rules.ComfortGrams));
        }
    }

    /// <summary>The item in a slot, or null if it is empty.</summary>
    public ItemKind? KindIn(int slot) => slot >= 0 && slot < Slots.Count && !_slots[slot].Empty ? Kind(_slots[slot]) : null;

    private ItemKind Kind(in ItemStack stack) => _data.Items[stack.Item];

    /// <summary>Whether something may go into a slot at all.</summary>
    private bool Suits(int slot, in ItemStack stack) => slot < Slots.Count || stack.Empty || (Kind(stack).Worn is not WornOn.None and var place && SlotFor(place) == slot);

    private void Set(int slot, in ItemStack stack)
    {
        ref var old = ref _slots[slot];
        if (!old.Empty)
            Grams -= Kind(old).Grams * old.Count;
        old = stack.Empty ? default : stack;
        if (!old.Empty)
            Grams += Kind(old).Grams * old.Count;
    }

    /// <summary>How many more of the same could go on top of what is in a slot.</summary>
    private int Room(int slot, in ItemStack stack)
    {
        var there = _slots[slot];
        if (there.Empty)
            return Kind(stack).Stack;
        // A stack can be over the limit if the limit was lowered since.
        return there.Same(stack) ? Math.Max(0, Kind(stack).Stack - there.Count) : 0;
    }

    /// <summary>How many of these could be picked up, going by both space and weight.</summary>
    public int RoomFor(in ItemStack stack)
    {
        if (stack.Empty || Kind(stack).Large)
            return 0;
        int grams = Kind(stack).Grams, space = 0;
        for (int i = 0; i < Slots.Count && space < stack.Count; i++)
            space += Room(i, stack);
        int weight = grams == 0 ? stack.Count : Math.Max(0, MaxGrams - Grams) / grams;
        return Math.Min(stack.Count, Math.Min(space, weight));
    }

    /// <summary>Puts in as many as fit and returns how many that was. Fills started stacks first.</summary>
    public int Add(in ItemStack stack)
    {
        int left = RoomFor(stack), added = left;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < Slots.Count && left > 0; i++)
            {
                if (_slots[i].Empty != (pass == 1))
                    continue;
                int count = Math.Min(left, Room(i, stack));
                if (count == 0)
                    continue;
                Set(i, stack with { Count = (ushort)(_slots[i].Count + count) });
                left -= count;
            }
        return added - left;
    }

    /// <summary>Removes up to this many from a slot and returns them.</summary>
    public ItemStack Take(int slot, int count)
    {
        if (slot < 0 || slot >= _slots.Length || count <= 0 || _slots[slot].Empty)
            return default;
        var there = _slots[slot];
        count = Math.Min(count, there.Count);
        Set(slot, there with { Count = (ushort)(there.Count - count) });
        return there with { Count = (ushort)count };
    }

    public int CountOf(ushort item)
    {
        int count = 0;
        foreach (var s in Slots)
            count += !s.Empty && s.Item == item ? s.Count : 0;
        return count;
    }

    /// <summary>Uses up this many of something, from the last slots first. Only call when there are enough.</summary>
    public void Spend(ushort item, int count)
    {
        for (int i = Slots.Count - 1; i >= 0 && count > 0; i--)
            if (!_slots[i].Empty && _slots[i].Item == item)
                count -= Take(i, count).Count;
    }

    /// <summary>Makes a tool like new.</summary>
    public void Mend(int slot) => Set(slot, _slots[slot] with { Wear = 0 });

    /// <summary>Whether something in here could hold more water.</summary>
    public bool Thirsty => Slots.Any(s => !s.Empty && Kind(s).Holds > 0 && s.Wear > 0);

    /// <summary>Fills everything that holds water.</summary>
    public void Fill()
    {
        for (int i = 0; i < Slots.Count; i++)
            if (!_slots[i].Empty && Kind(_slots[i]).Holds > 0)
                Set(i, _slots[i] with { Wear = 0 });
    }

    /// <summary>Takes one drink out of something that has some left.</summary>
    public void Sip(int slot) => Set(slot, _slots[slot] with { Wear = (ushort)(_slots[slot].Wear + 1) });

    /// <summary>Uses a tool once. Returns true if that broke it.</summary>
    public bool Use(int slot)
    {
        if (slot < 0 || slot >= _slots.Length || _slots[slot] is not { Empty: false } tool || Kind(tool).Uses == 0)
            return false;
        bool broke = tool.Wear + 1 >= Kind(tool).Uses;
        Set(slot, broke ? default : tool with { Wear = (ushort)(tool.Wear + 1) });
        return broke;
    }

    /// <summary>
    /// Moves some of one slot to another: onto more of the same, into an empty one, or swapping two whole
    /// stacks. Returns false if nothing changed.
    /// </summary>
    public bool Move(int from, int to, int count)
    {
        if (from == to || from < 0 || to < 0 || from >= _slots.Length || to >= _slots.Length || count <= 0 || _slots[from].Empty)
            return false;
        ItemStack a = _slots[from], b = _slots[to];
        if (!Suits(to, a) || !Suits(from, b) && !b.Same(a))
            return false;
        count = Math.Min(count, a.Count);
        if (b.Empty && count == a.Count || !b.Empty && !b.Same(a))
        {
            if (count < a.Count)
                return false;
            Set(from, b);
            Set(to, a);
            return true;
        }
        count = Math.Min(count, Room(to, a));
        if (count == 0)
            return false;
        Set(from, a with { Count = (ushort)(a.Count - count) });
        Set(to, a with { Count = (ushort)(b.Count + count) });
        return true;
    }

    /// <summary>
    /// Moves some of a slot into a slot of another pack or chest, as far as there is room. Different things swap places, if
    /// both can carry them. Returns false if nothing changed.
    /// </summary>
    public static bool Transfer(Pack from, int slot, Pack to, int toSlot, int count)
    {
        if (from == to)
            return from.Move(slot, toSlot, count);
        if (slot < 0 || toSlot < 0 || slot >= from._slots.Length || toSlot >= to._slots.Length || count <= 0 || from._slots[slot].Empty)
            return false;
        ItemStack a = from._slots[slot], b = to._slots[toSlot];
        if (!to.Suits(toSlot, a) || !from.Suits(slot, b) && !b.Same(a))
            return false;
        count = Math.Min(count, a.Count);
        if (!b.Empty && !b.Same(a))
        {
            int gain = to.Kind(a).Grams * a.Count - to.Kind(b).Grams * b.Count;
            // Whoever is over the limit already may still make it better.
            if (count < a.Count || (gain > 0 && to.Grams + gain > to.MaxGrams) || (gain < 0 && from.Grams - gain > from.MaxGrams))
                return false;
            from.Set(slot, b);
            to.Set(toSlot, a);
            return true;
        }
        int grams = to.Kind(a).Grams;
        count = Math.Min(count, to.Room(toSlot, a));
        if (grams > 0)
            count = Math.Min(count, Math.Max(0, to.MaxGrams - to.Grams) / grams);
        if (count == 0)
            return false;
        to.Set(toSlot, a with { Count = (ushort)(b.Count + count) });
        from.Set(slot, a with { Count = (ushort)(a.Count - count) });
        return true;
    }

    /// <summary>Puts a saved stack back exactly where it was, even if the rules have become stricter.</summary>
    public void Restore(int slot, in ItemStack stack) => Set(slot, stack);

    /// <summary>Empties the pack and returns everything that was in it.</summary>
    public ItemStack[] Clear()
    {
        var all = _slots.Where(s => !s.Empty).ToArray();
        Array.Clear(_slots);
        Grams = 0;
        return all;
    }

    public void Write(PacketWriter w)
    {
        w.Byte((byte)Slots.Count);
        foreach (var s in _slots)
            s.Write(w);
    }

    /// <summary>Returns null if the message is damaged.</summary>
    public static Pack? Read(ref PacketReader r, GameData data, bool chest = false)
    {
        var pack = new Pack(data, r.Byte(), chest);
        for (int i = 0; i < pack._slots.Length && !r.Failed; i++)
        {
            var stack = ItemStack.Read(ref r);
            if (!stack.Empty && stack.Item >= data.Items.Count)
                return null;
            pack.Set(i, stack);
        }
        return r.Failed ? null : pack;
    }
}
