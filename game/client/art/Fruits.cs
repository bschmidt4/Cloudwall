using System;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>Strange fruits, each with a body of any shape, a pattern, a stem and colors of its own. None of that tells what it teaches.</summary>
public static class Fruits
{
    /// <summary>The shader their skin is drawn with</summary>
    public const string Skin = "fruit";

    /// <summary>Signs of eight by eight dots, one row after another. Some of them can be read, and others only look like it.</summary>
    private static readonly string[] Drawn =
    [
        "........ ........ ........ ........ ........ ........ ........ ........",
        "........ ........ ........ ........ ........ ...##... ...##... ........",
        "........ ...##... ...##... ........ ........ ...##... ...##... ........",
        "........ ........ ........ .######. ........ ........ ........ ........",
        "........ ........ ........ .##..#.. .#.##... ........ ........ ........",
        "......#. .....##. ....##.. ...##... ..##.... .##..... .#...... ........",
        "........ ...##... ...##... .######. ...##... ...##... ........ ........",
        "........ .######. ........ ........ .######. ........ ........ ........",
        "..####.. .##..##. .....##. ....##.. ...##... ........ ...##... ........",
        "........ .##..##. ..####.. ######## ..####.. .##..##. ........ ........",
        ".##..##. .##..##. ..####.. ...##... .######. ...##... .######. ...##...",
        "..####.. .#....#. #..##..# #.#..#.# #.#..#.# #..###.. .#...... ..####..",
        "######## ....##.. ...##... .####### ...##... ..##.... .##..... ########",
        ".##..##. ######## .##..##. .##..##. .##..##. ######## .##..##. ........",
        "..####.. .##..##. ##.##.## ##.##.## ##....## ##.##.## .##..##. ..####..",
        ".######. ##.##.## ######## ##.##.## ###..### ######## ##.##.## .######.",
    ];

    private static ImageTexture? _signs;
    /// <summary>All signs next to each other, from the emptiest to the fullest</summary>
    private static ImageTexture Signs => _signs ??= DrawSigns();

    private static ImageTexture DrawSigns()
    {
        string[] sorted = [.. Drawn.Select(s => s.Replace(" ", "")).OrderBy(s => s.Count(c => c == '#'))];
        var image = Image.CreateEmpty(8 * sorted.Length, 8, false, Image.Format.Rgb8);
        for (int n = 0; n < sorted.Length; n++)
            for (int i = 0; i < 64; i++)
                image.SetPixel(n * 8 + i % 8, i / 8, sorted[n][i] == '#' ? Colors.White : Colors.Black);
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Lies in the hand at the origin, and stands upright. It takes too long to grow to wait for, so it is empty for a moment.</summary>
    public static Mesh Build(Find f)
    {
        var mesh = new ArrayMesh();
        // Nobody sees it without a screen.
        if (DisplayServer.GetName() == "headless")
            return mesh;
        Growing++;
        Task.Run(() =>
        {
            var body = FruitBody.Grow(f, SizeOf(f));
            Callable.From(() => Finish(mesh, f, body)).CallDeferred();
        });
        return mesh;
    }

    /// <summary>How many meters it measures at its longest</summary>
    private static float SizeOf(in Find f) => 0.15f + 0.05f * f.Length / 255f;

    /// <summary>How many still grow</summary>
    public static int Growing { get; private set; }

    private static void Finish(ArrayMesh mesh, in Find f, FruitBody.Grown body)
    {
        Growing--;
        var kit = new Handmade.Kit();
        Material mark = Blades.Metal(f.TrimColor == f.WrapColor ? f.Of.Color : f.TrimColor, 0.2f), leaf = Blades.Metal(0x6FCB4A, 0.08f), stalk = Blades.Metal(0x9A6A3C, 0f);
        // Its skin is made of signs that stream over it and never rest, so nobody can quite make out what is on it.
        kit.Add(body.Mesh(), Look.Material(Skin, ("picture", Paint(f)), ("signs", Signs), ("many", (float)Drawn.Length), ("wide", SizeOf(f)), ("low", -body.High), ("high", body.High),
            ("seed", (f.Bend * 7 + f.Width * 3 + f.Length) % 97f)));

        // Whatever shape it has, its stem comes out at the top, from a little inside.
        Vector3 top = body.Top + Vector3.Down * 0.006f;
        void Leaf(float turn, float lean, float size) => kit.Add(Handmade.Ball(0.5f, sides: 6), leaf,
            new Transform3D(new Basis(Vector3.Up, turn) * new Basis(Vector3.Forward, lean) * Basis.FromScale(new Vector3(size * 0.42f, size, size * 0.1f)), top + new Basis(Vector3.Up, turn) * new Basis(Vector3.Forward, lean) * new Vector3(0, size * 0.45f, 0)));
        switch (f.Pommel)
        {
            case 0:
                // A stem that curls up like a spring
                for (int i = 0; i < 9; i++)
                {
                    float t = i / 9f, angle = t * 9f, far = 0.016f * (1f - t * 0.6f);
                    kit.Add(Handmade.Ball(0.0075f, sides: 5), stalk, top + new Vector3(MathF.Cos(angle) * far - far * 0.5f, 0.004f + t * 0.055f, MathF.Sin(angle) * far));
                }
                break;
            case 1:
                kit.Add(Handmade.Rod(0.008f, 0.045f, 0.005f, 5), stalk, top + new Vector3(0, 0.018f, 0));
                Leaf(0.5f, 1.1f, 0.075f);
                Leaf(0.5f + MathF.PI, 0.9f, 0.06f);
                break;
            case 2:
                // A crown
                for (int i = 0; i < 6; i++)
                    Leaf(i * MathF.Tau / 6f, 0.55f, 0.05f);
                break;
            case 3:
                kit.Add(Handmade.Rod(0.006f, 0.08f, 0.004f, 5), stalk, top + new Vector3(0, 0.035f, 0)).Add(Handmade.Ball(0.014f, sides: 6), mark, top + new Vector3(0, 0.08f, 0));
                break;
            default:
                kit.Add(Handmade.Rod(0.01f, 0.03f, 0.007f, 5), stalk, top + new Vector3(0, 0.01f, 0));
                for (int i = 0; i < 5; i++)
                    Leaf(i * MathF.Tau / 5f, 1.45f, 0.055f);
                break;
        }
        kit.Done(mesh);
    }

    /// <summary>The skin once around, from top to bottom, with soft edges between its colors.</summary>
    private static ImageTexture Paint(in Find f)
    {
        const int wide = 128, tall = 64;
        Color skin = Blades.ColorOf(f.WrapColor), mark = Blades.ColorOf(f.TrimColor == f.WrapColor ? f.Of.Color : f.TrimColor);
        float twist = 0.5f + f.Bend / 255f;
        int often = 3 + f.Bend % 3;
        var image = Image.CreateEmpty(wide, tall, false, Image.Format.Rgb8);
        for (int y = 0; y < tall; y++)
            for (int x = 0; x < wide; x++)
            {
                float turn = x / (float)wide, v = 1f - (y + 0.5f) / tall, around = turn * MathF.Tau;
                // How far inside the marks this is. Below 0 it is outside.
                float inside;
                switch (f.Grip)
                {
                    case 0:
                        // Ribbons that wind up around it
                        inside = MathF.Sin(around * often + v * 9f * twist + 0.6f * MathF.Sin(v * 12f)) - 0.15f;
                        break;
                    case 1:
                        // Curls in rows, each second row between those below
                        float row = v * 4f, column = turn * (often + 2) + (MathF.Floor(row) % 2f) * 0.5f;
                        var at = new Vector2(Mathf.PosMod(column, 1f) - 0.5f, Mathf.PosMod(row, 1f) - 0.5f);
                        float far = at.Length();
                        inside = far > 0.42f ? (0.42f - far) * 8f : MathF.Sin(at.Angle() + far * 24f) + 0.1f;
                        break;
                    case 2:
                        // Waves around the middle
                        inside = 1.4f * MathF.Sin(v * 22f + 1.6f * MathF.Sin(around * often) * twist) - 0.2f;
                        break;
                    default:
                        // Flames from below
                        inside = (0.36f + 0.16f * MathF.Sin(around * often) + 0.08f * MathF.Sin(around * (often * 2 + 1) + 1f) - v) * 14f;
                        break;
                }
                // Paler towards the stem, and darker below, like anything that ripened in the sun
                image.SetPixel(x, y, skin.Lerp(mark, Mathf.Clamp(inside * 2f + 0.5f, 0f, 1f)).Lerp(Colors.White, 0.22f * Mathf.SmoothStep(0.6f, 1f, v)) * (0.86f + 0.14f * v));
            }
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
