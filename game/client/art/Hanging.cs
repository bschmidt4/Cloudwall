using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// A tail that hangs from the body by its own weight. It swings when the animal turns, stops or sways, streams behind it when it runs, and never goes
/// through its legs. The clip only says how the first part of it is carried.
/// </summary>
public sealed class Hanging
{
    private const float Pulls = 9.8f, Drags = 0.7f, Substep = 1f / 120f, Bends = 0.38f, Settles = 2.2f;
    /// <summary>How strongly each part is held where the clip has it, from the dock on.</summary>
    private static readonly float[] Held = [40f, 9f];

    private readonly Puppet _body;
    private readonly int[] _bones;
    // Where each joint is and how it moves, on whatever carries the animal
    private readonly Vector3[] _at, _fast, _held;
    private readonly float[] _long;
    private readonly float _phase = GD.Randf() * 100f;
    private float _age;
    private Vector3 _dock, _wind;
    private bool _hangs;

    /// <param name="name">The bones are called that and a number, from 1 on.</param>
    public Hanging(Puppet body, string name)
    {
        _body = body;
        var bones = new List<int>();
        for (int i = 1; body.Bone(name + i) is >= 0 and var bone; i++)
            bones.Add(bone);
        _bones = [.. bones];
        (_at, _fast, _held) = (new Vector3[_bones.Length], new Vector3[_bones.Length], new Vector3[_bones.Length]);
        _long = new float[_bones.Length];
    }

    /// <summary>Comes after the clip and all that turns the body.</summary>
    /// <param name="at">Where the animal is on whatever carries it, and which way it looks there.</param>
    /// <param name="leaps">Whether it was put somewhere else, and nothing should fly after it.</param>
    public void Step(Vector3 at, float facing, float delta, bool leaps)
    {
        int count = _bones.Length;
        if (count < 3 || delta <= 0f)
            return;
        var there = new Transform3D(new Basis(Vector3.Up, facing), at) * _body.Transform;
        var back = there.AffineInverse();
        for (int i = 0; i < count; i++)
            _held[i] = there * _body.PoseOf(_bones[i]).Origin;
        if (!_hangs || leaps || _held[0].DistanceSquaredTo(_dock) > 4f)
        {
            for (int i = 0; i < count; i++)
                (_at[i], _fast[i], _long[i]) = (_held[i], default, i == 0 ? 0f : _held[i].DistanceTo(_held[i - 1]));
            (_hangs, _dock, _wind) = (true, _held[0], default);
        }
        _age += delta;
        // Always the whole time since the last picture, or the tail would be dragged along unevenly.
        int steps = Mathf.CeilToInt(Mathf.Min(delta, 0.1f) / Substep);
        float step = delta / steps;
        Vector3 from = _dock, goes = (_held[0] - _dock) / delta;
        // Steady speed only. The ups and downs of the body would whip it up.
        _wind = _wind.Lerp(goes with { Y = goes.Y * 0.3f }, 1f - Mathf.Exp(-5f * delta));
        // A little air, and now and then it flicks at a fly.
        float flick = Mathf.Pow(Mathf.Max(0f, Mathf.Sin((_age + _phase) * 0.55f)), 14f) * Mathf.Sin(_age * 7f) * 9f;
        var aside = there.Basis.X * (0.55f * Mathf.Sin((_age + _phase) * 1.1f) + flick);
        var behind = there.Basis.Z;
        for (int k = 1; k <= steps; k++)
        {
            _at[0] = from.Lerp(_held[0], (float)k / steps);
            var before = (_held[1] - _held[0]).Normalized();
            for (int i = 1; i < count; i++)
            {
                var push = Vector3.Down * Pulls + aside * ((float)i / count) - _wind * Drags - (_fast[i] - goes) * Settles;
                if (i <= Held.Length)
                    push += (_held[i] - _held[0] + _at[0] - _at[i]) * Held[i - 1] - (_fast[i] - goes) * (6f - i);
                _fast[i] += push * step;
                var was = _at[i];
                var way = (was + _fast[i] * step - _at[i - 1]).Normalized();
                // It is made of hair on a few bones, and no part of it bends sharply against the one before.
                float bends = before.AngleTo(way), most = i == 1 ? 0.7f : Bends;
                if (bends > most && bends < 3.1f)
                    way = before.Slerp(way, most / bends);
                // Never into the hind legs, but behind them
                if (way.Dot(behind) is var far && far < 0.06f)
                    way = (way + behind * (0.06f - far)).Normalized();
                // Nor higher than level
                if (way.Y > 0.05f)
                    way = (way with { Y = 0.05f }).Normalized();
                var now = _at[i - 1] + way * _long[i];
                // What held it back slows it, but nothing throws it.
                _fast[i] = ((now - was) / step - goes).LimitLength(7f) + goes;
                (_at[i], before) = (now, way);
            }
        }
        _dock = _held[0];
        for (int i = 0; i + 1 < count; i++)
            _body.Point(_bones[i], _bones[i + 1], back.Basis * (_at[i + 1] - _at[i]));
    }
}
