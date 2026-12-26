using System;
using System.Collections.Generic;

namespace Cloudwall.Game.Client.Voice;

/// <summary>Turns sound at the rate of a microphone into the rate we send, without the whistling that leaving out samples would cause.</summary>
public sealed class Resampler
{
    private const int Phases = 128;
    private readonly int _half;
    private readonly double _step;
    private readonly float[] _kernel;
    private readonly List<float> _input = [];
    private double _at;

    public Resampler(double from, double to)
    {
        _step = from / to;
        // How much of the highest pitch is kept, as a part of the rate it comes in
        double keep = 0.46 * Math.Min(1.0, to / from);
        _half = (int)Math.Ceiling(12 / Math.Min(1.0, to / from));
        int taps = 2 * _half;
        _kernel = new float[(Phases + 1) * taps];
        for (int phase = 0; phase <= Phases; phase++)
        {
            double sum = 0;
            for (int i = 0; i < taps; i++)
            {
                double x = i - _half + 1 - (double)phase / Phases;
                double wave = x == 0 ? 2 * keep : Math.Sin(2 * Math.PI * keep * x) / (Math.PI * x);
                double window = 0.5 + 0.5 * Math.Cos(Math.PI * Math.Clamp(x / _half, -1, 1));
                sum += _kernel[phase * taps + i] = (float)(wave * window);
            }
            for (int i = 0; i < taps; i++)
                _kernel[phase * taps + i] /= (float)sum;
        }
        Clear();
    }

    /// <summary>Forgets what came before.</summary>
    public void Clear()
    {
        _input.Clear();
        for (int i = 0; i < _half; i++)
            _input.Add(0f);
        _at = _half - 1;
    }

    public void Add(ReadOnlySpan<float> sound, List<float> result)
    {
        _input.AddRange(sound);
        int taps = 2 * _half;
        while ((int)_at + _half < _input.Count)
        {
            int whole = (int)_at, phase = (int)Math.Round((_at - whole) * Phases);
            float sum = 0f;
            for (int i = 0; i < taps; i++)
                sum += _input[whole - _half + 1 + i] * _kernel[phase * taps + i];
            result.Add(sum);
            _at += _step;
        }
        int done = Math.Min(_input.Count, (int)_at - _half + 1);
        if (done <= 0)
            return;
        _input.RemoveRange(0, done);
        _at -= done;
    }
}
