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
    private const float Radius = 30f, BreakSeconds = 0.75f, HitSeconds = 0.28f;
    private const int Cracks = 7;

    private readonly record struct Fill(Vector2[] Points, Color Color);
    private readonly record struct Line(Vector2[] Points, Color Color, float Width);
    private sealed record Shard(List<Fill> Fills, List<Line> Lines, Vector2 Middle, float Turn, float Speed);

    private readonly List<Fill> _fills = [];
    private readonly List<Line> _lines = [];
    private readonly List<Shard> _shards = [];
    /// <summary>From the heart to the rim, in the order around it, and when each begins to open.</summary>
    private readonly List<(Vector2[] Way, float Begins)> _cracks = [];
    private Vector2[] _rim = [];
    private Color _dark, _pale;

    private WorkSeen? _seen;
    private (WorkKey, CrackLook)? _built;
    private float _done, _alpha, _hit = HitSeconds, _broken = -1f;

    public CrackIcon() => (MouseFilter, CustomMinimumSize, Visible) = (MouseFilterEnum.Ignore, new Vector2(76f, 76f), false);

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
        bool moves = _hit < HitSeconds || _broken >= 0f || _alpha < 1f;
        _hit += step;
        if (_seen is { } seen && _done != seen.Done)
            (_done, moves) = (Mathf.MoveToward(_done, seen.Done, step * 2.5f), true);
        if (moves || _hit < HitSeconds + 0.1f)
            QueueRedraw();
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
        Vector2[] Ring(float far, float uneven, Vector2 at = default) => [.. Enumerable.Range(0, 48).Select(i => i * Mathf.Tau / 48f)
            .Select(a => at + Vector2.FromAngle(a) * far * (1f + uneven * (0.6f * MathF.Sin(3f * a + turn) + 0.4f * MathF.Sin(5f * a + turn * 2f))))];
        // Pushed in a little here and there, as nothing is cut straight
        Vector2[] Square(float half, float uneven) => [.. new Vector2[] { new(-1, -0.8f), new(-0.8f, -1), new(0, -1), new(0.8f, -1), new(1, -0.8f), new(1, 0), new(1, 0.8f), new(0.8f, 1), new(0, 1), new(-0.8f, 1), new(-1, 0.8f), new(-1, 0) }
            .Select(p => p * half + new Vector2(Some(uneven), Some(uneven)))];
        Vector2[] Grown(Vector2[] shape, float by, Vector2 to = default) => [.. shape.Select(p => p * by + to)];
        Vector2[] Closed(Vector2[] shape) => [.. shape, shape[0]];
        switch (look)
        {
            case CrackLook.Stump:
                var heart = new Vector2(Some(0.1f), Some(0.1f));
                _rim = Ring(1f, 0.05f);
                _fills.Add(new Fill(_rim, new Color(0.33f, 0.21f, 0.13f)));
                _fills.Add(new Fill(Grown(_rim, 0.87f), new Color(0.90f, 0.73f, 0.48f)));
                _fills.Add(new Fill(Ring(0.52f, 0.06f, heart * 0.6f), new Color(0.85f, 0.65f, 0.40f)));
                _fills.Add(new Fill(Ring(0.2f, 0.08f, heart), new Color(0.74f, 0.52f, 0.30f)));
                foreach (float far in new[] { 0.34f, 0.52f, 0.68f, 0.79f })
                    _lines.Add(new Line(Closed(Ring(far, 0.06f, heart * (1f - far))), new Color(0.62f, 0.42f, 0.24f, 0.75f), 0.035f));
                (_dark, _pale) = (new Color(0.15f, 0.08f, 0.04f), new Color(1f, 0.90f, 0.70f, 0.8f));
                break;
            case CrackLook.Rock:
                int corners = 10;
                _rim = [.. Enumerable.Range(0, corners).Select(i => Vector2.FromAngle((i + Some(0.25f)) * Mathf.Tau / corners + turn) * (0.96f + Some(0.1f)))];
                _fills.Add(new Fill(_rim, new Color(0.40f, 0.42f, 0.46f)));
                _fills.Add(new Fill(Grown(_rim, 0.84f, new Vector2(-0.05f, -0.07f)), new Color(0.58f, 0.60f, 0.64f)));
                _fills.Add(new Fill(Grown(_rim, 0.5f, new Vector2(-0.12f, -0.17f)), new Color(0.70f, 0.72f, 0.75f)));
                (_dark, _pale) = (new Color(0.11f, 0.12f, 0.15f), new Color(0.90f, 0.92f, 0.95f, 0.7f));
                break;
            case CrackLook.Boards:
                _rim = Square(0.9f, 0.03f);
                _fills.Add(new Fill(_rim, new Color(0.42f, 0.27f, 0.16f)));
                for (int i = 0; i < 3; i++)
                {
                    float top = -0.83f + i * 0.565f, tone = 1f + Some(0.07f);
                    _fills.Add(new Fill([new(-0.82f, top), new(0.82f, top + Some(0.02f)), new(0.82f, top + 0.52f), new(-0.82f, top + 0.52f)], new Color(0.80f * tone, 0.60f * tone, 0.37f * tone)));
                    for (int k = 1; k < 3; k++)
                        _lines.Add(new Line([new(-0.78f, top + 0.17f * k), new(-0.2f, top + 0.17f * k + Some(0.04f)), new(0.3f, top + 0.17f * k + Some(0.04f)), new(0.78f, top + 0.17f * k)], new Color(0.58f, 0.39f, 0.22f, 0.7f), 0.03f));
                }
                (_dark, _pale) = (new Color(0.15f, 0.08f, 0.04f), new Color(1f, 0.90f, 0.70f, 0.8f));
                break;
            default:
                _rim = Square(0.9f, 0.04f);
                _fills.Add(new Fill(_rim, new Color(0.38f, 0.39f, 0.42f)));
                _fills.Add(new Fill(Grown(_rim, 0.86f, new Vector2(-0.03f, -0.04f)), new Color(0.63f, 0.63f, 0.63f)));
                _fills.Add(new Fill(Grown(_rim, 0.62f, new Vector2(-0.05f, -0.07f)), new Color(0.70f, 0.70f, 0.69f)));
                (_dark, _pale) = (new Color(0.11f, 0.12f, 0.15f), new Color(0.90f, 0.92f, 0.95f, 0.7f));
                break;
        }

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
            float side1 = Some(1f) < 0f ? -1f : 1f;
            _cracks.Add(([from, .. Enumerable.Range(1, 4).Select(k => from.Lerp(end, k / 5f) + across * (k % 2 == 0 ? side1 : -side1) * (0.02f + 0.05f * dice.NextSingle()) * MathF.Min(1f, k / 2f)), end], 0.7f * order[i] / (Cracks - 1)));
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

    public override void _Draw()
    {
        if (_rim.Length == 0)
            return;
        var middle = CustomMinimumSize / 2f;
        float hit = Math.Clamp(1f - _hit / HitSeconds, 0f, 1f);
        // It jumps with the blow and trembles.
        var shake = new Vector2(MathF.Sin(_hit * 95f), MathF.Cos(_hit * 78f)) * hit * hit * 3f;
        float scale = Radius * (1f + 0.13f * hit * hit);
        if (_broken >= 0f)
        {
            float t = _broken / BreakSeconds, fade = 1f - Mathf.SmoothStep(0.45f, 1f, t);
            foreach (var shard in _shards)
            {
                // Quick at first, then it falls.
                var away = shard.Middle.Normalized() * shard.Speed * (1f - MathF.Pow(1f - t, 2.5f)) * 0.8f + new Vector2(0f, 0.9f * t * t);
                DrawSetTransformMatrix(new Transform2D(0f, new Vector2(Radius, Radius), 0f, middle + (away + shard.Middle) * Radius) * new Transform2D(shard.Turn * t, Vector2.Zero) * new Transform2D(0f, -shard.Middle));
                Paint(shard.Fills, shard.Lines, fade);
            }
            DrawSetTransformMatrix(Transform2D.Identity);
            return;
        }
        DrawSetTransform(middle + new Vector2(0f, 2f), 0f, new Vector2(scale, scale) * 1.09f);
        DrawColoredPolygon(_rim, new Color(0f, 0f, 0f, 0.4f * _alpha));
        DrawSetTransform(middle + shake, 0f, new Vector2(scale, scale));
        Paint(_fills, _lines, _alpha);
        // First the lit edge of each and then the dark, or one would be drawn over another where they meet.
        foreach (var (way, begins) in _cracks)
            Crack(way, begins, _pale with { A = _pale.A * _alpha }, new Vector2(0.022f, 0.03f));
        foreach (var (way, begins) in _cracks)
            Crack(way, begins, _dark with { A = _alpha }, default);
        DrawSetTransform(Vector2.Zero);
    }

    private void Paint(List<Fill> fills, List<Line> lines, float alpha)
    {
        foreach (var (points, color) in fills)
        {
            var now = color with { A = color.A * alpha };
            DrawColoredPolygon(points, now);
            // Smooth edges
            if (alpha >= 1f)
                DrawPolyline([.. points, points[0]], now, 0.03f, true);
        }
        foreach (var (points, color, width) in lines)
            DrawPolyline(points, color with { A = color.A * alpha }, width, true);
    }

    /// <summary>A crack is widest in the middle of it all, and runs out to a point until it reaches the rim.</summary>
    private void Crack(Vector2[] way, float begins, Color color, Vector2 aside)
    {
        float open = Math.Clamp((_done - begins) / 0.3f, 0f, 1f);
        if (open <= 0f)
            return;
        float far = MathF.Pow(open, 0.7f) * (way.Length - 1), wide = 0.032f + 0.034f * open + 0.02f * _done;
        float Wide(float at) => wide * (1f - at / far * (open >= 1f ? 0.45f : 1f));
        for (int i = 0; i < far; i++)
        {
            float end = MathF.Min(far, i + 1f);
            Vector2 a = way[i] + aside, b = way[i].Lerp(way[i + 1], end - i) + aside, across = (b - a).Normalized().Orthogonal();
            float from = Wide(i), to = Wide(end);
            if (to > 0.004f)
                DrawColoredPolygon([a + across * from, b + across * to, b - across * to, a - across * from], color);
            else
                DrawColoredPolygon([a + across * from, b, a - across * from], color);
            DrawCircle(a, from, color);
        }
    }
}
