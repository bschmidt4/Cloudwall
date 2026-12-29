using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.People;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>Makes a guise of someone in photos: their shapes by <see cref="FaceFit"/>, and here their colors, their hair and their beard.</summary>
public static class FaceLook
{
    private static readonly int[] LeftEye = [33, 7, 163, 144, 145, 153, 154, 155, 133, 173, 157, 158, 159, 160, 161, 246], RightEye = [263, 249, 390, 373, 374, 380, 381, 382, 362, 398, 384, 385, 386, 387, 388, 466];
    /// <summary>Where nothing but skin is: the forehead, the cheeks and the nose</summary>
    private static readonly int[] Skin = [151, 9, 108, 337, 69, 299, 50, 280, 101, 330, 205, 425, 195, 5];
    private static readonly int[] Lips = [37, 267, 39, 269, 84, 314, 17, 91, 321, 181, 405];

    /// <param name="start">Whatever photos don't tell stays as it is there.</param>
    /// <param name="off">How far the shapes are off in the end, as a share of the face.</param>
    /// <param name="says">Gets told what was measured.</param>
    public static Guise Of(Guise start, IReadOnlyList<Seen> photos, IReadOnlyList<Side> sides, out float off, Action<string>? says = null)
    {
        var guise = FaceFit.Fit(start, photos, sides, out off);
        var front = photos.MinBy(p => MathF.Abs(p.Aside))!;
        var light = Light(front, out float bright);
        // The brighter half, as shadows say more about the lamp than about the skin
        var skins = Skin.Select(p => Middle(front, front[p], 0.02f)).OrderByDescending(Bright).ToArray();
        var seen = skins[2..8].Aggregate((a, b) => a + b) / 6f;
        var skin = seen / light;
        // The white of small eyes hardly tells what light there is. But nobody has violet or green skin, so whatever is odd about it comes from a screen or a lamp, and falls on everything else as well.
        var likely = Likely(skin, out float odd);
        light *= skin / likely.Max(Vector3.One * 1e-3f);
        // Where the light is odd, how bright a photo is says little either, and the white of the eyes says more.
        float more = MathF.Max(1f, Mathf.Lerp(1f, bright, 0.35f) / Mathf.Lerp(1f, bright, 0.35f + 0.5f * odd));
        (skin, light) = (likely * more, light / more);
        guise = Tone(guise, skin * Sun);
        says?.Invoke($"[selfie]   light {light}, skin {skin} is {guise.Skin} and {guise.Warmth}");

        // The eyes. The upper part of the iris is in the shadow of the lid.
        if (Iris(front) is { } eye)
            guise = guise.WithRightEyeColor(guise.EyeColor).WithEyeColor(Number(Vivid(eye / light * 1.15f, 1.3f)));
        var lip = Lips.Select(p => Middle(front, front[p], 0.008f)).OrderBy(Bright).ElementAt(Lips.Length / 2) / light;
        guise = guise.WithLipColor(Number(lip)).With(Mark.LipColor, 0.5f);

        var (brow, thick) = Brow(front, seen);
        guise = guise.With(Shape.BrowThickness, thick);
        says?.Invoke($"[selfie]   odd light {odd:0.00}, eyes tell {bright:0.00} bright, brows {thick:0.00} thick of {brow}");
        guise = Hair(guise, front, light, brow, seen, says);
        return Beard(guise, front, light, seen, says);
    }

    // --- Colors --------------------------------------------------------------------------------

    /// <summary>How bright light is, as eyes see it.</summary>
    private static float Bright(Vector3 c) => c.X * 0.2126f + c.Y * 0.7152f + c.Z * 0.0722f;

    private static Vector3 Linear(Vector3 c) => new(Even(c.X), Even(c.Y), Even(c.Z));
    private static float Even(float v) => Mathf.Pow(Math.Clamp(v / 255f, 0f, 1f), 2.2f);

    /// <summary>The color of a surface as guises keep it.</summary>
    private static uint Number(Vector3 linear)
    {
        static uint One(float v) => (uint)MathF.Round(255f * MathF.Pow(Math.Clamp(v, 0f, 1f), 1f / 2.2f));
        return One(linear.X) << 16 | One(linear.Y) << 8 | One(linear.Z);
    }

    private static Vector3 Vivid(Vector3 c, float much)
    {
        float gray = Bright(c);
        return (new Vector3(gray, gray, gray) + (c - new Vector3(gray, gray, gray)) * much).Max(Vector3.Zero);
    }

    /// <summary>The color around a place of a photo, without single points that are off.</summary>
    /// <param name="share">How far around, as a share of the face.</param>
    private static Vector3 Middle(Seen photo, Vector2 at, float share)
    {
        float r = MathF.Max(1f, photo.Large * share);
        var all = new List<Vector3>();
        for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
                all.Add(Linear(photo.Photo.At(at + new Vector2(x, y) * r / 2f)));
        return Median(all);
    }

    private static Vector3 Median(List<Vector3> all) => all.Count == 0 ? Vector3.Zero : new(all.Select(c => c.X).Order().ElementAt(all.Count / 2), all.Select(c => c.Y).Order().ElementAt(all.Count / 2), all.Select(c => c.Z).Order().ElementAt(all.Count / 2));

    private static bool Inside(Vector2[] shape, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
            if (shape[i].Y > p.Y != shape[j].Y > p.Y && p.X < (shape[j].X - shape[i].X) * (p.Y - shape[i].Y) / (shape[j].Y - shape[i].Y) + shape[i].X)
                inside = !inside;
        return inside;
    }

    private static IEnumerable<(Vector2 At, Vector2 FromIris, float Iris, Vector3 Color)> InEyes(Seen photo)
    {
        foreach (var (eye, iris) in new[] { (LeftEye, 468), (RightEye, 473) })
        {
            Vector2[] shape = [.. eye.Select(p => photo[p])];
            float radius = Enumerable.Range(1, 4).Average(i => (photo[iris + i] - photo[iris]).Length());
            Vector2 least = shape.Aggregate((a, b) => a.Min(b)), most = shape.Aggregate((a, b) => a.Max(b));
            float step = MathF.Max(0.5f, (most.X - least.X) / 60f);
            for (float y = least.Y; y <= most.Y; y += step)
                for (float x = least.X; x <= most.X; x += step)
                    if (Inside(shape, new Vector2(x, y)))
                        yield return (new Vector2(x, y), new Vector2(x, y) - photo[iris], radius, Linear(photo.Photo.At(new Vector2(x, y))));
        }
    }

    /// <summary>What light falls on the face. The white of the eyes is about the same for everyone, so it tells yellow lamps from yellow skin, and dark rooms from dark skin.</summary>
    private static Vector3 Light(Seen photo, out float bright)
    {
        Vector3[] white = [.. InEyes(photo).Where(e => e.FromIris.Length() > e.Iris * 1.12f).Select(e => e.Color).OrderByDescending(Bright)];
        // Usual light, in which most skin comes out about right
        var usual = Vector3.One;
        bright = 1f;
        if (white.Length < 12)
            return usual;
        var eye = Median([.. white.Skip(white.Length / 12).Take(Math.Max(3, white.Length / 4))]);
        // It lies in the shadow of the lids, and is a little rosy.
        var told = eye / new Vector3(0.46f, 0.35f, 0.31f);
        bright = Math.Clamp(Bright(told), 0.5f, 1.8f);
        told /= MathF.Max(1e-3f, Bright(told));
        // Tears and small photos make it unsure, so it only counts in part.
        told = told.Clamp(Vector3.One * 0.7f, Vector3.One * 1.4f).Lerp(Vector3.One, 0.6f);
        return told * Mathf.Lerp(usual.X, bright, 0.35f);
    }

    private static Vector3? Iris(Seen photo)
    {
        Vector3[] all = [.. InEyes(photo).Where(e => e.FromIris.Length() is var far && far > e.Iris * 0.45f && far < e.Iris * 0.88f && e.FromIris.Y > -e.Iris * 0.35f).Select(e => e.Color).OrderBy(Bright)];
        // Neither lashes nor the reflections of lamps
        return all.Length < 12 ? null : Median([.. all.Skip(all.Length / 5).Take(all.Length / 2)]);
    }

    /// <summary>The brighter sun of the game, compared with what most photos are taken in: the same skin has to be darker there to look the same.</summary>
    private static readonly Vector3 Sun = new(0.70f, 0.70f, 0.62f);

    private static Vector3 Compare(Vector3 c) => new(MathF.Log(MathF.Max(0.01f, Bright(c))), MathF.Log(MathF.Max(0.01f, c.X) / MathF.Max(0.01f, c.Y)) * 1.2f, MathF.Log(MathF.Max(0.01f, c.Y) / MathF.Max(0.01f, c.Z)) * 0.8f);

    /// <summary>The same skin without the color of a lamp or a screen. Skin that people really have stays as it is.</summary>
    /// <param name="odd">How much was wrong with it, from 0 to 1.</param>
    private static Vector3 Likely(Vector3 skin, out float odd)
    {
        // As far as it is from any skin there is, and what is usual for one as bright as this
        float off = float.MaxValue, far = float.MaxValue;
        var usual = skin;
        var want = Compare(skin);
        for (int tone = 0; tone <= 100; tone += 4)
            for (int warm = 10; warm <= 90; warm += 20)
            {
                var c = Likeness.SkinColor(tone, warm);
                var its = Linear(new Vector3(c.R, c.G, c.B) * 255f) / Sun;
                var apart = Compare(its) - want;
                off = MathF.Min(off, new Vector2(apart.Y, apart.Z).Length());
                if (warm == 50 && MathF.Abs(apart.X) < far)
                    (usual, far) = (its * (Bright(skin) / Bright(its)), MathF.Abs(apart.X));
            }
        odd = Math.Clamp((off - 0.06f) / 0.2f, 0f, 1f);
        return skin.Lerp(usual, odd);
    }

    /// <summary>The skin of the game that comes closest.</summary>
    private static Guise Tone(Guise guise, Vector3 skin)
    {
        var want = Compare(skin);
        var (best, far) = ((0, 50), float.MaxValue);
        for (int tone = 0; tone <= 100; tone += 2)
            for (int warm = 0; warm <= 100; warm += 5)
            {
                var c = Likeness.SkinColor(tone, warm);
                float off = (Compare(Linear(new Vector3(c.R, c.G, c.B) * 255f)) - want).Length() + MathF.Abs(warm - 50) * 0.001f;
                if (off < far)
                    (best, far) = ((tone, warm), off);
            }
        return guise.WithSkin(best.Item1, best.Item2);
    }

    // --- Brows ---------------------------------------------------------------------------------

    /// <summary>The color of the brows, and how thick they are.</summary>
    private static (Vector3 Color, float Thick) Brow(Seen photo, Vector3 skin)
    {
        var up = (photo[10] - photo[152]).Normalized();
        float eyes = (photo[468] - photo[473]).Length();
        var high = new List<float>();
        var dark = new List<Vector3>();
        // Straight through the thick part of each
        foreach (var (above, below) in new[] { (105, 52), (66, 65), (334, 282), (296, 295), (63, 53), (293, 283) })
        {
            var middle = (photo[above] + photo[below]) / 2f;
            Vector3[] line = [.. Enumerable.Range(-20, 41).Select(i => Linear(photo.Photo.At(middle + up * (i / 20f * eyes * 0.16f))))];
            float least = line.Min(Bright), edge = Mathf.Lerp(least, MathF.Min(Bright(skin), line.Max(Bright)), 0.7f);
            high.Add(line.Count(c => Bright(c) < edge) / 20f * 0.16f);
            // Only the darkest of it, as skin shows through and blurs into the rest of a small one.
            dark.AddRange(line.Where(c => Bright(c) <= Mathf.Lerp(least, edge, 0.15f)));
        }
        return (Median(dark), Math.Clamp((high.Order().Skip(2).Take(3).Average() / 0.115f - 1f) / 0.65f, -0.8f, 0.9f));
    }

    // --- Hair ----------------------------------------------------------------------------------

    private static Guise Hair(Guise guise, Seen photo, Vector3 light, Vector3 brow, Vector3 skin, Action<string>? says)
    {
        // Everything is reckoned from the middle between the eyes, as shares of the face from its top to the chin.
        var middle = (photo[468] + photo[473]) / 2f;
        var up = (photo[10] - photo[152]).Normalized();
        var across = new Vector2(-up.Y, up.X);
        float high = (photo[10] - photo[152]).Length(), chin = (middle - photo[152]).Dot(up) / high, top = (photo[10] - middle).Dot(up) / high, wide = (photo[454] - photo[234]).Length() / high / 2f;
        const float step = 0.02f;
        var colors = new List<Vector3>();
        float all = 0f, above = 0f, widest = 0f, fringe = 0f, forehead = 0f;
        // How far down it goes on each side, as long as there is a good deal of it
        float[] low = [0f, 0f];
        for (float y = 1.4f; y > -1.6f; y -= step)
        {
            float left = 0f, right = 0f, far = 0f;
            for (float x = -1.5f; x < 1.5f; x += step)
            {
                var at = middle + (across * x + up * y) * high;
                bool hair = photo.At(at) == Eyes.Kind.Hair, face = MathF.Abs(x) < wide * 0.9f && y < top * 0.9f && y > -chin;
                if (face && y > top * 0.35f)
                    (fringe, forehead) = (fringe + (hair ? 1f : 0f), forehead + 1f);
                // What grows on the face below the brows is a beard.
                if (!hair || MathF.Abs(x) < wide * 0.85f && y < 0.1f)
                    continue;
                all += step * step;
                if (y > -0.4f)
                {
                    colors.Add(Linear(photo.Photo.At(at)));
                    far = MathF.Max(far, MathF.Abs(x));
                }
                if (x < 0f)
                    left += step;
                else
                    right += step;
            }
            if (y > 0f)
                widest = MathF.Max(widest, far / wide);
            if (left + right > 0.12f && above == 0f)
                // The skull itself goes on above the face.
                above = y - top - 0.27f;
            if (left > 0.06f)
                low[0] = y;
            if (right > 0.06f)
                low[1] = y;
        }
        float down = -(low[0] + low[1]) / 2f;
        fringe /= MathF.Max(1f, forehead);
        // Shiny places don't show the color.
        var color = Median([.. colors.OrderBy(Bright).Skip(colors.Count / 3).Take(colors.Count / 2)]);
        bool bald = all < 0.16f;
        // Short hair makes the skull darker than the face. A bald one is as bright, and only its upper edge is taken for hair now and then, but nothing at the temples.
        Vector2[] crown = [.. Enumerable.Range(-3, 7).SelectMany(i => new[] { 0.06f, 0.11f, 0.16f }.Select(h => middle + (across * (i * wide * 0.15f) + up * (top + h)) * high))];
        float skull = 1f - Bright(Median([.. crown.Select(at => Linear(photo.Photo.At(at)))])) / Bright(skin), covered = crown.Count(at => photo.At(at) == Eyes.Kind.Hair) / (float)crown.Length;
        if (bald)
            // Skin shows through brows, so the hair itself is darker.
            color = brow * 0.5f;
        float curly = bald ? 0f : Curly(photo, middle, across, up, high, wide, top);
        var style = bald ? all < 0.04f || skull < 0.3f && covered < 0.3f && down < -0.4f ? HairStyle.Bald : HairStyle.Shaved
            : down > chin * 2.1f ? curly > 0.5f ? HairStyle.LongCurls : HairStyle.Long
            : down > chin * 1.35f ? curly > 0.6f ? HairStyle.Ringlets : curly > 0.45f ? HairStyle.Waves : HairStyle.Shoulder
            : down > chin * 0.8f ? curly > 0.5f ? HairStyle.Curls : HairStyle.Bob
            : curly > 0.5f ? down < 0.3f * chin && (curly > 0.6f || widest < 1.4f) ? HairStyle.Afro : HairStyle.Curls
            : fringe > 0.45f ? HairStyle.Bowl
            : above > 0.2f ? HairStyle.Quiff
            : above > 0.12f ? fringe < 0.12f ? HairStyle.SweptBack : HairStyle.Messy
            : HairStyle.Crop;
        says?.Invoke($"[selfie]   hair {all:0.00} of the face, {above:0.00} high, {widest:0.00} wide, {down / chin:0.00} down, {fringe:0.00} over the forehead, {curly:0.00} curly, skull {skull:0.00} darker and {covered:0.00} covered: {style}");
        uint its = Number(color / light);
        // Long hair can hang over the forehead as well.
        bool covers = fringe > 0.45f && down > chin * 0.8f && !bald;
        return guise.With(style).With(covers ? FringeStyle.Straight : FringeStyle.None).WithTipColor(guise.HairColor).WithHairColor(its).WithBeardColor(its).With(Shape.HairWaves, Math.Clamp((curly - 0.3f) * 2.5f, 0f, 1f)).With(Shape.HairVolume, bald ? 0f : style == HairStyle.Afro ? Math.Clamp((widest - 1.7f) * 2f, -1f, 1f) : Math.Clamp((widest - 1.45f) * 1.2f, -0.6f, 0.8f)).With(Shape.HairLength, style == HairStyle.Crop ? Math.Clamp(above * 8f - 0.9f, -0.8f, 0.3f) : 0f);
    }

    /// <summary>How much hair goes every way at once, from 0 to 1. Straight hair goes the same way as what is beside it.</summary>
    private static float Curly(Seen photo, Vector2 middle, Vector2 across, Vector2 up, float high, float wide, float top)
    {
        float sum = 0f, weight = 0f;
        const float step = 0.012f;
        float Shade(Vector2 at) => MathF.Sqrt(Bright(Linear(photo.Photo.At(at))));
        for (float y = 0f; y < top + 0.5f; y += 0.08f)
            for (float x = -wide * 1.8f; x < wide * 1.8f; x += 0.08f)
            {
                float xx = 0f, yy = 0f, xy = 0f;
                int there = 0;
                for (int j = -3; j <= 3; j++)
                    for (int i = -3; i <= 3; i++)
                    {
                        var at = middle + (across * (x + i * step) + up * (y + j * step)) * high;
                        if (photo.At(at) != Eyes.Kind.Hair)
                            continue;
                        there++;
                        float dx = Shade(at + across * step * high * 0.5f) - Shade(at - across * step * high * 0.5f), dy = Shade(at + up * step * high * 0.5f) - Shade(at - up * step * high * 0.5f);
                        (xx, yy, xy) = (xx + dx * dx, yy + dy * dy, xy + dx * dy);
                    }
                if (there < 45 || xx + yy < 1e-6f)
                    continue;
                float even = MathF.Sqrt((xx - yy) * (xx - yy) + 4f * xy * xy) / (xx + yy);
                (sum, weight) = (sum + (1f - even), weight + 1f);
            }
        return weight < 4f ? 0f : sum / weight;
    }

    // --- Beards --------------------------------------------------------------------------------

    private static Guise Beard(Guise guise, Seen photo, Vector3 light, Vector3 skin, Action<string>? says)
    {
        float Dark(params (int A, int B, float Share)[] places)
        {
            // How much darker than the skin it is, where 0 is not at all
            float[] all = [.. places.Select(p => photo[p.A].Lerp(photo[p.B], p.Share)).Select(at => MathF.Max(photo.At(at) == Eyes.Kind.Hair ? 0.5f : 0f, 1f - Bright(Middle(photo, at, 0.016f)) / Bright(skin))).Order()];
            return MathF.Max(0f, all[all.Length / 2]);
        }
        float lip = Dark((2, 0, 0.5f), (97, 37, 0.5f), (326, 267, 0.5f), (98, 39, 0.6f), (327, 269, 0.6f));
        float chin = Dark((17, 152, 0.45f), (17, 152, 0.7f), (84, 148, 0.6f), (314, 377, 0.6f));
        float jaw = Dark((136, 61, 0.45f), (365, 291, 0.45f), (172, 61, 0.45f), (397, 291, 0.45f), (150, 61, 0.45f), (379, 291, 0.45f));
        // Dark skin and light from above make a chin darker without any beard.
        const float beard = 0.52f;
        var style = (lip > beard, chin > beard, jaw > beard) switch
        {
            (true, true, true) => BeardStyle.Short, (true, true, false) => BeardStyle.VanDyke, // The nose throws a shadow there, so it only is one if there is nothing on the jaw.
            (true, false, false) => lip > 0.7f && jaw < 0.25f ? BeardStyle.Moustache : BeardStyle.None, (false, true, false) => BeardStyle.Goatee, // The jaw of someone lit from above is dark as well, the more so the darker their skin is.
            (false, true, true) => chin > 0.65f ? BeardStyle.ChinStrap : BeardStyle.None,
            _ => BeardStyle.None,
        };
        var up = (photo[10] - photo[152]).Normalized();
        float high = (photo[10] - photo[152]).Length(), below = 0f;
        while (style == BeardStyle.Short && below < 0.6f && photo.At(photo[152] - up * high * (below + 0.02f)) == Eyes.Kind.Hair)
            below += 0.02f;
        if (below > 0.05f)
            style = below > 0.2f ? BeardStyle.Long : BeardStyle.Full;
        // Shaved faces have shadows of up to 0.35 there, and short stubble 0.4 to 0.5. A chin often has bare spots.
        float stubble = style != BeardStyle.None ? 0.6f : Math.Clamp((MathF.Min(lip, jaw) - 0.33f) * 7f, 0f, 0.95f);
        says?.Invoke($"[selfie]   darker above the lip {lip:0.00}, on the chin {chin:0.00}, on the jaw {jaw:0.00}: {style}, stubble {stubble:0.00}");
        if (style != BeardStyle.None)
        {
            var color = Median([.. new[] { photo[17].Lerp(photo[152], 0.5f), photo[17].Lerp(photo[152], 0.7f), photo[2].Lerp(photo[0], 0.5f) }.Select(at => Middle(photo, at, 0.02f))]);
            guise = guise.WithBeardColor(Number(color / light * 0.85f));
        }
        return guise.With(style).With(Mark.Stubble, stubble).With(Shape.BeardLength, 0f);
    }
}
