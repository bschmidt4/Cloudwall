using System;
using System.Collections.Generic;
using System.Linq;

namespace Cloudwall.Game.Client.Voice;

/// <summary>
/// What one person says, as it arrives: late, out of order, or not at all. Waits for a little of it before it starts, so that small delays
/// can't be heard.
/// </summary>
public sealed class VoiceStream : IDisposable
{
    private const int LeastAhead = 3, MostAhead = 6, MostGuessed = 2;
    /// <summary>After this many pieces without a late one, it waits for less of it next time.</summary>
    private const int Smooth = 250;
    /// <summary>With more waiting than this, some is left out to catch up.</summary>
    private const int TooMany = MostAhead + 2;
    private const double LongestWait = 0.2;

    private readonly VoiceCodec.Unpacker _unpacker = new();
    private readonly SortedDictionary<long, byte[]> _waiting = [];
    private long _newest = 1L << 32, _next;
    private int _ahead = LeastAhead, _guessed, _smooth;
    private double _since;
    public bool Playing { get; private set; }
    /// <summary>How many pieces came too late to be heard.</summary>
    public int Late { get; private set; }

    public void Add(ushort sequence, ReadOnlySpan<byte> packed, double now)
    {
        long number = _newest + (short)(sequence - (ushort)_newest);
        if (Playing && number < _next)
        {
            // Too late. Wait for more of it next time.
            _ahead = Math.Min(MostAhead, _ahead + 1);
            (_smooth, Late) = (0, Late + 1);
            return;
        }
        if (_waiting.Count == 0)
            _since = now;
        _newest = Math.Max(_newest, number);
        _waiting[number] = packed.ToArray();
        while (_waiting.Count > TooMany)
            _waiting.Remove(_waiting.Keys.First());
    }

    /// <summary>The next piece of sound. False while there is none.</summary>
    /// <param name="urgent">Whether to make something up if it isn't here yet. Otherwise there is still time to wait for it.</param>
    public bool Next(Span<float> sound, double now, bool urgent = true)
    {
        if (!Playing)
        {
            if (_waiting.Count == 0 || _waiting.Count < _ahead && now - _since < LongestWait)
                return false;
            (Playing, _next, _guessed) = (true, _waiting.Keys.First(), 0);
            if (_smooth > Smooth)
                (_ahead, _smooth) = (Math.Max(LeastAhead, _ahead - 1), 0);
        }
        // More of it piles up after a hiccup. Leave some out, or they would be heard later and later.
        while (_waiting.Count > _ahead + 2)
        {
            _waiting.Remove(_waiting.Keys.First());
            _next = _waiting.Keys.First();
        }
        long first = _waiting.Count > 0 ? _waiting.Keys.First() : long.MaxValue;
        if (_waiting.Remove(_next, out byte[]? packed))
        {
            _unpacker.Unpack(packed, sound);
            _guessed = 0;
            _smooth++;
        }
        else if (!urgent)
        {
            return false;
        }
        else if (first == _next + 1)
            _unpacker.Unpack(_waiting[first], sound, before: true);
        else if (_guessed < MostGuessed && first - _next > 1 && (first == long.MaxValue || first - _next < 10))
        {
            _unpacker.Guess(sound);
            _guessed++;
        }
        else
        {
            // They stopped talking, or too much is missing.
            Playing = false;
            _unpacker.Reset();
            _since = now;
            return false;
        }
        _next++;
        return true;
    }

    public void Dispose() => _unpacker.Dispose();
}
