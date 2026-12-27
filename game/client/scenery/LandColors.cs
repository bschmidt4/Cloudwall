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
    /// <param name="Grass">Leaves lean toward it.</param>
    /// <param name="Marks">How much there is of nothing, lava, mud, and snow higher up.</param>
    private readonly record struct Paint(Color Grass, Color Rock, Color Marks);

    private const int Layers = 5, Step = 16;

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
        var images = new Godot.Collections.Array<Image>();
        for (int layer = 0; layer < Layers; layer++)
        {
            var colors = new Color[Enum.GetValues<Biome>().Length];
            foreach (var biome in Enum.GetValues<Biome>())
            {
                var paint = Of(biome);
                // Regions four by four, in the order in which they are numbered. Beyond the land it is as in the meadow.
                int at = Math.Max(0, (int)biome - 1) - (layer - 3) * 4;
                colors[(int)biome] = layer switch { 0 => paint.Grass, 1 => paint.Rock, 2 => paint.Marks, _ => new Color(at == 0 ? 1f : 0f, at == 1 ? 1f : 0f, at == 2 ? 1f : 0f, at == 3 ? 1f : 0f) };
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
        _kept = picture;
        RenderingServer.GlobalShaderParameterSet("land_look", picture);
        RenderingServer.GlobalShaderParameterSet("land_span", (float)across * Step);
    }

    /// <summary>The engine doesn't keep it.</summary>
    private static Texture2DArray? _kept;
}
