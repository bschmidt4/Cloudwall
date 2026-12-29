using System.Collections.Immutable;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Items;

/// <summary>How something to throw flies, and what it does.</summary>
/// <param name="Damage">What it does to whoever it hits, as fast as it is thrown. Slower ones do less.</param>
/// <param name="Speed">How fast it is thrown, in meters a second.</param>
/// <param name="Weight">How hard the ground pulls it, compared with an arrow.</param>
/// <param name="Bounces">How often it jumps off whatever it hits.</param>
/// <param name="Keeps">How much of its speed is left after each time.</param>
/// <param name="Lands">What happens where it comes to rest, or null for nothing.</param>
public sealed record OrbKind(float Damage, float Speed, float Weight, int Bounces, float Keeps, SpellKind? Lands);

/// <summary>Everything that can be found and is no blade or fruit: how it is made up, and what its parts do.</summary>
public readonly partial record struct Find
{
    public FindSort Family => Shape.Family;

    /// <summary>What a found staff can do.</summary>
    public static readonly ImmutableArray<Spell> StaffDeeds = [Spell.Bolt, Spell.Gust, Spell.Ward, Spell.Blink, Spell.Pull, Spell.Quake, Spell.Leap, Spell.Mend];
    /// <summary>What something to throw can do where it lands. Bolt stands for fire.</summary>
    public static readonly ImmutableArray<Spell> OrbDeeds = [Spell.None, Spell.Bolt, Spell.Ward, Spell.Pull, Spell.Quake, Spell.Mend];

    public static bool StaffSuits(Spell deed, Way way) => StaffDeeds.Contains(deed) && way switch
    {
        Way.Quick or Way.Mighty => true,
        Way.Lasting => deed == Spell.Ward,
        Way.Windy => deed is Spell.Bolt or Spell.Ward or Spell.Blink or Spell.Leap or Spell.Mend,
        Way.Soothing => deed != Spell.Mend,
        Way.Blazing => deed is Spell.Gust or Spell.Pull or Spell.Quake or Spell.Blink or Spell.Leap,
        Way.Echoing => deed is Spell.Bolt or Spell.Gust or Spell.Pull or Spell.Quake or Spell.Mend,
        Way.Splitting => deed == Spell.Bolt,
        Way.Wide => deed is Spell.Gust or Spell.Pull or Spell.Quake or Spell.Ward or Spell.Mend,
        _ => false,
    };

    private bool SuitsDeeds => Family switch
    {
        FindSort.Staff => StaffSuits((Spell)Deed, (Way)Twist) && Cost == 0,
        FindSort.Charm => CharmKind.Suits((Moment)Deed, (CharmDeed)Twist, (Price)Cost),
        FindSort.Orb => OrbDeeds.Contains((Spell)Deed) && Twist == 0 && Cost == 0,
        FindSort.Figurehead => (ShipDeed)Deed is > ShipDeed.None and <= ShipDeed.Feather && Twist == 0 && Cost == 0,
        // Whether somebody dyed it
        _ when Clothes => Deed <= 1 && (Twist, Cost) == (0, 0),
        _ => (Deed, Twist, Cost) == (0, 0, 0),
    };

    /// <summary>From 0.9 to 1.1: how good it is among those of its grade.</summary>
    private float Better => 0.9f + 0.2f * Might / 255f;
    /// <summary>How much better it is than what can be made: about 1.1, 1.3 and 1.5. What was in use is a little worse.</summary>
    private float Beyond => Grade switch { FindGrade.Wonder => 1.5f, FindGrade.Relic => 1.3f, FindGrade.Used => 0.85f, _ => 1.1f } * Better;

    /// <summary>One that nobody has ever seen, of whatever this item stands for.</summary>
    /// <param name="dice">Must come from something only the server knows.</param>
    public static Find Roll(ItemKind item, FindGrade grade, Craftwork style, ref Dice dice)
    {
        if (item.Family == FindSort.Fruit)
            return RollFruit(ref dice);
        var find = Roll(grade, style, ref dice);
        if (item.Family == FindSort.Blade)
            return find;
        find = find with { Form = FormOf(item.Family, style.Strange, ref dice) };
        switch (item.Family)
        {
            case FindSort.Staff:
                var deed = StaffDeeds[dice.Next(StaffDeeds.Length)];
                Way way;
                do
                    way = (Way)(1 + dice.Next((int)Way.Wide));
                while (!StaffSuits(deed, way));
                return find with { Deed = (byte)deed, Twist = (byte)way };
            case FindSort.Charm:
                var some = CharmKind.All[dice.Next(CharmKind.All.Count)];
                return find with { Deed = (byte)some.When, Twist = (byte)some.Does, Cost = (byte)some.Price };
            case FindSort.Orb:
                // The plainest are only something to throw.
                return find with { Deed = (byte)OrbDeeds[grade == FindGrade.Odd ? 0 : 1 + dice.Next(OrbDeeds.Length - 1)] };
            case FindSort.Figurehead:
                return find with { Deed = (byte)AnyShipDeed(ref dice) };
            case FindSort.Hat or FindSort.Top or FindSort.Bottom or FindSort.Boots or FindSort.Gloves or FindSort.Back:
                if (dice.Next(3) > 0)
                    find = find with { Form = style.Usual(item.Family) };
                return find.Hard ? find : find with { Stuff = dice.Next(3) > 0 ? style.Cloth : Craftwork.AnyCloth(style.Strange, ref dice) };
            case FindSort.Metal:
                return find with { Stuff = (Stuff)((int)Stuff.SunGold + dice.Next(5)) };
            default:
                return find;
        }
    }

    internal static BladeForm FormOf(FindSort family, bool strange, ref Dice dice)
    {
        var all = new List<BladeForm>();
        for (int i = 1; i < FormKinds.Length; i++)
            if (FormKinds[i].Family == family && (strange || !FormKinds[i].Strange))
                all.Add((BladeForm)i);
        return all[dice.Next(all.Count)];
    }

    /// <summary>What comes out of forging something from found metal: as strong as that metal, and with the best of it.</summary>
    public static Find Forge(ItemKind makes, in Find metal, ref Dice dice)
    {
        var made = Roll(makes, metal.Grade, Craftwork.Any(false, ref dice), ref dice);
        return made with { Stuff = metal.Stuff, Trim = metal.Trim, Ornament = metal.Ornament, Might = (byte)(200 + dice.Next(56)) };
    }

    private ItemKind ImproveOther(ItemKind kind, FindRules rules)
    {
        // Lambdas in structs can not see its parts.
        byte deed = Deed;
        var better = kind with { Name = Name, Find = this, Uses = Uses, Color = Of.Color, Metal = Of.Metal, Value = rules.ValueOf(Grade) };
        float heft = Shape.Heft * Of.Heft * (0.75f + 0.5f * Width / 255f), wide = Width / 255f, lengthy = Length / 255f;
        if (ShipPart)
            return ImprovePart(better, rules);
        switch (Family)
        {
            case FindSort.Bow when kind.Bow is { } bow:
                // A strong one takes longer to draw. So all of a grade do about as much in the same time.
                float seconds = Math.Clamp(0.45f + 0.55f * heft, 0.6f, 1.35f);
                seconds = MathF.Round(seconds * SimConfig.TickRate) / SimConfig.TickRate;
                return better with
                {
                    Grams = (int)(1000f * heft), Metal = false,
                    Bow = bow with { Damage = Math.Min(60, (int)MathF.Round(bow.Damage * Beyond * Of.Damage * (0.5f + 0.5f * seconds))), Speed = 48f + 30f * lengthy, Seconds = seconds },
                };
            case FindSort.Shield:
                return better with { Grams = (int)(3200f * heft), Steady = Math.Clamp((1.15f - 0.4f * wide) / Beyond / MathF.Sqrt(Of.Heft), 0.35f, 1f), Armor = MathF.Min(0.12f, 0.03f * Beyond * (0.8f + 0.8f * wide)) };
            case FindSort.Staff when rules.Staffs is { } staffs && Array.Find(staffs, s => s.Does == (Spell)deed) is { } spell:
                return better with { Grams = (int)(2000f * heft), Metal = false, Spell = Twisted(spell), Way = (Way)Twist };
            case FindSort.Hat:
                return ImproveHat(better);
            case FindSort.Top or FindSort.Bottom or FindSort.Boots or FindSort.Gloves or FindSort.Back:
                return ImproveClothes(better);
            case FindSort.Charm:
                return better with { Grams = 100, Metal = false, Worn = WornOn.Charm, Charm = new CharmKind((Moment)Deed, (CharmDeed)Twist, (Price)Cost, Beyond) };
            case FindSort.Metal:
                return better with { Grams = (int)(1500f * Of.Heft) };
            case FindSort.Engine:
                var does = Form switch { BladeForm.Jet => EngineDoes.Jet, BladeForm.Kicker => EngineDoes.Kick, _ => EngineDoes.Lift };
                // Those that push harder are empty sooner.
                float hard = 0.8f + 0.4f * lengthy, lasts = Beyond * (1.2f - 0.4f * lengthy);
                return better with
                {
                    Grams = (int)(2500f * heft),
                    Engine = does switch
                    {
                        EngineDoes.Jet => new EngineKind(does, 27f * hard, (int)(38f * lasts)),
                        EngineDoes.Kick => new EngineKind(does, 11f * hard, (int)(60f * lasts)),
                        _ => new EngineKind(does, 3f * hard, (int)(75f * lasts)),
                    },
                };
            case FindSort.Orb:
                (float weight, int bounces, float keeps) = Form switch
                {
                    BladeForm.Smooth => (1.1f, 4 + (int)(4f * lengthy), 0.72f + 0.16f * wide), BladeForm.Studded => (1.1f, 0, 0f),
                    BladeForm.Hollow => (0.22f + 0.2f * wide, 2, 0.5f), _ => (1.9f, 1, 0.3f),
                };
                // The heavier, the slower it is thrown and the harder it hits.
                float speed = Math.Clamp(30f / MathF.Sqrt(heft), 14f, 34f), mass = heft * speed / 30f;
                return better with
                {
                    Grams = (int)(1200f * heft), Metal = false, Orb = new OrbKind(MathF.Min(rules.MostDamage * 1.3f, 32f * mass * Beyond), speed, weight, bounces, keeps, Landing),
                    Spell = new SpellKind(Spell.Toss, 12, 0.7f, Strength: 1f, Speed: speed),
                };
            case FindSort.Luck:
                // Mostly good for a laugh, so traders don't give much for it.
                return better with { Grams = kind.Toy ? 100 : Form switch { BladeForm.MusicBox => 900, BladeForm.Jar => 700, _ => 150 }, Metal = false, Value = better.Value * 0.3f };
            default:
                return better;
        }
    }

    /// <summary>What happens where a thing that was thrown comes to rest.</summary>
    private SpellKind? Landing => (Spell)Deed switch
    {
        Spell.Bolt => new SpellKind(Spell.Bolt, 0, 0f, Burns: 1f),
        Spell.Ward => new SpellKind(Spell.Ward, 0, 0f, 90f * Beyond, 3.5f, Seconds: 9f),
        Spell.Pull => new SpellKind(Spell.Pull, 0, 0f, 11f, 7f * Better),
        Spell.Quake => new SpellKind(Spell.Quake, 0, 0f, 10f, 5f * Better),
        Spell.Mend => new SpellKind(Spell.Mend, 0, 0f, 14f * Beyond, 5f),
        _ => null,
    };

    private SpellKind Twisted(SpellKind spell)
    {
        (float strong, float rest) = (Way)Twist switch { Way.Quick => (0.85f, 0.55f), Way.Mighty => (1.25f, 1.35f), Way.Splitting => (0.5f, 1f), Way.Wide => (0.8f, 1.1f), _ => (1f, 1f) };
        float reach = (Way)Twist == Way.Wide ? 1.45f : 1f;
        bool jumps = spell.Does is Spell.Blink or Spell.Leap;
        return spell with
        {
            // Nobody may jump further than hits allow for, so better ones of those take less breath instead.
            Cost = Math.Max(5, (int)MathF.Round(spell.Cost / (jumps ? Beyond : 1f))), Rest = Math.Clamp(spell.Rest * rest / MathF.Sqrt(Beyond), 0.4f, 8f),
            Strength = spell.Does switch
            {
                Spell.Leap => MathF.Min(16f, spell.Strength * MathF.Sqrt(strong) * Better),
                // How hard people are thrown changes little, or they would never come down.
                Spell.Gust or Spell.Pull or Spell.Quake => MathF.Min(18f, spell.Strength * MathF.Sqrt(strong * Beyond)),
                Spell.Bolt => MathF.Min(75f, spell.Strength * strong * Beyond),
                _ => spell.Strength * strong * Beyond,
            },
            Reach = spell.Does == Spell.Blink ? MathF.Min(10f, spell.Reach * strong * Better) : MathF.Min(16f, spell.Reach * reach * Better),
            Seconds = spell.Seconds * ((Way)Twist == Way.Lasting ? 1.7f : 1f),
        };
    }
}
