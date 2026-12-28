using Cloudwall.Shared.Net;

namespace Cloudwall.Shared.Items;

/// <summary>What essences make someone better at, for good. Saved by name, so never rename one.</summary>
public enum Power : byte { Health, Stamina, Running, Gliding, Carrying }

/// <summary>How much essences help. Each one closes the same part of the gap to the most there can be, so the first help the most.</summary>
/// <param name="Ceiling">What nobody ever gets beyond, as a part of what everyone has.</param>
/// <param name="Closes">Which part of what is missing to that each of them adds.</param>
public sealed record PowerRules(float Ceiling, float Closes)
{
    /// <summary>One that would add less than this is not used up for it.</summary>
    private const float Noticeable = 0.0025f;

    public string? Problem => Ceiling is not (>= 0.01f and <= 1f) || Closes is not (>= 0.01f and <= 1f) ? "ceiling and closes must be 0.01 to 1" : null;

    /// <summary>How much better someone is after this many.</summary>
    public float After(int count) => Ceiling * (1f - MathF.Pow(1f - Closes, count));

    public bool Helps(int count) => count < byte.MaxValue && After(count + 1) - After(count) >= Noticeable;
}

/// <summary>How many essences of each kind someone has taken in, and what a strange fruit taught them.</summary>
/// <param name="ReadyAt">When a legendary power has rested enough, in seconds since 1970. It goes on resting while its owner is away. Only the server knows it, players are told how long it still takes.</param>
public readonly record struct Powers(byte Health, byte Stamina, byte Running, byte Gliding, byte Carrying, Gift Gift = default, long ReadyAt = 0)
{
    public byte this[Power power] => power switch
    {
        Power.Health => Health, Power.Stamina => Stamina, Power.Running => Running, Power.Gliding => Gliding, _ => Carrying,
    };

    public Powers With(Power power, byte count) => power switch
    {
        Power.Health => this with { Health = count }, Power.Stamina => this with { Stamina = count }, Power.Running => this with { Running = count },
        Power.Gliding => this with { Gliding = count }, _ => this with { Carrying = count },
    };

    /// <summary>How many percent better they are at something.</summary>
    public byte Percent(Power power, PowerRules? rules) => (byte)MathF.Round(100f * (rules?.After(this[power]) ?? 0f));

    public void Write(PacketWriter w)
    {
        foreach (var power in Enum.GetValues<Power>())
            w.Byte(this[power]);
        Gift.Write(w);
    }

    public static Powers Read(ref PacketReader r) => new(r.Byte(), r.Byte(), r.Byte(), r.Byte(), r.Byte(), Gift.Read(ref r));

    /// <summary>As saved: "Health=2 Running=1 Gift=0101010180800000".</summary>
    public override string ToString()
    {
        var all = this;
        return string.Join(' ', Enum.GetValues<Power>().Where(p => all[p] > 0).Select(p => $"{p}={all[p]}").Concat(all.Gift.Made ? [$"Gift={all.Gift.ToText()}"] : []).Concat(all.ReadyAt > 0 ? [$"Ready={all.ReadyAt}"] : []));
    }

    public static Powers Parse(string text)
    {
        var all = default(Powers);
        foreach (string part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            all = part.StartsWith("Gift=") && Gift.Parse(part[5..]) is { } gift ? all with { Gift = gift } : part.StartsWith("Ready=") && long.TryParse(part[6..], out long ready) ? all with { ReadyAt = ready } : part.Split('=') is [var name, var count] && Enum.TryParse<Power>(name, out var power) && Enum.IsDefined(power) && byte.TryParse(count, out byte number)
                ? all.With(power, number) : throw new InvalidDataException($"Saved powers are damaged: \"{text}\"");
        return all;
    }
}
