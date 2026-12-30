using System;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// A piece of cloth that moves like one: points that are held together by threads. Some of them are fastened to sticks, and the wind pushes the others about.
/// Everything is measured from whatever carries it, which flies towards -Z.
/// </summary>
public sealed class ClothSheet
{
    /// <summary>How long one step takes, and how many there are at most for one picture.</summary>
    private const float Step = 1f / 90f;
    private const int MostSteps = 4, Tightens = 5;
    /// <summary>Nothing gets further from where it would be without wind than this.</summary>
    private const float Furthest = 0.55f;

    private readonly int _wide, _deep, _count;
    private readonly Vector3[] _rest, _at, _was, _normals;
    private readonly bool[] _held;
    private readonly (int A, int B, float Long)[] _threads;
    private readonly float _stiff, _heavy, _flaps;
    private readonly ArrayMesh _mesh = new();
    private readonly Godot.Collections.Array _arrays = [];
    private readonly Vector3[] _points, _ways;
    private readonly Material _material;
    private float _due, _time = GD.Randf() * 20f;
    private bool _begun;

    /// <summary>How it looks. It shows both sides.</summary>
    public Mesh Mesh => _mesh;

    /// <param name="at">Where a point is without wind: from left to right and from front to back, both from 0 to 1.</param>
    /// <param name="held">Which points are fastened, by column and row.</param>
    /// <param name="hem">How far the last rows are darker, from 0 to 1, by how far back they are.</param>
    /// <param name="stiff">0 for cloth, and more for what keeps its shape, such as feathers.</param>
    /// <param name="flaps">How much the wind plays with it.</param>
    public ClothSheet(int wide, int deep, Func<float, float, Vector3> at, Func<int, int, bool> held, Material material, Func<float, float, float>? shade = null, float stiff = 0f, float flaps = 1f, float heavy = 3f, float slack = 1.03f)
    {
        (_wide, _deep, _count, _material, _stiff, _flaps, _heavy) = (wide + 1, deep + 1, (wide + 1) * (deep + 1), material, stiff, flaps, heavy);
        (_rest, _normals, _held) = (new Vector3[_count], new Vector3[_count], new bool[_count]);
        for (int z = 0; z < _deep; z++)
            for (int x = 0; x < _wide; x++)
                (_rest[z * _wide + x], _held[z * _wide + x]) = (at(x / (float)wide, z / (float)deep), held(x, z));
        (_at, _was) = ([.. _rest], [.. _rest]);
        var threads = new System.Collections.Generic.List<(int, int, float)>();
        void Tie(int x, int z, int x2, int z2, float gives)
        {
            if (x2 < 0 || x2 >= _wide || z2 >= _deep)
                return;
            int a = z * _wide + x, b = z2 * _wide + x2;
            if (!_held[a] || !_held[b])
                threads.Add((a, b, _rest[a].DistanceTo(_rest[b]) * gives));
        }
        for (int z = 0; z < _deep; z++)
            for (int x = 0; x < _wide; x++)
            {
                Tie(x, z, x + 1, z, slack);
                Tie(x, z, x, z + 1, slack);
                Tie(x, z, x + 1, z + 1, slack);
                Tie(x, z, x - 1, z + 1, slack);
            }
        _threads = [.. threads];

        // Each point is there twice: seen from above, and from below, where it is darker.
        (_points, _ways) = (new Vector3[_count * 2], new Vector3[_count * 2]);
        var (uv, colors, corners) = (new Vector2[_count * 2], new Color[_count * 2], new int[wide * deep * 12]);
        for (int i = 0; i < _count; i++)
        {
            uv[i] = uv[i + _count] = new Vector2(_rest[i].X, _rest[i].Z);
            float dark = shade?.Invoke(i % _wide / (float)wide, i / _wide / (float)deep) ?? 1f;
            colors[i] = new Color(dark, dark, dark);
            colors[i + _count] = new Color(dark * 0.76f, dark * 0.77f, dark * 0.80f);
        }
        int n = 0;
        for (int z = 0; z < deep; z++)
            for (int x = 0; x < wide; x++)
            {
                int a = z * _wide + x, b = a + _wide, c = b + 1, d = a + 1;
                foreach (int k in new[] { a, c, b, a, d, c })
                    corners[n++] = k;
                foreach (int k in new[] { a, b, c, a, c, d })
                    corners[n++] = k + _count;
            }
        _arrays.Resize((int)Mesh.ArrayType.Max);
        _arrays[(int)Mesh.ArrayType.TexUV] = uv;
        _arrays[(int)Mesh.ArrayType.Color] = colors;
        _arrays[(int)Mesh.ArrayType.Index] = corners;
        Draw();
    }

    /// <summary>Lets it move for a while.</summary>
    /// <param name="seconds">Since the last time.</param>
    /// <param name="frame">Where the sticks are now, against where they are when all is open.</param>
    /// <param name="air">How the air moves past it, in meters a second.</param>
    /// <param name="turned">How whatever carries it was turned since the last time, as seen from it. The cloth lags behind.</param>
    public void Move(float seconds, in Transform3D frame, Vector3 air, Basis turned)
    {
        if (!_begun)
        {
            _begun = true;
            for (int i = 0; i < _count; i++)
                _at[i] = _was[i] = frame * _rest[i];
        }
        for (int i = 0; i < _count; i++)
            if (!_held[i])
                (_at[i], _was[i]) = (_at[i].Lerp(turned * _at[i], 0.6f), _was[i].Lerp(turned * _was[i], 0.6f));
        _due = MathF.Min(_due + seconds, Step * MostSteps);
        for (; _due >= Step; _due -= Step)
            Once(frame, air);
        Draw();
    }

    private void Once(in Transform3D frame, Vector3 air)
    {
        _time += Step;
        float gust = 1f + 0.22f * MathF.Sin(_time * 2.3f) + 0.13f * MathF.Sin(_time * 5.9f + 1f), speed = air.Length();
        for (int i = 0; i < _count; i++)
        {
            if (_held[i])
            {
                _at[i] = _was[i] = frame * _rest[i];
                continue;
            }
            Vector3 at = _at[i], moves = at - _was[i], way = _normals[i];
            // The air pushes against it, and waves run back along it.
            float push = way.Dot(air * gust - moves / Step * 0.8f) * 5.5f;
            float wave = MathF.Sin(at.Z * 9f - _time * (9f + speed * 1.3f) + at.X * 4f) + 0.6f * MathF.Sin(at.Z * 15f - _time * 27f - at.X * 7f);
            var force = way * (push + wave * _flaps * speed * 1.1f) + air * 0.9f - new Vector3(0f, _heavy, 0f);
            _was[i] = at;
            at += moves * 0.975f + force * (Step * Step);
            if (_stiff > 0f)
                at = at.Lerp(frame * _rest[i], _stiff);
            _at[i] = at;
        }
        for (int again = 0; again < Tightens; again++)
            foreach (var (a, b, length) in _threads)
            {
                var along = _at[b] - _at[a];
                float far = along.Length();
                // Cloth folds, but it doesn't stretch.
                if (far <= length || far < 1e-5f)
                    continue;
                along *= (far - length) / far;
                if (_held[a])
                    _at[b] -= along;
                else if (_held[b])
                    _at[a] += along;
                else
                {
                    _at[a] += along * 0.5f;
                    _at[b] -= along * 0.5f;
                }
            }
        for (int i = 0; i < _count; i++)
            if (!_held[i])
            {
                var home = frame * _rest[i];
                var off = _at[i] - home;
                if (!off.IsFinite())
                    _at[i] = _was[i] = home;
                else if (off.LengthSquared() > Furthest * Furthest)
                    _at[i] = home + off.Normalized() * Furthest;
            }
        Ways();
    }

    private void Ways()
    {
        for (int z = 0; z < _deep; z++)
            for (int x = 0; x < _wide; x++)
            {
                Vector3 across = _at[z * _wide + Math.Min(x + 1, _wide - 1)] - _at[z * _wide + Math.Max(x - 1, 0)], back = _at[Math.Min(z + 1, _deep - 1) * _wide + x] - _at[Math.Max(z - 1, 0) * _wide + x];
                var way = back.Cross(across);
                _normals[z * _wide + x] = way.LengthSquared() > 1e-12f ? way.Normalized() : Vector3.Up;
            }
    }

    private void Draw()
    {
        Ways();
        for (int i = 0; i < _count; i++)
        {
            _points[i] = _points[i + _count] = _at[i];
            _ways[i] = _normals[i];
            _ways[i + _count] = -_normals[i];
        }
        _arrays[(int)Mesh.ArrayType.Vertex] = _points;
        _arrays[(int)Mesh.ArrayType.Normal] = _ways;
        _mesh.ClearSurfaces();
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, _arrays);
        _mesh.SurfaceSetMaterial(0, _material);
    }
}
