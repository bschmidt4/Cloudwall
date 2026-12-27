using System.Globalization;
using System.Numerics;

namespace Cloudwall.Shared.World;

/// <summary>One way along the old roads, from one place to another.</summary>
public sealed class RoadWay(int from, int to, Vector2[] points)
{
    private readonly float[] _along = Measure(points);

    /// <summary>The numbers of the places at both ends.</summary>
    public int From { get; } = from;
    public int To { get; } = to;
    public IReadOnlyList<Vector2> Points => points;
    public float Length => _along[^1];

    private static float[] Measure(Vector2[] points)
    {
        var along = new float[points.Length];
        for (int i = 1; i < points.Length; i++)
            along[i] = along[i - 1] + Vector2.Distance(points[i - 1], points[i]);
        return along;
    }

    /// <summary>Where one is after so many meters.</summary>
    public Vector2 At(float along)
    {
        int i = Array.BinarySearch(_along, along);
        if (i < 0)
            i = ~i;
        if (i <= 0 || i >= points.Length)
            return points[Math.Clamp(i, 0, points.Length - 1)];
        return Vector2.Lerp(points[i - 1], points[i], (along - _along[i - 1]) / MathF.Max(0.001f, _along[i] - _along[i - 1]));
    }

    /// <summary>How far along the nearest place on it is.</summary>
    /// <param name="near">Only looks this far before and after <paramref name="about"/>, because a way may come back to where it was.</param>
    public float Nearest(Vector2 at, float about, float near)
    {
        float best = float.MaxValue, along = about;
        for (float s = MathF.Max(0f, about - near); s <= MathF.Min(Length, about + near); s += 1f)
            if (Vector2.DistanceSquared(At(s), at) is var d && d < best)
                (best, along) = (d, s);
        return along;
    }
}

/// <summary>A place where hostile people live.</summary>
/// <param name="Turn">Which way it opens, as the angle of <see cref="Sim.CampPlan.Of"/>.</param>
/// <param name="Size">0 to 2.</param>
public readonly record struct CampSite(Vector2 At, float Turn, int Size);

/// <summary>
/// The old roads of a land as ways between places, and where hostile people have their camps. Made by tools/Cloudwall.WorldGen from the map,
/// for whoever lives there by themselves.
/// </summary>
public sealed class RoadMap
{
    public ulong Land { get; private init; }
    public IReadOnlyList<Landmark> Places { get; private init; } = [];
    /// <summary>The first of the places are the start points of the land.</summary>
    public int Starts { get; private init; }
    public IReadOnlyList<RoadWay> Ways { get; private init; } = [];
    public IReadOnlyList<CampSite> Camps { get; private init; } = [];

    public static RoadMap Create(ulong land, IReadOnlyList<Landmark> places, int starts, IReadOnlyList<RoadWay> ways, IReadOnlyList<CampSite>? camps = null) => new() { Land = land, Places = places, Starts = starts, Ways = ways, Camps = camps ?? [] };

    /// <summary>One line for the land, then one for each place, camp and way. Points are in tenths of a meter, each measured from the one before.</summary>
    public string Write()
    {
        var text = new System.Text.StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"roads {Land:x16} {Starts}\n");
        foreach (var p in Places)
            text.Append(CultureInfo.InvariantCulture, $"place {p.X:0.#} {p.Z:0.#} {p.Name}\n");
        foreach (var c in Camps)
            text.Append(CultureInfo.InvariantCulture, $"camp {c.At.X:0.#} {c.At.Y:0.#} {c.Turn:0.##} {c.Size}\n");
        foreach (var w in Ways)
        {
            text.Append(CultureInfo.InvariantCulture, $"way {w.From} {w.To}");
            (int x, int z) = (0, 0);
            foreach (var p in w.Points)
            {
                (int nx, int nz) = ((int)MathF.Round(p.X * 10f), (int)MathF.Round(p.Y * 10f));
                text.Append(CultureInfo.InvariantCulture, $" {nx - x} {nz - z}");
                (x, z) = (nx, nz);
            }
            text.Append('\n');
        }
        return text.ToString();
    }

    public static RoadMap Read(string text)
    {
        ulong land = 0;
        int starts = 0;
        var places = new List<Landmark>();
        var ways = new List<RoadWay>();
        var camps = new List<CampSite>();
        static float Number(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = line.Split(' ');
            switch (parts[0])
            {
                case "roads":
                    (land, starts) = (ulong.Parse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
                    break;
                case "place":
                    places.Add(new Landmark(string.Join(' ', parts[3..]), Number(parts[1]), Number(parts[2])));
                    break;
                case "camp":
                    camps.Add(new CampSite(new Vector2(Number(parts[1]), Number(parts[2])), Number(parts[3]), Math.Clamp(int.Parse(parts[4], CultureInfo.InvariantCulture), 0, 2)));
                    break;
                case "way":
                    var points = new Vector2[(parts.Length - 3) / 2];
                    var at = Vector2.Zero;
                    for (int i = 0; i < points.Length; i++)
                        points[i] = (at += new Vector2(Number(parts[3 + i * 2]), Number(parts[4 + i * 2]))) / 10f;
                    ways.Add(new RoadWay(int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture), points));
                    break;
                default:
                    throw new InvalidDataException($"The roads can't be read: {line[..Math.Min(line.Length, 40)]}");
            }
        }
        return new RoadMap { Land = land, Places = places, Starts = starts, Ways = ways, Camps = camps };
    }
}
