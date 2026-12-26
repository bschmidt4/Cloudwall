using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Remembers tunnels, how much stone is left in their walls, and whose cellars are still in use.</summary>
internal sealed partial class ServerTerrain
{
    /// <summary>Idle times are only saved in steps this large, in seconds.</summary>
    private const long IdleStep = 3600;

    /// <summary>What was left in each vein, and when.</summary>
    private readonly Dictionary<(uint Cellar, RockCell Cell), (double Stones, long At)> _veins = [];
    private readonly HashSet<(uint Cellar, RockCell Cell)> _rockToSave = [];
    private readonly Dictionary<uint, (long Seconds, long Saved)> _idle = [];
    private readonly HashSet<uint> _idleToSave = [];

    private void LoadRock(WorldChanges saved)
    {
        foreach (var (cellar, cell, stones, at) in saved.Rock)
        {
            // How full it is follows as soon as the clock is known.
            if (stones is { } left)
                _veins[(cellar, cell)] = (left, at);
            Map.SetRock(cellar, cell, stones == null ? RockState.Dug : new RockState(0));
        }
        foreach (var (cellar, seconds) in saved.IdleCellars)
            _idle[cellar] = (seconds, seconds);
    }

    public void SetOwner(uint cellar, string? owner)
    {
        if (owner == null)
            _cellarOwners.Remove(cellar);
        else
            _cellarOwners[cellar] = owner;
        _newOwners.Add((cellar, owner ?? ""));
    }

    public void Dig(uint cellar, RockCell cell)
    {
        // There may have been a vein, if the rules were different then.
        _veins.Remove((cellar, cell));
        if (Map.SetRock(cellar, cell, RockState.Dug))
            _rockToSave.Add((cellar, cell));
    }

    public double StonesIn(uint cellar, RockCell cell, long now, VeinRules rules) => _veins.TryGetValue((cellar, cell), out var vein) ? Left(vein, now, rules) : rules.Stones;

    private static double Left((double Stones, long At) vein, long now, VeinRules rules) =>
        Math.Min(rules.Stones, vein.Stones + Math.Max(0, now - vein.At) * (rules.Stones / (rules.Days * 86400.0)));

    /// <summary>Changes how much stone a vein holds. Returns whether it looks different now.</summary>
    public bool SetVein(uint cellar, RockCell cell, double stones, long now, VeinRules rules)
    {
        _veins[(cellar, cell)] = (stones, now);
        _rockToSave.Add((cellar, cell));
        return Map.SetRock(cellar, cell, new RockState(rules.Fullness(stones)));
    }

    /// <summary>Works out how full veins are now. Returns those that look different.</summary>
    public List<(Cellar Cellar, RockCell Cell)> Refill(long now, TunnelRules rules)
    {
        var changed = new List<(Cellar, RockCell)>();
        // The clock was set back since. They must not wait until then.
        foreach (var (key, vein) in _veins.Where(v => v.Value.At > now).ToList())
        {
            _veins[key] = vein with { At = now };
            _rockToSave.Add(key);
        }
        foreach (var cellar in Map.Cellars)
        {
            var veins = rules.VeinsIn(cellar);
            foreach (var (cell, state) in Map.RockOf(cellar.Id).ToList())
                if (!state.Open && veins.Fullness(StonesIn(cellar.Id, cell, now, veins)) is var full && full != state.Left && Map.SetRock(cellar.Id, cell, new RockState(full)))
                    changed.Add((cellar, cell));
        }
        return changed;
    }

    /// <summary>Counts how long a cellar has been left alone, in seconds, or starts again at 0. After long enough it is nobody's.</summary>
    public void Rest(uint cellar, int seconds, long most)
    {
        var (idle, saved) = _idle.GetValueOrDefault(cellar);
        idle = seconds == 0 ? 0 : idle + seconds;
        if (idle >= most)
        {
            SetOwner(cellar, null);
            idle = 0;
        }
        if (idle - saved >= IdleStep || idle < saved)
        {
            _idleToSave.Add(cellar);
            saved = idle;
        }
        _idle[cellar] = (idle, saved);
    }

    /// <summary>Has all of it saved, before the server stops.</summary>
    public void SaveIdle()
    {
        foreach (var (cellar, (seconds, saved)) in _idle.ToList())
            if (seconds != saved)
            {
                _idleToSave.Add(cellar);
                _idle[cellar] = (seconds, seconds);
            }
    }

    private void CollectRock(WorldChanges changes)
    {
        foreach (var (cellar, cell) in _rockToSave)
            changes.Rock.Add(_veins.TryGetValue((cellar, cell), out var vein) ? new SavedRock(cellar, cell, vein.Stones, vein.At) : new SavedRock(cellar, cell, null, 0));
        _rockToSave.Clear();
        foreach (uint cellar in _idleToSave)
            changes.IdleCellars.Add((cellar, _idle[cellar].Seconds));
        _idleToSave.Clear();
    }
}
