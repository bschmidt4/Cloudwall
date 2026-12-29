using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;

namespace Cloudwall.Shared.World;

/// <summary>What traders on the roads mostly sell. Everything about them goes with it.</summary>
public enum TradeTheme : byte { Furs, Cloth, Arms, Powder, Harvest, Remedies, Fishing, Metal, Curios }

/// <summary>What someone holds and what is on their arm, as ids of items. What makes them different from others of that kind comes with it.</summary>
public readonly record struct Wielded(string Held = "", Find Weapon = default, string Shield = "", Find Guard = default)
{
    public static Wielded Nothing { get; } = new("");

    public static Wielded Of(Find weapon, Find guard = default) => new(weapon.Made ? weapon.ItemId : "", weapon, guard.Made ? guard.ItemId : "", guard);
}

/// <summary>What people look like who belong together. The server and every player work it out alike.</summary>
public interface ILooks
{
    Guise GuiseOf(CreatureKind kind, uint id);
    /// <summary>How large they are compared with a player.</summary>
    float SizeOf(CreatureKind kind, uint id);
    Outfit OutfitOf(CreatureKind kind, uint id);
    Wielded ArmsOf(CreatureKind kind, uint id);
}

/// <summary>
/// A trader on the roads of the land with everyone who comes along. One number says all about them: which region they are from, what they sell, how rich
/// they are, who guards them, and what all of them wear. So only that number is sent.
/// </summary>
public sealed class Caravan : ILooks
{
    public const int MostGuards = 4, MostMules = 3;

    /// <summary>What everything about them follows from. Never 0. The last four bits are the region.</summary>
    public uint Seed { get; }
    public Biome From { get; }
    public TradeTheme Theme { get; }
    /// <summary>From 0 for someone who has next to nothing to 3 for the rich.</summary>
    public int Wealth { get; }
    public int Guards { get; }
    /// <summary>How many pack animals they have. Without any, the trader carries everything.</summary>
    public int Mules { get; }
    /// <summary>Their colors, as numbers of <see cref="Find.PaintNames"/>.</summary>
    public int Main { get; }
    public int Second { get; }
    public int Trim { get; }
    /// <summary>Whether they lead horses instead of mules, and of which color.</summary>
    public bool Horses { get; }
    public int Coat { get; }

    private readonly Outfit _trader;
    private readonly Outfit[] _guards = new Outfit[MostGuards];
    private readonly Wielded[] _arms = new Wielded[MostGuards];

    private const int Gold = 0, Silver = 1, Orange = 2, Red = 3, Green = 4, Blue = 5, Purple = 6, Pink = 7, Black = 8, Cream = 9, Sky = 10, Lime = 11;

    /// <summary>How often each kind of goods comes from a region, in the order of <see cref="TradeTheme"/>.</summary>
    private static int[] SharesOf(Biome from) => from switch
    {
        Biome.Forest => [6, 2, 2, 1, 4, 4, 2, 1, 2],
        Biome.Highlands => [6, 3, 2, 1, 3, 2, 1, 4, 1],
        Biome.Mountains => [4, 1, 3, 2, 1, 1, 1, 7, 2],
        Biome.Canyon => [1, 3, 2, 6, 1, 1, 1, 4, 4],
        Biome.Swamp => [2, 1, 1, 1, 2, 6, 6, 1, 3],
        Biome.Jungle => [2, 4, 1, 1, 4, 6, 3, 1, 4],
        Biome.Volcanic => [1, 1, 4, 6, 1, 2, 1, 6, 2],
        _ => [2, 5, 3, 1, 6, 3, 2, 2, 3],
    };

    /// <summary>In which colors each kind of trader likes to be seen. Black with red is what bandits wear.</summary>
    private static (int, int, int)[] PalettesOf(TradeTheme theme) => theme switch
    {
        TradeTheme.Furs => [(Orange, Cream, Green), (Green, Orange, Cream), (Cream, Orange, Red)],
        TradeTheme.Cloth => [(Purple, Gold, Cream), (Pink, Cream, Gold), (Red, Gold, Cream), (Sky, Purple, Silver), (Blue, Gold, Sky)],
        TradeTheme.Arms => [(Blue, Silver, Red), (Red, Silver, Cream), (Silver, Blue, Gold)],
        TradeTheme.Powder => [(Gold, Black, Orange), (Orange, Black, Gold), (Black, Gold, Cream)],
        TradeTheme.Harvest => [(Lime, Cream, Orange), (Cream, Green, Gold), (Orange, Lime, Cream), (Sky, Cream, Orange)],
        TradeTheme.Remedies => [(Green, Lime, Cream), (Cream, Purple, Green), (Lime, Purple, Gold), (Green, Cream, Pink)],
        TradeTheme.Fishing => [(Sky, Cream, Blue), (Blue, Cream, Orange), (Cream, Blue, Sky)],
        TradeTheme.Metal => [(Silver, Orange, Black), (Black, Silver, Orange), (Orange, Silver, Blue)],
        _ => [(Purple, Lime, Orange), (Pink, Sky, Lime), (Orange, Purple, Sky), (Lime, Pink, Purple), (Gold, Purple, Pink)],
    };

    /// <summary>What clothes are sewn from in a region.</summary>
    private static Items.Stuff[] ClothsOf(Biome from) => from switch
    {
        Biome.Mountains => [Items.Stuff.Fur, Items.Stuff.Felt], Biome.Highlands => [Items.Stuff.Felt, Items.Stuff.Fur, Items.Stuff.Leather], Biome.Forest => [Items.Stuff.Leather, Items.Stuff.Felt],
        Biome.Canyon or Biome.Jungle => [Items.Stuff.Linen], Biome.Swamp => [Items.Stuff.Linen, Items.Stuff.Leather], Biome.Volcanic => [Items.Stuff.Leather, Items.Stuff.Linen], _ => [Items.Stuff.Linen, Items.Stuff.Felt],
    };

    private static bool IsCold(Biome from) => from is Biome.Mountains or Biome.Highlands;
    private static bool IsHot(Biome from) => from is Biome.Canyon or Biome.Jungle or Biome.Volcanic;

    /// <summary>A number for others that nobody has met yet.</summary>
    public static uint Any(Biome from, Random random) => (uint)random.Next(1, 1 << 24) << 4 | (uint)from & 15u;

    /// <summary>Who anyone with such a number is: those with a trader, or else bandits, who are alike in each band.</summary>
    /// <param name="look">0 for whoever has none.</param>
    public static ILooks? Of(CreatureKind kind, uint look) => look == 0 ? null : kind switch
    {
        CreatureKind.Trader or CreatureKind.Guard or CreatureKind.Mule => new Caravan(look),
        CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief => new Islanders(look, 0f, null),
        _ => null,
    };

    private static T One<T>(ReadOnlySpan<T> all, ref Dice dice) => all[dice.Next(all.Length)];

    public Caravan(uint seed)
    {
        Seed = seed;
        From = (seed & 15u) is var region && region <= (uint)Biome.Volcanic ? (Biome)region : Biome.Meadow;
        var dice = new Dice(seed ^ 0x3C6EF372u);
        var shares = SharesOf(From);
        int roll = dice.Next(shares.Sum());
        while ((roll -= shares[(int)Theme]) >= 0)
            Theme++;
        // Silk and swords make people rich more often than fish does.
        int luck = dice.Next(100) + (Theme is TradeTheme.Cloth or TradeTheme.Arms or TradeTheme.Curios ? 12 : Theme is TradeTheme.Harvest or TradeTheme.Fishing or TradeTheme.Furs ? -12 : 0);
        Wealth = luck < 28 ? 0 : luck < 62 ? 1 : luck < 86 ? 2 : 3;
        Guards = Wealth switch { 0 => dice.Next(2), 1 => 1 + dice.Next(4) / 3, 2 => 2 + dice.Next(2), _ => 3 + (dice.Next(3) + 1) / 2 };
        Mules = Wealth switch { 0 => dice.Next(3) == 0 ? 0 : 1, 1 => 1, 2 => 1 + dice.Next(2), _ => 2 + dice.Next(2) };
        var palettes = PalettesOf(Theme);
        (Main, Second, Trim) = palettes[dice.Next(palettes.Length)];
        Horses = Wealth >= 2 && dice.Next(2) == 0;
        Coat = dice.Next(4);

        var craft = Craftwork.Any(false, ref dice);
        var cloth = One<Items.Stuff>(ClothsOf(From), ref dice);
        _trader = DressTrader(craft, cloth, ref dice);
        // All guards of one trader wear the same, but not on their heads, and each has a weapon of their own.
        var uniform = DressGuard(craft, cloth, ref dice);
        for (int i = 0; i < MostGuards; i++)
        {
            _guards[i] = uniform with { Hat = HatOfGuard(craft, cloth, ref dice) };
            _arms[i] = ArmGuard(i, craft, ref dice);
        }
    }

    private static Find Made(BladeForm form, Items.Stuff of, int color, int trim, in Craftwork craft, ref Dice d, bool plain = false) =>
        new(FindGrade.Used, form, of, plain ? (byte)0 : craft.Guard, (byte)d.Next(Find.Grips), (byte)d.Next(Find.Pommels), 0, (byte)trim, (byte)color, (byte)(60 + d.Next(136)), (byte)(60 + d.Next(136)), (byte)(60 + d.Next(136)), 128, 0, 0,
            // Cloth has the colors of the group rather than its own.
            Find.IsCloth(of) ? (byte)1 : (byte)0);

    private Outfit DressTrader(Craftwork craft, Items.Stuff cloth, ref Dice d)
    {
        bool rich = Wealth >= 2, cold = IsCold(From);
        BladeForm[] tops = (rich, cold) switch
        {
            (true, _) => [BladeForm.LongCoat, BladeForm.Robe, BladeForm.Doublet], (_, true) => [BladeForm.WrapCoat, BladeForm.LongCoat], _ when IsHot(From) => [BladeForm.Robe, BladeForm.Vest, BladeForm.Shirt], _ => [BladeForm.Vest, BladeForm.Tunic, BladeForm.WrapCoat],
        };
        BladeForm[] hats = Theme switch
        {
            TradeTheme.Furs => [BladeForm.Hood, BladeForm.SoftCap], TradeTheme.Cloth or TradeTheme.Arms => rich ? [BladeForm.TallHat, BladeForm.WideHat] : [BladeForm.SoftCap, BladeForm.WideHat],
            TradeTheme.Remedies => [BladeForm.PointedHat, BladeForm.Hood], TradeTheme.Curios => [BladeForm.PointedHat, BladeForm.TallHat, BladeForm.HeadWrap],
            TradeTheme.Powder or TradeTheme.Metal => [BladeForm.HeadWrap, BladeForm.SoftCap], _ => [BladeForm.WideHat],
        };
        var hat = One<BladeForm>(hats, ref d);
        // Whoever sells furs or straw hats wears them too.
        var felt = Theme == TradeTheme.Furs ? Items.Stuff.Fur : hat == BladeForm.WideHat && !cold ? Items.Stuff.Straw : Items.Stuff.Felt;
        var legs = One<BladeForm>(rich ? [BladeForm.Breeches, BladeForm.Trousers] : IsHot(From) ? [BladeForm.Baggy, BladeForm.LegWraps] : [BladeForm.Trousers, BladeForm.LegWraps, BladeForm.Breeches, BladeForm.Skirt], ref d);
        return new Outfit(Made(hat, felt, Trim, Main, craft, ref d, plain: !rich), Made(One<BladeForm>(tops, ref d), Theme == TradeTheme.Furs && cold ? Items.Stuff.Fur : cloth, Main, Trim, craft, ref d, plain: Wealth == 0),
            Made(legs, cloth == Items.Stuff.Fur ? Items.Stuff.Leather : cloth, Second, Trim, craft, ref d, plain: true),
            Made(Wealth == 0 && !cold ? BladeForm.FootWraps : rich ? BladeForm.TallBoots : BladeForm.AnkleBoots, Items.Stuff.Leather, Trim, Main, craft, ref d, plain: true),
            rich || cold ? Made(rich ? BladeForm.ShortGloves : BladeForm.ArmWraps, Items.Stuff.Leather, Trim, Second, craft, ref d, plain: true) : default,
            Wealth == 3 || cold || Theme == TradeTheme.Furs ? Made(One<BladeForm>(Wealth == 3 ? [BladeForm.Mantle, BladeForm.Cape] : [BladeForm.ShortCape, BladeForm.Cape], ref d), Theme == TradeTheme.Furs ? Items.Stuff.Fur : cloth, Second, Trim, craft, ref d, plain: true) : default);
    }

    /// <summary>The metal of their gear. Only the rich have the best.</summary>
    private Items.Stuff MetalOf(Craftwork craft) => Wealth switch { 0 => Items.Stuff.Bone, 1 => Items.Stuff.Bronze, 2 => craft.Main is Items.Stuff.Bone or Items.Stuff.Bronze ? Items.Stuff.Iron : craft.Main, _ => craft.Main is Items.Stuff.BlackIron ? Items.Stuff.BlackIron : Items.Stuff.PaleSteel };

    private Outfit DressGuard(Craftwork craft, Items.Stuff cloth, ref Dice d)
    {
        var metal = MetalOf(craft);
        var soft = cloth == Items.Stuff.Fur ? Items.Stuff.Leather : cloth;
        return Wealth switch
        {
            // Hired for a few coins, in whatever they had
            0 => new Outfit(default, Made(One<BladeForm>([BladeForm.Vest, BladeForm.Tunic, BladeForm.Shirt], ref d), soft, Second, Main, craft, ref d, plain: true), Made(BladeForm.LegWraps, soft, Main, Second, craft, ref d, plain: true), Made(BladeForm.FootWraps, Items.Stuff.Leather, Trim, Main, craft, ref d, plain: true), default),
            1 => new Outfit(default, Made(One<BladeForm>([BladeForm.Doublet, BladeForm.WrapCoat], ref d), Items.Stuff.Leather, Main, Trim, craft, ref d), Made(BladeForm.Trousers, soft, Second, Trim, craft, ref d, plain: true), Made(BladeForm.AnkleBoots, Items.Stuff.Leather, Trim, Main, craft, ref d, plain: true), Made(BladeForm.ArmWraps, Items.Stuff.Leather, Second, Main, craft, ref d, plain: true)),
            2 => new Outfit(default, Made(BladeForm.MailShirt, metal, Main, Main, craft, ref d), Made(One<BladeForm>([BladeForm.Trousers, BladeForm.Baggy], ref d), soft, Main, Second, craft, ref d, plain: true), Made(BladeForm.TallBoots, Items.Stuff.Leather, Second, Main, craft, ref d, plain: true), Made(BladeForm.Bracers, metal, Main, Main, craft, ref d)),
            _ => new Outfit(default, Made(BladeForm.Breastplate, metal, Main, Trim, craft, ref d), Made(BladeForm.PlateLegs, metal, Main, Trim, craft, ref d), Made(BladeForm.PlateBoots, metal, Main, Trim, craft, ref d), Made(BladeForm.Gauntlets, metal, Main, Trim, craft, ref d),
                Made(One<BladeForm>([BladeForm.Cape, BladeForm.HalfCape, BladeForm.ShortCape], ref d), soft, Main, Trim, craft, ref d, plain: true)),
        };
    }

    private Find HatOfGuard(Craftwork craft, Items.Stuff cloth, ref Dice d) => Wealth switch
    {
        0 => d.Next(3) == 0 ? default : Made(One<BladeForm>([BladeForm.Hood, BladeForm.HeadWrap, BladeForm.SoftCap], ref d), cloth, Main, Second, craft, ref d, plain: true),
        1 => Made(One<BladeForm>([BladeForm.KettleHelm, BladeForm.OpenHelm, BladeForm.KettleHelm], ref d), Items.Stuff.Bronze, Main, Trim, craft, ref d),
        2 => Made(One<BladeForm>([BladeForm.KettleHelm, BladeForm.OpenHelm], ref d), MetalOf(craft), Main, Main, craft, ref d),
        _ => Made(One<BladeForm>([BladeForm.OpenHelm, BladeForm.ClosedHelm], ref d), MetalOf(craft), Main, Trim, craft, ref d),
    };

    private Wielded ArmGuard(int number, Craftwork craft, ref Dice d)
    {
        var metal = MetalOf(craft);
        // Whoever has several of them has one with a bow, and the rich have two among four.
        if (Wealth >= 2 && number % 2 == 1)
            return Wielded.Of(Made(One<BladeForm>([BladeForm.Longbow, BladeForm.Recurve, BladeForm.Hornbow], ref d), metal, Second, Trim, craft, ref d));
        BladeForm[] kinds = Wealth switch
        {
            0 => [BladeForm.Mace, BladeForm.Axe, BladeForm.Pike], 1 => [BladeForm.Straight, BladeForm.Broad, BladeForm.Axe, BladeForm.Pike, BladeForm.Mace], 2 => [BladeForm.Straight, BladeForm.Leaf, BladeForm.Curved, BladeForm.Trident, BladeForm.Axe, BladeForm.Mace],
            _ => [BladeForm.Maul, BladeForm.TwinAxe, BladeForm.Glaive, BladeForm.Trident, BladeForm.Straight, BladeForm.Curved, BladeForm.Cleaver],
        };
        var weapon = Made(One<BladeForm>(kinds, ref d), metal, Second, Main, craft, ref d);
        bool shield = Wealth > 0 && !weapon.TwoHanded;
        return Wielded.Of(weapon, shield ? Made(One<BladeForm>([BladeForm.Round, BladeForm.Kite, BladeForm.Tower], ref d), metal, Main, Trim, craft, ref d) : default);
    }

    /// <summary>What one of the guards can do. That goes by how rich the trader is, and by the weapon.</summary>
    public CreatureRules GuardRules(CreatureRules usual, int number)
    {
        var (health, harm) = Wealth switch { 0 => (0.6f, 0.65f), 1 => (1f, 0.9f), 2 => (1.15f, 1f), _ => (1.4f, 1.15f) };
        if (usual.Attack is not { } attack)
            return usual;
        var weapon = _arms[number % MostGuards].Weapon;
        attack = weapon.Family switch
        {
            FindSort.Bow => attack with { Damage = (int)MathF.Round(attack.Damage * harm * 0.6f), Ready = 1.1f, Rest = 1.5f, Range = 32f },
            FindSort.Spear => attack with { Damage = (int)MathF.Round(attack.Damage * harm * 0.9f), Reach = attack.Reach + 0.7f },
            // Those are slow, but no shield holds against them.
            FindSort.Club when weapon.TwoHanded => attack with { Damage = (int)MathF.Round(attack.Damage * harm * 1.25f), Ready = attack.Ready * 1.6f, Rest = attack.Rest * 1.3f, Reach = attack.Reach + 0.2f, Breaks = true },
            FindSort.Club => attack with { Damage = (int)MathF.Round(attack.Damage * harm * 1.1f), Ready = attack.Ready * 1.15f },
            _ => attack with { Damage = (int)MathF.Round(attack.Damage * harm) },
        };
        return usual with { Health = Math.Max(1, (int)MathF.Round(usual.Health * health)), Attack = attack };
    }

    /// <summary>How many coins they have, compared with others.</summary>
    public float Purse => Wealth switch { 0 => 0.35f, 1 => 0.8f, 2 => 1.6f, _ => 3f };
    /// <summary>How much they have of what they sell.</summary>
    public float Plenty => Wealth switch { 0 => 0.6f, 1 => 1f, 2 => 1.4f, _ => 2f };

    public float SizeOf(CreatureKind kind, uint id) => 1f;

    public Guise GuiseOf(CreatureKind kind, uint id)
    {
        var dice = new Dice(Seed ^ ((uint)kind << 8 | id) * 0x9E3779B1u ^ 0x51A5u);
        var guise = Guise.Any(dice.Next(2) == 0 ? Figure.Man : Figure.Woman, new Random((int)(dice.Roll() >> 1)));
        // Whoever has a stand can reach its roof.
        return kind == CreatureKind.Trader && Mules > 0 ? guise.With(Shape.Height, MathF.Max(-0.15f, guise[Shape.Height])) : guise;
    }

    public Outfit OutfitOf(CreatureKind kind, uint id) => kind switch { CreatureKind.Trader => _trader, CreatureKind.Guard => _guards[id % MostGuards], _ => default };

    public Wielded ArmsOf(CreatureKind kind, uint id) => kind == CreatureKind.Guard ? _arms[id % MostGuards] : Wielded.Nothing;
}
