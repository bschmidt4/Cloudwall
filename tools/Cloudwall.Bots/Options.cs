using System.Globalization;
using Cloudwall.Shared.Net;

namespace Cloudwall.Bots;

/// <summary>Reads "--name value" pairs.</summary>
internal sealed class Options(string[] args)
{
    public string Get(string name, string fallback)
    {
        int i = Array.IndexOf(args, "--" + name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    /// <summary>The same each time, because the names of bots belong to it in worlds that are kept.</summary>
    public PlayerKey Key { get; } = PlayerKey.Load(Path.Combine(Path.GetTempPath(), "cloudwall-bots.key"));

    public int Get(string name, int fallback) => int.Parse(Get(name, fallback.ToString()), CultureInfo.InvariantCulture);
}
