namespace Cloudwall.Shared.Items;

/// <summary>What is found to wear on the head: how large its parts are, and what it is good for. That follows from its shape and from what it is made of, and it never has a rule of its own.</summary>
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

    /// <summary>Whether a hat is of metal, or something as hard.</summary>
    public bool Hard => Form is >= BladeForm.OpenHelm and <= BladeForm.Crown;
    /// <summary>Whether hair can be seen under a hat, and whether beards can.</summary>
    public bool ShowsHair => Form is BladeForm.SoftCap or BladeForm.WideHat or BladeForm.PointedHat or BladeForm.TallHat or BladeForm.HeadWrap or BladeForm.PetalHat or BladeForm.KettleHelm or BladeForm.Crown;
    public bool ShowsBeard => Form != BladeForm.ClosedHelm;

    /// <summary>Whether it can be dyed, and whether that was done.</summary>
    public bool Dyeable => Made && Family == FindSort.Hat;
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
        BladeForm.KettleHelm => 0.045f + 0.03f * Width / 255f, _ => 0f,
    };

    /// <summary>How high a hat is above its band, in meters, without what sits on top. The top of a head takes up 0.1.</summary>
    public float Tall => Form switch
    {
        BladeForm.PointedHat => 0.2f + 0.16f * Length / 255f, BladeForm.TallHat => 0.13f + 0.13f * Length / 255f, BladeForm.HeadWrap => 0.13f + 0.05f * Length / 255f, BladeForm.Crown => 0.05f + 0.06f * Length / 255f,
        BladeForm.Hood => 0.122f + 0.02f * Length / 255f, _ => 0.115f + 0.03f * Length / 255f,
    };

    /// <summary>How far down it goes below its band, in meters.</summary>
    public float Drop => Form switch
    {
        BladeForm.Hood => 0.17f, BladeForm.ClosedHelm => 0.155f, BladeForm.OpenHelm or BladeForm.HornedHelm or BladeForm.ShellHelm => 0.07f + 0.05f * Bend / 255f, _ => 0f,
    };

    private ItemKind ImproveHat(ItemKind hat)
    {
        float wide = Width / 255f, heft = Shape.Heft * (0.85f + 0.3f * wide);
        if (Hard)
        {
            float armor = Form switch { BladeForm.ClosedHelm => 0.25f, BladeForm.KettleHelm => 0.21f, BladeForm.Crown => 0.16f, _ => 0.225f };
            return hat with
            {
                Grams = (int)(1500f * heft * Of.Heft), Armor = MathF.Min(0.38f, armor * Beyond * (0.6f + 0.4f * Of.Damage)),
                Shade = Form == BladeForm.KettleHelm ? 0.25f * Beyond : 0f, Warmth = Form == BladeForm.ClosedHelm ? 0.1f * Beyond : 0f,
            };
        }
        var cloth = Cloths[Math.Clamp((int)Stuff - (int)Stuff.Straw, 0, Cloths.Length - 1)];
        (float warm, float cool, float tough) = Form switch
        {
            BladeForm.SoftCap => (1.1f, 0.3f, 1.3f), BladeForm.WideHat => (0.6f, 0.42f + 0.2f * wide, 0.9f), BladeForm.PointedHat => (0.7f, 0.36f + 0.2f * wide, 0.8f), BladeForm.TallHat => (0.9f, 0.36f + 0.1f * wide, 1f),
            BladeForm.HeadWrap => (1f, 0.42f, 1.1f), BladeForm.Hood => (1.5f, 0.3f, 1.1f), _ => (0.5f, 0.45f + 0.15f * wide, 0.9f),
        };
        return hat with
        {
            Grams = Math.Max(60, (int)(cloth.Grams * heft)), Metal = false, Armor = cloth.Tough * tough * Beyond, Warmth = cloth.Warm * warm * Beyond, Shade = MathF.Min(0.9f, cloth.Cool * cool * Beyond),
            Hides = MathF.Min(0.6f, (cloth.Quiet + (Form == BladeForm.Hood ? 0.2f : 0f)) * Beyond),
        };
    }
}
