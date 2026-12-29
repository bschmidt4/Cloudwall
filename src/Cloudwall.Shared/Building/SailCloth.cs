using System.Numerics;

namespace Cloudwall.Shared.Building;

/// <summary>
/// The cloth of one sail, as a net of points with threads between them. Wind, its own weight and the movement of the ship pull at it. Only for the eye:
/// each client works it out for itself, and nothing in the game depends on it. All places are measured from the piece, like in <see cref="SailCut"/>.
/// </summary>
public sealed class SailCloth
{
    /// <summary>How many points there are each way.</summary>
    public const int Side = 16, Count = Side * Side;
    private const float Step = 1f / 60f;
    private const int MostSteps = 3, Rounds = 5;
    /// <summary>How hard the wind presses, how heavy cloth is in the air, and how long it takes to fall open.</summary>
    private const float Presses = 0.55f, Weighs = 5f, Opens = 1.1f;
    /// <summary>However a ship is turned, its sails catch at least this much of the wind.</summary>
    private const float Least = 0.35f;

    private readonly record struct Thread(int A, int B, float Length);

    private readonly SailCut _cut;
    private readonly Vector3[] _at = new Vector3[Count], _was = new Vector3[Count], _tied = new Vector3[Count], _push = new Vector3[Count];
    private readonly bool[] _held = new bool[Count];
    private readonly Thread[] _threads;
    private readonly float _chance;
    private float _left, _time, _open = 1f, _side = -1f;

    public ReadOnlySpan<Vector3> Points => _at;

    /// <param name="unrolls">Whether it has just been let go, and falls open from its pole.</param>
    public SailCloth(PieceShape shape, uint seed, bool unrolls = false)
    {
        _cut = SailCut.Of(shape);
        _chance = seed * 2654435761u % 1000u / 100f;
        for (int i = 0; i < Count; i++)
        {
            float u = i % Side / (Side - 1f), v = i / Side / (Side - 1f);
            _at[i] = _tied[i] = _cut.At(u, v);
            _held[i] = _cut.Held(u, v);
        }
        var threads = new List<Thread>();
        void Sew(int a, int b) => threads.Add(new Thread(a, b, Vector3.Distance(_at[a], _at[b])));
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                int here = j * Side + i;
                if (i + 1 < Side)
                    Sew(here, here + 1);
                if (j + 1 < Side)
                    Sew(here, here + Side);
                if (i + 1 < Side && j + 1 < Side)
                {
                    Sew(here, here + Side + 1);
                    Sew(here + 1, here + Side);
                }
            }
        // Nothing can be pulled out between two points that are tied.
        _threads = [.. threads.Where(t => !_held[t.A] || !_held[t.B])];
        if (unrolls)
        {
            _open = 0f;
            for (int i = 0; i < Count; i++)
                _at[i] = _cut.Rolled(_at[i]) + new Vector3(MathF.Sin(i * 1.7f), 0f, MathF.Cos(i * 2.3f)) * 0.03f;
        }
        _at.CopyTo(_was, 0);
    }

    /// <param name="passed">Seconds since the last time.</param>
    /// <param name="wind">In meters per second, along the axes of the piece.</param>
    /// <param name="hurries">How much faster the ship gets each second, along the same axes.</param>
    public void Move(float passed, Vector3 wind, Vector3 hurries)
    {
        _left = MathF.Min(_left + passed, Step * MostSteps);
        for (; _left >= Step; _left -= Step)
            Once(wind, hurries);
    }

    /// <summary>How the wind really fills it: never from ahead into the mast, and a sail along the ship goes over to the other side once the wind does.</summary>
    private Vector3 Filled(Vector3 wind, out float shakes)
    {
        float all = wind.Length();
        if (all < 0.01f)
        {
            shakes = 0f;
            return wind;
        }
        float across = _cut.Square ? -wind.Z : MathF.Abs(wind.X);
        if (!_cut.Square && across > 0.12f * all)
            _side = MathF.Sign(wind.X);
        // What isn't filled well shakes.
        shakes = 0.1f + 0.5f * Math.Clamp((0.45f - across / all) / 0.45f, 0f, 1f);
        float fills = MathF.Max(across, Least * all);
        return _cut.Square ? new Vector3(wind.X * 0.5f, 0f, -fills) : new Vector3(_side * fills, 0f, wind.Z * 0.5f);
    }

    private void Once(Vector3 wind, Vector3 hurries)
    {
        _time += Step;
        _open = MathF.Min(1f, _open + Step / Opens);
        float open = _open * _open * (3f - 2f * _open), t = _time + _chance;
        var filled = Filled(wind, out float shakes);
        float all = filled.Length();
        // It blows in gusts.
        filled *= 1f + 0.16f * MathF.Sin(t * 0.9f) + 0.09f * MathF.Sin(t * 2.3f + 1f);
        var pulls = new Vector3(0f, -Weighs, 0f) - Vector3.Clamp(hurries, new Vector3(-8f), new Vector3(8f));
        Array.Fill(_push, pulls);
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                int here = j * Side + i;
                if (_held[here])
                    continue;
                Vector3 u = _at[j * Side + Math.Min(i + 1, Side - 1)] - _at[j * Side + Math.Max(i - 1, 0)], v = _at[Math.Min(j + 1, Side - 1) * Side + i] - _at[Math.Max(j - 1, 0) * Side + i];
                var normal = Vector3.Cross(u, v);
                float size = normal.Length();
                if (size < 1e-5f)
                    continue;
                normal /= size;
                // Ripples run along it with the wind.
                float x = i / (Side - 1f), y = j / (Side - 1f);
                float ripple = shakes * all * (MathF.Sin(x * 8f - t * 7.3f + y * 3f) + 0.7f * MathF.Sin(y * 11f + t * 9.1f - x * 4f) + 0.5f * MathF.Sin(x * 17f - t * 12.7f));
                float meets = Vector3.Dot(filled - (_at[here] - _was[here]) / Step, normal) + ripple;
                _push[here] += normal * Math.Clamp(meets * MathF.Abs(meets) * Presses, -90f, 90f);
            }
        for (int i = 0; i < Count; i++)
        {
            if (_held[i])
            {
                _was[i] = _at[i];
                _at[i] = open >= 1f ? _tied[i] : Vector3.Lerp(_cut.Rolled(_tied[i]), _tied[i], open);
                continue;
            }
            Vector3 way = (_at[i] - _was[i]) * 0.985f + _push[i] * (Step * Step);
            // Whatever happens, it doesn't fly to pieces.
            float far = way.Length();
            _was[i] = _at[i];
            _at[i] += far > 0.35f ? way * (0.35f / far) : way;
        }
        for (int round = 0; round < Rounds; round++)
        {
            foreach (var (a, b, length) in _threads)
            {
                Vector3 way = _at[b] - _at[a];
                float far = way.Length();
                if (far < 1e-5f)
                    continue;
                // Threads hold when they are pulled, and give way when they are pushed together.
                float wrong = (far - length) / far * (far > length ? 1f : 0.12f);
                if (_held[a])
                    _at[b] -= way * wrong;
                else if (_held[b])
                    _at[a] += way * wrong;
                else
                {
                    _at[a] += way * (wrong * 0.5f);
                    _at[b] -= way * (wrong * 0.5f);
                }
            }
        }
        for (int i = 0; i < Count; i++)
            if (!_held[i])
                _at[i] = PastMast(_at[i]);
    }

    /// <summary>The mast is in the way.</summary>
    private Vector3 PastMast(Vector3 at)
    {
        // Wider than it is, as only the points are kept out and not the threads between them
        const float off = PieceForm.Thick + 0.04f, wide = PieceForm.Thick + 0.25f;
        if (_cut.Square)
            return at.Z > -off && MathF.Abs(at.X) < wide ? at with { Z = -off } : at;
        return _cut.Beside && at.X > -off && MathF.Abs(at.Z) < wide ? at with { X = -off } : at;
    }
}
