using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Shared.Items;

/// <summary>What a figurehead does for the whole ship. Saved as a number, so only ever add to the end.</summary>
public enum ShipDeed : byte { None,
    /// <summary>Fog around the ship, in which no pirate finds it.</summary>
    Cloak,
    /// <summary>It shoots ahead.</summary>
    Lunge,
    /// <summary>It breathes fire at whatever is ahead.</summary>
    Breath,
    /// <summary>It shoves other ships away, and whoever loads cannons there has to begin again.</summary>
    Shout,
    /// <summary>Whatever hits the ship does much less.</summary>
    Ward,
    /// <summary>It mends every part of the ship.</summary>
    Mend,
    /// <summary>Lightning strikes the nearest other ship.</summary>
    Thunder,
    /// <summary>The ship leaps up.</summary>
    Leap,
    // These always work.
    /// <summary>Its sails always have full wind.</summary>
    FairWind,
    /// <summary>It turns faster.</summary>
    Nimble,
    /// <summary>It weighs less.</summary>
    Feather }

/// <summary>What is better about a found part of a ship.</summary>
/// <param name="Push">How many times as hard it pushes as a plain one, for sails and engines.</param>
/// <param name="Turns">How many times as fast the ship turns, for wheels.</param>
/// <param name="Harm">How many times as much its balls do, for cannons.</param>
/// <param name="Loads">How many times as long loading takes.</param>
/// <param name="Flies">How many times as fast its balls fly.</param>
/// <param name="Deed">What a figurehead does.</param>
/// <param name="Might">How strong that is: about 1 to 1.65.</param>
public sealed record PartKind(float Push = 1f, float Turns = 1f, float Harm = 1f, float Loads = 1f, float Flies = 1f, ShipDeed Deed = ShipDeed.None, float Might = 1f)
{
    /// <summary>Whether someone has to wake it, or it always works.</summary>
    public bool Wakes => Deed is > ShipDeed.None and < ShipDeed.FairWind;

    /// <summary>For how many seconds it acts, and for how many it rests from when it was woken.</summary>
    public float Seconds => Deed switch { ShipDeed.Cloak => 16f * Might, ShipDeed.Lunge => 3f * Might, ShipDeed.Breath => 2.5f, ShipDeed.Ward => 9f * Might, ShipDeed.Leap => 2.2f, ShipDeed.Shout => 2f, _ => 0f };
    public float Rest => Deed switch { ShipDeed.Cloak => 120f, ShipDeed.Lunge => 45f, ShipDeed.Breath => 50f, ShipDeed.Shout => 50f, ShipDeed.Ward => 90f, ShipDeed.Mend => 120f, ShipDeed.Thunder => 60f, ShipDeed.Leap => 40f, _ => 0f };

    /// <summary>How far it reaches, for those that do something to other ships.</summary>
    public float Reach => Deed switch { ShipDeed.Shout => 75f * Might, ShipDeed.Thunder => 110f * Might, _ => 0f };

    /// <summary>What a figurehead does, for whoever holds it.</summary>
    public string Tells => Deed switch
    {
        ShipDeed.Cloak => $"hides the whole ship in fog for {Seconds:0} seconds, and pirates lose sight of it",
        ShipDeed.Lunge => $"makes the ship shoot ahead for {Seconds:0} seconds",
        ShipDeed.Breath => "breathes fire at whatever is ahead of the ship",
        ShipDeed.Shout => $"shouts so loud that every ship within {Reach:0} meters is shoved away, and nobody there can load a cannon for a while",
        ShipDeed.Ward => $"keeps three quarters of every hit away from the ship for {Seconds:0} seconds",
        ShipDeed.Mend => $"mends {MathF.Min(100f, 50f * Might):0}% of what is broken on every part of the ship",
        ShipDeed.Thunder => $"calls lightning down on the nearest other ship within {Reach:0} meters",
        ShipDeed.Leap => "makes the ship leap up out of the way",
        ShipDeed.FairWind => "always gives the sails full wind, wherever it blows",
        ShipDeed.Nimble => $"makes the ship turn {Nimble * 100f - 100f:0}% faster",
        ShipDeed.Feather => $"makes the ship {100f - Weighs * 100f:0}% lighter",
        _ => "",
    };

    /// <summary>How much faster a ship turns with it, and how much it then still weighs.</summary>
    public float Nimble => Deed == ShipDeed.Nimble ? 1f + 0.35f * Might : 1f;
    public float Weighs => Deed == ShipDeed.Feather ? 1f - 0.18f * Might : 1f;
}

/// <summary>What everyone hears when a figurehead wakes.</summary>
/// <param name="At">Where in the world it does something, for those that reach something else.</param>
/// <param name="Seconds">For how long it acts. 0 if it only rests.</param>
/// <param name="Rest">How long it then takes until it can wake again, from now on. 0 with no seconds if no other ship was near enough.</param>
public readonly record struct FigureInfo(ushort Ship, ShipDeed Deed, float Might, Vector3 At, float Seconds, float Rest)
{
    public void Write(PacketWriter w)
    {
        w.UInt16(Ship);
        w.Byte((byte)Deed);
        w.Single(Might);
        w.Vector3(At);
        w.Single(Seconds);
        w.Single(Rest);
    }

    public static FigureInfo Read(ref PacketReader r) => new(r.UInt16(), (ShipDeed)r.Byte(), r.Single(), r.Vector3(), r.Single(), r.Single());
}

public readonly partial record struct Find
{
    /// <summary>Whether it is built into a ship.</summary>
    public bool ShipPart => Family >= FindSort.Figurehead;

    private ItemKind ImprovePart(ItemKind better, FindRules rules)
    {
        float heft = MathF.Sqrt(Shape.Heft * Of.Heft) * (0.8f + 0.4f * Width / 255f), lengthy = Length / 255f;
        better = better with { Grams = (int)(better.Grams * heft), Metal = false, Value = better.Value * 1.5f };
        return better with
        {
            Part = Family switch
            {
                FindSort.Figurehead => new PartKind(Deed: (ShipDeed)Deed, Might: Beyond),
                FindSort.Helm => new PartKind(Turns: 1f + 0.35f * Beyond * (0.8f + 0.4f * lengthy)),
                // Two shots with a heavy one do as much as three with a light one.
                FindSort.ShipCannon => new PartKind(Harm: Beyond * (Form == BladeForm.Stout ? 1.25f : Form == BladeForm.LongGun ? 0.9f : 1.05f), Loads: (Form == BladeForm.Stout ? 1.15f : Form == BladeForm.LongGun ? 0.85f : 0.95f) / MathF.Sqrt(Beyond),
                    Flies: MathF.Min(1.35f, (Form == BladeForm.LongGun ? 1.2f : 1f) * (0.95f + 0.2f * lengthy))),
                // The larger, the harder it pushes.
                _ => new PartKind(Push: Beyond * (1f + 0.18f * lengthy)),
            },
        };
    }

    private static ShipDeed AnyShipDeed(ref Dice dice) => (ShipDeed)(1 + dice.Next((int)ShipDeed.Feather));
}
