using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Items;

/// <summary>One thing that someone wears, as others see it.</summary>
/// <param name="Item">Null for nothing.</param>
/// <param name="Find">What makes it different, if it was found.</param>
public readonly record struct Garb(ushort? Item, Find Find)
{
    public static Garb Of(in ItemStack stack) => stack.Empty ? default : new(stack.Item, stack.Find);
}

/// <summary>What someone wears below the head, as others see it.</summary>
public readonly record struct Dress(Garb Body, Garb Legs, Garb Feet, Garb Hands, Garb Back)
{
    public static Dress Of(Pack pack)
    {
        Garb On(WornOn place) => Garb.Of(pack.Worn[(int)place - 1]);
        return new(On(WornOn.Body), On(WornOn.Legs), On(WornOn.Feet), On(WornOn.Hands), On(WornOn.Back));
    }

    /// <summary>One bit for each place, and then only what is there.</summary>
    public void Write(PacketWriter w)
    {
        ReadOnlySpan<Garb> all = [Body, Legs, Feet, Hands, Back];
        int there = 0;
        for (int i = 0; i < all.Length; i++)
            there |= (all[i].Item != null ? 1 << i : 0);
        w.Byte((byte)there);
        foreach (var garb in all)
            if (garb.Item is { } item)
            {
                w.VarUInt(item);
                w.Bool(garb.Find.Made);
                if (garb.Find.Made)
                    garb.Find.Write(w);
            }
    }

    public static Dress Read(ref PacketReader r, GameData data)
    {
        int there = r.Byte();
        Span<Garb> all = stackalloc Garb[5];
        for (int i = 0; i < all.Length; i++)
            if ((there >> i & 1) != 0)
            {
                uint item = r.VarUInt();
                var find = r.Bool() ? Find.Read(ref r) : default;
                all[i] = item < data.Items.Count ? new((ushort)item, find) : default;
            }
        return new(all[0], all[1], all[2], all[3], all[4]);
    }
}
