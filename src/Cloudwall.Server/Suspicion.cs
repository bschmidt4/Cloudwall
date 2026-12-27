namespace Cloudwall.Server;

/// <summary>
/// Notices what hardly any person can do, for one player. It only ever leads to a report: an admin decides what it means.
/// </summary>
internal sealed class Suspicion
{
    /// <summary>How long one look at someone's aim lasts.</summary>
    internal const int LookTicks = 45;
    /// <summary>A hand on a mouse is off by more than this, and never by the same amount.</summary>
    internal const float Steady = 0.15f * MathF.PI / 180f;
    /// <summary>How far whom they look at has to move across their view meanwhile. Someone who stands still is easy to keep in sight.</summary>
    internal const float Across = 10f * MathF.PI / 180f;
    internal const int LooksToTell = 3, Shots = 20, HitsToTell = 18;
    private const int ForgetTicks = 10 * 60 * 30, PaceTicks = 60 * 30;
    private const float TooFast = 1.15f;

    private readonly Queue<uint> _looks = [];
    private readonly Queue<bool> _shots = [];
    private uint _target, _paceSequence;
    private double? _paceAt;
    private int _ticks, _fastMinutes;
    /// <summary>How far they have turned since a look began, and the furthest to both sides.</summary>
    private float _lastBearing, _lastWithin, _turned, _least, _most, _turnedWithin, _leastWithin, _mostWithin;
    private double _sum, _squares;

    /// <summary>Whom they have in sight now, or 0.</summary>
    public uint Target => _target;

    public void LoseSight() => _target = 0;

    /// <summary>Call for each tick in which they have someone in sight who moves about.</summary>
    /// <param name="off">By how much they look past them, in radians.</param>
    /// <param name="bearing">Which way that is in the world, and <paramref name="within"/> measured from what they stand on. Whoever only turns along with their ship does not aim.</param>
    /// <returns>What is suspicious, or null.</returns>
    public string? Follow(uint target, float off, float bearing, float within, uint tick)
    {
        if (target != _target)
        {
            (_target, _lastBearing, _lastWithin) = (target, bearing, within);
            Restart();
            return null;
        }
        _turned += MathF.IEEERemainder(bearing - _lastBearing, MathF.Tau);
        _turnedWithin += MathF.IEEERemainder(within - _lastWithin, MathF.Tau);
        (_least, _most, _leastWithin, _mostWithin) = (MathF.Min(_least, _turned), MathF.Max(_most, _turned), MathF.Min(_leastWithin, _turnedWithin), MathF.Max(_mostWithin, _turnedWithin));
        (_lastBearing, _lastWithin) = (bearing, within);
        _sum += off;
        _squares += off * (double)off;
        if (++_ticks < LookTicks)
            return null;
        double mean = _sum / _ticks, spread = Math.Sqrt(Math.Max(0.0, _squares / _ticks - mean * mean));
        float across = MathF.Min(_most - _least, _mostWithin - _leastWithin);
        Restart();
        if (across < Across || spread > Steady)
            return null;
        while (_looks.TryPeek(out uint old) && tick - old > ForgetTicks)
            _looks.Dequeue();
        _looks.Enqueue(tick);
        if (_looks.Count < LooksToTell)
            return null;
        _looks.Clear();
        return FormattableString.Invariant($"Follows people with their aim too exactly: {LooksToTell} times within 10 minutes, the last time {spread * 180.0 / Math.PI:0.00} degrees off while they moved {across * 180f / MathF.PI:0} degrees across.");
    }

    private void Restart()
    {
        (_ticks, _sum, _squares) = (0, 0.0, 0.0);
        _turned = _least = _most = _turnedWithin = _leastWithin = _mostWithin = 0f;
    }

    /// <summary>Call when a shot at someone far away who moved about has ended.</summary>
    public string? Shot(bool hit)
    {
        _shots.Enqueue(hit);
        if (_shots.Count < Shots)
            return null;
        int hits = _shots.Count(h => h);
        if (hits >= HitsToTell)
        {
            _shots.Clear();
            return $"Hit someone far away who was moving with {hits} of their last {Shots} shots.";
        }
        _shots.Dequeue();
        return null;
    }

    /// <summary>Call now and then with the number of the newest input. Each stands for one tick, so there can't be more of them than ticks for long.</summary>
    /// <param name="tick">How many ticks there should have been by now.</param>
    public string? Pace(uint sequence, double tick)
    {
        if (_paceAt is not { } since)
        {
            (_paceAt, _paceSequence) = (tick, sequence);
            return null;
        }
        if (tick - since < PaceTicks)
            return null;
        float pace = (sequence - _paceSequence) / (float)(tick - since);
        (_paceAt, _paceSequence) = (tick, sequence);
        // What was held up on the way may all arrive in one minute, but not in two.
        _fastMinutes = pace > TooFast ? _fastMinutes + 1 : 0;
        if (_fastMinutes < 2)
            return null;
        _fastMinutes = 0;
        return FormattableString.Invariant($"Their game runs {pace:0.0} times as fast as it should. That does not make them faster, as the server only takes one step per tick.");
    }
}
