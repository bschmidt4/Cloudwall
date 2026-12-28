using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The black, splintered holes that cannonballs leave in a ship, until what they hit is gone or repaired.</summary>
public partial class Scars : Node3D
{
    private const int Most = 40;
    private readonly List<(uint Piece, Decal Hole)> _holes = [];
    private static ImageTexture? _burnt;

    /// <summary>For checks.</summary>
    public int Count => _holes.Count;

    /// <summary>It goes right through, so both sides show it.</summary>
    /// <param name="at">Where, measured from the ship.</param>
    /// <param name="way">Which way the ball flew there.</param>
    public void Add(uint piece, Vector3 at, Vector3 way)
    {
        if (_holes.Count >= Most)
            Remove(0);
        // It shines down along its own Y.
        Vector3 up = -way.Normalized(), aside = up.Cross(Mathf.Abs(up.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
        var hole = new Decal
        {
            TextureAlbedo = Burnt(), Size = new Vector3(1.9f, 1.4f, 1.9f), UpperFade = 0.3f, LowerFade = 0.3f,
            Transform = new Transform3D(new Basis(aside, up, aside.Cross(up)) * new Basis(Vector3.Up, GD.Randf() * Mathf.Tau), at),
            DistanceFadeEnabled = true, DistanceFadeBegin = 160f, DistanceFadeLength = 40f,
        };
        AddChild(hole);
        _holes.Add((piece, hole));
    }

    public void Mended(uint piece) => Keep(p => p != piece);

    /// <summary>Takes away those in pieces that are not there any more.</summary>
    public void Keep(Func<uint, bool> there)
    {
        for (int i = _holes.Count - 1; i >= 0; i--)
            if (!there(_holes[i].Piece))
                Remove(i);
    }

    private void Remove(int which)
    {
        _holes[which].Hole.QueueFree();
        _holes.RemoveAt(which);
    }

    /// <summary>A hole with a ragged edge, split boards to all sides and soot around it.</summary>
    private static ImageTexture Burnt()
    {
        if (_burnt != null)
            return _burnt;
        const int size = 128;
        var random = new Random(5);
        // How far the hole reaches in each direction
        var ragged = Enumerable.Range(0, 26).Select(i => 0.24f + 0.1f * random.NextSingle() + (i % 3 == 0 ? 0.2f * random.NextSingle() : 0f)).ToArray();
        var image = Image.CreateEmpty(size, size, true, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f, far = MathF.Sqrt(dx * dx + dy * dy);
                float turn = (MathF.Atan2(dy, dx) / MathF.Tau + 1f) % 1f * ragged.Length;
                int i = (int)turn % ragged.Length;
                float edge = Mathf.Lerp(ragged[i], ragged[(i + 1) % ragged.Length], turn - MathF.Floor(turn));
                var color = far < edge ? new Color(0.015f, 0.012f, 0.012f, 1f)
                    // Bare, light wood where it broke off
                    : far < edge + 0.05f ? new Color(0.75f, 0.52f, 0.3f, 0.95f)
                    : new Color(0.07f, 0.05f, 0.045f, 0.8f * MathF.Pow(Mathf.Clamp(1f - (far - edge) / (0.98f - edge), 0f, 1f), 1.5f));
                image.SetPixel(x, y, color);
            }
        image.GenerateMipmaps();
        return _burnt = ImageTexture.CreateFromImage(image);
    }
}
