using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <param name="Main">The id of what it is mostly made of, and <paramref name="Side"/> of what comes second, or empty. Meals from before that was known have neither.</param>
public sealed record SavedMeal(string Main, int Food, int Water, Effect Effect, int Minutes, int Strength = 2, Grade Grade = Grade.None, Style Style = Style.None, string Side = "")
{
    private static string IdOf(ushort more, GameData data) => more == 0 ? "" : data.Items[more - 1].Id;

    public static SavedMeal? From(in Meal m, GameData data) => m == default ? null : new SavedMeal(IdOf(m.Main, data), m.Food, m.Water, m.Effect, m.Minutes, m.Strength, m.Grade, m.Style, IdOf(m.Side, data));

    /// <summary>Null if it is damaged.</summary>
    public Meal? ToMeal(GameData data)
    {
        if (Food is < 0 or > 100 || Water is < 0 or > 100 || Minutes is < 0 or > byte.MaxValue || Strength is < 0 or > 3 || !Enum.IsDefined(Effect) || !Enum.IsDefined(Grade) || !Enum.IsDefined(Style))
            return null;
        // One that is made of something that no longer exists only loses its name.
        ushort Of(string id) => (ushort)(data.Find(id) is { Cook: not null } kind ? kind.Index + 1 : 0);
        return new Meal((byte)Food, (byte)Water, Effect, (byte)Minutes, (byte)(Effect == Effect.None ? 0 : Strength), Grade, Style, Of(Main), Of(Side));
    }
}

/// <summary>Items as saved: by id, because their order in the list can change.</summary>
public readonly record struct SavedStack(int Slot, string Item, int Count, int Wear, SavedMeal? Meal = null, Trait Traits = Trait.None, Find Find = default)
{
    public static SavedStack[] From(IReadOnlyList<ItemStack> slots, GameData data) =>
        [.. slots.Select((s, i) => (s, i)).Where(p => !p.s.Empty).Select(p => new SavedStack(p.i, data.Items[p.s.Item].Id, p.s.Count, p.s.Wear,
            SavedMeal.From(p.s.Meal, data), p.s.Traits, p.s.Find))];

    /// <summary>What someone wears is saved as if in slots from here on, whatever the size of their pack.</summary>
    public const int FirstWorn = 200;

    public static SavedStack[] From(Pack pack, GameData data) =>
        [.. From(pack.Slots, data), .. From(pack.Worn, data).Select(s => s with { Slot = s.Slot + FirstWorn })];

    /// <summary>A pack with these in it, exactly where they were.</summary>
    public static Pack ToPack(IReadOnlyCollection<SavedStack> saved, GameData data)
    {
        var pack = new Pack(data, saved.Where(s => s.Slot < FirstWorn).Select(s => s.Slot + 1).DefaultIfEmpty().Max());
        foreach (var s in saved)
        {
            var stack = s.ToStack(data);
            int slot = s.Slot < FirstWorn ? s.Slot : pack.Slots.Count + s.Slot - FirstWorn;
            // Cloaks were worn on the body once.
            if (slot == pack.SlotFor(WornOn.Body) && data.Items[stack.Item].Worn == WornOn.Back)
                slot = pack.SlotFor(WornOn.Back);
            pack.Restore(slot, stack);
        }
        return pack;
    }

    public ItemStack ToStack(GameData data)
    {
        // Leaving the item out would destroy it for good, so refuse to open the world instead.
        var kind = data.Find(Item) ?? throw new InvalidDataException(
            $"This world contains \"{Item}\", which is not in items.json. Put it back to open this world.");
        if (Count is < 1 or > ushort.MaxValue || Wear is < 0 or > ushort.MaxValue || Slot is < 0 or >= FirstWorn + Pack.WornSlots)
            throw new InvalidDataException($"A saved stack of {Item} is damaged.");
        var stack = new ItemStack(kind.Index, (ushort)Count, (ushort)Wear, Traits: Traits, Find: Find);
        return Meal is not { } meal ? stack : stack with { Meal = meal.ToMeal(data) ?? throw new InvalidDataException($"A saved stack of {Item} is damaged.") };
    }
}

/// <summary>The grid of a building.</summary>
public sealed record SavedBuilding(uint Id, Vector3 Origin, float Yaw);

/// <param name="Item">The id of the item it is made from.</param>
/// <param name="Owner">The key of the player it belongs to.</param>
/// <param name="Placed">In seconds since 1970.</param>
/// <param name="Worn">From 0 when new to 1 when it crumbles.</param>
/// <param name="Sleeper">For a bed, the key of whoever wakes up there, if anyone does.</param>
/// <param name="Burns">For an engine, for how many more seconds what it was last given burns.</param>
public sealed record SavedPiece(uint Id, uint Building, string Item, Place At, bool Open, bool Shallow, string Owner, long Placed, SavedStack[] Chest, double Worn = 0.0, string Sleeper = "", double Burns = 0.0);

/// <summary>A ship. Its pieces are saved with all others, and this says to which building they belong.</summary>
/// <param name="Id">Its number among all that carries people. Whoever and whatever is aboard is saved with that.</param>
/// <param name="Owner">The key of the player it belongs to.</param>
/// <param name="At">Where in the world it is.</param>
/// <param name="Tied">The island it is tied to, 0 for the land, or -1 for nothing.</param>
/// <param name="Empty">For how many seconds nobody has been aboard while the server was running.</param>
public sealed record SavedShip(ushort Id, uint Building, string Owner, Vector3 At, float Yaw, int Tied = -1, double Empty = 0.0);

/// <summary>A log, a felled tree, or things lying on the ground.</summary>
/// <param name="Burns">Until when a fire has wood, in seconds since 1970. For logs, carts and benches, for how many seconds nobody touched them.</param>
/// <param name="Island">The cloud island it lies on, and then its place is measured from there, or 0.</param>
/// <param name="Owner">Whose animal it is, and with how much health, if it is one that flies.</param>
public sealed record SavedObject(uint Id, ObjectForm Form, ObjectPose Pose, bool Resting, SavedStack[] Contents, long Burns = 0, ushort Island = 0, string Owner = "", float Health = 0f);
