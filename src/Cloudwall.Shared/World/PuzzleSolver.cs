namespace Cloudwall.Shared.World;

/// <summary>One thing someone does to a puzzle: which stone, for a ball in which direction, and for a bowl what they bring.</summary>
public readonly record struct PuzzleStep(int Stone, int Way = 0, Element With = Element.None);

/// <summary>
/// For checks: solves puzzles with nothing but what anyone can see. What each stone does it finds out by trying. Not for runes that have an
/// order, which someone has to tell.
/// </summary>
public sealed class PuzzleSolver(IslandShape shape)
{
    private readonly byte[]?[] _does = new byte[shape.StateCount][];
    /// <summary>Which other bowls could still be the one that changes with each, or -1 for none.</summary>
    private readonly List<int>[] _links = [.. Enumerable.Range(0, shape.StateCount).Select(i => Enumerable.Range(-1, shape.StateCount + 1).Where(k => k != i).ToList())];
    private readonly Queue<PuzzleStep> _plan = [];
    private byte[]? _expected;

    private int Turns => shape.Puzzle == PuzzleKind.Wind ? 4 : 2;

    public bool Done(byte[] state) => shape.Puzzle switch
    {
        PuzzleKind.Glow => state.All(s => s == 1),
        PuzzleKind.Wind => shape.Trace(state),
        PuzzleKind.Beams => shape.Shine(state),
        PuzzleKind.Balls => shape.AllOn(state),
        PuzzleKind.Elements => Enumerable.Range(0, state.Length).All(i => state[i] == (byte)shape.Wanted(i)),
        _ => throw new NotSupportedException(),
    };

    /// <summary>What happens, as far as is known.</summary>
    private byte[] After(byte[] state, PuzzleStep step)
    {
        byte[] then = [.. state];
        if (shape.Puzzle == PuzzleKind.Balls)
        {
            if (step.Stone == state.Length)
                return [.. shape.Stones.Take(state.Length).Select(s => IslandShape.Number(s.Cell))];
            then[step.Stone] = shape.RollsTo(state, step.Stone, step.Way);
        }
        else if (shape.Puzzle == PuzzleKind.Elements)
            Pour(then, step, _links[step.Stone][0]);
        else
            for (int i = 0; i < then.Length; i++)
                then[i] = (byte)((then[i] + _does[step.Stone]![i]) % Turns);
        return then;
    }

    private static void Pour(byte[] state, PuzzleStep step, int link)
    {
        state[step.Stone] = (byte)IslandShape.After((Bowl)state[step.Stone], step.With);
        if (link >= 0)
            state[link] = (byte)IslandShape.After((Bowl)state[link], step.With);
    }

    /// <summary>What to do next, or null if there is no way.</summary>
    public PuzzleStep? Next(byte[] state)
    {
        if (_plan.Count > 0 && _expected.AsSpan().SequenceEqual(state))
            return Planned(state);
        _plan.Clear();
        if (shape.Puzzle is not (PuzzleKind.Balls or PuzzleKind.Elements) && Array.IndexOf(_does, null) is >= 0 and var unknown)
            return new PuzzleStep(unknown);
        static string Key(byte[] s) => string.Concat(s.Select(b => (char)('0' + b)));
        var from = new Dictionary<string, (string? Before, PuzzleStep Step)> { [Key(state)] = (null, default) };
        var next = new Queue<byte[]>([state]);
        while (next.TryDequeue(out var now))
        {
            if (Done(now))
            {
                var way = new List<PuzzleStep>();
                for (var (before, step) = from[Key(now)]; before != null; (before, step) = from[before!])
                    way.Add(step);
                way.Reverse();
                way.ForEach(_plan.Enqueue);
                return _plan.Count == 0 ? null : Planned(state);
            }
            foreach (var step in Steps)
                if (Certain(now, step) && After(now, step) is var then && from.TryAdd(Key(then), (Key(now), step)))
                    next.Enqueue(then);
        }
        // What it believes about some bowl must be wrong, so it tries one of those that could still be linked to several others.
        if (shape.Puzzle != PuzzleKind.Elements)
            return null;
        int Tells(PuzzleStep step) => _links[step.Stone].Select(link =>
        {
            byte[] then = [.. state];
            Pour(then, step, link);
            return Key(then);
        }).Distinct().Count();
        var some = Steps.Where(s => Changes(state, s)).ToList();
        return some.Count == 0 ? null : some.MaxBy(Tells) is var best && Tells(best) > 1 ? best : some[_tries++ % some.Count];
    }

    private int _tries;

    private static bool Changes(byte[] state, PuzzleStep step) => (byte)IslandShape.After((Bowl)state[step.Stone], step.With) != state[step.Stone];

    /// <summary>Whether a step is sure to do something.</summary>
    private bool Certain(byte[] state, PuzzleStep step) => shape.Puzzle != PuzzleKind.Elements || _links[step.Stone].Count == 1 || Changes(state, step);

    private PuzzleStep Planned(byte[] state)
    {
        var step = _plan.Dequeue();
        _expected = After(state, step);
        return step;
    }

    private IEnumerable<PuzzleStep> Steps => shape.Puzzle switch
    {
        PuzzleKind.Balls => Enumerable.Range(0, shape.StateCount * 4).Select(i => new PuzzleStep(i / 4, i % 4)).Append(new PuzzleStep(shape.StateCount)),
        PuzzleKind.Elements => Enumerable.Range(0, shape.StateCount * 2).Select(i => new PuzzleStep(i / 2, 0, i % 2 == 0 ? Element.Fire : Element.Water)),
        _ => Enumerable.Range(0, shape.StateCount).Select(i => new PuzzleStep(i)),
    };

    /// <summary>Learns from what a step did.</summary>
    public void Saw(byte[] before, PuzzleStep step, byte[] after)
    {
        if (shape.Puzzle == PuzzleKind.Elements)
            _links[step.Stone].RemoveAll(link =>
            {
                byte[] then = [.. before];
                Pour(then, step, link);
                return !then.AsSpan().SequenceEqual(after);
            });
        else if (shape.Puzzle != PuzzleKind.Balls)
            _does[step.Stone] ??= [.. after.Select((s, i) => (byte)((s - before[i] + Turns) % Turns))];
    }
}
