namespace Cloudwall.Server;

/// <summary>The settings file of a server: one "name = value" on each line. Everything after a # at the beginning of a line is a remark.</summary>
public static class ServerConfig
{
    /// <summary>What may be in it. All of them can also be given on the command line, which then counts instead.</summary>
    public static readonly string[] Names = ["port", "password", "admins", "max-players", "max-per-address", "world"];
    private static readonly string[] Numbers = ["port", "max-players", "max-per-address"];

    /// <summary>The same as it would be on the command line. A value that is left empty counts as not being there.</summary>
    /// <param name="folder">Where the file is. The world is looked for from there.</param>
    public static List<string> Read(string text, string folder)
    {
        var args = new List<string>();
        int number = 0;
        foreach (string raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            number++;
            string line = raw.Trim();
            if (line == "" || line[0] == '#')
                continue;
            // A password may have such a sign in it as well.
            int at = line.IndexOf('=');
            if (at < 0)
                throw new InvalidDataException($"Line {number} of the settings is not \"name = value\".");
            string name = line[..at].Trim().ToLowerInvariant(), value = line[(at + 1)..].Trim();
            if (!Names.Contains(name))
                throw new InvalidDataException($"Line {number} of the settings: there is no \"{name}\". There are: {string.Join(", ", Names)}.");
            if (args.Contains("--" + name))
                throw new InvalidDataException($"Line {number} of the settings: \"{name}\" is there twice.");
            if (value == "")
                continue;
            if (Numbers.Contains(name) && !(int.TryParse(value, out int count) && count is > 0 and <= 65535))
                throw new InvalidDataException($"Line {number} of the settings: \"{name}\" must be a number from 1 to 65535.");
            args.Add("--" + name);
            args.Add(name == "world" ? Path.GetFullPath(value, Path.GetFullPath(folder)) : value);
        }
        return args;
    }
}
