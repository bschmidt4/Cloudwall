namespace Cloudwall.Shared.Items;

/// <summary>What is found to wear: how large its parts are, and what it is good for. That follows from its shape and from what it is made of, and it never has a rule of its own.</summary>
public readonly partial record struct Find
{
    /// <summary>What a cloth is good for: how much of the cold and heat it takes away, how much of every blow, and how well animals don't hear it.</summary>
    private readonly record struct ClothKind(float Warm, float Cool, float Tough, float Quiet, int Grams);

    private static readonly ClothKind[] Cloths =
    [
        new(0f, 1.15f, 0.02f, 0f, 90), new(0f, 1f, 0.03f, 0.05f, 120), new(0.22f, 0.8f, 0.05f, 0.1f, 160), new(0.1f, 0.7f, 0.11f, 0f, 280), new(0.4f, 0.3f, 0.06f, 0.08f, 300),
        new(0.05f, 1.3f, 0.07f, 0.1f, 60), new(0.55f, 0.5f, 0.09f, 0.1f, 130), new(0.2f, 0.7f, 0.16f, 0f, 240), new(0.25f, 0.9f, 0.09f, 0.25f, 160),
    ];

    public static bool IsCloth(Stuff stuff) => stuff is >= Stuff.Straw and <= Stuff.StarVelvet;

    /// <summary>Whether it is something to wear that was sewn or forged for one place on the body.</summary>
    public bool Clothes => Family is FindSort.Hat or FindSort.Top or FindSort.Bottom or FindSort.Boots or FindSort.Gloves or FindSort.Back;

    /// <summary>Whether something to wear is of metal, or something as hard.</summary>
    public bool Hard => Form is >= BladeForm.OpenHelm and <= BladeForm.Crown or >= BladeForm.Breastplate and <= BladeForm.ShellPlate or BladeForm.PlateLegs or BladeForm.MailLegs or BladeForm.PlateBoots or BladeForm.ClawBoots or >= BladeForm.Gauntlets and <= BladeForm.ShellGauntlets
        or >= BladeForm.FullPlate and <= BladeForm.HalfArmor or BladeForm.Tassets or BladeForm.Sabatons or BladeForm.PlateArms or BladeForm.GreatHelm or BladeForm.Sallet or BladeForm.Coif or BladeForm.Mask or BladeForm.Plumed;
    /// <summary>Whether hair can be seen under a hat, and whether beards can.</summary>
    public bool ShowsHair => Form is BladeForm.SoftCap or BladeForm.WideHat or BladeForm.PointedHat or BladeForm.TallHat or BladeForm.HeadWrap or BladeForm.PetalHat or BladeForm.KettleHelm or BladeForm.Crown or BladeForm.FurHat or BladeForm.ConeHat or BladeForm.Mask;
    public bool ShowsBeard => Form is not (BladeForm.ClosedHelm or BladeForm.GreatHelm or BladeForm.Mask);

    /// <summary>Whether it can be dyed, and whether that was done.</summary>
    public bool Dyeable => Made && Clothes;
    public bool Dyed => Dyeable && Deed == 1;

    /// <summary>The same in another color.</summary>
    /// <param name="trim">Whether that goes on its ribbon rather than its cloth.</param>
    public Find Dye(int color, bool trim) => trim ? this with { Trim = (byte)color } : this with { Wrap = (byte)color, Deed = 1 };

    /// <summary>Whether that would change anything that can be seen. Metal takes no dye, only what is sewn onto it.</summary>
    public bool Takes(int color, bool trim) => Dyeable && color >= 0 && color < Colors && (trim ? Trim != color : !Hard && (Wrap != color || Deed == 0));

    /// <summary>How far the brim of a hat stands out, in meters.</summary>
    public float Brim => Form switch
    {
        BladeForm.WideHat => 0.08f + 0.1f * Width / 255f, BladeForm.PetalHat => 0.08f + 0.06f * Width / 255f, BladeForm.PointedHat => 0.03f + 0.1f * Width / 255f, BladeForm.TallHat => 0.03f + 0.04f * Width / 255f,
        BladeForm.KettleHelm => 0.045f + 0.03f * Width / 255f, BladeForm.ConeHat => 0.11f + 0.07f * Width / 255f, BladeForm.Sallet => 0.03f, _ => 0f,
    };

    /// <summary>How high a hat is above its band, in meters, without what sits on top. The top of a head takes up 0.1.</summary>
    public float Tall => Form switch
    {
        BladeForm.PointedHat => 0.2f + 0.16f * Length / 255f, BladeForm.TallHat => 0.13f + 0.13f * Length / 255f, BladeForm.HeadWrap => 0.13f + 0.05f * Length / 255f, BladeForm.Crown => 0.05f + 0.06f * Length / 255f,
        BladeForm.Hood => 0.122f + 0.02f * Length / 255f, BladeForm.Coif => 0.112f, BladeForm.ConeHat => 0.16f + 0.06f * Length / 255f, BladeForm.Mask => 0.05f, _ => 0.115f + 0.03f * Length / 255f,
    };

    /// <summary>How far down it goes below its band, in meters.</summary>
    public float Drop => Form switch
    {
        BladeForm.Hood or BladeForm.Coif => 0.17f, BladeForm.ClosedHelm => 0.155f, BladeForm.GreatHelm => 0.165f, BladeForm.Mask => 0.13f, BladeForm.Sallet => 0.075f, BladeForm.Plumed => 0.09f, BladeForm.OpenHelm or BladeForm.HornedHelm or BladeForm.ShellHelm => 0.07f + 0.05f * Bend / 255f, _ => 0f,
    };

    /// <summary>What a shape is good for, as shares of what its cloth can do: against cold, against heat, against blows, and for not being heard. For what is hard, only the third counts, and says how much of a blow it stops.</summary>
    private (float Warm, float Cool, float Tough, float Quiet) Good => Form switch
    {
        BladeForm.Shirt => (1.5f, 0.38f, 1.7f, 0.5f), BladeForm.Tunic => (1.8f, 0.36f, 1.8f, 0.6f), BladeForm.Vest => (0.9f, 0.4f, 1.9f, 0.6f), BladeForm.WrapCoat => (2f, 0.34f, 1.8f, 0.7f),
        BladeForm.LongCoat => (2.35f, 0.28f, 2.1f, 0.6f), BladeForm.Robe => (1.9f, 0.42f, 1.6f, 1.1f),
        BladeForm.FullPlate => (0f, 0f, 0.42f, 0f), BladeForm.Lamellar => (0f, 0f, 0.395f, 0f), BladeForm.Brigandine => (0f, 0f, 0.375f, 0f), BladeForm.HalfArmor => (0f, 0f, 0.31f, 0f),
        BladeForm.Gambeson => (2f, 0.24f, 2.6f, 0.4f), BladeForm.StuddedCoat => (1.7f, 0.24f, 2.7f, 0.4f), BladeForm.HunterJacket => (2.3f, 0.22f, 2f, 0.9f), BladeForm.ApronDress => (1.5f, 0.38f, 1.8f, 0.6f), BladeForm.Sweater => (2.2f, 0.24f, 1.6f, 0.8f),
        BladeForm.HoodedJacket => (1.9f, 0.32f, 1.7f, 1.2f), BladeForm.Regalia => (2.1f, 0.44f, 2f, 0.6f), BladeForm.Overalls => (1.1f, 0.26f, 0.8f, 0.5f), BladeForm.Chaps => (1f, 0.22f, 1f, 0.4f), BladeForm.TrainSkirt => (0.9f, 0.4f, 0.5f, 0.8f), BladeForm.Tassets => (0f, 0f, 0.095f, 0f),
        BladeForm.FurBoots => (1.1f, 0.05f, 0.3f, 1.3f), BladeForm.Sandals => (0.2f, 0.2f, 0.12f, 1.5f), BladeForm.Sabatons => (0f, 0f, 0.062f, 0f), BladeForm.Mittens => (0.9f, 0.04f, 0.25f, 0.3f), BladeForm.PlateArms => (0f, 0f, 0.058f, 0f),
        BladeForm.Poncho => (1.7f, 0.34f, 1.3f, 1f), BladeForm.Scarf => (0.8f, 0.14f, 0.4f, 0.5f), BladeForm.Train => (1.6f, 0.34f, 1.1f, 0.8f),
        BladeForm.Skirt => (0.6f, 0.36f, 0.4f, 0.8f), BladeForm.Kilt => (0.65f, 0.3f, 0.6f, 0.6f), BladeForm.Layered => (0.8f, 0.36f, 0.5f, 0.9f),
        BladeForm.Cape => (1.7f, 0.3f, 1.1f, 1.2f), BladeForm.ShortCape => (1.3f, 0.2f, 1.2f, 0.7f), BladeForm.HalfCape => (1f, 0.24f, 0.9f, 0.9f), BladeForm.Mantle => (2.3f, 0.2f, 1.6f, 0.9f), BladeForm.WingCape => (1.3f, 0.36f, 1.1f, 1.4f), BladeForm.LeafCape => (1.8f, 0.3f, 1.2f, 1.6f),
        BladeForm.Doublet => (1.8f, 0.26f, 2.3f, 0.4f), BladeForm.PetalTunic => (1.3f, 0.45f, 1.7f, 0.7f),
        BladeForm.Breastplate => (0f, 0f, 0.39f, 0f), BladeForm.MailShirt => (0f, 0f, 0.36f, 0f), BladeForm.RibPlate => (0f, 0f, 0.37f, 0f), BladeForm.ShellPlate => (0f, 0f, 0.4f, 0f),
        BladeForm.Trousers => (0.9f, 0.24f, 0.6f, 0.5f), BladeForm.Breeches => (0.5f, 0.32f, 0.5f, 0.6f), BladeForm.Baggy => (0.8f, 0.34f, 0.5f, 0.4f), BladeForm.LegWraps => (1f, 0.22f, 0.7f, 0.7f), BladeForm.Flared => (0.9f, 0.3f, 0.6f, 0.5f),
        BladeForm.PlateLegs => (0f, 0f, 0.1f, 0f), BladeForm.MailLegs => (0f, 0f, 0.085f, 0f),
        BladeForm.Shoes => (0.4f, 0.12f, 0.2f, 1.4f), BladeForm.AnkleBoots => (0.6f, 0.08f, 0.3f, 1.1f), BladeForm.TallBoots => (0.9f, 0.06f, 0.4f, 0.8f), BladeForm.FootWraps => (0.5f, 0.12f, 0.15f, 1.8f), BladeForm.CurledShoes => (0.5f, 0.14f, 0.2f, 1.6f),
        BladeForm.PlateBoots => (0f, 0f, 0.055f, 0f), BladeForm.ClawBoots => (0f, 0f, 0.06f, 0f),
        BladeForm.ShortGloves => (0.45f, 0.05f, 0.2f, 0.2f), BladeForm.LongGloves => (0.65f, 0.05f, 0.3f, 0.2f), BladeForm.Fingerless => (0.3f, 0.09f, 0.2f, 0.4f), BladeForm.ArmWraps => (0.4f, 0.08f, 0.2f, 0.5f),
        BladeForm.Gauntlets => (0f, 0f, 0.05f, 0f), BladeForm.Bracers => (0f, 0f, 0.04f, 0f), _ => (0f, 0f, 0.052f, 0f),
    };

    private ItemKind ImproveClothes(ItemKind worn)
    {
        var (warm, cool, tough, quiet) = Good;
        // How much there is of it, compared with a hat
        float much = Family switch { FindSort.Top => 4.5f, FindSort.Bottom => 3.5f, FindSort.Boots => 2.2f, FindSort.Back => 4f, _ => 0.9f } * Shape.Heft * (0.85f + 0.3f * Width / 255f);
        if (Hard)
            return worn with { Grams = Math.Min(8900, (int)(1200f * much * Of.Heft)), Armor = MathF.Min(0.58f, tough * Beyond * (0.6f + 0.4f * Of.Damage)) };
        var cloth = Cloths[Math.Clamp((int)Stuff - (int)Stuff.Straw, 0, Cloths.Length - 1)];
        return worn with
        {
            Grams = Math.Max(60, (int)(cloth.Grams * much)), Metal = false, Armor = MathF.Min(0.5f, cloth.Tough * tough * Beyond), Warmth = cloth.Warm * warm * Beyond, Shade = MathF.Min(0.9f, cloth.Cool * cool * Beyond),
            // Whoever walks on wraps is quiet whatever they are made of.
            Hides = MathF.Min(0.5f, (cloth.Quiet * quiet + (Form == BladeForm.FootWraps ? 0.12f : 0f)) * Beyond),
        };
    }

    private ItemKind ImproveHat(ItemKind hat)
    {
        float wide = Width / 255f, heft = Shape.Heft * (0.85f + 0.3f * wide);
        if (Hard)
        {
            float armor = Form switch { BladeForm.ClosedHelm => 0.25f, BladeForm.GreatHelm => 0.26f, BladeForm.KettleHelm => 0.21f, BladeForm.Coif => 0.2f, BladeForm.Crown or BladeForm.Mask => 0.16f, _ => 0.225f };
            return hat with
            {
                Grams = (int)(1500f * heft * Of.Heft), Armor = MathF.Min(0.38f, armor * Beyond * (0.6f + 0.4f * Of.Damage)),
                Shade = Form == BladeForm.KettleHelm ? 0.25f * Beyond : 0f, Warmth = Form is BladeForm.ClosedHelm or BladeForm.GreatHelm ? 0.1f * Beyond : 0f,
            };
        }
        var cloth = Cloths[Math.Clamp((int)Stuff - (int)Stuff.Straw, 0, Cloths.Length - 1)];
        (float warm, float cool, float tough) = Form switch
        {
            BladeForm.SoftCap => (1.1f, 0.3f, 1.3f), BladeForm.WideHat => (0.6f, 0.42f + 0.2f * wide, 0.9f), BladeForm.PointedHat => (0.7f, 0.36f + 0.2f * wide, 0.8f), BladeForm.TallHat => (0.9f, 0.36f + 0.1f * wide, 1f),
            BladeForm.HeadWrap => (1f, 0.42f, 1.1f), BladeForm.Hood => (1.5f, 0.3f, 1.1f), BladeForm.FurHat => (1.7f, 0.2f, 1.3f), BladeForm.ConeHat => (0.5f, 0.52f + 0.2f * wide, 0.9f), _ => (0.5f, 0.45f + 0.15f * wide, 0.9f),
        };
        return hat with
        {
            Grams = Math.Max(60, (int)(cloth.Grams * heft)), Metal = false, Armor = cloth.Tough * tough * Beyond, Warmth = cloth.Warm * warm * Beyond, Shade = MathF.Min(0.9f, cloth.Cool * cool * Beyond),
            Hides = MathF.Min(0.6f, (cloth.Quiet + (Form == BladeForm.Hood ? 0.2f : 0f)) * Beyond),
        };
    }
}
