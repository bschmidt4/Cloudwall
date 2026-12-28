using System;
using System.Collections.Generic;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Draws the wood that players build with: boards of all widths and ages next to each other, as they were found, nailed on and left out in the rain.
/// Every picture is as wide and tall as one square of a building, and goes on at its other side. Saves them as assets with: -- --boards res://assets/textures
/// or as pictures to look at with any other folder.
/// </summary>
public partial class Boards(string folder) : Node
{
    private const int Size = 512;
    private const float Meters = 3f, Dot = Meters / Size;

    /// <summary>Old wood goes grey, some of it stays brown, and a few boards are new. None of it is dark, or whole houses would be.</summary>
    private static readonly Color[] Old =
    [
        new(0.62f, 0.57f, 0.51f), new(0.68f, 0.62f, 0.54f), new(0.55f, 0.50f, 0.46f), new(0.66f, 0.51f, 0.37f), new(0.58f, 0.43f, 0.31f), new(0.72f, 0.58f, 0.42f),
        new(0.57f, 0.43f, 0.34f), new(0.78f, 0.68f, 0.53f), new(0.52f, 0.43f, 0.36f), new(0.64f, 0.55f, 0.47f),
    ];

    public Boards() : this("") { }

    public override void _Ready()
    {
        Save("boards", Wall(new Dice(4021), 0.13f, 0.29f, Old, 1f));
        Save("boards-floor", Wall(new Dice(77), 0.2f, 0.34f, [Old[0], Old[1], Old[3], Old[5], Old[9], Old[7]], 0.7f));
        Save("timber", Wall(new Dice(913), 3f, 3f, [new(0.56f, 0.46f, 0.37f)], 1.5f));
        Save("plank", Wall(new Dice(2207), 3f, 3f, [new(0.63f, 0.55f, 0.46f)], 0.8f));
        GetTree().Quit();
    }

    private void Save(string id, Image image)
    {
        if (!folder.StartsWith("res://"))
        {
            image.SavePng($"{folder}/{id}.png");
            return;
        }
        image.GenerateMipmaps();
        ResourceSaver.Save(ImageTexture.CreateFromImage(image), $"{folder}/{id}.res", ResourceSaver.SaverFlags.Compress);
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

    private readonly record struct Board(float Left, float Wide, float Top, float Tall, Color Color, int Seed, Vector3[] Knots, float Cracked, float Saw);

    /// <param name="narrow">The least that a board is wide, in meters, and <paramref name="wide"/> the most.</param>
    /// <param name="rough">How much the weather did to it.</param>
    private static Image Wall(Dice dice, float narrow, float wide, Color[] colors, float rough)
    {
        var boards = new List<Board>();
        float left = 0f;
        int last = -1;
        while (left < Meters - 1e-3f)
        {
            float w = MathF.Min(wide, dice.Between(narrow, wide));
            // The last one takes what is left, but is never a sliver.
            if (Meters - left - w < narrow)
                w = Meters - left < wide * 1.3f ? Meters - left : (Meters - left) / 2f;
            int parts = narrow >= Meters ? 1 : dice.Next(100) < 45 ? 1 : 2;
            float top = dice.Between(0f, Meters);
            float cut = parts == 1 ? Meters : dice.Between(0.9f, 2.1f);
            for (int i = 0; i < parts; i++)
            {
                int color = dice.Next(colors.Length);
                if (color == last)
                    color = (color + 1) % colors.Length;
                last = color;
                float tall = parts == 1 ? Meters : i == 0 ? cut : Meters - cut, light = dice.Between(0.93f, 1.08f);
                var knots = new Vector3[dice.Next(3)];
                for (int k = 0; k < knots.Length; k++)
                    knots[k] = new Vector3(dice.Between(0.25f, 0.75f) * w, dice.Between(0.15f, 0.85f) * tall, dice.Between(0.012f, 0.026f));
                boards.Add(new Board(left, w, (top + (i == 0 ? 0f : cut)) % Meters, tall, colors[color].Lerp(new Color(0.635f, 0.55f, 0.46f), 0.5f) * light, dice.Next(100000), knots, dice.Next(100) < 40 ? dice.Between(0.3f, 0.7f) : -1f, dice.Next(100) < 35 ? 1f : 0f));
            }
            left += w;
        }
        var image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgb8);
        bool single = narrow >= Meters;
        foreach (var b in boards)
            for (int px = Mathf.FloorToInt(b.Left / Dot); px < Mathf.CeilToInt((b.Left + b.Wide) / Dot) && px < Size; px++)
                for (int j = 0; j < Mathf.CeilToInt(b.Tall / Dot); j++)
                {
                    float x = (px + 0.5f) * Dot - b.Left, y = (j + 0.5f) * Dot;
                    if (x < 0f || x > b.Wide)
                        continue;
                    int py = (Mathf.FloorToInt(b.Top / Dot) + j) % Size;
                    float u = (px + 0.5f) / Size, v = (py + 0.5f) / Size;
                    // The grain bends around knots.
                    float bend = 0f, knot = 0f;
                    foreach (var k in b.Knots)
                    {
                        float dx = x - k.X, dy = (y - k.Y) * 0.45f, far = MathF.Sqrt(dx * dx + dy * dy);
                        bend += MathF.Sign(dx) * k.Z * 0.9f * MathF.Exp(-far * far / (k.Z * k.Z * 9f));
                        knot = MathF.Max(knot, 1f - Mathf.SmoothStep(k.Z * 0.35f, k.Z * 1.1f, far));
                    }
                    float sway = (Noise(b.Seed, u, v, 7, 3) - 0.5f) * 0.02f;
                    float at = (px + 0.5f) / Size + (sway - bend) / Meters;
                    float coarse = Noise(b.Seed + 1, at, v, 96, 4), fine = Noise(b.Seed + 2, at, v, 230, 9), hair = Noise(b.Seed + 3, at, v, 400, 24), patch = Noise(b.Seed + 4, u, v, 14, 6);
                    float light = 1f + ((coarse - 0.5f) * 0.3f + (fine - 0.5f) * 0.24f + (hair - 0.5f) * 0.14f) * rough + (patch - 0.5f) * 0.2f;
                    // Where rain washed the soft wood out, the grain stands in dark lines.
                    light -= Mathf.SmoothStep(0.72f, 0.9f, fine) * 0.2f * rough;
                    if (b.Saw > 0f)
                        light += 0.035f * MathF.Sin((y + x * 0.25f) * 230f);
                    var color = b.Color.Lerp(new Color(0.67f, 0.62f, 0.55f), Mathf.SmoothStep(0.5f, 0.85f, patch) * 0.45f);
                    color = color.Lerp(new Color(0.32f, 0.2f, 0.13f), knot * 0.75f);
                    if (b.Cracked > 0f && !single)
                    {
                        float line = b.Cracked * b.Wide + (Noise(b.Seed + 5, 0.5f, v, 3, 26) - 0.5f) * 0.02f, open = MathF.Max(0f, 1f - y / (0.35f + b.Cracked * 0.7f));
                        light *= 1f - 0.62f * open * (1f - Mathf.SmoothStep(0.001f, 0.0045f + 0.004f * open, MathF.Abs(x - line)));
                    }
                    if (!single)
                    {
                        // Uneven gaps, a worn edge that catches the light, and dark ends
                        float edge = MathF.Min(x, b.Wide - x) - (Noise(b.Seed + 6, u, v, 40, 34) - 0.3f) * 0.006f, end = MathF.Min(y, b.Tall - y) - Noise(b.Seed + 7, u, v, 130, 5) * 0.008f;
                        light *= Mathf.Lerp(0.25f, 1f, Mathf.SmoothStep(0.001f, 0.0095f, edge));
                        light += 0.12f * (1f - Mathf.SmoothStep(0.004f, 0.012f, MathF.Abs(x - 0.017f)));
                        if (b.Tall < Meters)
                            light *= Mathf.Lerp(0.28f, 1f, Mathf.SmoothStep(0f, 0.01f, end)) * Mathf.Lerp(0.88f, 1f, Mathf.SmoothStep(0f, 0.16f, end));
                        // Two nails wherever a beam runs behind, and at both ends. Rust runs down from them.
                        foreach (float nx in new[] { 0.25f, 0.75f })
                        {
                            float dx = x - nx * b.Wide;
                            void Nail(float dy)
                            {
                                float far = MathF.Sqrt(dx * dx + dy * dy);
                                float run = dy > 0f ? MathF.Exp(-dy * 13f) * (1f - Mathf.SmoothStep(0.004f, 0.011f, MathF.Abs(dx))) : 0f;
                                color = color.Lerp(new Color(0.42f, 0.24f, 0.14f), run * 0.5f);
                                if (far < 0.0105f)
                                    color = new Color(0.3f, 0.25f, 0.23f) * (dy < -0.002f ? 1.7f : 1f);
                            }
                            if (b.Tall < Meters)
                            {
                                Nail(y - 0.055f);
                                Nail(y - b.Tall + 0.055f);
                            }
                            float row = (py + 0.5f) * Dot;
                            foreach (float beam in new[] { 0.32f, 1.62f, 2.7f })
                                if (y > 0.13f && b.Tall - y > 0.13f)
                                    Nail(row - beam - (b.Seed % 7 - 3) * 0.004f);
                        }
                    }
                    else
                    {
                        // Hewn with an axe, and split by the sun
                        float hewn = Noise(b.Seed + 8, u, v, 9, 22), split = Noise(b.Seed + 9, at, v, 60, 3);
                        float axe = rough > 1f ? 1f : 0.3f;
                        light += (hewn - 0.5f) * 0.22f * axe;
                        light *= 1f - (rough > 1f ? 0.6f : 0.12f) * Mathf.SmoothStep(0.84f, 0.9f, split);
                        light += ((hair - 0.5f) * 0.25f - Mathf.SmoothStep(0.62f, 0.8f, fine) * 0.16f) * axe;
                    }
                    light = Mathf.Max(light, 0.12f);
                    image.SetPixel(px, py, new Color(Mathf.Clamp(color.R * light, 0f, 1f), Mathf.Clamp(color.G * light, 0f, 1f), Mathf.Clamp(color.B * light, 0f, 1f)));
                }
        return image;
    }
}
