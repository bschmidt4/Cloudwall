using System.Collections.Immutable;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World.Towns;

/// <summary>How large the people of an island are.</summary>
public enum IslandBuild : byte { Usual, Dwarfs, Giants, Mixed }

/// <summary>What one of them wears. Each part may be missing.</summary>
public readonly record struct Outfit(Find Hat, Find Top, Find Legs, Find Feet, Find Hands, Find Back = default);

/// <summary>
/// Who lives on one island: how large they are, how many, what they look like and what they wear. All of it follows from the seed of the island and the
/// number of each of them, so the server and every player work out the same people and nothing about them is sent.
/// </summary>
public sealed class Islanders : ILooks
{
    /// <summary>How large the smallest and the largest are compared with a player.</summary>
    public const float Smallest = 0.5f, Largest = 1.95f;
    /// <summary>Nobody who sells things is larger, or their head would be in the roof of the stall.</summary>
    private const float AtStall = 1.3f;
    /// <summary>No island has more villagers.</summary>
    public const int Most = 40;

    private readonly uint _seed;
    private readonly Town? _town;
    private readonly Outfit[] _villagers;
    private readonly Outfit _trader, _guard, _bandit, _archer, _chief;
    /// <summary>What those who fight there have in their hands. Each of them has one of a few.</summary>
    private readonly Wielded[] _swords, _blades;
    private readonly Wielded _bow, _best;

    public IslandBuild Build { get; }
    /// <summary>How large they are on average.</summary>
    public float Size { get; } = 1f;
    /// <summary>How many live there compared with other islands of that size.</summary>
    public float Crowd { get; } = 1f;
    /// <summary>They all have ears like that, or usual ones at 0.</summary>
    private readonly float _ears;

    /// <summary>The colors that everyone wears, as numbers of <see cref="Find.PaintNames"/>.</summary>
    public int Main { get; }
    public int Second { get; }
    public int Trim { get; }

    /// <summary>What the people of most places are like, in shares.</summary>
    private static readonly (IslandBuild Build, int Share)[] Builds = [(IslandBuild.Usual, 46), (IslandBuild.Dwarfs, 21), (IslandBuild.Giants, 21), (IslandBuild.Mixed, 12)];
    /// <summary>How crowded islands are. Any size of people can go with any of them.</summary>
    private static readonly float[] Crowds = [0.4f, 0.7f, 1f, 1f, 1.4f, 2f, 3.4f];

    private const int Gold = 0, Silver = 1, Orange = 2, Red = 3, Green = 4, Blue = 5, Purple = 6, Pink = 7, Black = 8, Cream = 9, Sky = 10, Lime = 11;

    /// <summary>Which colors go with what a place looks like: what most is made of, the other half, and the edges.</summary>
    private static (int, int, int)[] PalettesOf(IslandLook look) => look switch
    {
        IslandLook.White => [(Cream, Sky, Gold), (Cream, Blue, Silver), (Cream, Green, Gold)],
        IslandLook.Golden => [(Gold, Cream, Red), (Gold, Purple, Cream), (Gold, Blue, Cream)],
        IslandLook.Crimson => [(Red, Cream, Gold), (Red, Gold, Cream)],
        IslandLook.Azure => [(Blue, Cream, Gold), (Sky, Blue, Silver), (Blue, Sky, Orange)],
        IslandLook.Rosy => [(Pink, Cream, Purple), (Pink, Purple, Gold), (Pink, Sky, Cream)],
        IslandLook.Jade => [(Green, Cream, Gold), (Green, Lime, Cream), (Green, Orange, Gold)],
        IslandLook.Dark => [(Black, Purple, Silver), (Purple, Black, Lime), (Black, Sky, Silver)],
        IslandLook.Flowery => [(Lime, Pink, Cream), (Pink, Lime, Gold), (Orange, Pink, Cream)],
        IslandLook.Overgrown => [(Lime, Green, Orange), (Green, Gold, Lime)],
        IslandLook.Autumn => [(Orange, Gold, Green), (Orange, Cream, Red), (Gold, Orange, Black)],
        IslandLook.Frosty => [(Sky, Cream, Silver), (Silver, Blue, Sky), (Cream, Sky, Purple)],
        IslandLook.Crystal => [(Purple, Sky, Silver), (Sky, Pink, Purple), (Purple, Pink, Silver)],
        IslandLook.Rainbow => [(Purple, Orange, Lime), (Pink, Sky, Gold), (Orange, Blue, Lime), (Lime, Purple, Pink)],
        _ => [(Cream, Green, Orange), (Orange, Cream, Blue), (Blue, Gold, Cream), (Green, Cream, Pink), (Lime, Blue, Cream)],
    };

    public Islanders(uint seed, float radius, Town? town)
    {
        (_seed, _town) = (seed, town);
        bool far = radius > IslandShape.FarFrom;
        var dice = new Dice(seed ^ 0x9E091E5Fu);
        var craft = Craftwork.Of(seed, far);
        if (town != null)
        {
            int roll = dice.Next(Builds.Sum(b => b.Share));
            foreach (var (build, share) in Builds)
                if ((roll -= share) < 0)
                {
                    Build = build;
                    break;
                }
            Size = Build switch { IslandBuild.Dwarfs => dice.Between(0.55f, 0.72f), IslandBuild.Giants => dice.Between(1.4f, 1.8f), IslandBuild.Mixed => 1f, _ => dice.Between(0.94f, 1.06f) };
            Crowd = Crowds[dice.Next(Crowds.Length)];
            _ears = dice.Next(6) == 0 ? dice.Between(0.5f, 1f) : 0f;
        }
        var palettes = PalettesOf(town?.Look ?? IslandLook.Plain);
        (Main, Second, Trim) = palettes[dice.Next(palettes.Length)];

        // Everything is sewn alike, with the same pattern. Loot that is found there is made in the same way.
        var cloth = craft.Cloth;
        Find Sewn(BladeForm form, int color, int trim, ref Dice d, bool plain = false, Items.Stuff? of = null) => new(FindGrade.Used, form, of ?? cloth, plain ? (byte)0 : craft.Guard, (byte)d.Next(Find.Grips), (byte)d.Next(Find.Pommels), 0,
            (byte)trim, (byte)color, (byte)(60 + d.Next(136)), (byte)(60 + d.Next(136)), (byte)(60 + d.Next(136)), 128, 0, 0, 1);
        Find Forged(BladeForm form, Items.Stuff of, int trim, ref Dice d) => Sewn(form, 0, trim, ref d, of: of) with { Deed = 0 };
        BladeForm One(ReadOnlySpan<BladeForm> all, BladeForm usual, ref Dice d)
        {
            // What is mostly found there, if such people would wear it
            if (all.Contains(usual) && d.Next(2) == 0)
                return usual;
            return all[d.Next(all.Length)];
        }

        var (tops, legs, feet, hats, hatted, gloved, cloaked) = DressIn(town?.Theme ?? IslandTheme.Wild, town?.Folk ?? IslandFolk.Friendly, far);
        _villagers = new Outfit[2 + dice.Next(2)];
        var hat = One(hats, craft.Hat, ref dice);
        for (int i = 0; i < _villagers.Length; i++)
        {
            // The second wears the same colors the other way around, and the third all in one.
            var (up, low) = i switch { 0 => (Main, Second), 1 => (Second, Main), _ => (Main, Main) };
            _villagers[i] = new Outfit(dice.Next(100) < hatted ? Sewn(hat, i == 1 ? Main : Second, Trim, ref dice, plain: true) : default,
                Sewn(One(tops, craft.Top, ref dice), up, Trim, ref dice), Sewn(One(legs, craft.Bottom, ref dice), low, Trim, ref dice, plain: true),
                Sewn(One(feet, craft.Boots, ref dice), Trim, up, ref dice, plain: true, Items.Stuff.Leather), dice.Next(100) < gloved ? Sewn(BladeForm.ShortGloves, Trim, up, ref dice, plain: true) : default,
                dice.Next(100) < cloaked ? Sewn(One(far ? [BladeForm.Cape, BladeForm.ShortCape, BladeForm.HalfCape, BladeForm.WingCape, BladeForm.LeafCape, BladeForm.Scarf] : [BladeForm.Cape, BladeForm.ShortCape, BladeForm.HalfCape, BladeForm.Poncho, BladeForm.Scarf], craft.Back, ref dice), low, Trim, ref dice, plain: true) : default);
        }
        // Whoever sells things stands out by a large hat and a coat.
        _trader = new Outfit(Sewn(One([BladeForm.WideHat, BladeForm.TallHat, BladeForm.HeadWrap], craft.Hat, ref dice), Trim, Main, ref dice, plain: true), Sewn(One([BladeForm.WrapCoat, BladeForm.LongCoat, BladeForm.Robe], craft.Top, ref dice), Main, Trim, ref dice),
            Sewn(BladeForm.Baggy, Second, Trim, ref dice, plain: true), Sewn(far ? BladeForm.CurledShoes : BladeForm.AnkleBoots, Trim, Main, ref dice, plain: true, Items.Stuff.Leather), Sewn(BladeForm.Fingerless, Second, Trim, ref dice, plain: true));

        // Guards wear metal over the colors of the place.
        var metal = craft.Main;
        _guard = new Outfit(Forged(One(far ? [BladeForm.KettleHelm, BladeForm.OpenHelm, BladeForm.ShellHelm, BladeForm.Plumed] : [BladeForm.KettleHelm, BladeForm.OpenHelm, BladeForm.Sallet, BladeForm.Coif], craft.Hat, ref dice), metal, Main, ref dice),
            Forged(One([BladeForm.Breastplate, BladeForm.MailShirt, BladeForm.Brigandine, BladeForm.Lamellar], craft.Top, ref dice), metal, Main, ref dice), Sewn(BladeForm.Trousers, Main, Second, ref dice, plain: true),
            Sewn(BladeForm.TallBoots, Second, Main, ref dice, plain: true, Items.Stuff.Leather), Forged(BladeForm.Bracers, metal, Main, ref dice));

        // Whoever means harm wears black and red everywhere, as on their banners. How it is cut still goes by the island.
        bool honor = town?.Folk == IslandFolk.Warlike;
        const Items.Stuff dark = Items.Stuff.BlackIron, rough = Items.Stuff.Felt;
        _bandit = honor
            ? new Outfit(Forged(One(far ? [BladeForm.OpenHelm, BladeForm.HornedHelm, BladeForm.ShellHelm, BladeForm.Mask] : [BladeForm.OpenHelm, BladeForm.KettleHelm, BladeForm.Sallet], craft.Hat, ref dice), dark, Red, ref dice),
                Forged(One(far ? [BladeForm.Breastplate, BladeForm.MailShirt, BladeForm.RibPlate, BladeForm.ShellPlate, BladeForm.Lamellar] : [BladeForm.Breastplate, BladeForm.MailShirt, BladeForm.Lamellar, BladeForm.HalfArmor], craft.Top, ref dice), dark, Red, ref dice),
                Sewn(BladeForm.Baggy, Red, Black, ref dice, plain: true, of: rough), Sewn(BladeForm.TallBoots, Black, Red, ref dice, plain: true, Items.Stuff.Leather), Forged(BladeForm.Gauntlets, dark, Red, ref dice))
            : new Outfit(Sewn(One([BladeForm.HeadWrap, BladeForm.SoftCap], craft.Hat, ref dice), Red, Black, ref dice, plain: true, of: rough), Sewn(One([BladeForm.Vest, BladeForm.Shirt, BladeForm.Tunic, BladeForm.StuddedCoat, BladeForm.Gambeson], craft.Top, ref dice), Red, Black, ref dice, of: rough),
                Sewn(One([BladeForm.LegWraps, BladeForm.Trousers], craft.Bottom, ref dice), Black, Red, ref dice, plain: true, of: rough), Sewn(BladeForm.AnkleBoots, Black, Red, ref dice, plain: true, Items.Stuff.Leather), Sewn(BladeForm.ArmWraps, Black, Red, ref dice, plain: true, of: rough));
        _archer = _bandit with { Hat = Sewn(BladeForm.Hood, Red, Black, ref dice, plain: true, of: rough), Hands = Sewn(BladeForm.Fingerless, Black, Red, ref dice, plain: true, of: rough) };
        _chief = _bandit with
        {
            Hat = Forged(far ? BladeForm.HornedHelm : BladeForm.ClosedHelm, dark, Red, ref dice), Top = Forged(BladeForm.FullPlate, dark, Red, ref dice), Legs = Forged(BladeForm.PlateLegs, dark, Red, ref dice),
            Hands = Forged(BladeForm.Gauntlets, dark, Red, ref dice), Back = Sewn(BladeForm.Mantle, Red, Black, ref dice, plain: true, of: rough) with { Ornament = (byte)(1 + dice.Next(Find.Ornaments - 1)) },
        };

        // Their weapons are made there as well. Guards have shields, and the best of the others.
        Wielded Armed(BladeForm form, Items.Stuff of, BladeForm guard, int color, ref Dice d) => Forged(form, of, color, ref d) with { Wrap = (byte)Second } is var weapon && guard != BladeForm.None && !weapon.TwoHanded ? Wielded.Of(weapon, Forged(guard, of, color, ref d)) : Wielded.Of(weapon);
        var board = One([BladeForm.Round, BladeForm.Kite, BladeForm.Tower], BladeForm.None, ref dice);
        BladeForm[] sharp = far ? [BladeForm.Straight, BladeForm.Curved, BladeForm.Flame, BladeForm.Hook, BladeForm.Split] : [BladeForm.Straight, BladeForm.Leaf, BladeForm.Broad, BladeForm.Curved], crude = [BladeForm.Cleaver, BladeForm.Axe, BladeForm.Mace, BladeForm.Straight, BladeForm.Curved];
        _swords = [Armed(One(sharp, craft.Form, ref dice), metal, board, Main, ref dice), Armed(One(sharp, craft.Form, ref dice), metal, board, Main, ref dice)];
        _blades = [.. Enumerable.Range(0, 4).Select(_ => default(Wielded))];
        for (int i = 0; i < _blades.Length; i++)
            _blades[i] = honor ? Armed(One(sharp, craft.Form, ref dice), metal, BladeForm.None, Red, ref dice) : Armed(crude[dice.Next(crude.Length)], dice.Next(2) == 0 ? Items.Stuff.Bone : Items.Stuff.Iron, BladeForm.None, Red, ref dice);
        _bow = Armed(One([BladeForm.Longbow, BladeForm.Recurve, BladeForm.Hornbow], BladeForm.None, ref dice), dark, BladeForm.None, Red, ref dice);
        _best = Armed(One([BladeForm.Broad, BladeForm.Cleaver, BladeForm.TwinAxe], BladeForm.None, ref dice), dark, board, Red, ref dice);
    }

    /// <summary>What people wear where they live like that, and how many of a hundred have a hat, gloves or a cape.</summary>
    private static (BladeForm[] Tops, BladeForm[] Legs, BladeForm[] Feet, BladeForm[] Hats, int Hatted, int Gloved, int Cloaked) DressIn(IslandTheme theme, IslandFolk folk, bool far)
    {
        BladeForm[] shoes = [BladeForm.Shoes, BladeForm.AnkleBoots, BladeForm.TallBoots], plain = [BladeForm.Trousers, BladeForm.Breeches, BladeForm.LegWraps, BladeForm.Skirt];
        if (folk == IslandFolk.Haughty)
            return ([BladeForm.Doublet, BladeForm.LongCoat, .. far ? [BladeForm.PetalTunic, BladeForm.Regalia] : Array.Empty<BladeForm>()], far ? [BladeForm.Flared, BladeForm.Breeches, BladeForm.Layered, BladeForm.TrainSkirt] : [BladeForm.Breeches, BladeForm.Trousers], far ? [BladeForm.CurledShoes, BladeForm.TallBoots] : [BladeForm.TallBoots, BladeForm.Shoes],
                far ? [BladeForm.TallHat, BladeForm.PetalHat] : [BladeForm.TallHat, BladeForm.WideHat], 70, 80, 60);
        if (folk == IslandFolk.Shy)
            return ([BladeForm.Tunic, BladeForm.Robe, BladeForm.Shirt], plain, [BladeForm.FootWraps, BladeForm.Shoes], [BladeForm.Hood, BladeForm.HeadWrap], 85, 10, 45);
        return theme switch
        {
            IslandTheme.Farm or IslandTheme.Vineyard or IslandTheme.Orchard or IslandTheme.Ranch => ([BladeForm.Vest, BladeForm.Shirt, BladeForm.Tunic, BladeForm.ApronDress], [BladeForm.Breeches, BladeForm.Trousers, BladeForm.Skirt, BladeForm.Overalls], shoes, [BladeForm.WideHat, BladeForm.ConeHat], 75, 15, 0),
            IslandTheme.Camp => ([BladeForm.Vest, BladeForm.WrapCoat, BladeForm.Tunic, BladeForm.HunterJacket], [BladeForm.Baggy, BladeForm.LegWraps, BladeForm.Kilt, BladeForm.Chaps], [BladeForm.AnkleBoots, BladeForm.FootWraps, BladeForm.Shoes], [BladeForm.HeadWrap, BladeForm.WideHat], 70, 10, 20),
            IslandTheme.Temple or IslandTheme.Garden or IslandTheme.Monastery or IslandTheme.Shrine => ([BladeForm.WrapCoat, BladeForm.Robe], [BladeForm.Baggy, BladeForm.LegWraps], [BladeForm.FootWraps, BladeForm.Shoes, BladeForm.Sandals], [BladeForm.Hood, BladeForm.HeadWrap, BladeForm.ConeHat], 45, 0, 25),
            IslandTheme.Academy or IslandTheme.Graveyard or IslandTheme.Archive or IslandTheme.Alchemy => ([BladeForm.Robe, BladeForm.LongCoat, BladeForm.Doublet], plain, shoes, [BladeForm.PointedHat, BladeForm.SoftCap, BladeForm.Hood], 75, 25, 40),
            IslandTheme.City or IslandTheme.Bazaar or IslandTheme.Harbor => ([BladeForm.Doublet, BladeForm.LongCoat, BladeForm.Shirt, BladeForm.Tunic, BladeForm.Vest, BladeForm.Sweater, BladeForm.HoodedJacket, BladeForm.ApronDress], [BladeForm.Trousers, BladeForm.Breeches, BladeForm.Baggy, BladeForm.Skirt, BladeForm.Overalls], shoes, [BladeForm.SoftCap, BladeForm.TallHat, BladeForm.WideHat], 45, 25, 20),
            _ => ([BladeForm.Shirt, BladeForm.Tunic, BladeForm.Vest, BladeForm.Sweater, BladeForm.HoodedJacket], [BladeForm.Trousers, BladeForm.Breeches, BladeForm.LegWraps, BladeForm.Baggy, BladeForm.Skirt, BladeForm.Kilt, BladeForm.Overalls], shoes, [BladeForm.SoftCap, BladeForm.FurHat, BladeForm.WideHat, BladeForm.PointedHat, BladeForm.HeadWrap], 45, 10, 12),
        };
    }

    /// <summary>Whether whoever fights there does so with honor.</summary>
    public bool Honest => _town?.Folk == IslandFolk.Warlike;

    /// <summary>Whether its villagers march in step.</summary>
    public bool Marches => _town?.Folk == IslandFolk.Marching;

    /// <summary>Whether this kind is a person with looks of their own.</summary>
    public static bool IsPerson(CreatureKind kind) => kind is CreatureKind.Trader or CreatureKind.Villager or CreatureKind.Guard or CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief;

    private Dice DiceFor(uint id) => new(_seed ^ id * 0x9E3779B1u ^ 0x7E0B1Eu);

    /// <summary>Whether they belong there. Bandits who only lie before a place came from elsewhere.</summary>
    private bool Belongs(CreatureKind kind) => _town != null && (kind is CreatureKind.Trader or CreatureKind.Villager or CreatureKind.Guard || _town.Folk is IslandFolk.Warlike or IslandFolk.Treacherous || Folks.Banded(_town.Folk));

    /// <summary>How large one of them is compared with a player.</summary>
    public float SizeOf(CreatureKind kind, uint id)
    {
        if (!IsPerson(kind))
            return 1f;
        var dice = DiceFor(id);
        float own = dice.Between(0.94f, 1.06f), size = !Belongs(kind) ? own : Build == IslandBuild.Mixed ? dice.Next(2) == 0 ? dice.Between(0.55f, 0.95f) : dice.Between(1.05f, 1.75f) : Size * own;
        if (kind == CreatureKind.Chief)
            size *= 1.12f;
        return Math.Clamp(kind == CreatureKind.Trader ? MathF.Min(size, AtStall) : size, Smallest, Largest);
    }

    /// <summary>How much more someone of a size can take and do.</summary>
    public static float MightOf(float size) => MathF.Pow(size, 0.8f);
    /// <summary>How many times as far their arms reach, with what they hold.</summary>
    public static float ReachOf(float size) => 0.5f + 0.5f * size;

    /// <summary>How many villagers there are: more on large islands, but some small ones are full of people and some large ones nearly empty.</summary>
    public int Villagers(float radius) => _town == null ? 0 : (int)Math.Clamp(MathF.Round(radius / 7f * Crowd * (_town.Theme == IslandTheme.Lone && Crowd < 3f ? 0.2f : 1f)), 1f, Most);

    /// <summary>How many fight there. Large ones are fewer, and small ones more, so that all are about as hard to beat.</summary>
    /// <param name="usual">How many there would be on other islands.</param>
    public int Fighters(int usual) => _town == null ? usual : Math.Max(1, (int)MathF.Round(usual * MathF.Pow(Crowd, 0.4f) / MightOf(Size)));

    /// <summary>What one of them looks like. No two are the same.</summary>
    public Guise GuiseOf(CreatureKind kind, uint id)
    {
        var dice = DiceFor(id ^ 0x51A5u);
        var guise = Guise.Any(dice.Next(2) == 0 ? Figure.Man : Figure.Woman, new Random((int)(dice.Roll() >> 1)));
        float size = SizeOf(kind, id);
        void More(Shape shape, float much) => guise = guise.With(shape, guise[shape] + much);
        if (size < 0.85f)
        {
            // Broad and short-legged, with large heads and often a beard
            float much = MathF.Min(1f, (0.95f - size) / 0.3f);
            More(Shape.HeadSize, 0.9f * much);
            More(Shape.Legs, -0.8f * much);
            More(Shape.Shoulders, 0.4f * much);
            More(Shape.NoseWidth, 0.3f * much);
            if (guise.Figure == Figure.Man && dice.Next(3) > 0)
                guise = guise.With((BeardStyle)((int)BeardStyle.Short + dice.Next(4))).With(Shape.BeardLength, dice.Between(-0.2f, 0.9f));
        }
        else if (size > 1.2f)
        {
            float much = MathF.Min(1f, (size - 1.1f) / 0.5f);
            More(Shape.HeadSize, -0.6f * much);
            More(Shape.Shoulders, 0.4f * much);
            More(Shape.Muscle, 0.3f * much);
            More(Shape.JawWidth, 0.3f * much);
            More(Shape.Arms, 0.3f * much);
        }
        return _ears > 0f ? guise.With(Shape.EarPoint, _ears) : guise;
    }

    /// <summary>What one of them wears.</summary>
    public Outfit OutfitOf(CreatureKind kind, uint id) => kind switch
    {
        CreatureKind.Trader => _trader, CreatureKind.Guard => _guard, CreatureKind.Bandit => _bandit, CreatureKind.Archer => _archer, CreatureKind.Chief => _chief,
        // Those who march all wear the same, and those who quarrel show whose side they are on.
        _ when _town?.Folk == IslandFolk.Marching => _guard,
        _ when _town?.Folk == IslandFolk.Quarreling => _villagers[id % 2],
        _ => _villagers[DiceFor(id ^ 0xD8E55u).Next(_villagers.Length)],
    };

    /// <summary>What one of them holds.</summary>
    public Wielded ArmsOf(CreatureKind kind, uint id) => kind switch
    {
        CreatureKind.Guard => _swords[id % _swords.Length], CreatureKind.Bandit => _blades[id % _blades.Length], CreatureKind.Archer => _bow, CreatureKind.Chief => _best,
        // Whoever marches carries a spear.
        CreatureKind.Villager when Marches => new Wielded("stone_spear"),
        _ => Wielded.Nothing,
    };

    /// <summary>The few sets of clothes that villagers wear.</summary>
    public ImmutableArray<Outfit> Worn => [.. _villagers];

    /// <summary>What someone would notice at once, or nothing.</summary>
    public string About
    {
        get
        {
            if (_town == null || _town.Folk == IslandFolk.Nobody)
                return "";
            string size = Build switch { IslandBuild.Dwarfs => "They are dwarfs", IslandBuild.Giants => "They are giants", IslandBuild.Mixed => "Dwarfs and giants live there side by side", _ => "" };
            string crowd = Crowd >= 3f ? "it is terribly crowded" : "";
            return (size, crowd) switch { ("", "") => "", ("", _) => " It is terribly crowded.", (_, "") => $" {size}.", _ => $" {size}, and {crowd}." };
        }
    }
}
