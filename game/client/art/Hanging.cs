using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// A tail that hangs from the body by its own weight. It swings when the animal turns, sets off or stops, and trails behind it when it runs. It is only
/// moved by where the animal goes. If the ups and downs of each step moved it as well, it would crack like a whip at a gallop.
/// </summary>
public sealed class Hanging
{
    private const float Pulls = 9.8f, Drags = 0.62f, Settles = 2.4f, Bends = 0.3f, Substep = 1f / 90f;
    /// <summary>How strongly each part is held where it grows, from the dock on.</summary>
    private static readonly float[] Held = [45f, 12f];

    private readonly Puppet _body;
    private readonly int[] _bones;
    // Where each joint is from the first one and how it moves, turned as whatever carries the animal is
    private readonly Vector3[] _at, _fast, _rest;
    private readonly float[] _long;
    private readonly float _phase = GD.Randf() * 100f;
    private float _age;
    private Vector3 _wind, _was;
    private bool _hangs;

    /// <param name="name">The bones are called that and a number, from 1 on.</param>
    public Hanging(Puppet body, string name)
    {
        _body = body;
        var bones = new List<int>();
        for (int i = 1; body.Bone(name + i) is >= 0 and var bone; i++)
            bones.Add(bone);
        _bones = [.. bones];
        int count = _bones.Length;
        (_at, _fast, _rest, _long) = (new Vector3[count], new Vector3[count], new Vector3[count], new float[count]);
    }

    /// <summary>Comes after the clip and all that turns the body.</summary>
    /// <param name="at">Where the animal is on whatever carries it, and which way it looks there.</param>
    public void Step(Vector3 at, float facing, float delta)
    {
        int count = _bones.Length;
        if (count < 3 || delta <= 0f)
            return;
        var there = new Basis(Vector3.Up, facing) * _body.Basis;
        if (!_hangs)
        {
            var dock = _body.RestOf(_bones[0]).Origin;
            for (int i = 1; i < count; i++)
            {
                _rest[i] = _body.RestOf(_bones[i]).Origin - dock;
                (_at[i], _long[i]) = (there * _rest[i], _rest[i].DistanceTo(_rest[i - 1]));
            }
            (_hangs, _was) = (true, at);
        }
        _age += delta;
        var goes = (at - _was) / delta;
        _was = at;
        // Whoever was put somewhere else did not run there.
        if (goes.Length() > 40f)
            goes = _wind;
        var before = _wind;
        _wind = _wind.Lerp(goes with { Y = goes.Y * 0.3f }, 1f - Mathf.Exp(-4f * delta));
        // When the body sets off, the tail stays behind for a moment.
        var left = ((before - _wind) / delta).LimitLength(9f);
        // A little air, a slow wave while it moves, and now and then it flicks at a fly.
        float flick = Mathf.Pow(Mathf.Max(0f, Mathf.Sin((_age + _phase) * 0.55f)), 14f) * Mathf.Sin(_age * 6f) * 6f, speed = _wind.Length();
        float height = _body.PoseOf(_bones[0]).Origin.Y;
        var behind = there.Z;
        int steps = Mathf.CeilToInt(Mathf.Min(delta, 0.1f) / Substep);
        float step = Mathf.Min(delta, 0.1f) / steps;
        for (int k = 0; k < steps; k++)
        {
            var last = (there * _rest[1]).Normalized();
            for (int i = 1; i < count; i++)
            {
                float sways = 0.5f * Mathf.Sin((_age + _phase) * 1.1f) + flick + Mathf.Min(speed, 12f) * 0.13f * Mathf.Sin(_age * 3.2f - i * 0.6f);
                var push = Vector3.Down * Pulls - _wind * Drags + left + there.X * (sways * i / count) - _fast[i] * Settles;
                if (i <= Held.Length)
                    push += (there * _rest[i] - _at[i]) * Held[i - 1] - _fast[i] * 4f;
                _fast[i] += push * step;
                var was = _at[i];
                var way = (was + _fast[i] * step - _at[i - 1]).Normalized();
                // It is made of hair on a few bones, and no part of it bends sharply against the one before.
                float bends = last.AngleTo(way), most = i == 1 ? 0.6f : Bends;
                if (bends > most && bends < 3.1f)
                    way = last.Slerp(way, most / bends);
                // Never into the hind legs, but behind them, and always a little downwards
                if (way.Dot(behind) is var far && far < 0.06f)
                    way = (way + behind * (0.06f - far)).Normalized();
                if (way.Y > -0.12f)
                    way = (way with { Y = -0.12f }).Normalized();
                // Whatever reaches the ground lies on it.
                float low = 0.05f - height - _at[i - 1].Y;
                if (way.Y * _long[i] < low)
                    way = (way with { Y = Mathf.Min(0.9f, low / _long[i]) }).Normalized();
                var now = _at[i - 1] + way * _long[i];
                _fast[i] = ((now - was) / step).LimitLength(4f);
                (_at[i], last) = (now, way);
            }
        }
        var back = there.Inverse();
        for (int i = 0; i + 1 < count; i++)
            _body.Point(_bones[i], _bones[i + 1], back * (_at[i + 1] - _at[i]));
    }
}
