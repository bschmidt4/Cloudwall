using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>The puzzle of one island: how it stands, and what nobody is told. There always is a way to solve it.</summary>
public abstract class IslandPuzzle
{
    /// <summary>How long everyone sees that something was wrong, before they can try again.</summary>
    public const uint WrongTicks = 2 * Shared.SimConfig.TickRate;

    protected readonly IslandShape Shape;
    protected uint WrongUntil;

    protected IslandPuzzle(IslandShape shape, bool solved) => (Shape, State, Solved) = (shape, new byte[shape.StateCount], solved);

    /// <summary>Every part of it as a number. What those mean depends on its kind.</summary>
    public byte[] State { get; protected set; }
    public bool Solved { get; protected set; }
    public bool Wrong => WrongUntil != 0;
    /// <summary>How balls of stone last rolled. Empty for all other kinds.</summary>
    public virtual BallMove[] Moves => [];

    /// <param name="secret">Decides whatever players have to find out.</param>
    /// <param name="saved">How it stood, or null for a new island.</param>
    public static IslandPuzzle For(IslandShape shape, ulong secret, byte[]? saved = null, bool solved = false)
    {
        if (saved?.Length != shape.StateCount)
            saved = null;
        return shape.Puzzle switch
        {
            PuzzleKind.Balls => new BallPuzzle(shape, saved, solved),
            PuzzleKind.Voices => new VoicePuzzle(shape, secret, saved, solved),
            PuzzleKind.None => new NoPuzzle(shape),
            PuzzleKind.Elements => new ElementPuzzle(shape, secret, saved, solved),
            _ => new StonePuzzle(shape, secret, saved, solved),
        };
    }

    /// <summary>Someone touches a stone. Returns whether anything changed.</summary>
    /// <param name="feet">Where they stand, from the middle of the island.</param>
    /// <param name="with">What they carry to it.</param>
    public abstract bool Touch(int stone, uint tick, Vector3 feet = default, Element with = Element.None);

    /// <summary>Call once per tick. Returns whether anything changed.</summary>
    public virtual bool Update(uint tick) => false;

    /// <summary>What a tablet says: which rune comes at which place, from 0. Together they tell all of them.</summary>
    public virtual IEnumerable<(byte Place, Rune Rune)> Read(int tablet) => [];
}

/// <summary>Balls that roll until something stops them. Everyone can see all there is to know.</summary>
public sealed class BallPuzzle : IslandPuzzle
{
    /// <summary>How long balls take to vanish and appear where they were in the beginning. No ball ever rolls for exactly as long.</summary>
    public const uint BackTicks = Shared.SimConfig.TickRate;
    private readonly BallMove[] _moves;

    public override BallMove[] Moves => _moves;

    public BallPuzzle(IslandShape shape, byte[]? saved, bool solved) : base(shape, solved)
    {
        _moves = new BallMove[State.Length];
        for (int i = 0; i < State.Length; i++)
            State[i] = IslandShape.Number(shape.Stones[i].Cell);
        if (saved != null && saved.Distinct().Count() == saved.Length)
            State = [.. saved];
        for (int i = 0; i < State.Length; i++)
            _moves[i] = new BallMove(State[i], 0, 0);
    }

    private bool Still(uint tick) => _moves.All(m => tick >= m.Still);

    public override bool Touch(int stone, uint tick, Vector3 feet = default, Element with = Element.None)
    {
        // One after the other, so that none runs into another on the way.
        if (Solved || (uint)stone > State.Length || !Still(tick))
            return false;
        if (stone == State.Length)
        {
            byte[] start = [.. Shape.Stones.Take(State.Length).Select(s => IslandShape.Number(s.Cell))];
            if (State.SequenceEqual(start))
                return false;
            for (int i = 0; i < start.Length; i++)
                _moves[i] = start[i] == State[i] ? new BallMove(State[i], 0, 0) : new BallMove(State[i], tick, tick + BackTicks);
            State = start;
            return true;
        }
        byte from = State[stone], to = Shape.RollsTo(State, stone, Shape.PushedFrom(feet, Shape.PlaceOf(stone, State)));
        if (to == from)
            return false;
        State[stone] = to;
        _moves[stone] = new BallMove(from, tick, tick + IslandShape.RollTicks(from, to));
        return true;
    }

    /// <summary>The vault opens once the last ball has come to rest.</summary>
    public override bool Update(uint tick) => !Solved && Shape.AllOn(State) && Still(tick) && (Solved = true);
}

/// <summary>Runes in an order that only those who stand on the plates in the ruins are told, one at a time.</summary>
public sealed class VoicePuzzle : IslandPuzzle
{
    /// <summary>Which stones to touch, one after the other.</summary>
    private readonly byte[] _order = new byte[IslandShape.VoicesLength];
    private int Runes => Shape.Stones.Count;

    public VoicePuzzle(IslandShape shape, ulong secret, byte[]? saved, bool solved) : base(shape, solved)
    {
        var dice = Dice.Secret(secret, 1);
        StonePuzzle.Order(_order, Runes, ref dice);
        if (saved == null)
            return;
        // Nobody is on the plates any more, and a mistake is forgotten.
        Array.Copy(saved, State, Runes);
        int touched = State.Count(s => s != 0);
        if (touched > _order.Length || Enumerable.Range(0, touched).Any(i => State[_order[i]] != i + 1))
            Array.Clear(State);
        Solved |= touched == _order.Length && State.Any(s => s != 0);
    }

    /// <summary>Whether someone stands on every plate. Otherwise the runes don't answer.</summary>
    public bool Held => !State.AsSpan(Runes).Contains((byte)0);

    /// <summary>Someone stepped onto a plate, or nobody is there any more. Returns whether that is new.</summary>
    public bool Hold(int plate, bool held)
    {
        if (Solved || State[Runes + plate] == (held ? 1 : 0))
            return false;
        State[Runes + plate] = (byte)(held ? 1 : 0);
        return true;
    }

    /// <summary>What someone on a plate sees. They take turns.</summary>
    public (Whisper Says, Rune Rune) Tells(int plate)
    {
        int next = State.AsSpan(0, Runes).ToArray().Count(s => s != 0);
        return Solved ? (Whisper.Nothing, default) : !Held ? (Whisper.Alone, default) : Wrong || next >= _order.Length ? (Whisper.Wait, default)
            : next % Shape.Plates.Count == plate ? (Whisper.Rune, Shape.Stones[_order[next]].Rune) : (Whisper.Wait, default);
    }

    public override bool Touch(int stone, uint tick, Vector3 feet = default, Element with = Element.None)
    {
        if (Solved || Wrong || !Held || (uint)stone >= Runes || State[stone] != 0)
            return false;
        int already = 0;
        for (int i = 0; i < Runes; i++)
            already += State[i] != 0 ? 1 : 0;
        State[stone] = (byte)(already + 1);
        if (_order[already] != stone)
            WrongUntil = tick + WrongTicks;
        else if (already + 1 == _order.Length)
        {
            Solved = true;
            // The plates have done their part.
            Array.Clear(State, Runes, Shape.Plates.Count);
        }
        return true;
    }

    public override bool Update(uint tick)
    {
        if (!Wrong || tick < WrongUntil)
            return false;
        WrongUntil = 0;
        Array.Clear(State, 0, Runes);
        return true;
    }
}

/// <summary>Bowls that change with the fire or water that someone brings, some of them two at a time.</summary>
public sealed class ElementPuzzle : IslandPuzzle
{
    /// <summary>At least this much must be brought.</summary>
    private const int Least = 4, Most = 9;
    /// <summary>Which other bowl changes with each, or -1.</summary>
    private readonly int[] _linked;

    public ElementPuzzle(IslandShape shape, ulong secret, byte[]? saved, bool solved) : base(shape, solved)
    {
        var dice = Dice.Secret(secret, 1);
        _linked = new int[State.Length];
        do
        {
            for (int i = 0; i < _linked.Length; i++)
                _linked[i] = dice.Next(3) == 0 ? -1 : (i + 1 + dice.Next(_linked.Length - 1)) % _linked.Length;
            for (int i = 0; i < State.Length; i++)
                State[i] = (byte)dice.Next(4);
        }
        while (!Good());
        if (saved != null && saved.All(s => s < 4))
            State = [.. saved];
        Solved |= Done(State);
    }

    private bool Done(byte[] state)
    {
        for (int i = 0; i < state.Length; i++)
            if (state[i] != (byte)Shape.Wanted(i))
                return false;
        return true;
    }

    private static int Number(byte[] state) => state.Aggregate(0, (n, s) => n * 4 + s);

    private void Pour(byte[] state, int bowl, Element with)
    {
        state[bowl] = (byte)IslandShape.After((Bowl)state[bowl], with);
        if (_linked[bowl] is >= 0 and var other)
            state[other] = (byte)IslandShape.After((Bowl)state[other], with);
    }

    /// <summary>Whether it takes long enough, and nobody can ever get to where it can't be solved any more.</summary>
    private bool Good()
    {
        var far = new Dictionary<int, int> { [Number(State)] = 0 };
        var before = new Dictionary<int, List<int>>();
        var next = new Queue<byte[]>([State]);
        var ends = new List<int>();
        while (next.TryDequeue(out var now))
        {
            int number = Number(now);
            if (Done(now))
            {
                if (far[number] is < Least or > Most && ends.Count == 0)
                    return false;
                // Nobody goes on from there.
                ends.Add(number);
                continue;
            }
            for (int bowl = 0; bowl < now.Length; bowl++)
                foreach (var with in new[] { Element.Fire, Element.Water })
                {
                    byte[] then = [.. now];
                    Pour(then, bowl, with);
                    if (!before.TryGetValue(Number(then), out var from))
                        before[Number(then)] = from = [];
                    from.Add(number);
                    if (far.TryAdd(Number(then), far[number] + 1))
                        next.Enqueue(then);
                }
        }
        var back = new HashSet<int>(ends);
        var todo = new Queue<int>(ends);
        while (todo.TryDequeue(out int number))
            foreach (int from in before.GetValueOrDefault(number) ?? [])
                if (back.Add(from))
                    todo.Enqueue(from);
        return back.Count == far.Count;
    }

    public override bool Touch(int stone, uint tick, Vector3 feet = default, Element with = Element.None)
    {
        if (Solved || with == Element.None || (uint)stone >= State.Length)
            return false;
        byte[] then = [.. State];
        Pour(then, stone, with);
        if (then.AsSpan().SequenceEqual(State))
            return false;
        State = then;
        Solved = Done(State);
        return true;
    }
}

/// <summary>For islands without a vault. There is nothing to touch, and nothing ever changes.</summary>
public sealed class NoPuzzle(IslandShape shape) : IslandPuzzle(shape, solved: false)
{
    public override bool Touch(int stone, uint tick, Vector3 feet = default, Element with = Element.None) => false;
}
