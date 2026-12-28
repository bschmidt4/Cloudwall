using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.People;
using Godot;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>Someone seen right from the side: the edge of their face from the forehead to below the chin.</summary>
/// <param name="Edge">Up is above 0 and ahead is to the right, whichever way they look. About one high from the brows to the mouth.</param>
/// <param name="Sure">How much each part of the edge counts. Hair in front of the skin hides it.</param>
/// <param name="Eye">Where the eye is, and the corner of the mouth</param>
public sealed record Side(Photo Photo, Vector2[] Edge, float[] Sure, Vector2 Eye, Vector2 Mouth)
{
    /// <summary>How far a turned head has both eyes apart, as a share of the way down to the mouth. Seen right from the side they are at the same place.</summary>
    private const float Same = 0.42f;

    /// <summary>Null if nobody looks aside.</summary>
    /// <param name="marks">Both eyes, the tip of the nose, and both corners of the mouth</param>
    /// <param name="part">Tells what is at each point of a square part of the photo.</param>
    public static Side? Of(Photo photo, Vector2 middle, float large, Vector2[] marks, Func<Patch, byte[]> part)
    {
        var (eye, mouth) = ((marks[0] + marks[1]) / 2f, (marks[3] + marks[4]) / 2f);
        var down = mouth - eye;
        float scale = down.Length(), ahead = MathF.Sign((marks[2] - (eye + mouth) / 2f).X);
        if (scale < 12f || ahead == 0f || MathF.Abs((marks[0] - marks[1]).X) > scale * Same || (marks[2] - (eye + mouth) / 2f).X * ahead < scale * 0.2f)
            return null;
        var patch = new Patch(middle, large * 2.1f, 0f);
        byte[] all = part(patch);
        const int fine = Seen.Fine;
        var edge = new List<Vector2>();
        var sure = new List<float>();
        for (int y = 0; y < fine; y++)
        {
            float at = patch.Out(new Vector2(0f, (y + 0.5f) / fine)).Y;
            // From above the brows to a little below the chin
            if (at < eye.Y - scale * 0.8f || at > mouth.Y + scale * 0.85f)
                continue;
            // From ahead, where the person begins. Skin and clothes are sometimes mistaken for each other from the side, but hardly ever for what is behind.
            int found = -1;
            for (int i = 0; i < fine - 6 && found < 0; i++)
            {
                int run = 0;
                while (run < 6 && (Eyes.Kind)all[y * fine + At(i + run)] != Eyes.Kind.Nothing)
                    run++;
                if (run == 6)
                    found = i;
            }
            if (found < 1)
                continue;
            bool hidden = Enumerable.Range(0, 6).Count(i => (Eyes.Kind)all[y * fine + At(found + i)] == Eyes.Kind.Hair) > 1;
            var place = patch.Out(new Vector2(At(found) + (ahead > 0f ? 1f : 0f), y + 0.5f) / fine);
            edge.Add(new Vector2((place.X - eye.X) * ahead, eye.Y - place.Y) / scale);
            sure.Add(hidden ? 0f : 1f);
        }
        // Finer than the parts are: where the photo itself changes most across the edge
        for (int i = 0; i < edge.Count; i++)
        {
            Vector2 There(float off) => new(eye.X + (edge[i].X + off) * scale * ahead, eye.Y - edge[i].Y * scale);
            float best = 0f, move = 0f;
            for (float off = -0.045f; off <= 0.045f; off += 0.005f)
            {
                float step = (photo.At(There(off + 0.012f)) - photo.At(There(off - 0.012f))).Length() * (1f - MathF.Abs(off) * 8f);
                if (step > best)
                    (best, move) = (step, off);
            }
            if (best > 25f)
                edge[i] += new Vector2(move, 0f);
        }
        // Whole pieces far behind what is above and below them are holes in what was seen.
        var steady = edge.Select((_, i) => edge.Skip(Math.Max(0, i - 14)).Take(29).Select(p => p.X).Order().ToArray()).Select(x => x[x.Length / 2]).ToArray();
        for (int i = 0; i < edge.Count; i++)
            if (edge[i].X < steady[i] - 0.27f && edge[i].Y > -1.15f)
                sure[i] = 0f;
        // Single lines that jump out are mistakes.
        var smooth = edge.Select((e, i) => new Vector2(edge.Skip(Math.Max(0, i - 2)).Take(5).Select(p => p.X).Order().ElementAt(Math.Min(5, edge.Count - Math.Max(0, i - 2)) / 2), e.Y)).ToArray();
        return smooth.Length < 40 ? null : new Side(photo, smooth, [.. sure], Vector2.Zero, new Vector2(down.X * ahead, -down.Y) / scale);

        int At(int fromAhead) => ahead > 0f ? fine - 1 - fromAhead : fromAhead;
    }

    public const int Many = 60;
    private (Vector2 At, float Slope, float Sure)[]? _points;
    /// <summary>Places on the edge, evenly from above the brows to the chin, with how steep it is there and how much they count.</summary>
    public (Vector2 At, float Slope, float Sure)[] Points => _points ??= Pick();

    private (Vector2, float, float)[] Pick()
    {
        // Below the chin it turns back to the neck.
        float lips = Edge.Where(e => MathF.Abs(e.Y - Mouth.Y) < 0.12f).Select(e => e.X).DefaultIfEmpty(0f).Max();
        int end = Edge.Length;
        for (int i = 0; i < Edge.Length && end == Edge.Length; i++)
            if (Edge[i].Y < Mouth.Y - 0.25f && Edge[i].X < lips - 0.42f)
                end = i;
        return [.. Enumerable.Range(0, Many).Select(k =>
        {
            int i = Math.Min(end - 1, k * end / Many);
            var (c, d) = (Edge[Math.Max(0, i - 3)], Edge[Math.Min(end - 1, i + 3)]);
            return (Edge[i], (c.X - d.X) / MathF.Max(1e-3f, c.Y - d.Y), Sure[i]);
        })];
    }

    private static Vector3[]? _line;
    /// <summary>Places on the plain head along the middle of the face, from the forehead to below the chin.</summary>
    public static Vector3[] Line => _line ??= Trace();

    private static Vector3[] Trace()
    {
        var plain = BaseBody.Plain;
        var line = new List<Vector3>();
        for (float y = 0.27f; y > -0.275f; y -= 0.01f)
        {
            float ahead = 0f;
            for (int i = 0; i < plain.Corners.Length; i += 3)
                if (PlainHead.Hit(new Vector3(0.0005f, y, 1f), Vector3.Forward, plain.Points[plain.Corners[i]], plain.Points[plain.Corners[i + 1]], plain.Points[plain.Corners[i + 2]]) is { } far)
                    ahead = MathF.Max(ahead, 1f - far);
            if (ahead > 0f)
                line.Add(new Vector3(0f, y, ahead));
        }
        return [.. line];
    }
}
