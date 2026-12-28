using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>What was seen in a photo.</summary>
/// <param name="Points">Where 478 places of the face are in it, always the same ones. The third number is how far away, in the same measure, less being nearer.</param>
/// <param name="Part">What each point of the area is: see <see cref="Eyes.Kind"/>.</param>
public sealed record Seen(Photo Photo, Vector3[] Points, Patch Area, byte[] Part)
{
    /// <summary>How many points <see cref="Part"/> is wide and high.</summary>
    public const int Fine = 256;

    public Vector2 this[int point] => new(Points[point].X, Points[point].Y);

    /// <summary>What is at a place of the photo.</summary>
    public Eyes.Kind At(Vector2 at)
    {
        var p = Area.In(at) * Fine;
        return p.X < 0f || p.Y < 0f || p.X >= Fine || p.Y >= Fine || at.X < 0f || at.Y < 0f || at.X >= Photo.Wide || at.Y >= Photo.High ? Eyes.Kind.Nothing : (Eyes.Kind)Part[(int)p.Y * Fine + (int)p.X];
    }

    /// <summary>How far they look to their left (above 0) or right, from -1 to 1. 0 is straight ahead.</summary>
    public float Aside
    {
        get
        {
            // The tip of the nose between both sides of the face
            var across = this[454] - this[234];
            return Math.Clamp(((this[1] - this[234]).Dot(across) / across.LengthSquared() - 0.5f) * 2f, -1f, 1f);
        }
    }

    /// <summary>How many points of the photo the face is wide or high, whichever is more.</summary>
    public float Large => MathF.Max((this[454] - this[234]).Length(), (this[152] - this[10]).Length());
}

/// <summary>
/// Finds faces in photos and what belongs to them, all on this computer. Three small nets do it: one finds a face, one tells where 478 places of it are, and one
/// tells skin and hair apart.
/// </summary>
public sealed class Eyes : IDisposable
{
    public enum Kind : byte { Nothing, Hair, Body, Face, Clothes, Other }

    public static bool Loud;
    private readonly InferenceSession _find = Open("find"), _points = Open("points"), _parts = Open("parts");

    static Eyes()
    {
        // Nobody is told that or how this is used, and warnings about old ways to write a net down help nobody.
        var quiet = new EnvironmentCreationOptions { logId = "selfie", logLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        OrtEnv.CreateInstanceWithOptions(ref quiet).DisableTelemetryEvents();
    }

    private static InferenceSession Open(string name)
    {
        byte[] net = Godot.FileAccess.GetFileAsBytes($"res://assets/selfie/{name}.onnx");
        if (net.Length == 0)
            throw new System.IO.FileNotFoundException($"assets/selfie/{name}.onnx is missing");
        // Some threads stay free for the game.
        using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(System.Environment.ProcessorCount / 2, 1, 4), LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        return new InferenceSession(net, options);
    }

    public string About() => string.Join("\n", new[] { _find, _points, _parts }.Select(s => string.Join(" ", s.InputMetadata.Select(m => $"{m.Key}[{string.Join(",", m.Value.Dimensions)}]")) + " -> " + string.Join(" ", s.OutputMetadata.Select(m => $"{m.Key}[{string.Join(",", m.Value.Dimensions)}]"))));

    private static Dictionary<string, float[]> Run(InferenceSession net, float[] input, params int[] shape)
    {
        using var made = net.Run([NamedOnnxValue.CreateFromTensor(net.InputMetadata.Keys.First(), new DenseTensor<float>(input, shape))]);
        return made.ToDictionary(m => m.Name, m => m.AsEnumerable<float>().ToArray());
    }

    /// <summary>Looks at a photo. Null if there is no face.</summary>
    /// <param name="near">Where the face was a moment ago, to find it faster.</param>
    /// <param name="parts">Whether to tell skin and hair apart, which takes longest.</param>
    public Seen? Look(Photo photo, Seen? near = null, bool parts = true)
    {
        Patch? at = near != null ? Around(near.Points) : Find(photo)?.At;
        if (at is not { } patch)
            return null;
        Vector3[]? points = null;
        // Again, as the first look is only at about the right place
        for (int i = 0; i < (near != null ? 2 : 3); i++)
        {
            points = Points(photo, patch);
            if (points == null)
                return near != null ? Look(photo, null, parts) : null;
            patch = Around(points);
        }
        var area = new Patch(patch.Middle, patch.Side * 1.75f, patch.Turn);
        return new Seen(photo, points!, area, parts ? Parts(photo, area) : new byte[Seen.Fine * Seen.Fine]);
    }

    /// <summary>The part of a photo that has a face with some room around it.</summary>
    private static Patch Around(Vector3[] points)
    {
        // Upright, from the outer corner of one eye to that of the other
        var across = points[263] - points[33];
        float turn = MathF.Atan2(across.Y, across.X);
        Vector2 least = new(float.MaxValue, float.MaxValue), most = -least;
        foreach (var p in points.Take(468))
        {
            var q = new Vector2(p.X, p.Y).Rotated(-turn);
            (least, most) = (least.Min(q), most.Max(q));
        }
        return new Patch(((least + most) / 2f).Rotated(turn), MathF.Max(most.X - least.X, most.Y - least.Y) * 1.5f, turn);
    }

    /// <summary>Looks at a photo of someone from the side. Null if there is nobody, or if they don't look aside.</summary>
    public Side? LookAside(Photo photo) => Find(photo) is { } found ? Side.Of(photo, found.At.Middle, found.At.Side / Room, found.Marks, patch => Parts(photo, patch)) : null;

    /// <summary>How much room there is around a face that was found.</summary>
    private const float Room = 1.4f;

    /// <summary>The largest face, with both eyes, the tip of the nose and both corners of the mouth.</summary>
    private (Patch At, Vector2[] Marks)? Find(Photo photo)
    {
        const int size = 640;
        (float Much, Patch At, Vector2[] Marks)? best = null;
        // A face that fills the photo is only found when it is made smaller.
        foreach (float share in new[] { 1f, 0.5f, 0.25f })
        {
            float side = Math.Max(photo.Wide, photo.High) / share;
            var all = new Patch(new Vector2(photo.Wide, photo.High) / 2f, side, 0f);
            var cut = photo.Cut(all, size);
            var input = new float[size * size * 3];
            for (int i = 0; i < cut.Length; i++)
                (input[i], input[i + size * size], input[i + size * size * 2]) = (cut[i].Z, cut[i].Y, cut[i].X);
            var made = Run(_find, input, 1, 3, size, size);
            foreach (int step in new[] { 8, 16, 32 })
            {
                var (sure, there, box, marks) = (made[$"cls_{step}"], made[$"obj_{step}"], made[$"bbox_{step}"], made[$"kps_{step}"]);
                int wide = size / step;
                for (int i = 0; i < sure.Length; i++)
                {
                    float score = MathF.Sqrt(Math.Clamp(sure[i], 0f, 1f) * Math.Clamp(there[i], 0f, 1f));
                    if (score < 0.5f)
                        continue;
                    int x = i % wide, y = i / wide;
                    float large = MathF.Max(MathF.Exp(box[i * 4 + 2]), MathF.Exp(box[i * 4 + 3])) * step / size * side;
                    var middle = all.Out(new Vector2(x + box[i * 4], y + box[i * 4 + 1]) * step / size);
                    var eyes = new Vector2(marks[i * 10 + 2] - marks[i * 10], marks[i * 10 + 3] - marks[i * 10 + 1]);
                    float much = score * score * large;
                    if (best == null || much > best.Value.Much)
                        best = (much, new Patch(middle, large * Room, eyes.Angle()), [.. Enumerable.Range(0, 5).Select(k => all.Out(new Vector2(x + marks[i * 10 + k * 2], y + marks[i * 10 + k * 2 + 1]) * step / size))]);
                }
            }
            if (best != null)
                break;
        }
        if (Loud)
            GD.Print($"[selfie]     found: {best}");
        return best is { } b ? (b.At, b.Marks) : null;
    }

    private Vector3[]? Points(Photo photo, Patch patch)
    {
        const int size = 256;
        var made = Run(_points, Flat(photo.Cut(patch, size)), 1, size, size, 3).Values.ToArray();
        float[] all = made.First(m => m.Length == 478 * 3);
        // How sure it is that there is a face
        if (Loud)
            GD.Print("[selfie]     sure: " + string.Join(" ", made.Where(m => m.Length == 1).Select(m => m[0].ToString("0.000"))));
        if (made.Where(m => m.Length == 1).Select(m => m[0]).DefaultIfEmpty(1f).Max() is var sure && sure < 0.3f)
            return null;
        var points = new Vector3[478];
        for (int i = 0; i < points.Length; i++)
        {
            var at = patch.Out(new Vector2(all[i * 3], all[i * 3 + 1]) / size);
            points[i] = new Vector3(at.X, at.Y, all[i * 3 + 2] / size * patch.Side);
        }
        return points;
    }

    private static float[] Flat(Vector3[] cut)
    {
        var input = new float[cut.Length * 3];
        for (int i = 0; i < cut.Length; i++)
            (input[i * 3], input[i * 3 + 1], input[i * 3 + 2]) = (cut[i].X / 255f, cut[i].Y / 255f, cut[i].Z / 255f);
        return input;
    }

    private byte[] Parts(Photo photo, Patch area)
    {
        const int size = Seen.Fine, kinds = 6;
        float[] made = Run(_parts, Flat(photo.Cut(area, size)), 1, size, size, 3).Values.First();
        var part = new byte[size * size];
        for (int i = 0; i < part.Length; i++)
            for (int k = 1; k < kinds; k++)
                if (made[i * kinds + k] > made[i * kinds + part[i]])
                    part[i] = (byte)k;
        return part;
    }

    public void Dispose()
    {
        _find.Dispose();
        _points.Dispose();
        _parts.Dispose();
    }
}
