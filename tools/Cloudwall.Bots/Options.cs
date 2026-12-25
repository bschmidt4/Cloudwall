using System.Globalization;

namespace Cloudwall.Bots;

/// <summary>Reads "--name value" pairs.</summary>
internal sealed class Options(string[] args)
{
    public string Get(string name, string fallback)
    {
        int i = Array.IndexOf(args, "--" + name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    public int Get(string name, int fallback) => int.Parse(Get(name, fallback.ToString()), CultureInfo.InvariantCulture);
}
