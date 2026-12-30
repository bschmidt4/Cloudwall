using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Shares out the time for bringing in what comes into reach: ground, trees, grass, water, islands. Each has little to do in one picture,
/// but all of them at once could hold it up.
/// </summary>
public static class Pace
{
    /// <summary>Milliseconds in each picture for all of them together, and while nobody would mind because everything is only just coming.</summary>
    private const double Usual = 6, Rushed = 16;
    /// <summary>Whoever got nothing in this many pictures goes ahead anyway.</summary>
    private const int Patience = 3;

    private static readonly Dictionary<(string, int), ulong> LastTurn = [];
    private static ulong _picture, _rushUntil;
    private static double _spent;

    /// <summary>For measuring: how long each took each time. Null if nobody measures.</summary>
    public static Dictionary<string, List<double>>? Told { get; set; }

    /// <summary>For the next seconds it matters more that everything is there soon.</summary>
    public static void Rush(double seconds) => _rushUntil = Math.Max(_rushUntil, Time.GetTicksMsec() + (ulong)(seconds * 1000));

    /// <summary>Whether that is so right now.</summary>
    public static bool Rushes => Time.GetTicksMsec() < _rushUntil;

    /// <summary>A part of the time in this picture. Only ask for it if there is something to do, and dispose of it when done.</summary>
    /// <param name="who">What is being brought in.</param>
    /// <param name="most">How many milliseconds it may take at most.</param>
    /// <param name="which">Which one it is, if there are several of them. Each has patience of its own.</param>
    public static Turn Take(string who, double most, object? which = null)
    {
        ulong now = Engine.GetProcessFrames();
        if (now != _picture)
            (_picture, _spent) = (now, 0);
        bool rush = Rushes;
        double left = (rush ? Rushed : Usual) - _spent;
        var asks = (who, which == null ? 0 : RuntimeHelpers.GetHashCode(which));
        ulong last = LastTurn.GetValueOrDefault(asks);
        if (left < 0.3 && now - last <= Patience)
            return default;
        // Islands come and go.
        if (LastTurn.Count > 200)
            foreach (var (old, _) in LastTurn.Where(t => now - t.Value > 600).ToList())
                LastTurn.Remove(old);
        LastTurn[asks] = now;
        return new Turn(who, Math.Clamp(left, 0.3, rush ? most * 3 : most));
    }

    public readonly struct Turn(string who, double most) : IDisposable
    {
        private readonly long _start = Stopwatch.GetTimestamp();
        /// <summary>Whether there is any time for it in this picture.</summary>
        public bool Granted => most > 0;
        /// <summary>Whether its time is up.</summary>
        public bool Over => most <= 0 || Stopwatch.GetElapsedTime(_start).TotalMilliseconds > most;

        public void Dispose()
        {
            if (most <= 0)
                return;
            double took = Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            _spent += took;
            if (Told is not { } told)
                return;
            Lately.Enqueue((Engine.GetProcessFrames(), who, took));
            while (Lately.Count > 60)
                Lately.Dequeue();
            if (!told.TryGetValue(who, out var times))
                told[who] = times = [];
            times.Add(took);
        }
    }

    private static readonly Queue<(ulong Picture, string Who, double Took)> Lately = [];

    /// <summary>For measuring: what was brought in during the last pictures and took longest.</summary>
    public static string Latest() => string.Join(", ", Lately.Where(l => l.Picture + 3 >= Engine.GetProcessFrames() && l.Took > 1).Select(l => FormattableString.Invariant($"{l.Who} {l.Took:0} ms")));

    /// <summary>For measuring: one line for each.</summary>
    public static IEnumerable<string> Tell() => (Told ?? []).OrderByDescending(t => t.Value.Max()).Select(t =>
        FormattableString.Invariant($"{t.Key}: {t.Value.Sum():0} ms in {t.Value.Count} pictures, longest {t.Value.Max():0.0} ms, {t.Value.Count(v => v > 5)} over 5 ms"));
}
