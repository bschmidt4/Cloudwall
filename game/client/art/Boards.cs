using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Draws the wood that players build with: two meters of old wood, with its grain running up. How high it stands is in its alpha, for wood.gdshader.
/// Goes on at its other sides. Saves it as an asset with: -- --boards res://assets/textures or as a picture to look at with any other folder.
/// </summary>
public partial class Boards(string folder) : Node
{
    private const int Size = 1024;
    private const float Meters = 2f;

    public Boards() : this("") { }

    public override void _Ready()
    {
        var image = Draw();
        if (folder.StartsWith("res://"))
        {
            image.GenerateMipmaps();
            ResourceSaver.Save(ImageTexture.CreateFromImage(image), $"{folder}/plank.res", ResourceSaver.SaverFlags.Compress);
        }
        else
        {
            image.Convert(Image.Format.Rgb8);
            image.SavePng($"{folder}/plank.png");
        }
        GetTree().Quit();
    }

    /// <summary>Noise that goes on at the other side.</summary>
    private static float Noise(int seed, float x, float y, int wide, int tall)
    {
        static float Smooth(float t) => t * t * (3f - 2f * t);
        float At(int i, int j)
        {
            uint h = (uint)(((i % wide + wide) % wide) * 374761393 + ((j % tall + tall) % tall) * 668265263 + seed * 974634777);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xffff) / 65535f;
        }
        x *= wide;
        y *= tall;
        int a = Mathf.FloorToInt(x), b = Mathf.FloorToInt(y);
        float u = Smooth(x - a), v = Smooth(y - b);
        return Mathf.Lerp(Mathf.Lerp(At(a, b), At(a + 1, b), u), Mathf.Lerp(At(a, b + 1), At(a + 1, b + 1), u), v);
    }

    private static Image Draw()
    {
        var dice = new Dice(2207);
        var knots = new Vector3[5];
        for (int i = 0; i < knots.Length; i++)
            knots[i] = new Vector3(dice.Between(0f, Meters), dice.Between(0f, Meters), dice.Between(0.009f, 0.02f));
        var cracks = new Vector4[34];
        for (int i = 0; i < cracks.Length; i++)
            cracks[i] = new Vector4(dice.Between(0f, 1f), dice.Between(0f, 1f), dice.Between(0.03f, 0.17f), dice.Between(1f, 2.6f));
        var image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgba8);
        for (int py = 0; py < Size; py++)
            for (int px = 0; px < Size; px++)
            {
                float u = (px + 0.5f) / Size, v = (py + 0.5f) / Size;
                // The grain wanders, and bends around knots.
                float bend = 0f, knot = 0f, rim = 0f;
                foreach (var k in knots)
                {
                    float dx = Mathf.PosMod(u * Meters - k.X + Meters / 2f, Meters) - Meters / 2f, dy = (Mathf.PosMod(v * Meters - k.Y + Meters / 2f, Meters) - Meters / 2f) * 0.5f, far = MathF.Sqrt(dx * dx + dy * dy);
                    if (far > k.Z * 6f)
                        continue;
                    bend += dx / MathF.Max(far, 0.002f) * k.Z * MathF.Exp(-far * far / (k.Z * k.Z * 6f));
                    knot = MathF.Max(knot, 1f - Mathf.SmoothStep(k.Z * 0.6f, k.Z * 1.05f, far));
                    rim = MathF.Max(rim, 1f - Mathf.SmoothStep(0.001f, 0.004f, MathF.Abs(far - k.Z)));
                }
                float at = u + (Noise(1, u, v, 5, 2) - 0.5f) * 0.012f + (Noise(2, u, v, 20, 4) - 0.5f) * 0.003f - bend / Meters;
                float ring = Noise(3, at, v, 110, 1), fine = Noise(4, at, v, 330, 3), hair = Noise(5, at, v, 512, 9), weather = Noise(6, u, v, 9, 5), stain = Noise(10, at, v, 26, 3);
                // The sun splits it along the grain: narrow, and closed at both ends.
                float crack = 0f;
                foreach (var c in cracks)
                {
                    float along = Mathf.PosMod(v - c.Y + 0.5f, 1f) - 0.5f, open1 = 1f - MathF.Abs(along) / c.Z;
                    if (open1 <= 0f)
                        continue;
                    float away = MathF.Abs(Mathf.PosMod(at + (Noise(7, 0.5f, v, 1, 40) - 0.5f) * 0.0016f - c.X + 0.5f, 1f) - 0.5f) * Size, wide = c.W * MathF.Sqrt(open1);
                    crack = MathF.Max(crack, 1f - Mathf.SmoothStep(wide * 0.5f, wide + 0.7f, away));
                }
                float open = Mathf.SmoothStep(0.55f, 0.85f, fine);
                float light = 1f + (ring - 0.5f) * 0.2f + (fine - 0.5f) * 0.12f + (hair - 0.5f) * 0.26f + (weather - 0.5f) * 0.14f - Mathf.SmoothStep(0.55f, 0.9f, stain) * 0.16f - open * 0.14f - crack * 0.6f - rim * 0.25f;
                light += 0.03f * MathF.Sin(v * Mathf.Tau * 150f) * Mathf.SmoothStep(0.55f, 0.75f, Noise(8, u, v, 5, 4));
                var color = new Color(0.86f, 0.845f, 0.83f).Lerp(new Color(0.82f, 0.755f, 0.69f), Mathf.Clamp((ring - 0.45f) * 1.6f, 0f, 1f)).Lerp(new Color(0.4f, 0.27f, 0.2f), knot * 0.6f);
                float high = 0.9f + (hair - 0.5f) * 0.2f - open * 0.32f - (1f - ring) * 0.12f - crack * 0.85f - rim * 0.3f + knot * 0.08f;
                high = Mathf.Clamp(high, 0.03f, 1f);
                image.SetPixel(px, py, new Color(Mathf.Clamp(color.R * light, 0f, 1f), Mathf.Clamp(color.G * light, 0f, 1f), Mathf.Clamp(color.B * light, 0f, 1f), high * high));
            }
        return image;
    }
}
