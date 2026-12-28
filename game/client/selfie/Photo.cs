using System;
using System.IO;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>A picture of someone, upright and in plain bytes. It never leaves this computer.</summary>
public sealed class Photo
{
    public readonly int Wide, High;
    /// <summary>Red, green and blue of each point</summary>
    private readonly byte[] _all;

    /// <summary>Larger ones are made smaller, as no more than this can be made out of a face anyway.</summary>
    private const int Most = 1600;

    public Photo(int wide, int high, byte[] all) => (Wide, High, _all) = (wide, high, all);

    public static Photo Of(Image image)
    {
        if (image.IsCompressed())
            image.Decompress();
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgb8);
        int large = Math.Max(image.GetWidth(), image.GetHeight());
        if (large > Most)
            image.Resize(Math.Max(1, image.GetWidth() * Most / large), Math.Max(1, image.GetHeight() * Most / large), Image.Interpolation.Trilinear);
        return new Photo(image.GetWidth(), image.GetHeight(), image.GetData());
    }

    public Image Picture() => Image.CreateFromData(Wide, High, false, Image.Format.Rgb8, _all);

    /// <summary>Null if it isn't a picture that can be read.</summary>
    public static Photo? Load(string path)
    {
        try
        {
            // Nothing that anyone's camera makes is larger.
            if (new FileInfo(path).Length > 60_000_000)
                return null;
            return Read(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public static Photo? Read(byte[] file)
    {
        var image = new Image();
        var made = file switch
        {
            [0xFF, 0xD8, ..] => image.LoadJpgFromBuffer(file),
            [0x89, 0x50, 0x4E, 0x47, ..] => image.LoadPngFromBuffer(file),
            [0x52, 0x49, 0x46, 0x46, ..] => image.LoadWebpFromBuffer(file),
            [0x42, 0x4D, ..] => image.LoadBmpFromBuffer(file),
            _ => Error.FileUnrecognized,
        };
        if (made != Error.Ok || image.IsEmpty() || image.GetWidth() < 64 || image.GetHeight() < 64)
            return null;
        // Phones save pictures as their camera lies, and only note beside it which way is up.
        switch (Turned(file))
        {
            case 2: image.FlipX(); break;
            case 3: image.Rotate180(); break;
            case 4: image.FlipY(); break;
            case 5: image.Rotate90(ClockDirection.Clockwise); image.FlipX(); break;
            case 6: image.Rotate90(ClockDirection.Clockwise); break;
            case 7: image.Rotate90(ClockDirection.Counterclockwise); image.FlipX(); break;
            case 8: image.Rotate90(ClockDirection.Counterclockwise); break;
        }
        return Of(image);
    }

    /// <summary>Which way is up in a JPEG, from 1 to 8 as cameras write it. 1 if it says nothing.</summary>
    public static int Turned(ReadOnlySpan<byte> file)
    {
        if (file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8)
            return 1;
        for (int at = 2; at + 4 <= file.Length && file[at] == 0xFF;)
        {
            int kind = file[at + 1], length = file[at + 2] << 8 | file[at + 3];
            if (kind == 0xDA || length < 2 || at + 2 + length > file.Length)
                break;
            var part = file.Slice(at + 4, length - 2);
            at += 2 + length;
            if (kind != 0xE1 || part.Length < 14 || !part[..6].SequenceEqual("Exif\0\0"u8))
                continue;
            part = part[6..];
            bool little = part[0] == 'I';
            int Two(ReadOnlySpan<byte> p, int i) => i < 0 || i + 2 > p.Length ? 0 : little ? p[i] | p[i + 1] << 8 : p[i] << 8 | p[i + 1];
            int first = little ? Two(part, 4) | Two(part, 6) << 16 : Two(part, 4) << 16 | Two(part, 6);
            if (first < 8 || first > part.Length - 2)
                return 1;
            for (int i = 0, count = Two(part, first); i < count; i++)
                if (Two(part, first + 2 + i * 12) == 0x0112)
                    return Two(part, first + 2 + i * 12 + 8) is >= 1 and <= 8 and var way ? way : 1;
            return 1;
        }
        return 1;
    }

    /// <summary>The color at a place, from 0 to 255. Black outside.</summary>
    public Vector3 At(float x, float y)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float u = x - x0, v = y - y0;
        return Point(x0, y0) * ((1f - u) * (1f - v)) + Point(x0 + 1, y0) * (u * (1f - v)) + Point(x0, y0 + 1) * ((1f - u) * v) + Point(x0 + 1, y0 + 1) * (u * v);
    }

    private Vector3 Point(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Wide || y >= High)
            return Vector3.Zero;
        int i = (y * Wide + x) * 3;
        return new Vector3(_all[i], _all[i + 1], _all[i + 2]);
    }

    /// <summary>A square part of it, made to a size. Every point of what comes out is the middle of all that lies below it.</summary>
    public Vector3[] Cut(Patch patch, int size)
    {
        var made = new Vector3[size * size];
        int fine = Math.Clamp((int)MathF.Ceiling(patch.Side / size), 1, 6);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var sum = Vector3.Zero;
                for (int j = 0; j < fine; j++)
                    for (int i = 0; i < fine; i++)
                        sum += At(patch.Out(new Vector2((x + (i + 0.5f) / fine) / size, (y + (j + 0.5f) / fine) / size)));
                made[y * size + x] = sum / (fine * fine);
            }
        return made;
    }

    public Vector3 At(Vector2 at) => At(at.X - 0.5f, at.Y - 0.5f);
}

/// <summary>A square part of a photo, which can be turned.</summary>
public readonly record struct Patch(Vector2 Middle, float Side, float Turn)
{
    /// <summary>From 0 to 1 inside of it to where that is in the photo.</summary>
    public Vector2 Out(Vector2 inside) => Middle + ((inside - new Vector2(0.5f, 0.5f)) * Side).Rotated(Turn);
    /// <summary>And back.</summary>
    public Vector2 In(Vector2 outside) => (outside - Middle).Rotated(-Turn) / Side + new Vector2(0.5f, 0.5f);
}
