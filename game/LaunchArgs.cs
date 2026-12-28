using System;
using System.Globalization;

namespace Cloudwall.Game;

/// <summary>Options after "--" on the command line, such as "-- --server --port 7777".</summary>
public sealed class LaunchArgs(string[] args)
{
    /// <summary>The same with more of them. Those that are there already count instead.</summary>
    /// <param name="more">Names and values in turn, as on the command line.</param>
    public LaunchArgs With(System.Collections.Generic.IReadOnlyList<string> more)
    {
        var all = new System.Collections.Generic.List<string>(args);
        for (int i = 0; i + 1 < more.Count; i += 2)
            if (Array.IndexOf(args, more[i]) < 0)
                all.AddRange([more[i], more[i + 1]]);
        return new LaunchArgs([.. all]);
    }

    public bool Has(string name) => Array.IndexOf(args, "--" + name) >= 0;

    public string Get(string name, string fallback)
    {
        int i = Array.IndexOf(args, "--" + name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    public int Get(string name, int fallback) => int.Parse(Get(name, fallback.ToString()), CultureInfo.InvariantCulture);
    public float Get(string name, float fallback) => float.Parse(Get(name, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
}
