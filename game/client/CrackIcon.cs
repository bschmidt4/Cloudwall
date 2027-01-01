using System;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>What is being worked on: a tree or boulder, a trunk or log, a block of rock, or something built.</summary>
public readonly record struct WorkKey(PropId? Prop = null, uint Object = 0, (uint Cellar, RockCell Cell)? Rock = null, uint Piece = 0);

/// <summary>Wood is round, rock has corners, and what people built is square.</summary>
public enum CrackLook : byte { Stump, Rock, Block }

/// <param name="Done">From 0 for whole to 1 for broken.</param>
public readonly record struct WorkSeen(WorkKey Key, CrackLook Look, float Done);

/// <summary>
/// How far along felling, cutting or breaking something is: a small white shape with a few cracks, which each hit drives further in. The last one
/// breaks it apart. Nothing is shown of what nobody has hit yet.
/// </summary>
public sealed partial class CrackIcon : Control
{
    private const float Radius = 16f, BreakSeconds = 0.6f, HitSeconds = 0.25f;
    /// <summary>It lets a little of the world through, all of it alike, and not more where its parts lie over each other.</summary>
    private const float Solid = 0.8f;
    private static readonly Color Black = new(0.05f, 0.05f, 0.05f), White = new(0.98f, 0.98f, 0.96f);

    private readonly CanvasGroup _whole = new() { FitMargin = 12f, ClearMargin = 12f };
    private readonly Node2D _face = new();

    private const int Cracks = 4;
    /// <summary>Measured in radii from the middle: its edge, and the pieces between the cracks.</summary>
    private Vector2[] _rim = [];
    private readonly Vector2[][] _pieces = new Vector2[Cracks][];
    /// <summary>From the edge to the middle, and when each begins.</summary>
    private readonly (Vector2[] Way, float Begins)[] _cracks = new (Vector2[], float)[Cracks];

    private WorkSeen? _seen;
    private (WorkKey, CrackLook)? _built;
    private float _done, _alpha, _hit = HitSeconds, _broken = -1f;

    public CrackIcon() => (MouseFilter, CustomMinimumSize, Visible) = (MouseFilterEnum.Ignore, new Vector2(44f, 44f), false);

    public override void _Ready()
    {
        AddChild(_whole);
        _whole.AddChild(_face);
        _face.Draw += Paint;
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
        if (Build(work) || _broken >= 0f)
            (_broken, _done) = (-1f, 0f);
        if (work.Done > (_seen?.Key == work.Key ? _seen.Value.Done : _done) + 0.001f)
            _hit = 0f;
        _seen = work;
    }

    /// <summary>The last hit: it breaks apart.</summary>
    public void Break(WorkSeen last)
    {
        Build(last);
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
        float fade = _broken >= 0f ? 1f - Mathf.SmoothStep(0.4f, 1f, _broken / BreakSeconds) : 1f;
        _whole.SelfModulate = new Color(1f, 1f, 1f, Solid * _alpha * fade);
        bool moves = _hit < HitSeconds + 0.1f || _broken >= 0f || _alpha < 1f;
        _hit += step;
        if (_seen is { } seen && _done != seen.Done)
            (_done, moves) = (Mathf.MoveToward(_done, seen.Done, step * 2.5f), true);
        if (moves)
            _face.QueueRedraw();
    }

    /// <summary>Works out its shape. Each thing has cracks of its own, which stay the same.</summary>
    /// <returns>Whether it is another thing than before.</returns>
    private bool Build(WorkSeen work)
    {
        if (_built == (work.Key, work.Look))
            return false;
        _built = (work.Key, work.Look);
        var dice = new Random(work.Key.GetHashCode());
        float Some(float most) => (dice.NextSingle() * 2f - 1f) * most;
        const float corner = 0.2f, side = 0.88f - corner;
        _rim = work.Look switch
        {
            CrackLook.Stump => [.. Enumerable.Range(0, 48).Select(i => Vector2.FromAngle(i * Mathf.Tau / 48f))],
            CrackLook.Rock => [.. Enumerable.Range(0, 6).Select(i => Vector2.FromAngle((i + Some(0.2f)) * Mathf.Tau / 6f) * (1f + Some(0.08f)))],
            _ => [.. Enumerable.Range(0, 4).SelectMany(c => Enumerable.Range(0, 6).Select(k => new Vector2(side, side).Rotated(c * Mathf.Pi / 2f) + Vector2.FromAngle((c + k / 5f) * Mathf.Pi / 2f) * corner))],
        };
        float turn = Some(0.3f);
        var heart = new Vector2(Some(0.1f), Some(0.1f));
        int[] sides = new int[Cracks];
        for (int i = 0; i < Cracks; i++)
        {
            var way = Vector2.FromAngle((i + 0.5f + Some(0.13f)) * Mathf.Tau / Cracks + turn);
            (var edge, sides[i]) = Edge(heart, way);
            var aside = way.Orthogonal() * (dice.Next(2) == 0 ? 0.11f : -0.11f);
            // Those across from each other begin one after the other.
            _cracks[i] = ([edge, edge.Lerp(heart, 0.35f) + aside, edge.Lerp(heart, 0.65f) - aside, heart], new[] { 0f, 0.4f, 0.2f, 0.6f }[i]);
        }
        for (int i = 0; i < Cracks; i++)
        {
            int next = (i + 1) % Cracks, corners = (sides[next] - sides[i] + _rim.Length) % _rim.Length;
            _pieces[i] = [.. _cracks[i].Way.Reverse(), .. Enumerable.Range(1, corners).Select(k => _rim[(sides[i] + k) % _rim.Length]), .. _cracks[next].Way.SkipLast(1)];
        }
        return true;
    }

    /// <summary>Where a line from inside meets the rim, and after which of its corners.</summary>
    private (Vector2 At, int Corner) Edge(Vector2 from, Vector2 way)
    {
        for (int i = 0; i < _rim.Length; i++)
            if (Geometry2D.SegmentIntersectsSegment(from, from + way * 3f, _rim[i], _rim[(i + 1) % _rim.Length]) is { VariantType: Variant.Type.Vector2 } at)
                return (at.AsVector2(), i);
        return (from + way, 0);
    }

    private void Paint()
    {
        if (_rim.Length == 0)
            return;
        var middle = CustomMinimumSize / 2f;
        if (_broken >= 0f)
        {
            // Quick at first, and then they drop.
            float t = _broken / BreakSeconds, apart = 1f - (1f - t) * (1f - t);
            foreach (var piece in _pieces)
            {
                var away = piece.Aggregate(Vector2.Zero, (sum, p) => sum + p) / piece.Length;
                _face.DrawSetTransform(middle + (away.Normalized() * 0.6f * apart + new Vector2(0f, 0.6f * t * t)) * Radius, away.X * 0.5f * apart, new Vector2(Radius, Radius));
                Flat(piece);
            }
            return;
        }
        // It jumps with the blow.
        float hit = Math.Clamp(1f - _hit / HitSeconds, 0f, 1f), size = Radius * (1f + 0.15f * hit * hit);
        _face.DrawSetTransform(middle + new Vector2(0f, 1f), 0f, new Vector2(size, size) * 1.03f);
        // A breath of shade, or it would be lost on snow
        _face.DrawColoredPolygon(_rim, new Color(0f, 0f, 0f, 0.25f));
        _face.DrawSetTransform(middle, 0f, new Vector2(size, size));
        Flat(_rim);
        foreach (var (way, begins) in _cracks)
            if (Math.Clamp((_done - begins) / 0.4f, 0f, 1f) is > 0f and var far)
                foreach (var gap in Geometry2D.IntersectPolygons(Gap(way, far * (way.Length - 1)), _rim))
                {
                    _face.DrawColoredPolygon(gap, Black);
                    _face.DrawPolyline([.. gap, gap[0]], Black, 0.03f, true);
                }
    }

    /// <summary>A crack that is wide at the edge and runs out to a point.</summary>
    private static Vector2[] Gap(Vector2[] way, float far)
    {
        int whole = Math.Min((int)far, way.Length - 2);
        // It begins a little outside, so that it opens the edge.
        Vector2[] line = [way[0] + (way[0] - way[1]).Normalized() * 0.3f, .. way.Take(whole + 1), way[whole].Lerp(way[whole + 1], far - whole)];
        const float wide = 0.05f;
        Vector2 Aside(int i) => i == 0 ? (line[1] - line[0]).Normalized().Orthogonal() * wide
            : (line[i + 1] - line[i - 1]).Normalized().Orthogonal() * wide * (1f - 0.5f * (i - 1) / MathF.Max(far, 1f));
        var near = Enumerable.Range(0, line.Length - 1);
        return [.. near.Select(i => line[i] + Aside(i)), line[^1], .. near.Reverse().Select(i => line[i] - Aside(i))];
    }

    private void Flat(Vector2[] shape)
    {
        _face.DrawColoredPolygon(shape, White);
        // Smooth edges
        _face.DrawPolyline([.. shape, shape[0]], White, 0.03f, true);
    }
}
