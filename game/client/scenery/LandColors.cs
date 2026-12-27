using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// The colors of every region as one small picture of the whole land, from which ground, grass, rock, leaves and water all take theirs.
/// So they always agree, and regions run into each other. See land.gdshaderinc.
/// </summary>
public static class LandColors
{
    /// <param name="Grass">Its alpha is how much of it grows on rocks.</param>
    /// <param name="Patch">Flowers or dry grass here and there. Its alpha is how strongly they show.</param>
    /// <param name="Floor">What lies below the grass. Its alpha is how much of it the grass covers.</param>
    /// <param name="Marks">How much there is of layers in the rock, glowing cracks, mud, and snow higher up.</param>
    private readonly record struct Paint(Color Grass, Color Patch, Color Floor, Color Rock, Color Marks);

    private const int Layers = 5, Step = 16;

    private static readonly Paint
        Meadow = new(new(0.085f, 0.165f, 0.029f, 1f), new(0.230f, 0.235f, 0.060f, 0.35f), new(0.10f, 0.13f, 0.035f, 1f), new(0.215f, 0.175f, 0.140f), new(0f, 0f, 0f, 0f)),
        Forest = new(new(0.040f, 0.105f, 0.030f, 1f), new(0.110f, 0.150f, 0.035f, 0.30f), new(0.090f, 0.062f, 0.028f, 0.6f), new(0.165f, 0.155f, 0.130f), new(0f, 0f, 0f, 0f)),
        Highlands = new(new(0.150f, 0.155f, 0.042f, 0.7f), new(0.215f, 0.120f, 0.165f, 0.60f), new(0.170f, 0.140f, 0.060f, 0.85f), new(0.230f, 0.200f, 0.160f), new(0.3f, 0f, 0f, 0f)),
        Mountains = new(new(0.100f, 0.140f, 0.070f, 0.25f), new(0.200f, 0.205f, 0.170f, 0.35f), new(0.150f, 0.152f, 0.140f, 0.45f), new(0.205f, 0.205f, 0.225f), new(0.2f, 0f, 0f, 1f)),
        Canyon = new(new(0.300f, 0.230f, 0.080f, 0f), new(0.330f, 0.250f, 0.100f, 0.40f), new(0.430f, 0.205f, 0.092f, 0f), new(0.390f, 0.155f, 0.072f), new(1f, 0f, 0f, 0f)),
        Swamp = new(new(0.062f, 0.078f, 0.026f, 1f), new(0.140f, 0.105f, 0.045f, 0.50f), new(0.044f, 0.040f, 0.022f, 0.6f), new(0.115f, 0.115f, 0.090f), new(0f, 0f, 1f, 0f)),
        Jungle = new(new(0.026f, 0.130f, 0.024f, 1f), new(0.120f, 0.215f, 0.030f, 0.40f), new(0.075f, 0.066f, 0.030f, 0.85f), new(0.155f, 0.150f, 0.120f), new(0f, 0f, 0.3f, 0f)),
        Volcanic = new(new(0.110f, 0.075f, 0.045f, 0f), new(0.085f, 0.055f, 0.045f, 0.30f), new(0.044f, 0.040f, 0.041f, 0f), new(0.066f, 0.056f, 0.056f), new(0f, 1f, 0f, 0f));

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
                colors[(int)biome] = Of(biome) is var paint && layer switch { 0 => paint.Grass, 1 => paint.Patch, 2 => paint.Floor, 3 => paint.Rock, _ => paint.Marks } is var c ? c : default;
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
