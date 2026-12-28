namespace Cloudwall.Shared.World;

/// <summary>
/// When there is music. In the menu it begins right away. In the world there is a piece now and then, with minutes of nothing in between, and never while
/// there is a fight. Calmer ones are for the night. Knows nothing of how it is played.
/// </summary>
public sealed class MusicPlan(IReadOnlyList<string> menu, IReadOnlyList<string> day, IReadOnlyList<string> night, Random random)
{
    /// <summary>How long it is quiet in the world, in seconds, how long until the first piece there, and how long in the menu.</summary>
    public static readonly (float Least, float Most) Between = (240f, 540f), First = (60f, 150f), InMenu = (12f, 25f);
    /// <summary>How long after a fight there can be any at the earliest.</summary>
    public const float AfterFight = 90f;
    public const float FadeSeconds = 5f;

    private readonly List<string> _last = [];
    private bool? _inMenu;
    private float _wait;

    /// <summary>What is being played, or null.</summary>
    public string? Playing { get; private set; }
    /// <summary>How loud, from 0 to 1. It fades instead of breaking off.</summary>
    public float Share { get; private set; }
    private bool _fades;
    /// <summary>How long it stays quiet, as things are.</summary>
    public float Wait => _wait;

    private float Some((float Least, float Most) span) => span.Least + random.NextSingle() * (span.Most - span.Least);

    /// <summary>The piece came to its end.</summary>
    public void Ended()
    {
        (Playing, Share, _fades) = (null, 0f, false);
        _wait = Some(_inMenu == true ? InMenu : Between);
    }

    /// <param name="fight">Whether someone is after the player.</param>
    public void Step(float delta, bool inMenu, bool dark, bool fight)
    {
        if (_inMenu != inMenu)
        {
            _fades = Playing != null;
            _wait = inMenu ? 1f : Some(First);
            _inMenu = inMenu;
        }
        if (fight && !inMenu)
        {
            // One that was cut off counts as heard, or it would begin again after each skirmish.
            if (Playing != null && !_fades)
                (_fades, _wait) = (true, Some(Between));
            _wait = MathF.Max(_wait, AfterFight);
        }
        if (Playing != null)
        {
            Share = _fades ? MathF.Max(0f, Share - delta / FadeSeconds) : 1f;
            if (Share > 0f)
                return;
            (Playing, _fades) = (null, false);
        }
        if ((_wait -= delta) > 0f)
            return;
        var from = inMenu ? menu : dark ? night : day;
        // Not one of the last two, as long as there are others
        var fresh = from.Where(p => !_last.Contains(p)).ToList();
        if (fresh.Count == 0)
            fresh = from.Where(p => from.Count == 1 || p != _last[^1]).ToList();
        if (fresh.Count == 0)
            return;
        (Playing, Share) = (fresh[random.Next(fresh.Count)], 1f);
        _last.Add(Playing);
        if (_last.Count > 2)
            _last.RemoveAt(0);
    }
}
