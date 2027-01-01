using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What is being worked on: a tree or boulder, a trunk or log, a block of rock, or something built.</summary>
public readonly record struct WorkKey(PropId? Prop = null, uint Object = 0, (uint Cellar, RockCell Cell)? Rock = null, uint Piece = 0);

public enum CrackLook : byte { Stump, Rock, Boards, Block }

/// <param name="Done">From 0 for whole to 1 for broken.</param>
public readonly record struct WorkSeen(WorkKey Key, CrackLook Look, float Done);

/// <summary>
/// How far along felling, cutting or breaking something is: a small stump or stone seen from above. Each hit drives its cracks further, and the
/// last one breaks it apart along them. Nothing is shown of what nobody has hit yet.
/// </summary>
public sealed partial class CrackIcon : Control
{
    private const float Radius = 17f, BreakSeconds = 0.75f, HitSeconds = 0.28f;
    private const int Cracks = 5;

    private readonly record struct Fill(Vector2[] Points, Color Color);
    private readonly record struct Line(Vector2[] Points, Color Color, float Width);
    private sealed record Shard(List<Fill> Fills, List<Line> Lines, Vector2 Middle, float Turn, float Speed);

    private readonly List<Fill> _fills = [];
    private readonly List<Line> _lines = [];
    private readonly List<Shard> _shards = [];
    /// <summary>From the heart to the rim, in the order around it, and when each begins to open.</summary>
    private readonly List<(Vector2[] Way, float Begins)> _cracks = [];
    private Vector2[] _rim = [];
    private static readonly Color Black = new(0.05f, 0.05f, 0.05f), White = new(0.98f, 0.98f, 0.96f);

    private WorkSeen? _seen;
    private (WorkKey, CrackLook)? _built;
    private float _done, _alpha, _hit = HitSeconds, _broken = -1f;

    /// <summary>It lets a little of the world through, all of it alike, and not more where its parts lie over each other.</summary>
    private const float Solid = 0.8f;
    private readonly CanvasGroup _whole = new() { FitMargin = 12f, ClearMargin = 12f };
    private readonly Node2D _face = new();

    public CrackIcon() => (MouseFilter, CustomMinimumSize, Visible) = (MouseFilterEnum.Ignore, new Vector2(44f, 44f), false);

    public override void _Ready()
    {
        AddChild(_whole);
        _whole.AddChild(_face);
        _face.Draw += () => Paint(_face);
    }

    /// <summary>Whether it can be seen, and how far its cracks should go. For tests.</summary>
    public (bool Shown, float Done) State => (Visible && _alpha > 0.5f, _seen?.Done ?? 0f);

    /// <summary>What is in front of the player, or null for nothing, or nothing that was hit. Call it in every picture.</summary>
    public void Show(WorkSeen? now)
    {
        // What just broke is seen to its end, unless they already hit something else.
        if (_broken >= 0f && (now == null || now.Value.Key == _seen?.Key))
            return;
        if (now is not { Done: > 0f } work)
        {
            _seen = null;
            return;
        }
        if (_built != (work.Key, work.Look))
        {
            Build(work.Look, work.Key.GetHashCode());
            _built = (work.Key, work.Look);
            _done = 0f;
        }
        if (_broken >= 0f)
            (_broken, _done) = (-1f, 0f);
        if (work.Done > (_seen?.Key == work.Key ? _seen.Value.Done : _done) + 0.001f)
            _hit = 0f;
        _seen = work;
    }

    /// <summary>The last hit: it comes apart.</summary>
    public void Break(WorkSeen last)
    {
        if (_built != (last.Key, last.Look))
        {
            Build(last.Look, last.Key.GetHashCode());
            _built = (last.Key, last.Look);
        }
        (_seen, _done, _broken, _alpha) = (last with { Done = 1f }, 1f, 0f, 1f);
    }

    public override void _Process(double delta)
    {
        float step = (float)delta;
        if (_broken >= 0f && (_broken += step) > BreakSeconds)
            (_broken, _seen, _built, _alpha) = (-1f, null, null, 0f);
        _alpha = Mathf.MoveToward(_alpha, _seen != null ? 1f : 0f, step * 6f);
        Visible = _alpha > 0f;
        if (!Visible)
            return;
        float fade = _broken >= 0f ? 1f - Mathf.SmoothStep(0.45f, 1f, _broken / BreakSeconds) : 1f;
        _whole.SelfModulate = new Color(1f, 1f, 1f, Solid * _alpha * fade);
        bool moves = _hit < HitSeconds || _broken >= 0f || _alpha < 1f;
        _hit += step;
        if (_seen is { } seen && _done != seen.Done)
            (_done, moves) = (Mathf.MoveToward(_done, seen.Done, step * 2.5f), true);
        if (moves || _hit < HitSeconds + 0.1f)
            _face.QueueRedraw();
    }

    // --- Shape ----------------------------------------------------------------------------------

    /// <summary>Everything is measured in radii, with the middle at 0.</summary>
    private void Build(CrackLook look, int seed)
    {
        var dice = new Random(seed);
        float Some(float most) => (dice.NextSingle() * 2f - 1f) * most;
        _fills.Clear();
        _lines.Clear();
        _shards.Clear();
        _cracks.Clear();
        float turn = dice.NextSingle() * Mathf.Tau;
        // Flat and white, with only as many lines as it takes to tell what it is.
        Vector2[] Circle(float far) => [.. Enumerable.Range(0, 48).Select(i => Vector2.FromAngle(i * Mathf.Tau / 48f) * far)];
        switch (look)
        {
            case CrackLook.Stump:
                _rim = Circle(1f);
                _lines.Add(new Line([.. Circle(0.58f), new Vector2(0.58f, 0f)], Black, 0.08f));
                break;
            case CrackLook.Rock:
                const int corners = 6;
                _rim = [.. Enumerable.Range(0, corners).Select(i => Vector2.FromAngle((i + Some(0.2f)) * Mathf.Tau / corners + turn) * (1f + Some(0.08f)))];
                break;
            default:
                // A square with round corners
                const float half = 0.88f, round = 0.2f;
                _rim = [.. Enumerable.Range(0, 4).SelectMany(c => Enumerable.Range(0, 6).Select(k => (Vector2.One * (half - round)).Rotated(c * Mathf.Pi / 2f) + Vector2.FromAngle(c * Mathf.Pi / 2f + k * Mathf.Pi / 10f) * round))];
                if (look == CrackLook.Boards)
                    foreach (float high in new[] { -half / 3f, half / 3f })
                        _lines.Add(new Line([new(-half, high), new(half, high)], Black, 0.08f));
                break;
        }
        _fills.Add(new Fill(_rim, White));

        var from = new Vector2(Some(0.08f), Some(0.08f));
        // Not one after the other around it
        int[] order = [.. Enumerable.Range(0, Cracks)];
        dice.Shuffle(order);
        var ends = new List<(Vector2 At, int Side)>();
        for (int i = 0; i < Cracks; i++)
        {
            var way = Vector2.FromAngle((i + Some(0.2f)) * Mathf.Tau / Cracks + turn);
            var (end, side) = Edge(from, way);
            ends.Add((end, side));
            var across = way.Orthogonal();
            float bend = Some(1f) < 0f ? -1f : 1f;
            _cracks.Add(([from, .. Enumerable.Range(1, 2).Select(k => from.Lerp(end, k / 3f) + across * (k == 1 ? bend : -bend) * 0.07f), end], 0.7f * order[i] / (Cracks - 1)));
        }
        for (int i = 0; i < Cracks; i++)
        {
            int next = (i + 1) % Cracks;
            var outline = new List<Vector2>(_cracks[i].Way);
            for (int k = ends[i].Side; k != ends[next].Side; k = (k + 1) % _rim.Length)
                outline.Add(_rim[(k + 1) % _rim.Length]);
            outline.AddRange(_cracks[next].Way.Skip(1).Reverse());
            Vector2[] part = [.. outline];
            var fills = new List<Fill> { _fills[0] with { Points = part } };
            foreach (var fill in _fills.Skip(1))
                fills.AddRange(Geometry2D.IntersectPolygons(part, fill.Points).Where(p => Area(p) > 0.002f).Select(p => fill with { Points = p }));
            var lines = _lines.SelectMany(line => Geometry2D.IntersectPolylineWithPolygon(line.Points, part).Where(p => p.Length > 1).Select(p => line with { Points = p })).ToList();
            _shards.Add(new Shard(fills, lines, part.Aggregate(Vector2.Zero, (sum, p) => sum + p) / part.Length, Some(2.6f), 0.8f + dice.NextSingle() * 0.7f));
        }
    }

    private static float Area(Vector2[] shape)
    {
        float sum = 0f;
        for (int i = 0; i < shape.Length; i++)
            sum += shape[i].Cross(shape[(i + 1) % shape.Length]);
        return MathF.Abs(sum) / 2f;
    }

    /// <summary>Where a line from inside leaves the rim, and after which of its corners.</summary>
    private (Vector2 At, int Side) Edge(Vector2 from, Vector2 way)
    {
        for (int i = 0; i < _rim.Length; i++)
            if (Geometry2D.SegmentIntersectsSegment(from, from + way * 3f, _rim[i], _rim[(i + 1) % _rim.Length]) is { VariantType: Variant.Type.Vector2 } at)
                return (at.AsVector2(), i);
        return (from + way, 0);
    }

    // --- Drawing --------------------------------------------------------------------------------

    private void Paint(CanvasItem on)
    {
        if (_rim.Length == 0)
            return;
        var middle = CustomMinimumSize / 2f;
        float hit = Math.Clamp(1f - _hit / HitSeconds, 0f, 1f);
        // It jumps with the blow and trembles.
        var shake = new Vector2(MathF.Sin(_hit * 95f), MathF.Cos(_hit * 78f)) * hit * hit * 2f;
        float scale = Radius * (1f + 0.13f * hit * hit);
        if (_broken >= 0f)
        {
            float t = _broken / BreakSeconds;
            foreach (var shard in _shards)
            {
                // Quick at first, then it falls.
                var away = shard.Middle.Normalized() * shard.Speed * (1f - MathF.Pow(1f - t, 2.5f)) * 0.8f + new Vector2(0f, 0.9f * t * t);
                on.DrawSetTransformMatrix(new Transform2D(0f, new Vector2(Radius, Radius), 0f, middle + (away + shard.Middle) * Radius) * new Transform2D(shard.Turn * t, Vector2.Zero) * new Transform2D(0f, -shard.Middle));
                Paint(on, shard.Fills, shard.Lines);
            }
            on.DrawSetTransformMatrix(Transform2D.Identity);
            return;
        }
        on.DrawSetTransform(middle + shake + new Vector2(0f, 1f), 0f, new Vector2(scale, scale) * 1.03f);
        on.DrawColoredPolygon(_rim, new Color(0f, 0f, 0f, 0.25f));
        on.DrawSetTransform(middle + shake, 0f, new Vector2(scale, scale));
        Paint(on, _fills, _lines);
        foreach (var (way, begins) in _cracks)
            Crack(on, way, begins, Black);
        on.DrawSetTransform(Vector2.Zero);
    }

    private static void Paint(CanvasItem on, List<Fill> fills, List<Line> lines)
    {
        foreach (var (points, color) in fills)
        {
            on.DrawColoredPolygon(points, color);
            // Smooth edges
            on.DrawPolyline([.. points, points[0]], color, 0.03f, true);
        }
        foreach (var (points, color, width) in lines)
            on.DrawPolyline(points, color, width, true);
    }

    /// <summary>A crack is widest in the middle of it all, and runs out to a point until it reaches the rim.</summary>
    private void Crack(CanvasItem on, Vector2[] way, float begins, Color color)
    {
        float open = Math.Clamp((_done - begins) / 0.3f, 0f, 1f);
        if (open <= 0f)
            return;
        float far = MathF.Pow(open, 0.7f) * (way.Length - 1), wide = 0.05f + 0.035f * open;
        float Wide(float at) => wide * (1f - at / far * (open >= 1f ? 0.45f : 1f));
        for (int i = 0; i < far; i++)
        {
            float end = MathF.Min(far, i + 1f);
            Vector2 a = way[i], b = way[i].Lerp(way[i + 1], end - i), across = (b - a).Normalized().Orthogonal();
            float from = Wide(i), to = Wide(end);
            if (to > 0.004f)
                on.DrawColoredPolygon([a + across * from, b + across * to, b - across * to, a - across * from], color);
            else
                on.DrawColoredPolygon([a + across * from, b, a - across * from], color);
            on.DrawCircle(a, from, color);
        }
    }
}
