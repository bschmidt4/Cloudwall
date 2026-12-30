using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A kind of little bird. They are only there to be looked at: every player has their own, and the server knows of none.</summary>
/// <param name="Size">How long it is from its beak to the end of its tail, in meters.</param>
/// <param name="Wing">How long one wing is, compared to that, and <paramref name="Broad"/> is how broad.</param>
/// <param name="Legs">How far its middle is above the ground while it stands, compared to its size.</param>
/// <param name="Neck">How much longer its neck is than that of a sparrow.</param>
/// <param name="Tail">How long its tail is, where 1 is usual.</param>
/// <param name="Speed">How fast it flies, in meters per second.</param>
/// <param name="Beats">How often it beats its wings in a second.</param>
/// <param name="Glides">How much of the time it lets them be still.</param>
/// <param name="Few">How many of them there are in a flock at least, and <paramref name="Many"/> at most.</param>
/// <param name="Apart">How far they keep away from each other in the air, in meters.</param>
/// <param name="High">How high above the ground they fly.</param>
/// <param name="Lands">Whether they come down now and then.</param>
/// <param name="Wedge">Whether they fly in a V.</param>
/// <param name="Call">What they sound like, if we have that.</param>
public sealed record BirdKind(string Name, float Size, float Wing, float Broad, float Sweep, float Legs, float Neck, float Tail, float Speed, float Beats, float Glides, int Few, int Many, float Apart, float High,
    bool Lands, bool Wedge, string? Call, Color Back, Color Belly, Color Head, Color Tips, Color Beak, Color[] Shades)
{
    private static readonly Color[] Plain = [Colors.White];
    private static Color C(string hex) => new Color(hex).SrgbToLinear();

    public static readonly BirdKind Sparrow = new("sparrow", 0.3f, 0.75f, 0.42f, 0.1f, 0.3f, 0f, 1f, 8f, 9f, 0.3f, 14, 32, 0.7f, 6.5f, true, false, null, C("7d6a58"), C("cfc3b0"), C("6a5444"), C("463c36"), C("4a4038"), [Colors.White, new(1.15f, 1.05f, 0.95f), new(0.82f, 0.8f, 0.8f)]);
    public static readonly BirdKind Starling = new("starling", 0.34f, 0.8f, 0.4f, 0.2f, 0.3f, 0f, 0.8f, 10f, 7f, 0.15f, 40, 64, 0.9f, 13f, true, false, null, C("302f35"), C("3b3a40"), C("2b3338"), C("1e1d22"), C("c89a3c"), [Colors.White, new(1.2f, 1.12f, 1.15f)]);
    public static readonly BirdKind Dove = new("dove", 0.46f, 0.82f, 0.42f, 0.16f, 0.27f, 0f, 1.15f, 11f, 5.5f, 0.2f, 9, 20, 1.1f, 8.5f, true, false, null, C("747a84"), C("a8a4a6"), C("565f70"), C("3a404a"), C("6a5c58"), [Colors.White, new(1.35f, 1.35f, 1.35f), new(0.85f, 0.75f, 0.7f)]);
    public static readonly BirdKind Goose = new("goose", 1.35f, 0.95f, 0.36f, 0.12f, 0.36f, 1.1f, 0.6f, 13f, 2.6f, 0f, 9, 17, 3f, 62f, false, true, null, C("6e6256"), C("cfc4b2"), C("332e2c"), C("2e2a28"), C("403838"), Plain);
    public static readonly BirdKind Gull = new("gull", 0.72f, 1.25f, 0.3f, 0.3f, 0.27f, 0.1f, 0.7f, 9f, 2.6f, 0.75f, 5, 10, 2.6f, 11f, true, false, "gulls", C("a8b4c2"), C("f2f2ee"), C("f6f6f2"), C("2a2c30"), C("e8a83c"), Plain);
    public static readonly BirdKind Crow = new("crow", 0.66f, 1f, 0.44f, 0.12f, 0.3f, 0.1f, 1f, 9f, 3.1f, 0.45f, 5, 9, 1.9f, 12f, true, false, "crow-calls", C("24242a"), C("2c2b30"), C("202026"), C("17171b"), C("26262a"), Plain);
    public static readonly BirdKind Parrot = new("parrot", 0.52f, 0.72f, 0.38f, 0.14f, 0.26f, 0f, 1.7f, 10f, 5.5f, 0.1f, 7, 14, 1.15f, 9f, true, false, null, C("3f9a3e"), C("e4c23c"), C("c8382e"), C("2f62b8"), C("3a3432"), [Colors.White, new(0.75f, 1.05f, 1.8f), new(1.9f, 0.7f, 0.55f)]);
    public static readonly BirdKind Egret = new("egret", 0.92f, 0.85f, 0.42f, 0.08f, 0.62f, 1.4f, 0.4f, 8f, 2.1f, 0.35f, 4, 8, 2.3f, 9f, true, false, null, C("eeece4"), C("f8f6f0"), C("f8f6f0"), C("e6e2d8"), C("e0a838"), Plain);
    public static readonly BirdKind[] All = [Sparrow, Starling, Dove, Goose, Gull, Crow, Parrot, Egret];

    private Mesh? _mesh;
    /// <summary>One bird with its middle at the origin, looking along -Z, one meter long.</summary>
    public Mesh Mesh => _mesh ??= Make();

    private Mesh Make()
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        void Corner(Vector3 at, Vector3 normal, Color color, Vector2 uv, Vector2 uv2)
        {
            tool.SetNormal(normal);
            tool.SetColor(color);
            tool.SetUV(uv);
            tool.SetUV2(uv2);
            tool.AddVertex(at);
        }
        // From the beak to where the tail begins: how far along, how thick, how high up, and how much it goes with the head.
        float neck = Neck * 0.2f;
        (float Z, float Thick, float Up, float Head)[] rings =
        [
            (-0.44f - neck, 0.012f, 0.055f + neck * 0.5f, 1f), (-0.4f - neck, 0.055f, 0.065f + neck * 0.5f, 1f), (-0.33f - neck, 0.075f, 0.07f + neck * 0.5f, 1f), (-0.255f - neck * 0.75f, Neck > 0.5f ? 0.045f : 0.078f, 0.05f + neck * 0.3f, 0.8f),
            (-0.18f, 0.11f, 0.02f, 0.25f), (-0.05f, 0.135f, 0f, 0f), (0.09f, 0.115f, 0.005f, 0f), (0.2f, 0.06f, 0.02f, 0f), (0.26f, 0.02f, 0.03f, 0f),
        ];
        const int sides = 8;
        (Vector3 At, Vector3 Normal, Color Color, float Head) On(int ring, int side)
        {
            var (z, thick, up, head) = rings[ring];
            var (sin, cos) = MathF.SinCos(side * MathF.Tau / sides);
            // Brush strokes: no two spots are quite as light.
            float light = 0.93f + 0.14f * MathF.Abs(MathF.Sin(ring * 2.3f + side * 5.1f));
            var color = (ring <= 3 ? cos < -0.5f ? Belly.Lerp(Head, 0.5f) : Head : cos > -0.1f ? Back : Belly) * light;
            return (new Vector3(sin * thick, up + cos * thick * 0.95f, z), new Vector3(sin, cos, ring < 2 ? -0.6f : ring > 6 ? 0.4f : 0f).Normalized(), color with { A = 1f }, head);
        }
        for (int r = 0; r + 1 < rings.Length; r++)
            for (int s = 0; s < sides; s++)
                foreach (var (dr, ds) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
                {
                    var (at, normal, color, head) = On(r + dr, (s + ds) % sides);
                    Corner(at, normal, color, default, new Vector2(0f, head));
                }
        // Its beak
        float up = 0.055f + neck * 0.5f, front = -0.425f - neck, beak = Neck > 1.2f ? 0.15f : 0.075f;
        Vector3 tip = new(0f, up - 0.012f, front - beak);
        for (int s = 0; s < 4; s++)
        {
            Vector3 Around(int k) => new(0.024f * MathF.Sin(k * MathF.Tau / 4f), up + 0.024f * MathF.Cos(k * MathF.Tau / 4f), front);
            foreach (var at in new[] { Around(s), Around(s + 1), tip })
                Corner(at, new Vector3(at.X * 20f, (at.Y - up) * 20f, -0.4f).Normalized(), Beak, default, new Vector2(0f, 1f));
        }
        // Eyes
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 eye = new(side * 0.071f, 0.085f + neck * 0.5f, -0.365f - neck);
            foreach (var off in new[] { new Vector3(0, 0.014f, 0), new Vector3(0, -0.008f, 0.014f), new Vector3(0, -0.008f, -0.014f) })
                Corner(eye + off, new Vector3(side, 0f, 0f), new Color(0.01f, 0.01f, 0.012f), default, new Vector2(0f, 1f));
        }
        // Its tail spreads a little towards the end.
        float end = 0.24f + 0.26f * Tail;
        foreach (var (x, z, dark) in new[] { (-0.035f, 0.2f, 0f), (-0.085f, end, 1f), (0f, end + 0.025f, 1f), (-0.035f, 0.2f, 0f), (0f, end + 0.025f, 1f), (0.035f, 0.2f, 0f), (0.035f, 0.2f, 0f), (0f, end + 0.025f, 1f), (0.085f, end, 1f) })
            Corner(new Vector3(x, 0.035f - (z - 0.2f) * 0.06f, z), Vector3.Up, Back.Lerp(Tips, dark * 0.8f), default, default);
        // Its legs, each with a foot that points ahead
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 0.045f, thin = 0.011f;
            foreach (var at in new[] { new Vector3(x - thin, -0.04f, 0.03f), new Vector3(x + thin, -0.04f, 0.03f), new Vector3(x, -Legs, 0.02f), new Vector3(x, -0.04f, 0.03f - thin), new Vector3(x, -0.04f, 0.03f + thin), new Vector3(x, -Legs, 0.02f),
                         new Vector3(x, -Legs, 0.05f), new Vector3(x - 0.03f, -Legs, -0.055f), new Vector3(x + 0.03f, -Legs, -0.055f) })
                Corner(at, Vector3.Up, Beak * 0.9f, default, new Vector2(0f, 2f));
        }
        const int along = 6, across = 2;
        for (int side = -1; side <= 1; side += 2)
            for (int i = 0; i < along; i++)
                for (int k = 0; k < across; k++)
                    foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
                    {
                        float u = (i + x) / (float)along, v = (k + y) / (float)across;
                        var color = Back.Lerp(Tips, Mathf.SmoothStep(0.55f, 0.95f, u + v * 0.25f)) * (0.94f + 0.12f * MathF.Abs(MathF.Sin(i * 3.7f + k * 1.9f)));
                        // Something for its size, as the shader puts them in place
                        Corner(new Vector3(side * u * Wing, 0.05f, -0.2f + v * Broad), Vector3.Up, color with { A = 1f }, new Vector2(u, v), new Vector2(side, 0f));
                    }
        var mesh = tool.Commit();
        mesh.SurfaceSetMaterial(0, Look.Material("bird", ("span", Wing), ("broad", Broad), ("sweep", Sweep), ("pointed", Sweep > 0.15f ? 1.4f : 2.6f)));
        return mesh;
    }
}
