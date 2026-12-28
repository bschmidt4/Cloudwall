using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// The paths that whoever walks leaves in the grass. Each is a line of places with the way they were going there. wake.gdshaderinc parts the
/// blades to both sides of it, lays them the way they were run over, and lets them swing back up with time.
/// </summary>
public static class Wake
{
    /// <summary>Seconds until the last blade stands again.</summary>
    private const float Life = 3.8f;
    /// <summary>How many dots the picture is wide: one about the whole, then the paths one after another.</summary>
    private const int Wide = 64;
    /// <summary>How many places the path of the nearest one has, and those of all others.</summary>
    private const int Long = 19, Short = 6;
    /// <summary>Meters between places. Closer in turns.</summary>
    private const float Apart = 1.1f;
    /// <summary>How many meters away a path no longer matters.</summary>
    private const float Far = 20f;

    private struct Spot { public Vector3 At; public Vector2 Way; public float Age; }

    private sealed class Path
    {
        public readonly List<Spot> Spots = [];
        public Vector2 Way;
        public Vector3 Was;
        public float Size;
        public bool Seen;
        /// <summary>It is a thing that lies there. If there isn't room for all, feet come first.</summary>
        public bool Lies;
    }

    private static readonly Dictionary<ulong, Path> Paths = [];
    private static Image? _image;
    private static ImageTexture? _picture;

    /// <summary>Whether there is any grass that could be trodden down.</summary>
    public static bool On { get; private set; }

    public static void Begin()
    {
        Paths.Clear();
        _image ??= Image.CreateEmpty(Wide, 2, false, Image.Format.Rgbaf);
        _picture ??= ImageTexture.CreateFromImage(_image);
        RenderingServer.GlobalShaderParameterSet("wake", _picture);
        On = true;
    }

    /// <summary>Someone has their feet here in this picture.</summary>
    public static void Tread(ulong who, Vector3 at, float delta, float size = 1f)
    {
        if (!On)
            return;
        // New here, or put somewhere else
        if (!Paths.TryGetValue(who, out var path) || path.Was.DistanceTo(at) > 4f)
        {
            Paths[who] = path = new Path { Was = at, Size = size };
            path.Spots.Add(new Spot { At = at });
        }
        if (delta > 0f)
        {
            var speed = new Vector2(at.X - path.Was.X, at.Z - path.Was.Z) / delta;
            path.Way = path.Way.Lerp((speed / 5.5f).LimitLength(1.25f), 1f - MathF.Exp(-delta * 9f));
        }
        (path.Was, path.Seen) = (at, true);
        var here = new Spot { At = at, Way = path.Way };
        if (path.Spots.Count < 2)
            path.Spots.Add(here);
        path.Spots[0] = here;
        float gone = at.DistanceTo(path.Spots[1].At);
        if (gone > Apart || (gone > 0.22f && path.Spots[1].Way.Length() > 0.1f && MathF.Abs(path.Spots[1].Way.AngleTo(path.Way)) > 0.35f))
            path.Spots.Insert(0, here);
    }

    /// <summary>Something lies here in this picture, from one end to the other. The grass under it is pressed flat until it is gone.</summary>
    /// <param name="size">Twice as many meters as it reaches to its sides.</param>
    public static void Press(ulong who, Vector3 from, Vector3 to, float size)
    {
        if (!On)
            return;
        if (!Paths.TryGetValue(who, out var path))
            Paths[who] = path = new Path { Lies = true };
        (path.Was, path.Seen, path.Size) = (from, true, size);
        path.Spots.Clear();
        path.Spots.Add(new Spot { At = from });
        path.Spots.Add(new Spot { At = to });
    }

    /// <summary>Takes the paths on an island along with it.</summary>
    public static void Carry(Vector3 middle, float radius, Vector3 by)
    {
        foreach (var path in Paths.Values)
            if (new Vector2(path.Was.X - middle.X, path.Was.Z - middle.Z).Length() < radius)
                // Where they are now is told anew each time.
                for (int i = path.Seen ? 1 : 0; i < path.Spots.Count; i++)
                    path.Spots[i] = path.Spots[i] with { At = path.Spots[i].At + by };
    }

    /// <summary>Lets time pass, and tells the graphics card.</summary>
    /// <param name="eye">Where it matters most.</param>
    public static void Flow(float delta, Vector3 eye)
    {
        if (!On)
            return;
        foreach (var (who, path) in Paths.ToList())
        {
            // Whoever has gone leaves a path that fades where it ended.
            for (int i = path.Seen ? path.Lies ? path.Spots.Count : 1 : 0; i < path.Spots.Count; i++)
                path.Spots[i] = path.Spots[i] with { Age = path.Spots[i].Age + delta };
            path.Seen = false;
            while (path.Spots.Count > 0 && path.Spots[^1].Age > Life && (path.Spots.Count == 1 || path.Spots[^2].Age > Life))
                path.Spots.RemoveAt(path.Spots.Count - 1);
            if (path.Spots.Count == 0)
                Paths.Remove(who);
        }
        int at = 1;
        var box = new Rect2(eye.X, eye.Z, 0f, 0f);
        foreach (var path in Paths.Values.Where(p => p.Was.DistanceTo(eye) < Far).OrderBy(p => p.Lies).ThenBy(p => p.Was.DistanceSquaredTo(eye)))
        {
            int room = Math.Min(at == 1 ? Long : Short, Wide - 1 - at);
            if (room < 2)
                break;
            float along = 0f;
            for (int i = 0; i < Math.Min(path.Spots.Count, room); i++, at++)
            {
                var spot = path.Spots[i];
                if (i > 0)
                    along += spot.At.DistanceTo(path.Spots[i - 1].At);
                // A path longer than there is room for ends sooner, not all at once.
                float age = MathF.Max(spot.Age, path.Spots.Count > room - 2 ? Life * along / (Apart * (room - 1)) : 0f);
                _image!.SetPixel(at, 0, new Color(spot.At.X, spot.At.Y, spot.At.Z, age));
                _image.SetPixel(at, 1, new Color(spot.Way.X, spot.Way.Y, path.Size, path.Lies ? 1f : 0f));
                box = box.Expand(new Vector2(spot.At.X, spot.At.Z));
            }
            // The line breaks here.
            _image!.SetPixel(at++, 0, new Color(0f, 0f, 0f, 99f));
        }
        var middle = box.GetCenter();
        _image!.SetPixel(0, 0, new Color(middle.X, middle.Y, at > 1 ? box.Size.Length() / 2f + 2.6f : -1f, at));
        _picture!.Update(_image);
    }
}
