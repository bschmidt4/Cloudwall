using System;
using System.Collections.Generic;
using Cloudwall.Shared.Items;
using Godot;
using Stuff = Cloudwall.Shared.Items.Stuff;

namespace Cloudwall.Game.Client.People;

/// <summary>What clothes that were found look like: turns what makes each one different into a pattern that <see cref="Tailor"/> can sew. All measures are those of the plain body, so any of them fits anyone.</summary>
public static class Wardrobe
{
    // The pictures that outfit.gdshader is given: first one for each cloth, in the order of Stuff, and then these.
    public const int Cloths = 9, Brushed = 9, Rings = 10, Scales = 11, Pictures = 12;

    private static Color ColorOf(uint rgb) => new Color(rgb << 8 | 0xFF).SrgbToLinear();
    private static float Step(float from, float to, float v) => HeadShape.Step(from, to, v);
    /// <summary>Two straight cuts beside each other. One that is folded would miss whatever is narrower than a triangle of the body.</summary>
    private static Func<Vector3, float>[] Strip(Func<Vector3, float> of, float at, float half) => [p => of(p) - at + half, p => at + half - of(p)];
    private static float Bump(float v, float at, float wide) => MathF.Exp(-(v - at) * (v - at) / (wide * wide));

    /// <summary>The colors of a find, and what it is made of.</summary>
    private readonly struct Colors
    {
        /// <summary>Its own color, a second one that goes with it, straps, buckles, and the plain cloth that is worn with it.</summary>
        public readonly Tailor.Paint Main, Trim, Dark, Metal, Linen;

        public Colors(in Find f)
        {
            var stuff = f.Of;
            Color main = ColorOf(stuff.Color).LinearToSrgb(), wrap = ColorOf(f.WrapColor).LinearToSrgb(), trim = ColorOf(f.TrimColor).LinearToSrgb();
            var own = Art.Painted.Pigment(f.Hard ? main : main.SrgbToLinear().Lerp(wrap.SrgbToLinear(), f.Dyed ? 0.85f : 0.35f).LinearToSrgb());
            Color second = Art.Painted.Beside(own, trim), strap = Art.Painted.Strap(own);
            static Tailor.Paint Of(Color c, int cloth, float shine = 0f, float glow = 0f) => new(c.SrgbToLinear(), c.Darkened(0.35f).SrgbToLinear(), cloth, 0, shine, glow);
            Main = f.Hard ? Of(own, Brushed, 1f, stuff.Glow * 0.2f) : Of(own, (int)f.Stuff - (int)Stuff.Straw, 0f, stuff.Glow * 0.35f);
            Dark = f.Hard ? Of(own.Darkened(0.45f), Brushed, 0.6f) : Of(strap, (int)Stuff.Leather - (int)Stuff.Straw);
            Trim = Of(second, f.Hard ? Brushed : (int)Stuff.Felt - (int)Stuff.Straw, f.Hard ? 1f : 0f);
            Metal = Of(new Color("9a8a6a"), Brushed, 1f);
            Linen = Of(f.Hard ? Art.Painted.Pigment(wrap).Lerp(new Color("8d8069"), 0.35f) : new Color("c9bc9f").Lerp(second, 0.3f), (int)Stuff.Linen - (int)Stuff.Straw);
        }

        /// <summary>Fur along an edge, lighter than what it is sewn to.</summary>
        public Tailor.Paint Fur => Trim with { Color = Trim.Color.Lerp(new Color(0.62f, 0.5f, 0.36f), 0.45f), Cloth = (int)Stuff.Fur - (int)Stuff.Straw, Shine = 0f };
    }

    // What the hand of outfit.gdshader paints onto a cloth, all in its own color. 6 is wound around someone.
    private const int Wound = 6, Quilted = 7, Studded = 8, Knit = 9, Lames = 10, Riveted = 11;

    /// <summary>Parts that go with any shape. A third of all clothes have none, so that there is always something plain.</summary>
    private readonly struct Parts(in Find f)
    {
        private readonly bool _plain = (f.First + f.Second) % 3 == 0;
        private readonly int _guard = f.Guard, _ornament = f.Ornament, _second = f.Second;
        /// <summary>On the shoulders: 2 a yoke, 3 rolled caps, 4 a collar of fur, 5 a pad on one side. On armor 4 and 5 are a cloth over it.</summary>
        public int Shoulders => _plain ? 0 : _guard;
        /// <summary>1 pouches, 2 a sash, 3 a strap across the chest, 4 pockets. On legs, boots and gloves something else.</summary>
        public int Waist => _plain ? 0 : _ornament;
        /// <summary>1 turned back, 2 wound with straps.</summary>
        public int Cuffs => _plain ? 0 : _second / 3 % 4;
    }

    /// <summary>What someone wears, from the innermost to the outermost.</summary>
    public static List<Tailor.Garment> Of(BaseBody body, in Likeness.Set worn)
    {
        var at = body.Measures;
        var (top, legs, feet, hands, back) = worn;
        var all = new List<Tailor.Garment>();
        if (legs.Made)
        {
            all.Add(Legs(legs, at));
            if (legs.Form == BladeForm.Layered)
                all.Add(Legs(legs, at, second: true));
        }
        if (feet.Made)
            Feet(all, feet, at);
        // Wide sleeves fall over gloves, and gloves go over narrow ones.
        bool under = top.Made && top.Form is BladeForm.WrapCoat or BladeForm.Robe or BladeForm.Regalia;
        bool bib = legs.Made && legs.Form == BladeForm.Overalls && !(top.Made && (top.Hard || top.Form is BladeForm.WrapCoat or BladeForm.Robe or BladeForm.Regalia or BladeForm.LongCoat));
        if (hands.Made && under)
            all.Add(Hands(hands, at));
        if (top.Made)
            all.Add(Top(bib ? top with { Ornament = 0 } : top, at));
        if (bib)
            Bib(all, legs, at);
        if (top.Made && top.Hard && top.Form is not (BladeForm.RibPlate or BladeForm.ShellPlate or BladeForm.HalfArmor) && new Parts(top).Shoulders >= 4)
            all.Add(Tabard(top, at));
        if (hands.Made && !under)
            all.Add(Hands(hands, at));
        if (back.Made)
            Back(all, back, at);
        return all;
    }

    // --- Small things ----------------------------------------------------------------------------

    private static Vector3[] Box(float wide, float high, float deep, float turn = 0f)
    {
        var all = new List<Vector3>();
        float w = wide / 2f, h = high / 2f;
        Vector3[] c = [new(-w, -h, 0f), new(w, -h, 0f), new(w, h, 0f), new(-w, h, 0f), new(-w * 0.8f, -h * 0.8f, deep), new(w * 0.8f, -h * 0.8f, deep), new(w * 0.8f, h * 0.8f, deep), new(-w * 0.8f, h * 0.8f, deep)];
        void Quad(int i, int j, int k, int l) => all.AddRange([c[i], c[j], c[k], c[i], c[k], c[l]]);
        Quad(4, 5, 6, 7);
        for (int i = 0; i < 4; i++)
            Quad(i, (i + 1) % 4, 4 + (i + 1) % 4, 4 + i);
        return [.. all.ConvertAll(p => p.Rotated(Vector3.Back, turn))];
    }

    private static Vector3[] Knob(float r, float high, int sides = 8)
    {
        var all = new List<Vector3>();
        for (int i = 0; i < sides; i++)
        {
            Vector3 A(int k, float s, float z) => new(MathF.Cos(k * MathF.Tau / sides) * r * s, MathF.Sin(k * MathF.Tau / sides) * r * s, z);
            all.AddRange([A(i, 1f, 0f), A(i + 1, 1f, 0f), A(i + 1, 0.75f, high), A(i, 1f, 0f), A(i + 1, 0.75f, high), A(i, 0.75f, high), A(i, 0.75f, high), A(i + 1, 0.75f, high), new(0f, 0f, high * 1.25f)]);
        }
        return [.. all];
    }

    /// <summary>A horn that grows outward and bends up or down.</summary>
    private static Vector3[] Horn(float r, float far, float bend)
    {
        const int sides = 6, rows = 5;
        var all = new List<Vector3>();
        Vector3 A(int row, int k)
        {
            float t = row / (float)rows, wide = r * (1f - t * 0.97f), turn = k * MathF.Tau / sides;
            return new Vector3(MathF.Cos(turn) * wide, MathF.Sin(turn) * wide + bend * t * t, far * t * (1f - 0.35f * MathF.Abs(bend) / far * t) - 0.006f);
        }
        for (int row = 0; row < rows; row++)
            for (int k = 0; k < sides; k++)
                all.AddRange([A(row, k), A(row, k + 1), A(row + 1, k + 1), A(row, k), A(row + 1, k + 1), A(row + 1, k)]);
        return [.. all];
    }

    // --- Upper body ------------------------------------------------------------------------------

    private static Tailor.Garment Top(in Find f, Measures at)
    {
        var c = new Colors(f);
        float wide = f.Width / 255f, lengthy = f.Length / 255f, bend = f.Bend / 255f;
        var form = f.Form;
        var parts = new Parts(f);
        float waist = at.Hip + 0.13f;

        // How far down it goes, how far along the arms, and how loose it is there
        float low = form switch
        {
            BladeForm.Shirt or BladeForm.HunterJacket or BladeForm.Sweater or BladeForm.HoodedJacket or BladeForm.HalfArmor => at.Hip - 0.035f, BladeForm.FullPlate => at.Hip + 0.06f, BladeForm.Lamellar => at.Hip + 0.03f, BladeForm.Vest => at.Hip + 0.045f, BladeForm.Doublet => at.Hip + 0.05f, BladeForm.Breastplate or BladeForm.RibPlate => at.Hip + 0.075f, BladeForm.ShellPlate => at.Hip + 0.06f, _ => at.Hip - 0.005f,
        };
        float end = form switch
        {
            BladeForm.Shirt => bend < 0.35f ? at.Shoulder + 0.15f : at.Wrist - 0.015f, BladeForm.Tunic => bend < 0.3f ? at.Shoulder + 0.13f : bend < 0.6f ? at.Elbow + 0.09f : at.Wrist - 0.015f,
            BladeForm.WrapCoat => at.Wrist - 0.03f, BladeForm.Robe or BladeForm.Regalia or BladeForm.Sweater or BladeForm.HoodedJacket => at.Wrist - 0.01f, BladeForm.FullPlate or BladeForm.HalfArmor or BladeForm.Gambeson or BladeForm.HunterJacket => at.Wrist - 0.018f,
            BladeForm.StuddedCoat => bend < 0.4f ? at.Shoulder + 0.14f : at.Elbow + 0.09f, BladeForm.ApronDress => at.Elbow + 0.02f, BladeForm.LongCoat => at.Wrist - 0.02f, BladeForm.Doublet => at.Wrist - 0.015f, BladeForm.PetalTunic => at.Shoulder + 0.1f, BladeForm.MailShirt => at.Shoulder + 0.17f, BladeForm.Vest => at.Shoulder + 0.015f, _ => at.Shoulder + 0.005f,
        };
        bool hard = f.Hard, longSleeves = end > at.Elbow + 0.12f;
        float sleeve = form switch
        {
            BladeForm.Shirt or BladeForm.Tunic => 0.004f + 0.014f * wide, BladeForm.WrapCoat => 0.045f + 0.02f * wide, BladeForm.Robe or BladeForm.Regalia => 0.05f + 0.025f * wide, BladeForm.Gambeson or BladeForm.HunterJacket or BladeForm.ApronDress or BladeForm.HalfArmor => 0.012f + 0.006f * wide, BladeForm.Sweater or BladeForm.HoodedJacket => 0.014f + 0.01f * wide, BladeForm.StuddedCoat => 0.007f, BladeForm.FullPlate => 0.003f, BladeForm.LongCoat => 0.012f + 0.008f * wide, BladeForm.Doublet => 0.034f + 0.014f * wide, BladeForm.PetalTunic => 0.02f, BladeForm.MailShirt => 0.008f, _ => 0f,
        };
        float trunk = hard ? 0.004f : form switch { BladeForm.Vest => 0.004f, BladeForm.Doublet => 0.009f, BladeForm.LongCoat => 0.009f + 0.006f * wide, _ => 0.004f + 0.012f * wide };
        bool sash = !hard && parts.Waist == 2 && form is not (BladeForm.Vest or BladeForm.LongCoat);
        bool belt = sash || !hard && parts.Waist == 1 && form is not (BladeForm.Vest or BladeForm.LongCoat) || form is BladeForm.Gambeson or BladeForm.StuddedCoat or BladeForm.HunterJacket or BladeForm.Regalia or BladeForm.Brigandine or BladeForm.HalfArmor or BladeForm.ApronDress or BladeForm.Tunic or BladeForm.WrapCoat or BladeForm.Robe or BladeForm.Doublet or BladeForm.PetalTunic or BladeForm.MailShirt;
        var g = new Tailor.Garment
        {
            Main = form == BladeForm.MailShirt ? c.Main with { Cloth = Rings, Shine = 0.35f } : form == BladeForm.ShellPlate ? c.Main with { Cloth = Scales, Shine = 0.6f } : form == BladeForm.HalfArmor ? c.Linen
                : c.Main with { Pattern = form switch { BladeForm.Gambeson => Quilted, BladeForm.StuddedCoat => Studded, BladeForm.Sweater => Knit, BladeForm.Lamellar => Lames, BladeForm.Brigandine => Riveted, _ => 0 }, Shine = form == BladeForm.Brigandine ? 0.35f : c.Main.Shine },
            Thick = hard ? form == BladeForm.MailShirt ? 0.008f : 0.012f : f.Stuff is Stuff.Fur or Stuff.MoonWool || form is BladeForm.Gambeson or BladeForm.Sweater ? 0.011f : 0.006f,
            Loose = p =>
            {
                if (at.OnArm(p))
                {
                    float t = at.Along(p);
                    return sleeve * form switch
                    {
                        // Puffed above the elbow
                        BladeForm.Doublet => Bump(t, 0.24f, 0.17f), BladeForm.WrapCoat or BladeForm.Robe or BladeForm.Regalia => Step(0.1f, 1f, t), BladeForm.PetalTunic => Step(0f, 0.3f, t),
                        // Gathered at the cuff
                        _ => Step(0f, 0.2f, t) * (longSleeves ? Step(1f, 0.85f, t) : 1f),
                    };
                }
                return trunk * Step(at.Arm + 0.02f, at.Arm - 0.15f, p.Y) * (belt ? 1f - 0.9f * Bump(p.Y, waist, 0.05f) : 1f);
            },
        };

        // --- The neck
        bool furred = !hard && (parts.Shoulders == 4 || form == BladeForm.HunterJacket);
        int collar = furred || form is BladeForm.Sweater or BladeForm.HoodedJacket ? 0 : form is BladeForm.FullPlate or BladeForm.Gambeson ? 3 : form is BladeForm.WrapCoat ? 1 : form == BladeForm.LongCoat ? 3 + f.Pommel % 2 : f.Pommel;
        float deep = form is BladeForm.WrapCoat ? 0.15f : at.Woman ? 0.06f : 0.09f, open = form == BladeForm.PetalTunic || collar == 2 ? 0.05f : hard ? 0.035f : 0.028f;
        bool sharp = collar is 1 or 4 && !hard;
        float Neck(Vector3 p)
        {
            // Lower in front than behind, as necks are
            float line = at.Neck.Y - 0.25f * (p.Z - at.Neck.Z) - open - (collar == 2 ? 0.012f * Step(0.02f, 0.1f, p.Z - at.Neck.Z) : 0f);
            if (sharp && p.Z > at.Neck.Z)
                line -= deep * MathF.Max(0f, 1f - MathF.Abs(p.X) / (0.05f + deep * 0.25f));
            // Shoulders stay covered.
            float around = new Vector2(p.X, (p.Z - at.Neck.Z) * 0.9f).Length() - (0.074f + open * 1.1f);
            return MathF.Max(line - p.Y, p.Z > at.Neck.Z + 0.02f ? MathF.Min(around, MathF.Abs(p.X) - 0.07f) : around);
        }
        (Vector3, Vector3) FromNeck(Vector3 p, float up, float out_) => new Vector3(p.X - at.Neck.X, 0f, p.Z - at.Neck.Z).Normalized() is var way ? (new Vector3(way.X * out_, up, way.Z * out_), way) : default;
        // A hood that lies on the back, or a collar that stands up high behind the head
        Tailor.Flap? stands = form == BladeForm.HoodedJacket ? new(p => FromNeck(p, -0.3f, 0.75f), turn => 0.025f + (0.1f + 0.04f * wide) * Step(0.7f, 2.3f, MathF.Abs(turn)), 0f, 0.004f, c.Main, false, 0.015f, c.Trim)
            : form == BladeForm.Regalia ? new(p => FromNeck(p, 0.9f, 0.45f), turn => 0.03f + (0.07f + 0.06f * wide) * Step(0.6f, 1.9f, MathF.Abs(turn)), 0.01f, 0f, c.Trim, false, 0.012f, c.Linen)
            : collar == 3 && form != BladeForm.PetalTunic || form == BladeForm.Doublet
            ? new(p => (new Vector3(0f, 0.93f, 0.12f), new Vector3(p.X - at.Neck.X, 0f, p.Z - at.Neck.Z).Normalized()), _ => hard ? 0.03f : 0.036f, 0.002f, 0f, c.Trim) : null;
        g.Edges.Add(furred ? new(Neck, 0.02f, 0.05f, c.Fur, 0.022f + 0.008f * wide) : form == BladeForm.Sweater ? new(Neck, 0.02f, 0.03f, c.Main, 0.014f) : new(Neck, 0.02f, stands == null ? 0.014f : 0.008f, c.Trim, Flap: stands));

        // --- Sleeves
        bool broad = form is BladeForm.WrapCoat or BladeForm.Robe or BladeForm.Regalia, turned = !hard && parts.Cuffs == 1 && longSleeves && !broad;
        g.Edges.Add(new(p => end < at.Shoulder + 0.05f ? at.OnArm(p) ? end - at.Out(p) : p.Y > at.Arm - 0.25f ? end - MathF.Abs(p.X) : 1f : at.OnArm(p) ? end - at.Out(p) : 1f, broad ? 0.2f : 0.03f, hard ? 0.01f : broad || form == BladeForm.LongCoat ? 0.045f : turned ? 0.055f : form == BladeForm.Sweater ? 0.04f : 0.02f, form == BladeForm.HunterJacket ? c.Fur : form == BladeForm.Sweater ? c.Main : c.Trim, form == BladeForm.HunterJacket ? 0.012f : turned || form == BladeForm.Sweater ? 0.006f : 0.0025f,
            Flap: form == BladeForm.PetalTunic ? Petals(0.05f, 0.02f, p => at.Around(p) is var (from, way) ? (way, from.Normalized()) : default, c, false) : null));

        // --- What hangs below
        (Vector3, Vector3) Down(Vector3 p) => (Vector3.Down, new Vector3(p.X, 0f, p.Z - at.Front).Normalized());
        Tailor.Flap? skirt = form switch
        {
            BladeForm.Tunic => new(Down, _ => 0.12f + 0.14f * lengthy, 0.045f + 0.03f * wide, 0.008f, c.Main, true, 0.02f, c.Trim),
            BladeForm.WrapCoat => new(Down, _ => 0.16f + 0.14f * lengthy, 0.04f + 0.03f * wide, 0.006f, c.Main, true, 0.02f, c.Trim),
            // Down to the calves and cut away in front, or to the feet all around
            BladeForm.LongCoat => new(Down, turn => 0.04f + (0.42f + 0.2f * lengthy) * Step(0.06f, 0.42f + 0.3f * bend, MathF.Abs(turn)), 0.09f + 0.05f * wide, 0.012f, c.Main, true, 0.02f, c.Trim, 9),
            // Up to the knees in rows of small plates, or in broad ones
            BladeForm.FullPlate => new(Down, turn => 0.13f + 0.05f * lengthy + 0.03f * MathF.Abs(MathF.Sin(turn)), 0.06f + 0.02f * wide, 0f, c.Main with { Pattern = Lames }, true),
            BladeForm.Lamellar => new(Down, turn => (0.2f + 0.1f * lengthy) * (0.82f + 0.18f * MathF.Sqrt(MathF.Abs(MathF.Sin(turn * 2f)))), 0.065f, 0.004f, c.Main with { Pattern = Lames }, true, 0.012f, c.Dark, 7),
            BladeForm.Brigandine => new(Down, _ => 0.11f + 0.06f * lengthy, 0.045f, 0.005f, g.Main, true, 0.014f, c.Dark),
            BladeForm.Gambeson => new(Down, _ => 0.17f + 0.12f * lengthy, 0.05f + 0.02f * wide, 0.004f, g.Main, true, 0.02f, c.Trim),
            BladeForm.StuddedCoat => new(Down, turn => 0.06f + (0.1f + 0.16f * lengthy) * Step(0.03f, 0.2f, MathF.Abs(turn)), 0.055f, 0.006f, g.Main, true, 0.016f, c.Dark),
            // An apron in front, over a shirt
            BladeForm.ApronDress => new(Down, turn => 0.08f + (0.3f + 0.18f * lengthy) * Step(1.15f, 0.9f, MathF.Abs(turn)), 0.05f, 0.007f, c.Linen, true, 0.02f, c.Linen, 8),
            BladeForm.Regalia => new(Down, turn => 0.72f + 0.1f * lengthy, 0.13f + 0.07f * wide, 0.018f, c.Main, true, 0.07f, c.Trim, 11),
            BladeForm.Robe => new(Down, _ => 0.66f + 0.13f * lengthy, 0.09f + 0.07f * wide, 0.014f, c.Main, true, 0.04f, c.Trim, 10),
            BladeForm.Doublet => new(Down, _ => 0.075f, 0.05f, 0.007f, c.Main, false, 0.02f, c.Trim),
            BladeForm.MailShirt => new(Down, turn => 0.1f + 0.06f * lengthy + 0.012f * MathF.Abs(MathF.Sin(turn * 9f)), 0.03f, 0.004f, g.Main, true),
            BladeForm.PetalTunic => Petals(0.16f + 0.08f * lengthy, 0.07f, Down, c, true),
            BladeForm.Breastplate => new(Down, turn => 0.07f + 0.035f * MathF.Abs(MathF.Cos(turn * 4f)), 0.05f, 0f, c.Main),
            BladeForm.ShellPlate => new(Down, turn => 0.08f + 0.03f * MathF.Abs(MathF.Cos(turn * 5f)), 0.055f, 0f, g.Main),
            _ => null,
        };
        g.Edges.Add(new(p => p.Y - low, skirt != null ? -0.05f : 0.03f, skirt == null ? form switch { BladeForm.HunterJacket => 0.035f, BladeForm.Sweater => 0.045f, _ => 0.016f } : 0f, form == BladeForm.HunterJacket ? c.Fur : form == BladeForm.Sweater ? c.Main : c.Trim, form switch { BladeForm.HunterJacket => 0.016f, BladeForm.Sweater => 0.006f, _ => 0.0025f }, skirt));

        float middle = at.Front;
        // Hands hang beside the hips.
        Func<Vector3, float> trunkOf = p => at.Shoulder + 0.03f - MathF.Abs(p.X);
        bool Ahead(Vector3 p) => p.Z > middle;
        float AheadOf(Vector3 p) => p.Z - middle;
        // --- An open front, with a strap or two
        if (form == BladeForm.Vest)
        {
            float gap = 0.012f + 0.03f * bend;
            g.Edges.Add(new(p => Ahead(p) ? MathF.Abs(p.X) - gap : 1f, 0.02f, 0.013f, c.Trim));
            for (int i = 0; i < 3; i++)
                g.Pins.Add(new(new Vector3(0f, waist + 0.03f + i * 0.07f, 2f), Vector3.Forward, Box(gap * 2f + 0.04f, 0.011f, 0.005f, f.Grip == 2 ? i % 2 == 0 ? 0.5f : -0.5f : 0f), c.Trim));
        }
        // --- One side over the other
        if (form == BladeForm.WrapCoat)
            g.Patches.Add(new([AheadOf, .. Strip(p => p.X * 0.72f - (p.Y - (at.Neck.Y - 0.03f - deep)) * 0.42f, 0.004f, 0.014f), p => at.Neck.Y - deep - p.Y], _ => 0.004f, c.Trim));
        // --- A belt
        if (belt)
        {
            bool cloth = sash || form is BladeForm.WrapCoat or BladeForm.Regalia;
            float high = cloth ? 0.036f : form == BladeForm.ApronDress ? 0.014f : 0.02f;
            var leather = cloth ? c.Trim : form == BladeForm.ApronDress ? c.Linen : c.Dark;
            g.Patches.Add(new([trunkOf, .. Strip(p => p.Y, waist, high)], _ => 0.007f, leather));
            if (cloth)
            {
                // A knot, and its ends below
                g.Pins.Add(new(new Vector3(0.05f, waist, 2f), Vector3.Forward, Box(0.035f, 0.05f, 0.02f), leather));
                if (sash)
                    for (int i = 0; i < 2; i++)
                        g.Pins.Add(new(new Vector3(0.046f + 0.026f * i, waist - 0.075f + 0.02f * i, 2f), Vector3.Forward, Box(0.03f, 0.13f - 0.03f * i, 0.012f, 0.1f + 0.14f * i), leather));
            }
            else if (form != BladeForm.ApronDress)
                g.Pins.Add(new(new Vector3(0f, waist, 2f), Vector3.Forward, f.Grip % 2 == 0 ? Box(0.046f, 0.044f, 0.014f) : Knob(0.026f, 0.014f), c.Metal));
            if (parts.Waist == 1 && !cloth)
                // Pouches
                foreach (float x in f.First % 2 == 0 ? (ReadOnlySpan<float>)[-0.1f, 0.1f] : [0.075f, 0.125f])
                {
                    g.Pins.Add(new(new Vector3(x, waist - 0.028f, 2f), Vector3.Forward, Box(0.046f, 0.056f, 0.03f), c.Dark));
                    g.Pins.Add(new(new Vector3(x, waist - 0.012f, 2f), Vector3.Forward, Box(0.05f, 0.026f, 0.034f), c.Trim));
                }
        }
        // --- Two rows of buttons
        if (form == BladeForm.LongCoat)
        {
            g.Patches.Add(new([AheadOf, .. Strip(p => p.X, 0.045f, 0.006f), p => at.Neck.Y - 0.09f - p.Y], _ => 0.003f, c.Trim));
            for (int i = 0; i < 4; i++)
                foreach (float side in new[] { -1f, 1f })
                    g.Pins.Add(new(new Vector3(side * (0.062f + 0.006f * i) + (side < 0f ? 0.03f : 0f), at.Neck.Y - 0.15f - i * 0.075f, 2f), Vector3.Forward, Knob(0.0105f, 0.007f), c.Metal));
        }
        // --- How it is closed in front
        float top = at.Neck.Y - 0.075f - (sharp ? deep : 0f);
        if (!hard && form is BladeForm.Shirt or BladeForm.Tunic or BladeForm.Doublet or BladeForm.Gambeson or BladeForm.HunterJacket or BladeForm.HoodedJacket or BladeForm.StuddedCoat && f.Grip > 0)
        {
            float last = f.Grip == 2 ? top - 0.1f : waist + 0.05f;
            if (f.Grip == 3)
                g.Patches.Add(new([AheadOf, p => 0.015f - MathF.Abs(p.X)], _ => 0.002f, c.Trim));
            for (float y = top; y > last; y -= f.Grip == 2 ? 0.028f : 0.055f)
                if (f.Grip == 2)
                    foreach (float turn in new[] { 0.6f, -0.6f })
                        g.Pins.Add(new(new Vector3(0f, y, 2f), Vector3.Forward, Box(0.04f, 0.006f, 0.003f, turn), c.Trim));
                else
                    g.Pins.Add(new(new Vector3(0f, y, 2f), Vector3.Forward, Knob(0.0085f, 0.006f), c.Metal));
        }
        // --- Parts that go with any of them
        if (!hard)
        {
            // Narrower than a triangle of the body, so in two cuts
            Func<Vector3, float>[] chest = [AheadOf, .. Strip(p => MathF.Abs(p.X), 0.085f, 0.037f)];
            if (parts.Waist == 4 && form is not (BladeForm.ApronDress or BladeForm.Regalia))
            {
                float pocket = form is BladeForm.Vest or BladeForm.HoodedJacket or BladeForm.HunterJacket ? at.Hip + 0.06f : at.Arm - 0.17f;
                g.Patches.Add(new([.. chest, .. Strip(p => p.Y, pocket, 0.04f)], _ => 0.004f, c.Main with { Color = c.Main.Color.Lerp(c.Trim.Color, 0.4f), Pattern = 0 }));
                g.Patches.Add(new([.. chest, .. Strip(p => p.Y, pocket + 0.03f, 0.014f)], _ => 0.0065f, c.Trim));
            }
            if (parts.Waist == 3)
            {
                g.Patches.Add(new([trunkOf, .. Strip(p => p.X * 0.78f - (p.Y - at.Arm + 0.13f) * 0.62f, 0f, 0.016f)], _ => 0.007f, c.Dark));
                g.Pins.Add(new(new Vector3(0f, at.Arm - 0.13f, 2f), Vector3.Forward, Box(0.045f, 0.045f, 0.012f, 0.9f), c.Metal));
            }
            if (parts.Shoulders == 2)
                g.Patches.Add(new([p => p.Y - (at.Arm - 0.035f), p => MathF.Abs(p.X) - 0.085f, p => at.Shoulder + 0.06f - MathF.Abs(p.X)], _ => 0.004f, c.Trim));
            if (parts.Shoulders == 3 && end > at.Shoulder + 0.09f)
                g.Patches.Add(new([.. Strip(at.Out, at.Shoulder + 0.03f, 0.03f), p => at.OnArm(p) ? 1f : p.Y - at.Arm + 0.06f], p => 0.006f + 0.016f * Bump(at.Out(p), at.Shoulder + 0.03f, 0.024f), c.Main with { Pattern = 0 }));
            if (parts.Shoulders == 5)
            {
                // Leather over one shoulder, with a strap that holds it
                g.Patches.Add(new([p => p.X - at.Shoulder + 0.07f, p => at.Shoulder + 0.12f - at.Out(p), p => at.OnArm(p) ? at.Over(p) + 0.015f : p.Y - at.Arm + 0.02f], p => 0.012f + 0.01f * Step(at.Shoulder - 0.06f, at.Shoulder + 0.11f, at.Out(p)), c.Dark));
                g.Patches.Add(new([trunkOf, p => 0.07f + at.Shoulder - 0.07f - p.X, .. Strip(p => p.Y - p.X * 0.35f, at.Arm - 0.11f, 0.011f)], _ => 0.005f, c.Dark));
            }
            if (parts.Cuffs == 2 && longSleeves && !broad)
                g.Patches.Add(new([p => at.OnArm(p) ? at.Out(p) - end + 0.13f : -1f], _ => 0.005f, c.Dark with { Pattern = Wound }));
        }
        if (form == BladeForm.ApronDress)
        {
            g.Patches.Add(new([AheadOf, .. Strip(p => p.X, 0f, 0.105f), p => at.Arm - 0.06f - p.Y], _ => 0.005f, c.Linen));
            g.Patches.Add(new([p => p.Y - at.Arm + 0.07f, .. Strip(p => MathF.Abs(p.X), 0.09f, 0.014f)], _ => 0.005f, c.Linen));
        }
        if (form == BladeForm.Regalia)
        {
            // Two broad bands down the front, and a mantle over the shoulders
            g.Patches.Add(new([AheadOf, .. Strip(p => MathF.Abs(p.X), 0.052f, 0.022f)], _ => 0.005f, c.Linen));
            g.Patches.Add(new([p => at.OnArm(p) ? at.Shoulder + 0.1f - at.Out(p) : p.Y - at.Arm + 0.05f + 0.04f * MathF.Cos(p.X * 30f)], _ => 0.009f, c.Trim));
        }

        // --- Plates
        if (form is BladeForm.Breastplate or BladeForm.ShellPlate or BladeForm.FullPlate or BladeForm.Lamellar or BladeForm.Brigandine or BladeForm.HalfArmor || form == BladeForm.MailShirt && f.Ornament > 2)
        {
            // Those of half an armor cover only the arm that holds the weapon.
            float one = form == BladeForm.HalfArmor && f.Second % 2 == 0 ? 0.05f : -9f, big = parts.Shoulders is 2 or 3 && form != BladeForm.HalfArmor ? 0.014f : 0f;
            var over = c.Main with { Pattern = form == BladeForm.Lamellar ? Lames : 0 };
            // Over the shoulders, in two layers
            for (int i = 0; i < 2; i++)
            {
                float from = at.Shoulder - 0.045f + i * 0.04f, to = at.Shoulder + 0.06f + i * (0.05f + 0.03f * wide), thick = i == 0 ? 0.021f + 0.008f * wide + big : 0.012f + big * 0.5f;
                g.Patches.Add(new([p => MathF.Abs(p.X) - from, p => MathF.Min(1f, -p.X - one), p => to - at.Out(p), p => at.OnArm(p) ? at.Over(p) + 0.012f : p.Y - at.Arm + 0.03f], p => thick + 0.012f * Step(from, to, at.Out(p)), i == 0 || form == BladeForm.Lamellar ? over : c.Trim));
            }
            // They go further than what they are fixed to.
            if (form is not (BladeForm.FullPlate or BladeForm.HalfArmor))
                g.Edges[1] = new(p => at.OnArm(p) ? MathF.Min(at.Shoulder + 0.16f - at.Out(p), at.Over(p) + 0.014f) : p.Y > at.Arm - 0.25f && p.Y < at.Arm - 0.03f ? at.Shoulder + 0.005f - MathF.Abs(p.X) : 1f, 0.02f);
        }
        if (form == BladeForm.HalfArmor)
            // Only the chest is of metal.
            g.Patches.Add(new([trunkOf, p => p.Y - waist - 0.03f, p => at.Neck.Y - 0.07f - p.Y], p => 0.009f + 0.006f * Bump(p.Y, at.Arm - 0.12f, 0.1f), c.Main));
        if (form == BladeForm.FullPlate)
        {
            // Dark where the arms bend, and a cap over each elbow
            g.Patches.Add(new([.. Strip(at.Out, at.Elbow, 0.062f)], _ => 0.001f, c.Dark));
            g.Patches.Add(new([.. Strip(at.Out, at.Elbow, 0.036f)], p => 0.008f + 0.014f * Bump(at.Out(p), at.Elbow, 0.025f), c.Trim));
        }
        if (form is BladeForm.Breastplate or BladeForm.FullPlate)
        {
            // A ridge or two, and a rim over the belly
            g.Patches.Add(new([AheadOf, p => 0.012f - MathF.Abs(p.X), p => at.Neck.Y - 0.08f - p.Y], _ => 0.006f, c.Trim));
            g.Patches.Add(new([trunkOf, .. Strip(p => p.Y, waist + 0.01f, 0.012f)], _ => 0.007f, c.Trim));
        }
        if (form == BladeForm.RibPlate)
        {
            g.Main = c.Dark;
            for (int i = 0; i < 5; i++)
            {
                float y = low + 0.05f + i * 0.062f;
                g.Patches.Add(new([p => at.Shoulder + 0.02f - MathF.Abs(p.X), .. Strip(p => p.Y, y, 0.017f)], _ => 0.012f, c.Main));
            }
            g.Patches.Add(new([p => 0.018f - MathF.Abs(p.X)], _ => 0.016f, c.Main));
            g.Patches.Add(new([p => p.Y - (at.Arm + 0.005f), p => MathF.Abs(p.X) - 0.08f], _ => 0.013f, c.Main));
        }
        return g;
    }

    /// <summary>A cloth over armor, in front and behind.</summary>
    private static Tailor.Garment Tabard(in Find f, Measures at)
    {
        var c = new Colors(f);
        float far = 0.26f + 0.16f * f.Length / 255f;
        var g = new Tailor.Garment { Main = c.Linen, Thick = 0.006f };
        g.Edges.Add(new(p => MathF.Max(at.Neck.Y - 0.25f * (p.Z - at.Neck.Z) - 0.05f - p.Y, new Vector2(p.X, (p.Z - at.Neck.Z) * 0.9f).Length() - 0.125f), 0.02f));
        g.Edges.Add(new(p => at.OnArm(p) ? -1f : 0.125f - p.X, 0.03f, 0.012f, c.Linen with { Color = c.Linen.Other }));
        g.Edges.Add(new(p => at.OnArm(p) ? -1f : 0.125f + p.X, 0.03f, 0.012f, c.Linen with { Color = c.Linen.Other }));
        g.Edges.Add(new(p => p.Y - at.Hip - 0.04f, -0.05f, Flap: new(p => (Vector3.Down, new Vector3(p.X * 0.3f, 0f, p.Z - at.Front).Normalized()), _ => far, 0.09f, 0.006f, c.Linen, true, 0.02f, c.Linen with { Color = c.Linen.Other }, 7)));
        g.Patches.Add(new([.. Strip(p => p.Y, at.Hip + 0.13f, 0.018f)], _ => 0.006f, c.Dark with { Cloth = (int)Stuff.Leather - (int)Stuff.Straw, Shine = 0f }));
        return g;
    }

    private static Tailor.Flap Petals(float far, float flares, Func<Vector3, (Vector3, Vector3)> goes, Colors c, bool legs) =>
        new(goes, turn => far * (0.45f + 0.55f * MathF.Sqrt(MathF.Abs(MathF.Sin(turn * 4f)))), flares, 0.01f, c.Main, legs, 0.02f, c.Trim);

    // --- Legs ------------------------------------------------------------------------------------

    /// <param name="second">The upper of two layers.</param>
    private static Tailor.Garment Legs(in Find f, Measures at, bool second = false)
    {
        var c = new Colors(f);
        float wide = f.Width / 255f, lengthy = f.Length / 255f;
        var form = f.Form;
        var parts = new Parts(f);
        bool hard = f.Hard;
        bool skirt = form is BladeForm.TrainSkirt or BladeForm.Skirt or BladeForm.Kilt or BladeForm.Layered;
        float low = skirt ? at.Hip - 0.02f : form switch { BladeForm.Breeches => at.Knee - 0.06f - 0.05f * lengthy, BladeForm.Flared => at.Ankle - 0.02f, _ => at.Ankle + 0.025f }, high = at.Hip + 0.1f;
        float loose = form switch { _ when skirt => 0.006f, BladeForm.Trousers => 0.006f + 0.014f * wide, BladeForm.Overalls => 0.014f + 0.014f * wide, BladeForm.Tassets => 0.01f, BladeForm.Chaps => 0.012f + 0.008f * wide, BladeForm.Breeches => 0.014f + 0.012f * wide, BladeForm.Baggy => 0.038f + 0.016f * wide, BladeForm.LegWraps => 0.014f, BladeForm.Flared => 0.045f + 0.02f * wide, _ => 0.003f };
        var g = new Tailor.Garment
        {
            Main = form == BladeForm.MailLegs ? c.Main with { Cloth = Rings, Shine = 0.35f } : form is BladeForm.Tassets or BladeForm.Chaps ? c.Linen : hard ? c.Dark : c.Main,
            Thick = hard ? 0.007f : f.Stuff is Stuff.Fur or Stuff.MoonWool ? 0.01f : 0.005f,
            Loose = p =>
            {
                // Next to nothing between the legs, where one would rub against the other
                float room = Step(0.0f, 0.05f, MathF.Abs(p.X)), below = Step(at.Hip - 0.02f, at.Hip - 0.15f, p.Y);
                float share = form switch
                {
                    BladeForm.Trousers or BladeForm.Overalls or BladeForm.Chaps => 0.35f + 0.65f * Step(at.Hip, at.Knee, p.Y), BladeForm.Breeches or BladeForm.Baggy => Step(low, low + 0.09f, p.Y),
                    BladeForm.LegWraps => Step(at.Knee - 0.06f, at.Knee + 0.06f, p.Y), BladeForm.Flared => 0.15f + 0.85f * Step(at.Knee + 0.02f, at.Ankle, p.Y), _ => 1f,
                };
                return loose * share * (0.25f + 0.75f * below) * room;
            },
        };
        // On the belly there is less room below a vest.
        g.Edges.Add(new(p => at.OnArm(p) ? -1f : high - p.Y, 0.02f, 0.03f, c.Dark, 0.004f));
        if (skirt)
        {
            // A kilt is short and always checked, and all others are as long as they please.
            var paint = form == BladeForm.Kilt ? c.Main with { Other = c.Main.Color.Lerp(c.Trim.Color, 0.6f), Pattern = 2 } : second ? c.Main with { Color = c.Trim.Color, Other = c.Trim.Color * 0.6f } : c.Main;
            float far = form == BladeForm.Kilt ? 0.36f + 0.07f * lengthy : second ? 0.2f + 0.14f * lengthy : 0.36f + 0.38f * lengthy, flares = (second ? 0.075f : 0.05f) + 0.08f * wide;
            Func<Vector3, (Vector3, Vector3)> down = p => (Vector3.Down, new Vector3(p.X, 0f, p.Z - at.Front).Normalized());
            g.Main = paint;
            g.Edges.Add(new(p => at.OnArm(p) ? -1f : p.Y - low, -0.05f, Flap: form == BladeForm.Layered
                ? new(down, turn => far * (0.72f + 0.28f * MathF.Sqrt(MathF.Abs(MathF.Sin(turn * 3f + (second ? 0.5f : 0f))))), flares, 0.012f, paint, true, 0.02f, second ? c.Main : c.Trim, 8)
                // Short in front, and trailing behind
                : form == BladeForm.TrainSkirt ? new(down, turn => 0.42f + 0.1f * lengthy + 0.34f * Step(0.9f, 2.7f, MathF.Abs(turn)), 0.14f + 0.08f * wide, 0.016f, paint, true, 0.05f, c.Trim, 10)
                : new(down, _ => far, form == BladeForm.Kilt ? 0.07f + 0.03f * wide : flares, form == BladeForm.Kilt ? 0.02f : 0.014f, paint, true, 0.02f, c.Trim, form == BladeForm.Kilt ? 6 : 9)));
            if (form == BladeForm.Kilt)
                g.Pins.Add(new(new Vector3(0.1f, low + 0.03f, 2f), Vector3.Forward, Box(0.016f, 0.07f, 0.006f), c.Metal));
            g.Pins.Add(new(new Vector3(0f, high - 0.015f, 2f), Vector3.Forward, Box(0.032f, 0.03f, 0.008f), c.Metal));
            return g;
        }
        g.Edges.Add(new(p => p.Y - low, form == BladeForm.Flared ? 0.2f : 0.03f, form is BladeForm.Trousers ? 0.012f : form == BladeForm.LegWraps ? 0f : 0.024f, form == BladeForm.MailLegs ? c.Main : c.Trim));
        g.Pins.Add(new(new Vector3(0f, high - 0.015f, 2f), Vector3.Forward, Box(0.032f, 0.03f, 0.008f), c.Metal));
        if (form == BladeForm.LegWraps)
            g.Patches.Add(new([p => at.Knee - 0.035f - p.Y], _ => 0.003f, c.Main with { Color = c.Trim.Color, Other = c.Trim.Color * 0.45f, Pattern = Wound }));
        float Ahead(Vector3 p) => at.Before(p);
        if (form == BladeForm.PlateLegs)
        {
            g.Patches.Add(new([p => at.Hip - 0.09f - p.Y, p => p.Y - at.Knee - 0.065f, p => Ahead(p) + 0.03f], _ => 0.009f, c.Main));
            g.Patches.Add(new([p => at.Knee - 0.06f - p.Y, p => p.Y - at.Ankle - 0.05f, p => Ahead(p) + 0.03f], _ => 0.009f, c.Main));
            g.Patches.Add(new([.. Strip(p => p.Y, at.Knee, 0.062f), p => Ahead(p)], p => 0.012f + 0.02f * Bump(p.Y, at.Knee, 0.045f), c.Trim));
        }
        else if (form == BladeForm.Tassets)
        {
            // Rows of plates in front of the thighs, and caps on the knees
            g.Patches.Add(new([p => at.Hip - 0.0f - p.Y, p => p.Y - at.Knee - 0.1f + 0.06f * lengthy, p => Ahead(p) + 0.045f], p => 0.012f + 0.012f * Step(at.Hip, at.Knee + 0.08f, p.Y), c.Main with { Pattern = Lames }));
            g.Patches.Add(new([.. Strip(p => p.Y, at.Knee, 0.05f), p => Ahead(p)], p => 0.01f + 0.014f * Bump(p.Y, at.Knee, 0.04f), c.Trim));
        }
        else if (form == BladeForm.Chaps)
        {
            // Leather all around but between the legs
            g.Patches.Add(new([p => at.Hip - 0.03f - p.Y, p => MathF.Abs(p.X) - at.Leg + 0.035f, p => p.Y - low - 0.02f], _ => 0.007f, c.Main));
            g.Patches.Add(new([.. Strip(at.Before, -0.005f, 0.012f), p => MathF.Abs(p.X) - at.Leg, p => at.Hip - 0.05f - p.Y], _ => 0.011f, c.Trim));
        }
        else if (parts.Waist is 1 or 2 && !hard)
            // On the knees
            g.Patches.Add(new([.. Strip(p => p.Y, at.Knee + 0.01f, 0.055f), .. Strip(p => MathF.Abs(p.X), at.Leg, 0.042f), Ahead], _ => 0.005f, parts.Waist == 1 ? c.Dark : c.Trim));
        else if (parts.Waist == 3 && !hard)
            // Down the sides
            g.Patches.Add(new([.. Strip(at.Before, -0.005f, 0.013f), p => MathF.Abs(p.X) - at.Leg, p => high - 0.02f - p.Y], _ => 0.002f, c.Trim));
        return g;
    }

    /// <summary>What overalls have above the waist, which goes over a shirt.</summary>
    private static void Bib(List<Tailor.Garment> all, in Find f, Measures at)
    {
        var c = new Colors(f);
        float high = at.Arm - 0.09f, waist = at.Hip + 0.1f;
        var bib = new Tailor.Garment { Main = c.Main, Thick = 0.006f, Loose = p => 0.004f };
        bib.Edges.Add(new(p => at.OnArm(p) ? -1f : p.Z > at.Front ? high - p.Y : waist + 0.02f - p.Y, 0.02f, 0.018f, c.Trim));
        bib.Edges.Add(new(p => at.OnArm(p) ? -1f : p.Y - at.Hip + 0.05f, 0.03f));
        bib.Edges.Add(new(p => MathF.Max(0.105f - p.X, waist + 0.02f - p.Y), 0.02f));
        bib.Edges.Add(new(p => MathF.Max(0.105f + p.X, waist + 0.02f - p.Y), 0.02f));
        bib.Patches.Add(new([p => p.Z - at.Front, .. Strip(p => p.X, 0f, 0.055f), .. Strip(p => p.Y, high - 0.085f, 0.04f)], _ => 0.005f, c.Main with { Color = c.Main.Color.Lerp(c.Trim.Color, 0.5f) }));
        all.Add(bib);
        foreach (float side in new[] { -1f, 1f })
        {
            var strap = new Tailor.Garment { Main = c.Main, Thick = 0.007f, Loose = p => 0.004f };
            foreach (var cut in Strip(p => p.X * side, 0.083f, 0.015f))
                strap.Edges.Add(new(p => at.OnArm(p) ? -1f : cut(p), 0.012f));
            strap.Edges.Add(new(p => p.Z > at.Front ? p.Y - high + 0.02f : p.Y - waist, 0.012f));
            strap.Pins.Add(new(new Vector3(side * 0.083f, high - 0.012f, 2f), Vector3.Forward, Knob(0.013f, 0.012f), c.Metal));
            all.Add(strap);
        }
    }

    // --- What hangs down the back ----------------------------------------------------------------

    private static void Back(List<Tailor.Garment> all, in Find f, Measures at)
    {
        var c = new Colors(f);
        float wide = f.Width / 255f, lengthy = f.Length / 255f, bend = f.Bend / 255f;
        var form = f.Form;
        if (form == BladeForm.Scarf)
        {
            Scarf(all, f, at);
            return;
        }
        bool poncho = form == BladeForm.Poncho, warm = form == BladeForm.Mantle || !poncho && new Parts(f).Shoulders == 4, cloaks = poncho || form == BladeForm.ShortCape, half = form == BladeForm.HalfCape;
        var fur = warm ? c.Fur : c.Trim;

        // --- What lies on the shoulders and holds it
        float end = at.Shoulder + (poncho ? 0.24f + 0.06f * lengthy : cloaks ? 0.15f + 0.05f * lengthy : warm ? 0.1f : half ? 0.09f : 0.02f), drop = poncho ? 0.26f + 0.06f * lengthy : cloaks ? 0.15f + 0.05f * lengthy : warm ? 0.11f : 0.03f, open = warm ? 0.03f : 0.022f;
        // Patterns would be drawn out where it lies flat on the shoulders.
        var g = new Tailor.Garment { Main = cloaks ? c.Main : c.Main, Thick = f.Stuff is Stuff.Fur or Stuff.MoonWool ? 0.013f : 0.009f, Loose = p => cloaks || warm ? (poncho ? 0.03f : 0.012f) * Step(at.Arm + 0.05f, at.Arm - 0.1f, p.Y) + (at.OnArm(p) ? 0.012f : 0f) : 0.002f };
        g.Edges.Add(new(p =>
        {
            float line = at.Neck.Y - 0.25f * (p.Z - at.Neck.Z) - open, around = new Vector2(p.X, (p.Z - at.Neck.Z) * 0.9f).Length() - (0.078f + open * 1.1f);
            return MathF.Max(line - p.Y, around);
        }, 0.02f, warm ? 0.055f : 0.014f, fur, warm ? 0.022f + 0.012f * wide : 0.004f,
            Flap: !warm && f.Pommel >= 3 ? new(p => (new Vector3(0f, 0.9f, 0.05f), new Vector3(p.X - at.Neck.X, 0f, p.Z - at.Neck.Z).Normalized()), _ => 0.035f + 0.02f * bend, 0.012f, 0f, c.Trim) : null));
        // Arms carry only what lies on top of them.
        g.Edges.Add(new(p => at.OnArm(p) ? MathF.Min(end - at.Out(p), at.Over(p) + (cloaks ? 0.03f : 0.01f)) : 1f, 0.05f, cloaks ? 0.018f : 0f, c.Trim));
        g.Edges.Add(new(p => at.OnArm(p) ? 1f : p.Y - at.Arm + drop - (cloaks || p.Z < at.Front ? 0f : 0.01f), 0.03f, warm ? 0f : 0.016f, c.Trim, 0.003f,
            // It hangs on below, down to a point in front and behind.
            poncho ? new(p => (Vector3.Down, new Vector3(p.X, 0f, p.Z - at.Front).Normalized()), turn => 0.05f + (0.12f + 0.08f * lengthy) * MathF.Abs(MathF.Cos(turn)), 0.03f, 0.008f, c.Main, false, 0.03f, c.Trim) : null));
        if (poncho)
            g.Patches.Add(new([.. Strip(p => p.Y, at.Arm - 0.16f, 0.02f)], _ => 0.002f, c.Trim));
        else if (half)
            // Only over one shoulder, with a strap to hold it
            g.Edges.Add(new(p => p.X + 0.02f, 0.02f, 0.012f, c.Trim));
        else
        {
            // Open in front, with something across
            float gap = cloaks || warm ? 0.012f + 0.02f * bend : 0.045f + 0.03f * bend, high = at.Arm + (cloaks ? 0.005f : 0.012f);
            g.Edges.Add(new(p => p.Z > at.Front ? MathF.Abs(p.X) - gap : 1f, 0.02f, 0.012f, c.Trim));
            if (f.Grip % 2 == 0)
                g.Pins.Add(new(new Vector3(0f, high, 2f), Vector3.Forward, Box(gap * 2f + 0.03f, 0.014f, 0.02f), c.Metal));
            foreach (float side in new[] { -1f, 1f })
                g.Pins.Add(new(new Vector3(side * (gap + 0.012f), high, 2f), Vector3.Forward, f.Grip < 2 ? Knob(0.02f, 0.012f) : Box(0.03f, 0.03f, 0.01f, MathF.PI / 4f), c.Metal));
            if (f.Grip % 2 == 1)
                g.Pins.Add(new(new Vector3(0f, high, 2f), Vector3.Forward, Box(gap * 2f + 0.02f, 0.008f, 0.016f), c.Dark));
        }

        // --- And the rest of it
        float far = at.Shoulder + 0.005f;
        Tailor.Sheet Hangs(float from, float to, Func<float, float> tall, float spreads, float back, float hem, int columns = 12, float low = 0f, float lift = 0f, Tailor.Paint? of = null) =>
            new(from, to, tall, spreads, back, 0.012f + 0.02f * bend, of ?? c.Main, hem, c.Trim, low, lift, columns);
        switch (form)
        {
            case BladeForm.Cape:
                float plain = 0.72f + 0.42f * lengthy;
                int below = f.Pommel;
                // Straight, round or pointed below
                g.Sheets.Add(Hangs(-far, far, s => plain * (below switch { 1 => 0.86f + 0.14f * MathF.Sin(s * MathF.PI), 2 => 0.84f + 0.16f * (1f - MathF.Abs(s * 2f - 1f)), _ => 1f }), 0.05f + 0.12f * wide, 0.11f + 0.05f * wide, 0.022f));
                break;
            case BladeForm.Train:
                // Down to the ground, and on behind whoever wears it
                g.Sheets.Add(Hangs(-far, far, s => 1.2f + 0.05f * lengthy - 0.08f * MathF.Abs(s * 2f - 1f), 0.16f + 0.1f * wide, 0.42f + 0.14f * lengthy, 0.07f));
                break;
            case BladeForm.Mantle:
                g.Sheets.Add(Hangs(-far, far, _ => 0.95f + 0.2f * lengthy, 0.1f + 0.1f * wide, 0.14f, 0.04f));
                break;
            case BladeForm.HalfCape:
                g.Sheets.Add(Hangs(-0.06f, far + 0.01f, s => (0.55f + 0.3f * lengthy) * (0.8f + 0.2f * s), 0.05f + 0.06f * wide, 0.05f, 0.018f, 8));
                var strap = new Tailor.Garment { Main = c.Dark, Thick = 0.008f };
                foreach (var cut in Strip(p => p.X * 0.78f - (p.Y - at.Arm - 0.02f) * 0.62f - 0.1f, 0f, 0.017f))
                    strap.Edges.Add(new(p => at.OnArm(p) ? -1f : cut(p), 0.012f));
                strap.Pins.Add(new(new Vector3(-0.0f, at.Arm - 0.14f, 2f), Vector3.Forward, Box(0.045f, 0.045f, 0.012f, 0.9f), c.Metal));
                all.Add(strap);
                break;
            case BladeForm.WingCape:
                foreach (float side in new[] { -1f, 1f })
                    // Longest at the outer edge, with a point below each fold
                    g.Sheets.Add(Hangs(side < 0f ? -far - 0.02f : 0.004f, side < 0f ? -0.004f : far + 0.02f, s =>
                    {
                        float outer = side < 0f ? 1f - s : s;
                        return (0.62f + 0.35f * lengthy) * (0.55f + 0.33f * outer + 0.12f * MathF.Abs(MathF.Cos(outer * MathF.PI * 3f)));
                    }, 0.14f + 0.12f * wide, 0.08f, 0.02f, 14));
                break;
            case BladeForm.LeafCape:
                for (int i = 0; i < 3; i++)
                {
                    float tall = (0.95f + 0.15f * lengthy) * (1f - i * 0.31f);
                    int many = 5 + i;
                    var one = c.Main with { Cloth = c.Main.Cloth, Color = i % 2 == 0 ? c.Main.Color : c.Main.Color.Lerp(c.Trim.Color, 0.6f), Other = c.Trim.Color };
                    g.Sheets.Add(Hangs(-far, far, s => tall * (0.86f + 0.14f * MathF.Sqrt(MathF.Abs(MathF.Sin(s * MathF.PI * many)))), 0.08f + 0.08f * wide, 0.06f, 0.018f, 24, lift: i * 0.022f, of: one));
                }
                break;
        }
        all.Add(g);
    }

    /// <summary>Wound around the neck, with one end or two down the back.</summary>
    private static void Scarf(List<Tailor.Garment> all, in Find f, Measures at)
    {
        var c = new Colors(f);
        float wide = f.Width / 255f, lengthy = f.Length / 255f;
        var knit = c.Main with { Pattern = f.Grip % 2 == 0 ? Knit : 0 };
        var g = new Tailor.Garment { Main = knit, Thick = 0.02f + 0.008f * wide, Loose = _ => 0.008f };
        float Far(Vector3 p) => new Vector2(p.X - at.Neck.X, (p.Z - at.Neck.Z) * 0.9f).Length();
        g.Edges.Add(new(p => at.Neck.Y + 0.022f - 0.2f * (p.Z - at.Neck.Z) - p.Y, 0.02f, 0.02f, knit, 0.012f));
        g.Edges.Add(new(p => MathF.Min(0.125f - Far(p), p.Y - at.Arm + 0.06f), 0.02f, 0.03f, knit, 0.012f));
        for (int i = 0; i <= f.Guard % 2; i++)
            g.Sheets.Add(new(-0.02f - 0.075f * i, 0.07f - 0.075f * i, _ => 0.3f + 0.35f * lengthy - 0.09f * i, 0.012f, 0.05f + 0.02f * i, 0.008f, knit, 0.04f, c.Trim, 0.01f, 0.012f + 0.008f * i, 5));
        all.Add(g);
    }

    // --- Feet ------------------------------------------------------------------------------------

    private static void Feet(List<Tailor.Garment> all, in Find f, Measures at)
    {
        var c = new Colors(f);
        if (f.Form == BladeForm.Sandals)
        {
            var sole = new Tailor.Garment { Main = c.Dark, Thick = 0.009f };
            sole.Edges.Add(new(p => 0.022f - p.Y, 0.01f));
            all.Add(sole);
            // Straps over the toes and the instep, and one around the ankle
            void Strapped(Func<Vector3, float> of, float where, float half, float top)
            {
                var strap = new Tailor.Garment { Main = c.Main, Thick = 0.007f };
                foreach (var cut in Strip(of, where, half))
                    strap.Edges.Add(new(cut, 0.01f));
                strap.Edges.Add(new(p => top - p.Y, 0.01f));
                all.Add(strap);
            }
            Strapped(p => p.Z, at.Foot + 0.105f, 0.017f, at.Ankle);
            Strapped(p => p.Z + p.Y * 0.3f, at.Foot + 0.06f, 0.013f, at.Ankle);
            Strapped(p => p.Y, at.Ankle + 0.015f, 0.012f, at.Ankle + 0.1f);
            if (f.Length > 150)
                Strapped(p => p.Y, at.Ankle + 0.075f, 0.011f, at.Ankle + 0.2f);
            return;
        }
        var parts = new Parts(f);
        float wide = f.Width / 255f, lengthy = f.Length / 255f;
        var form = f.Form;
        float high = form switch
        {
            BladeForm.Shoes => at.Ankle - 0.005f, BladeForm.CurledShoes => at.Ankle, BladeForm.AnkleBoots => at.Ankle + 0.07f + 0.05f * lengthy, BladeForm.TallBoots => at.Knee - 0.11f + 0.05f * lengthy,
            BladeForm.FootWraps => at.Ankle + 0.09f, BladeForm.Sabatons => at.Knee - 0.07f, BladeForm.FurBoots => at.Ankle + 0.14f + 0.08f * lengthy, _ => at.Ankle + 0.13f + 0.09f * lengthy,
        };
        var g = new Tailor.Garment
        {
            Main = form == BladeForm.FootWraps ? c.Main with { Other = c.Main.Color * 0.5f, Pattern = Wound } : c.Main, Thick = f.Hard ? 0.011f : 0.009f,
            Loose = p => 0.012f * wide * Step(at.Ankle + 0.03f, high, p.Y),
        };
        float cuff = form is BladeForm.TallBoots ? 0.05f : form == BladeForm.AnkleBoots ? 0.026f : form is BladeForm.FootWraps ? 0f : 0.012f;
        bool warm = form == BladeForm.FurBoots || !f.Hard && parts.Waist == 1 && form is BladeForm.AnkleBoots or BladeForm.TallBoots;
        g.Edges.Add(warm ? new(p => high - p.Y, 0.03f, form == BladeForm.FurBoots ? 0.07f : 0.04f, c.Fur, 0.018f) : new(p => high - p.Y, 0.03f, cuff, c.Trim, form == BladeForm.TallBoots ? 0.008f : 0.004f));
        if (form == BladeForm.FurBoots || form == BladeForm.TallBoots && parts.Waist == 2)
            // Straps around the shin
            for (int i = 0; i < 2; i++)
                g.Patches.Add(new([.. Strip(p => p.Y, at.Ankle + 0.02f + 0.055f * i, 0.009f)], _ => 0.006f, c.Dark));
        if (form == BladeForm.TallBoots && parts.Waist == 3)
            // A guard for the shin
            g.Patches.Add(new([p => p.Y - at.Ankle - 0.05f, p => high - 0.06f - p.Y, at.Before], _ => 0.009f, c.Dark));
        // The sole, and a heel
        if (form != BladeForm.FootWraps)
            g.Patches.Add(new([p => 0.019f - p.Y], _ => 0.006f, c.Dark));
        foreach (float side in new[] { -1f, 1f })
        {
            var toe = new Vector3(side * (at.Leg + 0.02f), 0.035f, 2f);
            if (form == BladeForm.CurledShoes)
                g.Pins.Add(new(toe, Vector3.Forward, Horn(0.034f, 0.075f, 0.075f + 0.03f * lengthy), c.Main));
            if (form == BladeForm.ClawBoots)
                for (int i = -1; i <= 1; i++)
                    g.Pins.Add(new(toe + new Vector3(i * 0.027f, 0f, 0f), Vector3.Forward, Horn(0.012f, 0.045f, -0.014f), c.Trim));
            // Laces, or a buckle
            if (form is BladeForm.AnkleBoots or BladeForm.TallBoots)
                for (int i = 0; i < 4; i++)
                    g.Pins.Add(new(new Vector3(side * at.Leg, at.Ankle + 0.012f + i * 0.022f, 2f), Vector3.Forward, Box(0.036f, 0.006f, 0.004f, i % 2 == 0 ? 0.35f : -0.35f), c.Trim));
            else if (form == BladeForm.Shoes)
                g.Pins.Add(new(new Vector3(side * (at.Leg + 0.015f), 0.3f, at.Foot + 0.105f), Vector3.Down, Box(0.03f, 0.024f, 0.007f), c.Metal));
        }
        if (f.Hard)
        {
            g.Patches.Add(new([p => p.Z - at.Foot - 0.075f, p => p.Y - 0.015f], _ => 0.007f, c.Trim));
            g.Patches.Add(new([p => p.Y - at.Ankle - 0.02f, p => p.Z - at.Foot - 0.01f], _ => 0.008f, c.Main));
            if (form == BladeForm.Sabatons)
                // The ankle bends between two plates.
                g.Patches.Add(new([.. Strip(p => p.Y, at.Ankle + 0.005f, 0.018f)], _ => 0.012f, c.Dark));
        }
        all.Add(g);
    }

    // --- Hands -----------------------------------------------------------------------------------

    private static Tailor.Garment Hands(in Find f, Measures at)
    {
        var c = new Colors(f);
        float lengthy = f.Length / 255f, wide = f.Width / 255f;
        var form = f.Form;
        float from = form switch { BladeForm.ShortGloves or BladeForm.Fingerless => at.Wrist - 0.02f - 0.03f * lengthy, BladeForm.LongGloves => at.Elbow + 0.07f - 0.04f * lengthy, BladeForm.PlateArms => at.Elbow - 0.075f, BladeForm.Mittens => at.Wrist - 0.035f - 0.03f * lengthy, BladeForm.Gauntlets or BladeForm.ShellGauntlets => at.Wrist - 0.06f - 0.04f * lengthy, _ => at.Elbow + 0.05f };
        float to = form switch { BladeForm.Fingerless => at.Wrist + 0.085f, BladeForm.ArmWraps => at.Wrist + 0.055f, BladeForm.Bracers => at.Wrist - 0.02f, _ => 9f };
        var g = new Tailor.Garment
        {
            Main = form == BladeForm.ArmWraps ? c.Main with { Other = c.Main.Color * 0.5f, Pattern = Wound } : form is BladeForm.Gauntlets or BladeForm.ShellGauntlets or BladeForm.PlateArms ? c.Dark : form == BladeForm.Mittens ? c.Main with { Pattern = f.Stuff is Stuff.Leather or Stuff.Fur or Stuff.StormHide ? 0 : Knit } : c.Main, Thick = form is BladeForm.Bracers or BladeForm.Mittens ? 0.01f : 0.0035f,
            Loose = p => at.Out(p) < at.Wrist ? 0.004f : form == BladeForm.Mittens ? 0.008f * Step(at.Wrist, at.Wrist + 0.05f, at.Out(p)) : 0f,
        };
        bool warm = form == BladeForm.Mittens || form is BladeForm.ShortGloves or BladeForm.LongGloves && new Parts(f).Waist == 1;
        bool flares = form is BladeForm.Gauntlets or BladeForm.ShellGauntlets;
        Tailor.Flap? cuff = flares ? new(p => at.Around(p) is var (away, way) ? (-way, away.Normalized()) : default, turn => 0.055f, 0.026f + 0.012f * wide, 0f, c.Main) : null;
        g.Edges.Add(new(p => at.OnArm(p) ? at.Out(p) - from : -1f, 0.02f, form is BladeForm.ArmWraps ? 0f : warm ? 0.035f : form == BladeForm.LongGloves ? 0.03f : 0.014f, warm ? c.Fur : c.Trim, warm ? 0.014f : 0.0025f, cuff));
        if (to < 5f)
            g.Edges.Add(new(p => to - at.Out(p), 0.012f, form == BladeForm.Fingerless ? 0.007f : form == BladeForm.Bracers ? 0.014f : 0f, c.Trim, 0.0015f));
        // The backs of hands at rest look up.
        if (form == BladeForm.PlateArms)
        {
            g.Patches.Add(new([p => at.Out(p) - at.Elbow - 0.045f, p => at.Wrist - 0.008f - at.Out(p)], p => 0.007f + 0.006f * Step(at.Wrist - 0.03f, at.Elbow + 0.05f, at.Out(p)), c.Main));
            g.Patches.Add(new([.. Strip(at.Out, at.Elbow, 0.04f)], p => 0.009f + 0.014f * Bump(at.Out(p), at.Elbow, 0.027f), c.Trim));
        }
        if (flares || form == BladeForm.PlateArms)
        {
            g.Patches.Add(new([p => at.Over(p) + 0.004f, p => at.Out(p) - at.Wrist - 0.012f, p => at.Wrist + 0.075f - at.Out(p)], _ => 0.006f, c.Main with { Cloth = form == BladeForm.ShellGauntlets ? Scales : Brushed }));
            g.Patches.Add(new([p => at.Over(p) + 0.002f, p => at.Out(p) - at.Wrist - 0.078f, p => at.Wrist + 0.105f - at.Out(p)], _ => 0.007f, c.Trim));
        }
        if (form == BladeForm.Bracers)
            for (int i = 0; i < 2; i++)
            {
                float x = at.Elbow + 0.09f + i * 0.06f;
                g.Patches.Add(new([.. Strip(at.Out, x, 0.008f)], _ => 0.003f, c.Dark));
            }
        return g;
    }
}
