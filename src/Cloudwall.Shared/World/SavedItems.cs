using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>Items as saved: by id, because their order in the list can change.</summary>
public readonly record struct SavedStack(int Slot, string Item, int Count, int Wear)
{
    public static SavedStack[] From(IReadOnlyList<ItemStack> slots, GameData data) =>
        [.. slots.Select((s, i) => (s, i)).Where(p => !p.s.Empty).Select(p => new SavedStack(p.i, data.Items[p.s.Item].Id, p.s.Count, p.s.Wear))];

    public ItemStack ToStack(GameData data)
    {
        // Leaving the item out would destroy it for good, so refuse to open the world instead.
        var kind = data.Find(Item) ?? throw new InvalidDataException(
            $"This world contains \"{Item}\", which is not in items.json. Put it back to open this world.");
        if (Count is < 1 or > ushort.MaxValue || Wear is < 0 or > ushort.MaxValue || Slot is < 0 or > byte.MaxValue)
            throw new InvalidDataException($"A saved stack of {Item} is damaged.");
        return new ItemStack(kind.Index, (ushort)Count, (ushort)Wear);
    }
}

/// <summary>The grid of a building.</summary>
public sealed record SavedBuilding(uint Id, Vector3 Origin, float Yaw);

/// <param name="Item">The id of the item it is made from.</param>
/// <param name="Owner">The key of the player it belongs to.</param>
/// <param name="Placed">In seconds since 1970.</param>
public sealed record SavedPiece(uint Id, uint Building, string Item, Place At, bool Open, bool Shallow, string Owner, long Placed, SavedStack[] Chest);

/// <summary>A log, a felled tree, or things lying on the ground.</summary>
/// <param name="Burns">Until when a fire has wood, in seconds since 1970.</param>
public sealed record SavedObject(uint Id, ObjectForm Form, ObjectPose Pose, bool Resting, SavedStack[] Contents, long Burns = 0);
