using System;
using System.Collections.Generic;
using Godot;

namespace Cloudwall.Game.Client.Voice;

/// <summary>Listens to the player, but only while they want to talk. The system shows when a microphone is in use, and that should be true.</summary>
public sealed partial class Microphone : Node
{
    /// <summary>Starting takes a moment, so it stays on for a little in case they go on talking.</summary>
    private const double StaysOn = 5;
    /// <summary>A microphone that was plugged in later, or again, has to be started anew. Some send nothing while it is quiet, so try less and less often.</summary>
    private const double FirstRetry = 4, LastRetry = 30;
    private Resampler? _resampler;
    private float _rate;
    private float[] _mono = [];
    private double _unused, _silent, _retry = FirstRetry;
    private bool _on;

    public override void _ExitTree() => Turn(false);

    private void Turn(bool on)
    {
        if (on == _on)
            return;
        _on = on;
        // If this fails, no sound arrives, and it is tried again later.
        AudioServer.SetInputDeviceActive(on);
        (_silent, _resampler) = (0, null);
        if (on && AudioServer.GetInputFramesAvailable() is > 0 and var old)
            AudioServer.GetInputFrames(old);
    }

    /// <summary>Adds what was heard since the last time. Returns whether there was anything but perfect silence, which only a missing microphone sends.</summary>
    public bool Listen(bool wanted, double delta, List<float> sound)
    {
        _unused = wanted ? 0 : _unused + delta;
        if (wanted)
            Turn(true);
        else if (_unused > StaysOn)
            Turn(false);
        if (!_on)
            return false;
        bool heard = false;
        if (AudioServer.GetInputFramesAvailable() is > 0 and var count)
        {
            var both = AudioServer.GetInputFrames(count);
            if (_mono.Length < both.Length)
                _mono = new float[both.Length];
            for (int i = 0; i < both.Length; i++)
            {
                _mono[i] = Math.Clamp((both[i].X + both[i].Y) / 2f, -1f, 1f);
                heard |= _mono[i] != 0f;
            }
            // Another device can take over at any time.
            float rate = AudioServer.GetInputMixRate();
            if (_resampler == null || rate != _rate)
                (_resampler, _rate) = (new Resampler(rate, VoiceCodec.Rate), rate);
            _resampler.Add(_mono.AsSpan(0, both.Length), sound);
        }
        _silent = heard ? 0 : _silent + delta;
        if (heard)
        {
            _retry = FirstRetry;
        }
        else if (_silent > _retry)
        {
            _retry = Math.Min(LastRetry, _retry * 1.5);
            Turn(false);
            Turn(wanted);
        }
        return heard;
    }
}
