using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Items;

/// <param name="Wear">How many uses are gone, for things that wear out.</param>
/// <param name="Meal">What each of them gives, for cooked meals.</param>
/// <param name="Traits">What is better about it than about others, for relics.</param>
/// <param name="Find">What makes it different from all others, for finds.</param>
public readonly record struct ItemStack(ushort Item, ushort Count, ushort Wear = 0, Meal Meal = default, Trait Traits = Trait.None, Find Find = default)
{
    public bool Empty => Count == 0;

    /// <summary>Whether these can be told apart from others in no way but their number.</summary>
    public bool Same(in ItemStack other) => Item == other.Item && Wear == other.Wear && Meal == other.Meal && Traits == other.Traits && Find == other.Find;

    public void Write(PacketWriter w)
    {
        // Nearly nothing is a meal or a relic, so that costs no more than a bit each.
        bool meal = !Empty && Meal != default, relic = !Empty && Traits != Trait.None, find = !Empty && Find.Made;
        w.VarUInt(Count * 8u + (meal ? 1u : 0u) + (relic ? 2u : 0u) + (find ? 4u : 0u));
        if (Empty)
            return;
        w.VarUInt(Item);
        w.VarUInt(Wear);
        if (relic)
            w.Byte((byte)Traits);
        if (find)
            Find.Write(w);
        if (!meal)
            return;
        w.Byte(Meal.Food);
        w.Byte(Meal.Water);
        w.Byte((byte)((int)Meal.Effect | Meal.Strength << 4));
        w.Byte(Meal.Minutes);
        w.Byte((byte)((int)Meal.Grade | (int)Meal.Style << 4));
        w.VarUInt(Meal.Main);
        w.VarUInt(Meal.Side);
    }

    public static ItemStack Read(ref PacketReader r)
    {
        uint code = r.VarUInt();
        if ((ushort)(code / 8) is not (> 0 and var count))
            return default;
        var stack = new ItemStack((ushort)r.VarUInt(), count, (ushort)r.VarUInt());
        if ((code & 2) != 0)
            stack = stack with { Traits = (Trait)r.Byte() };
        if ((code & 4) != 0)
            stack = stack with { Find = Find.Read(ref r) };
        if (code % 2 == 0)
            return stack;
        byte food = r.Byte(), water = r.Byte(), effect = r.Byte(), minutes = r.Byte(), how = r.Byte();
        return stack with { Meal = new Meal(food, water, (Effect)(effect & 15), minutes, (byte)(effect >> 4), (Grade)(how & 15), (Style)(how >> 4), (ushort)r.VarUInt(), (ushort)r.VarUInt()) };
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
    public const int WornSlots = 10;
    /// <summary>So many of those are for charms.</summary>
    public const int CharmSlots = 3;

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

    /// <summary>How many percent more than others whoever carries this can carry.</summary>
    public byte Strength { get; set; }

    /// <summary>For testing: nothing in it is ever used up or worn out, there is enough of everything, and it weighs nothing.</summary>
    public bool Endless { get; set; }
    /// <summary>How many of anything there seem to be then.</summary>
    public const int Plenty = 999;

    private int With(int grams) => (int)(grams * (100L + Strength) / 100);
    /// <summary>The most that fits in, and how much of that slows nobody.</summary>
    public int MaxGrams => _chest ? int.MaxValue : With(_data.Pack.MaxGrams);
    public int ComfortGrams => With(_data.Pack.ComfortGrams);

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
            if (Endless)
                return 0;
            int most = With(_data.Pack.MaxGrams) - ComfortGrams;
            return (byte)((long)Math.Clamp(Grams - ComfortGrams, 0, most) * _data.Pack.SlowestPercent / most);
        }
    }

    /// <summary>The item in a slot, or null if it is empty.</summary>
    public ItemKind? KindIn(int slot) => slot >= 0 && slot < Slots.Count && !_slots[slot].Empty ? Kind(_slots[slot]) : null;

    private ItemKind Kind(in ItemStack stack) => _data.KindOf(stack);

    /// <summary>Whether something may go into a slot at all.</summary>
    private bool Suits(int slot, in ItemStack stack) => slot < Slots.Count || stack.Empty || (Kind(stack).Worn is not WornOn.None and var place && (SlotFor(place) == slot || place == WornOn.Charm && slot > SlotFor(place) && slot < SlotFor(place) + CharmSlots));

    private void Set(int slot, in ItemStack stack)
    {
        ref var old = ref _slots[slot];
        if (!old.Empty)
            Grams -= _data.Carried(Kind(old)) * old.Count;
        old = stack.Empty ? default : stack;
        if (!old.Empty)
            Grams += _data.Carried(Kind(old)) * old.Count;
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
        int grams = _data.Carried(Kind(stack)), space = 0;
        for (int i = 0; i < Slots.Count && space < stack.Count; i++)
            space += Room(i, stack);
        int weight = grams == 0 || Endless ? stack.Count : Math.Max(0, MaxGrams - Grams) / grams;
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

    /// <summary>Uses up one of something and returns it.</summary>
    public ItemStack UseUp(int slot) => Endless && slot >= 0 && slot < _slots.Length && !_slots[slot].Empty ? _slots[slot] with { Count = 1 } : Take(slot, 1);

    /// <summary>Relics and finds are too good for that, but found metal is there to be used.</summary>
    private bool Spendable(in ItemStack s, ushort item) => !s.Empty && s.Item == item && s.Traits == Trait.None && (!s.Find.Made || _data.Items[item].Family == FindSort.Metal);

    /// <summary>The found metal that would be used up next, or none.</summary>
    public Find NextMetal(ushort item) => Slots.LastOrDefault(s => Spendable(s, item)).Find;

    /// <summary>How many there are to make something of. Relics don't count, or they could be used up by mistake.</summary>
    public int CountOf(ushort item)
    {
        if (Endless)
            return Plenty;
        int count = 0;
        foreach (var s in Slots)
            count += Spendable(s, item) ? s.Count : 0;
        return count;
    }

    /// <summary>Uses up this many of something, from the last slots first. Only call when there are enough.</summary>
    public void Spend(ushort item, int count)
    {
        if (Endless)
            return;
        for (int i = Slots.Count - 1; i >= 0 && count > 0; i--)
            if (Spendable(_slots[i], item))
                count -= Take(i, count).Count;
    }

    /// <summary>Makes a tool like new.</summary>
    public void Mend(int slot) => Set(slot, _slots[slot] with { Wear = 0 });

    /// <summary>Turns something into something else that is worn just as much, such as a gun that was loaded.</summary>
    public void Change(int slot, ItemKind into) => Set(slot, _slots[slot] with { Item = into.Index });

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
    public void Sip(int slot) => Set(slot, _slots[slot] with { Wear = (ushort)(_slots[slot].Wear + (Endless ? 0 : 1)) });

    /// <summary>Uses a tool once. Returns true if that broke it.</summary>
    public bool Use(int slot)
    {
        if (Endless || slot < 0 || slot >= _slots.Length || _slots[slot] is not { Empty: false } tool || Kind(tool).Uses == 0)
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
            int gain = to._data.Carried(to.Kind(a)) * a.Count - to._data.Carried(to.Kind(b)) * b.Count;
            // Whoever is over the limit already may still make it better.
            if (count < a.Count || (gain > 0 && to.Grams + gain > to.MaxGrams) || (gain < 0 && from.Grams - gain > from.MaxGrams))
                return false;
            from.Set(slot, b);
            to.Set(toSlot, a);
            return true;
        }
        int grams = to._data.Carried(to.Kind(a));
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
        w.Byte(Strength);
        foreach (var s in _slots)
            s.Write(w);
    }

    /// <summary>Returns null if the message is damaged.</summary>
    public static Pack? Read(ref PacketReader r, GameData data, bool chest = false)
    {
        var pack = new Pack(data, r.Byte(), chest) { Strength = r.Byte() };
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
