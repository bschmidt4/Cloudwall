using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Which region is where, as one small picture of the whole land, from which ground, grass, rock, leaves and water all take their looks.
/// So they always agree, and regions run into each other. See land.gdshaderinc.
/// </summary>
public static class LandColors
{
    /// <param name="Grass">Leaves lean toward it, and blades of grass have it.</param>
    /// <param name="Marks">How much there is of nothing, lava, mud, and snow higher up.</param>
    private readonly record struct Paint(Color Grass, Color Rock, Color Marks);

    private const int Layers = 5, Step = 16;

    /// <summary>What blades of grass are like in a region: how thickly they grow, how many meters tall, and what share of them is straw.</summary>
    public readonly record struct Blades(float Grows, float Tall, float Dry)
    {
        public static Blades operator +(Blades a, Blades b) => new(a.Grows + b.Grows, a.Tall + b.Tall, a.Dry + b.Dry);
        public static Blades operator *(Blades a, float by) => new(a.Grows * by, a.Tall * by, a.Dry * by);
    }

    private static Blades BladesOf(Biome biome) => biome switch
    {
        Biome.Meadow => new(1f, 0.42f, 0.06f),
        Biome.Highlands => new(0.85f, 0.36f, 0.30f),
        Biome.Forest => new(0.6f, 0.34f, 0.08f),
        Biome.Jungle => new(0.8f, 0.50f, 0.03f),
        Biome.Swamp => new(0.6f, 0.55f, 0.25f),
        Biome.Mountains => new(0.6f, 0.26f, 0.20f),
        Biome.Canyon => new(0.10f, 0.32f, 0.85f),
        _ => default,
    };

    private static readonly Paint
        Meadow = new(new(0.085f, 0.165f, 0.029f), new(0.215f, 0.190f, 0.165f), new(0f, 0f, 0f, 0f)),
        Forest = new(new(0.060f, 0.125f, 0.030f), new(0.180f, 0.175f, 0.150f), new(0f, 0f, 0f, 0f)),
        Highlands = new(new(0.110f, 0.160f, 0.040f), new(0.230f, 0.205f, 0.170f), new(0f, 0f, 0f, 0f)),
        Mountains = new(new(0.080f, 0.150f, 0.050f), new(0.205f, 0.205f, 0.225f), new(0f, 0f, 0f, 1f)),
        Canyon = new(new(0.130f, 0.150f, 0.035f), new(0.430f, 0.185f, 0.090f), new(0f, 0f, 0f, 0f)),
        Swamp = new(new(0.075f, 0.115f, 0.026f), new(0.130f, 0.130f, 0.095f), new(0f, 0f, 1f, 0f)),
        Jungle = new(new(0.060f, 0.170f, 0.028f), new(0.165f, 0.165f, 0.125f), new(0f, 0f, 0.3f, 0f)),
        Volcanic = new(new(0.085f, 0.075f, 0.035f), new(0.075f, 0.064f, 0.062f), new(0f, 1f, 0f, 0f));

    private static Paint Of(Biome biome) => biome switch
    {
        Biome.Forest => Forest, Biome.Highlands => Highlands, Biome.Mountains => Mountains, Biome.Canyon => Canyon, Biome.Swamp => Swamp, Biome.Jungle => Jungle, Biome.Volcanic => Volcanic, _ => Meadow,
    };

    /// <summary>The region of each point of the picture, and what grows there, softened just as the picture is.</summary>
    private static (Color Tint, Blades Blades, float Snowy)[] _grass = [];
    private static int _across;

    /// <summary>The color and kind of the grass at a place, and how much snow lies there higher up. It agrees with land_uv and land_at in land.gdshaderinc.</summary>
    public static (Color Tint, Blades Blades, float Snowy) GrassAt(float x, float z)
    {
        float px = (x + (Rough(x * 0.021f, z * 0.021f) - 0.5f) * 34f) / Step + _across / 2, pz = (z + (Rough(x * 0.021f + 31.7f, z * 0.021f + 31.7f) - 0.5f) * 34f) / Step + _across / 2;
        px = Math.Clamp(px, 0f, _across - 1.001f);
        pz = Math.Clamp(pz, 0f, _across - 1.001f);
        int ix = (int)px, iz = (int)pz;
        float u = px - ix, v = pz - iz;
        var (a, b, c, d) = (_grass[iz * _across + ix], _grass[iz * _across + ix + 1], _grass[(iz + 1) * _across + ix], _grass[(iz + 1) * _across + ix + 1]);
        float wa = (1f - u) * (1f - v), wb = u * (1f - v), wc = (1f - u) * v, wd = u * v;
        return (a.Tint * wa + b.Tint * wb + c.Tint * wc + d.Tint * wd, a.Blades * wa + b.Blades * wb + c.Blades * wc + d.Blades * wd, a.Snowy * wa + b.Snowy * wb + c.Snowy * wc + d.Snowy * wd);
    }

    /// <summary>The same for something that is all of one region.</summary>
    public static (Color Tint, Blades Blades, float Snowy) GrassOf(Biome biome) => (Of(biome).Grass, BladesOf(biome), Of(biome).Marks.A);

    /// <summary>The same as vnoise in common.gdshaderinc.</summary>
    private static float Rough(float x, float z)
    {
        static float Part(float v) => v - MathF.Floor(v);
        static float Hash(float x, float z)
        {
            float a = Part(x * 0.1031f), b = Part(z * 0.1031f), c = a;
            float d = a * (b + 33.33f) + b * (c + 33.33f) + c * (a + 33.33f);
            return Part((a + d + b + d) * (c + d));
        }
        float ix = MathF.Floor(x), iz = MathF.Floor(z), u = x - ix, v = z - iz;
        (u, v) = (u * u * (3f - 2f * u), v * v * (3f - 2f * v));
        return Mathf.Lerp(Mathf.Lerp(Hash(ix, iz), Hash(ix + 1f, iz), u), Mathf.Lerp(Hash(ix, iz + 1f), Hash(ix + 1f, iz + 1f), u), v);
    }

    /// <summary>Paints everything in the colors of this land from now on.</summary>
    public static void Use(LandMap land)
    {
        int half = (int)(land.Radius * 1.12f / Step) + 4, across = half * 2 + 1;
        var kinds = new Biome[across * across];
        for (int z = 0; z < across; z++)
            for (int x = 0; x < across; x++)
            {
                float px = (x - half) * Step, pz = (z - half) * Step;
                var biome = land.RoughlyAt(px, pz).Biome;
                if (biome == Biome.Void && MathF.Sqrt(px * px + pz * pz) is > 1f and var r)
                {
                    // The cliffs look like the land above them.
                    float outX = px / r, outZ = pz / r, inside = land.EdgeRadius(outX, outZ) - 14f;
                    biome = land.RoughlyAt(outX * inside, outZ * inside).Biome;
                }
                kinds[z * across + x] = biome;
            }
        _across = across;
        _grass = new (Color, Blades, float)[across * across];
        for (int z = 0; z < across; z++)
            for (int x = 0; x < across; x++)
            {
                (Color tint, Blades blades, float snowy) = (default, default, 0f);
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var of = GrassOf(kinds[Math.Clamp(z + dz, 0, across - 1) * across + Math.Clamp(x + dx, 0, across - 1)]);
                        (tint, blades, snowy) = (tint + of.Tint, blades + of.Blades, snowy + of.Snowy);
                    }
                _grass[z * across + x] = (tint / 9f, blades * (1f / 9f), snowy / 9f);
            }
        var images = new Godot.Collections.Array<Image>();
        for (int layer = 0; layer < Layers; layer++)
        {
            var colors = new Color[Enum.GetValues<Biome>().Length];
            foreach (var biome in Enum.GetValues<Biome>())
            {
                var paint = Of(biome);
                // Regions four by four, in the order in which they are numbered. Beyond the land it is as in the meadow.
                int at = Math.Max(0, (int)biome - 1) - (layer - 3) * 4;
                colors[(int)biome] = layer switch { 0 => paint.Grass with { A = BladesOf(biome).Grows }, 1 => paint.Rock, 2 => paint.Marks, _ => new Color(at == 0 ? 1f : 0f, at == 1 ? 1f : 0f, at == 2 ? 1f : 0f, at == 3 ? 1f : 0f) };
            }
            var bytes = new byte[across * across * 8];
            for (int z = 0; z < across; z++)
                for (int x = 0; x < across; x++)
                {
                    // Softened, so that a region doesn't end at a line.
                    Color sum = default;
                    for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                            sum += colors[(int)kinds[Math.Clamp(z + dz, 0, across - 1) * across + Math.Clamp(x + dx, 0, across - 1)]];
                    sum /= 9f;
                    int at = (z * across + x) * 8;
                    BitConverter.TryWriteBytes(bytes.AsSpan(at), (Half)sum.R);
                    BitConverter.TryWriteBytes(bytes.AsSpan(at + 2), (Half)sum.G);
                    BitConverter.TryWriteBytes(bytes.AsSpan(at + 4), (Half)sum.B);
                    BitConverter.TryWriteBytes(bytes.AsSpan(at + 6), (Half)sum.A);
                }
            images.Add(Image.CreateFromData(across, across, false, Image.Format.Rgbah, bytes));
        }
        var picture = new Texture2DArray();
        picture.CreateFromImages(images);
        (Picture, Span) = (picture, (float)across * Step);
        RenderingServer.GlobalShaderParameterSet("land_look", picture);
        RenderingServer.GlobalShaderParameterSet("land_span", Span);
    }

    /// <summary>The picture, layer by layer as in land.gdshaderinc. The engine doesn't keep it.</summary>
    public static Texture2DArray? Picture { get; private set; }
    /// <summary>How many meters it is wide.</summary>
    public static float Span { get; private set; }
}
