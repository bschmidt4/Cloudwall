using System;
using System.Globalization;

namespace Cloudwall.Game;

/// <summary>Options after "--" on the command line, such as "-- --server --port 7777".</summary>
public sealed class LaunchArgs(string[] args)
{
    public bool Has(string name) => Array.IndexOf(args, "--" + name) >= 0;

    public string Get(string name, string fallback)
    {
        int i = Array.IndexOf(args, "--" + name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    public int Get(string name, int fallback) => int.Parse(Get(name, fallback.ToString()), CultureInfo.InvariantCulture);
    public float Get(string name, float fallback) => float.Parse(Get(name, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
}
