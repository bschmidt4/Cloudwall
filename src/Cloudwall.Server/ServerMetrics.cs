namespace Cloudwall.Server;

public readonly record struct MetricsReport(
    int Players, double P50Ms, double P99Ms, double MaxMs, double WithinBudgetPercent,
    double DownKBpsPerPlayer, long Disconnects);

/// <summary>Measures how long each tick takes and how much is sent.</summary>
public sealed class ServerMetrics
{
    private readonly List<double> _tickMs = [];
    private long _bytes;
    private double _playerSeconds;

    public long Disconnects { get; set; }

    public void AddBytes(int count) => _bytes += count;

    public void AddTick(double milliseconds, int players, double tickSeconds)
    {
        _tickMs.Add(milliseconds);
        _playerSeconds += players * tickSeconds;
    }

    /// <summary>Summarizes everything since the last call, then starts over.</summary>
    public MetricsReport Take(int players, double budgetMs)
    {
        _tickMs.Sort();
        int n = _tickMs.Count;
        double At(double q) => n == 0 ? 0 : _tickMs[Math.Min(n - 1, (int)(n * q))];
        double within = n == 0 ? 100 : 100.0 * _tickMs.Count(t => t <= budgetMs) / n;
        var report = new MetricsReport(players, At(0.5), At(0.99), At(1), within,
            _playerSeconds > 0 ? _bytes / 1024.0 / _playerSeconds : 0, Disconnects);
        _tickMs.Clear();
        _bytes = 0;
        _playerSeconds = 0;
        return report;
    }
}
