using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.World;

/// <summary>Where the ground rises from a tick on, how far around that, and how high at most by then.</summary>
public readonly record struct LandStamp(uint Tick, Vector2 At, float Radius, float Height);

/// <summary>
/// Ground that rises in one piece, because something is built on it or below it that can't bend. It gets as high as the ground around it on average,
/// so that a house ends up on a terrace of the hill.
/// </summary>
/// <param name="Rects">All of it, which may overlap.</param>
/// <param name="Buildings">What stands on it, and <paramref name="Cellars"/> what is below. They rise along.</param>
public sealed record LandBlock(GroundRect[] Rects, uint[] Buildings, uint[] Cellars)
{
    internal readonly List<(int X, int Z, Landrise.Point Point)> Points = [];
    internal int Risen;
    /// <summary>How far it rose just now, in meters.</summary>
    public float Delta { get; internal set; }

    public bool Covers(float x, float z)
    {
        int ix = (int)MathF.Round(x), iz = (int)MathF.Round(z);
        return Array.Exists(Rects, r => ix >= r.MinX && ix <= r.MaxX && iz >= r.MinZ && iz <= r.MaxZ);
    }

    public void Write(PacketWriter w)
    {
        w.VarUInt((uint)Rects.Length);
        foreach (var r in Rects)
        {
            w.UInt32((uint)r.MinX);
            w.UInt32((uint)r.MinZ);
            w.VarUInt((uint)(r.MaxX - r.MinX));
            w.VarUInt((uint)(r.MaxZ - r.MinZ));
        }
        foreach (uint[] ids in (uint[][])[Buildings, Cellars])
        {
            w.VarUInt((uint)ids.Length);
            foreach (uint id in ids)
                w.VarUInt(id);
        }
    }

    /// <summary>Returns null if the message is damaged.</summary>
    public static LandBlock? Read(ref PacketReader r)
    {
        const int most = 1000;
        var rects = new List<GroundRect>();
        for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
        {
            int x = (int)r.UInt32(), z = (int)r.UInt32();
            uint wide = r.VarUInt(), deep = r.VarUInt();
            if (wide > most || deep > most || rects.Count > most)
                return null;
            rects.Add(new GroundRect(x, z, x + (int)wide, z + (int)deep));
        }
        var ids = new List<uint>[] { [], [] };
        foreach (var list in ids)
            for (uint n = r.VarUInt(); n > 0 && !r.Failed; n--)
                list.Add(r.VarUInt());
        return r.Failed ? null : new LandBlock([.. rects], [.. ids[0]], [.. ids[1]]);
    }
}

/// <summary>
/// Ground that someone raises. The server says where and when. Everybody works out the rest in the same way, tick by tick, so that whoever stands
/// on it rides up without a hitch.
/// </summary>
/// <param name="level">For a bridge, how high its top is. NaN for hills and walls, which rise from whatever ground there is.</param>
public sealed class Landrise(TerrainMap map, uint id, float level = float.NaN)
{
    /// <summary>The narrowest and widest that one place rises, measured from its middle.</summary>
    public const float Narrow = 7f, Broad = 25f;
    /// <summary>How high a narrow wall gets, and a broad hill, and how far up from below a bridge may come.</summary>
    public const float WallHeight = 10f, HillHeight = 15f, BridgeHeight = 25f;
    /// <summary>The ground moves every few ticks, by this many meters a second at most.</summary>
    public const uint Every = 2;
    private const float Fastest = 5f;
    /// <summary>Raising the same place again and again ends here, measured from how the world was made.</summary>
    private const int Most = 60 * 64;
    private const int MostAtOnce = (int)(Fastest * 64 * Every / SimConfig.TickRate);

    internal sealed class Point
    {
        /// <summary>How much the ground was changed there before.</summary>
        public required int Before;
        /// <summary>How far it rises in the end, in steps, if this is a bridge.</summary>
        public required int Gap;
        /// <summary>Which part of the full height it gets, from 0 to 1.</summary>
        public float Share;
        /// <summary>How far it has risen, in steps.</summary>
        public int Risen;
        public LandBlock? Block;
        /// <summary>How far it rose in one go last, in steps, and when that was.</summary>
        public int Step, StepIn;
    }

    private readonly Dictionary<(int X, int Z), Point> _points = [];
    private readonly Queue<(uint Tick, LandStamp? Stamp, LandBlock? Block)> _stamps = [];
    private readonly List<LandBlock> _blocks = [];
    /// <summary>What rises in one piece.</summary>
    public IReadOnlyList<LandBlock> Blocks => _blocks;
    private float _height;
    private uint _played;
    private uint? _ends;
    private int _plays;
    private bool _busy;

    public uint Id => id;
    public float Level => level;
    public bool Bridges => !float.IsNaN(level);
    /// <summary>Whether nothing moves any more, and nothing will.</summary>
    public bool Over { get; private set; }
    /// <summary>All the ground that it has touched.</summary>
    public GroundRect Touched { get; private set; } = Nothing;
    /// <summary>Where it rose last.</summary>
    public Vector2 At { get; private set; }

    private static GroundRect Nothing => new(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);

    /// <summary>Lets the ground rise at one more place. They must come in order.</summary>
    public void Add(in LandStamp stamp)
    {
        // It rumbles there before anything rises.
        if (_height == 0f)
            At = stamp.At;
        _stamps.Enqueue((stamp.Tick, stamp, null));
    }

    /// <summary>From a tick on, this rises in one piece. It must come before the first stamp that reaches it.</summary>
    public void Add(uint tick, LandBlock block) => _stamps.Enqueue((tick, null, block));

    /// <summary>Lets no more ground begin to rise from a tick on. What has begun still gets as high as it should.</summary>
    public void End(uint tick) => _ends ??= tick;

    /// <summary>Which part of the full height the ground gets this far from the middle. Broad ones have flanks that people can walk up, narrow ones are walls.</summary>
    public static float ShareAt(float away, float radius)
    {
        float flat = 0.35f - 0.2f * Math.Clamp((radius - Narrow) / (Broad - Narrow), 0f, 1f), t = Math.Clamp((away / radius - flat) / (1f - flat), 0f, 1f);
        return 1f - 0.5f * t - 0.5f * t * t * (3f - 2f * t);
    }

    /// <summary>How far the ground has risen at a place.</summary>
    public float RisenAt(float x, float z) => _points.TryGetValue(((int)MathF.Round(x), (int)MathF.Round(z)), out var p) ? p.Risen / 64f : 0f;

    /// <summary>How high the ground was before.</summary>
    public float GroundBefore(float x, float z) => map.StandingHeightAt(x, z) - RisenAt(x, z);

    /// <summary>Lets time pass up to a tick.</summary>
    /// <param name="builds">What is built there. All that stands on ground that rises in one piece is lifted along.</param>
    /// <returns>The ground that changed.</returns>
    public GroundRect Play(uint tick, BuildingMap? builds = null)
    {
        var all = Nothing;
        _plays++;
        foreach (var block in _blocks)
            block.Delta = 0f;
        if (_played == 0)
            _played = (_stamps.Count > 0 ? _stamps.Peek().Tick : tick + 1) - 1;
        while (_played < tick && !Over)
        {
            _played++;
            while (_stamps.Count > 0 && _stamps.Peek().Tick <= _played)
                if (_stamps.Dequeue() is { Stamp: var stamp, Block: var block } && block != null)
                    Begin(block);
                else
                    Begin(stamp!.Value);
            if (_played % Every != 0)
                continue;
            var rect = Rise(builds);
            all = Join(all, rect);
            Over = !_busy && _stamps.Count == 0 && _ends <= _played;
        }
        Touched = Join(Touched, all);
        // Trees follow it roughly at first, as it takes long to draw them anew.
        if (!all.Empty)
            map.Lifted(all, 0.3f);
        if (Over && !Touched.Empty)
            map.Flora.Follow(Touched, 0f);
        return all;
    }

    /// <summary>
    /// How high someone or something is after the ground rose, given where it was. What is in a house or cellar rises with that, and what stands
    /// anywhere else with the ground below it.
    /// </summary>
    /// <param name="was">How high the ground was there before, see <see cref="TerrainMap.StandingHeightAt"/>.</param>
    public float Carry(Vector3 feet, float was, BuildingMap? builds)
    {
        const float below = 9f, above = 1f, over = 1.5f;
        foreach (var block in _blocks)
            if (block.Delta > 0f && block.Covers(feet.X, feet.Z))
            {
                bool inside = feet.Y > was - below && feet.Y < was + above;
                foreach (uint id in block.Buildings)
                    inside |= feet.Y > was - below && builds?.Buildings.GetValueOrDefault(id) is { } house && feet.Y < house.Top - block.Delta + over;
                return inside ? feet.Y + block.Delta : feet.Y;
            }
        return feet.Y > was - TerrainMap.StandingSlack && map.StandingHeightAt(feet.X, feet.Z) is var ground && ground > feet.Y ? ground : feet.Y;
    }

    /// <summary>The same for something that lies or stands around, given how high the ground is there now.</summary>
    public float CarryThing(Vector3 at, float now, BuildingMap? builds)
    {
        const float sunk = 1f;
        foreach (var block in _blocks)
            if (block.Covers(at.X, at.Z))
                return Carry(at, now - block.Delta, builds);
        return _points.TryGetValue(((int)MathF.Round(at.X), (int)MathF.Round(at.Z)), out var p) && p.StepIn == _plays && p.Step / 64f is var up && at.Y > now - up - sunk ? at.Y + up : at.Y;
    }

    private static GroundRect Join(in GroundRect a, in GroundRect b) => new(Math.Min(a.MinX, b.MinX), Math.Min(a.MinZ, b.MinZ), Math.Max(a.MaxX, b.MaxX), Math.Max(a.MaxZ, b.MaxZ));

    /// <summary>The point of the ground there, or null where it never moves: beyond the land, and at its very edge, which the cliffs hold.</summary>
    private Point? PointAt(int x, int z)
    {
        if (_points.TryGetValue((x, z), out var p))
            return p;
        if (!map.Land.IsLand(x, z) || map.Land.IsBedrock(x, z))
            return null;
        int before = map.ChangeAt(x, z);
        int gap = Bridges ? (int)(64f * Math.Clamp(level - map.Land.HeightAt(x, z) - before / 64f, 0f, BridgeHeight)) : 0;
        return _points[(x, z)] = new Point { Before = before, Gap = gap };
    }

    private void Begin(LandBlock block)
    {
        _blocks.Add(block);
        foreach (var r in block.Rects)
            for (int z = r.MinZ; z <= r.MaxZ; z++)
                for (int x = r.MinX; x <= r.MaxX; x++)
                    if (PointAt(x, z) is { Block: null } p)
                    {
                        // If some of it rose already, it goes on from there.
                        (p.Before, p.Risen, p.Block) = (p.Before + p.Risen, 0, block);
                        block.Points.Add((x, z, p));
                    }
    }

    private void Begin(in LandStamp stamp)
    {
        (At, _height, _busy) = (stamp.At, MathF.Max(_height, stamp.Height), true);
        int reach = (int)MathF.Ceiling(stamp.Radius), cx = (int)MathF.Round(stamp.At.X), cz = (int)MathF.Round(stamp.At.Y);
        for (int z = cz - reach; z <= cz + reach; z++)
            for (int x = cx - reach; x <= cx + reach; x++)
            {
                float share = ShareAt(Vector2.Distance(new(x, z), stamp.At), stamp.Radius);
                if (share <= 0f)
                    continue;
                if (PointAt(x, z) is { } p)
                    p.Share = MathF.Max(p.Share, share);
            }
    }

    private GroundRect Rise(BuildingMap? builds)
    {
        int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
        if (!_busy)
            return Nothing;
        _busy = false;
        float full = _height * 64f;
        int Goal(Point p) => Math.Min((int)(p.Share * (Bridges ? p.Gap : full)), Math.Max(0, Most - p.Before));
        void Set(int x, int z, Point p, int risen)
        {
            (p.Step, p.StepIn, p.Risen) = ((p.StepIn == _plays ? p.Step : 0) + risen - p.Risen, _plays, risen);
            map.SetChange(x, z, (short)(p.Before + risen));
            (minX, minZ, maxX, maxZ) = (Math.Min(minX, x), Math.Min(minZ, z), Math.Max(maxX, x), Math.Max(maxZ, z));
        }
        foreach (var ((x, z), p) in _points)
        {
            if (p.Block != null || Goal(p) is var target && target <= p.Risen)
                continue;
            Set(x, z, p, Math.Min(target, p.Risen + MostAtOnce));
            _busy |= p.Risen < target;
        }
        foreach (var block in _blocks)
        {
            long sum = 0;
            foreach (var (_, _, p) in block.Points)
                sum += Goal(p);
            int target = block.Points.Count == 0 ? 0 : (int)(sum / block.Points.Count), step = Math.Min(target - block.Risen, MostAtOnce);
            if (step <= 0)
                continue;
            block.Risen += step;
            _busy |= block.Risen < target;
            foreach (var (x, z, p) in block.Points)
                Set(x, z, p, block.Risen);
            float up = step / 64f;
            block.Delta += up;
            foreach (uint id in block.Cellars)
                map.LiftCellar(id, up);
            foreach (uint id in block.Buildings)
                builds?.Lift(id, up);
        }
        return new GroundRect(minX, minZ, maxX, maxZ);
    }
}
