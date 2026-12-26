using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// The puzzle of one island: how its stones stand, and what nobody is told. It is made up backward from its solution, so there always is one.
/// </summary>
public sealed class IslandPuzzle
{
    /// <summary>How long everyone sees that the runes were touched in the wrong order, before they can try again.</summary>
    public const uint WrongTicks = 2 * Shared.SimConfig.TickRate;
    /// <summary>With fewer touches than this it would be solved by accident.</summary>
    private const int LeastTouches = 3;

    private readonly IslandShape _shape;
    /// <summary>What else changes with each stone.</summary>
    private readonly byte[][] _linked;
    /// <summary>Which stones to touch, one after the other.</summary>
    private readonly byte[] _order;
    private uint _wrongUntil;

    /// <summary>For each stone: whether it glows, when it was touched (from 1), or which way it points.</summary>
    public byte[] State { get; private set; }
    public bool Solved { get; private set; }
    public bool Wrong => _wrongUntil != 0;

    /// <param name="saved">How the stones stood, or null for a new island.</param>
    public IslandPuzzle(IslandShape shape, ulong secret, byte[]? saved = null, bool solved = false)
    {
        _shape = shape;
        int count = shape.Stones.Count;
        var dice = Dice.Secret(secret, 1);
        _linked = new byte[count][];
        _order = [];
        State = new byte[count];
        Solved = solved;
        if (shape.Puzzle == PuzzleKind.Order)
        {
            var stones = Enumerable.Range(0, count).Select(i => (byte)i).ToList();
            _order = new byte[IslandShape.OrderLength];
            for (int i = 0; i < _order.Length; i++)
            {
                int pick = dice.Next(stones.Count);
                _order[i] = stones[pick];
                stones.RemoveAt(pick);
            }
        }
        else
        {
            do
            {
                Link(ref dice);
                Mix(ref dice);
            }
            while (Touches() < LeastTouches);
        }
        if (saved?.Length != count)
            return;
        State = [.. saved];
        // The server may have stopped between the last touch and the opening of the door.
        Solved |= shape.Puzzle == PuzzleKind.Order ? InOrder() : Done(State);
    }

    private bool InOrder()
    {
        for (int i = 0; i < _order.Length; i++)
            if (State[_order[i]] != i + 1)
                return false;
        return true;
    }

    private void Link(ref Dice dice)
    {
        int count = _linked.Length;
        for (int i = 0; i < count; i++)
        {
            // A pillar turns another one now and then, a rune always changes one or two.
            var others = new List<byte>();
            for (int more = _shape.Puzzle == PuzzleKind.Glow ? 1 + dice.Next(2) : dice.Next(2); more > 0; more--)
                if ((byte)dice.Next(count) is var other && other != i && !others.Contains(other))
                    others.Add(other);
            _linked[i] = [.. others];
        }
    }

    /// <summary>Starts from the end, and touches things at random. Touching any of them often enough undoes that.</summary>
    private void Mix(ref Dice dice)
    {
        if (_shape.Puzzle == PuzzleKind.Glow)
            Array.Fill(State, (byte)1);
        else
            for (int i = 0; i < State.Length; i++)
                State[i] = (byte)dice.Next(4);
        if (_shape.Puzzle == PuzzleKind.Wind)
            Aim();
        for (int i = 0; i < State.Length; i++)
            for (int n = dice.Next(Turns); n > 0; n--)
                Press(State, i);
    }

    /// <summary>Points the pillars so that the wind reaches the vault.</summary>
    private void Aim()
    {
        var path = new List<(int, int)>();
        bool Try(int left)
        {
            path.Clear();
            if (_shape.Trace(State, path))
                return true;
            // The last thing it met is where it went wrong, or anything before that.
            for (int i = 0; i < State.Length && left > 0; i++)
                if (path.Contains(_shape.Stones[i].Cell) && !_aimed.Contains(i))
                {
                    _aimed.Add(i);
                    for (int way = 0; way < 4; way++)
                    {
                        State[i] = (byte)way;
                        if (Try(left - 1))
                            return true;
                        path.Clear();
                        _shape.Trace(State, path);
                    }
                    _aimed.Remove(i);
                    return false;
                }
            return false;
        }
        _aimed.Clear();
        if (!Try(State.Length))
            throw new InvalidOperationException("The wind can't reach the vault.");
    }

    private readonly HashSet<int> _aimed = [];

    /// <summary>After how many touches a stone is as it was.</summary>
    private int Turns => _shape.Puzzle == PuzzleKind.Glow ? 2 : 4;

    private void Press(byte[] state, int stone)
    {
        state[stone] = (byte)((state[stone] + 1) % Turns);
        foreach (byte other in _linked[stone])
            state[other] = (byte)((state[other] + 1) % Turns);
    }

    private bool Done(byte[] state) => _shape.Puzzle == PuzzleKind.Glow ? !state.Contains((byte)0) : _shape.Trace(state);

    /// <summary>How many touches it takes at least, up to what is enough.</summary>
    private int Touches()
    {
        var now = new List<byte[]> { State };
        for (int touches = 0; touches < LeastTouches; touches++)
        {
            if (now.Exists(Done))
                return touches;
            now = [.. now.SelectMany(s => Enumerable.Range(0, s.Length).Select(i =>
            {
                byte[] next = [.. s];
                Press(next, i);
                return next;
            }))];
        }
        return now.Exists(Done) ? LeastTouches : LeastTouches + 1;
    }

    /// <summary>Someone touches a stone. Returns whether anything changed.</summary>
    public bool Touch(int stone, uint tick)
    {
        if (Solved || Wrong || (uint)stone >= State.Length)
            return false;
        if (_shape.Puzzle != PuzzleKind.Order)
        {
            Press(State, stone);
            Solved = Done(State);
            return true;
        }
        if (State[stone] != 0)
            return false;
        int already = State.Count(s => s != 0);
        State[stone] = (byte)(already + 1);
        if (already + 1 == _order.Length)
        {
            Solved = InOrder();
            if (!Solved)
                _wrongUntil = tick + WrongTicks;
        }
        return true;
    }

    /// <summary>Lets everyone try again after a mistake. Returns whether anything changed.</summary>
    public bool Update(uint tick)
    {
        // Also after a restart in the middle of that
        if (!Wrong && (Solved || _order.Length == 0 || State.Count(s => s != 0) < _order.Length) || tick < _wrongUntil)
            return false;
        _wrongUntil = 0;
        Array.Clear(State);
        return true;
    }

    /// <summary>What a tablet says: which rune comes at which place, from 0. Together they tell all of them.</summary>
    public IEnumerable<(byte Place, Rune Rune)> Read(int tablet)
    {
        for (int i = 0; i < _order.Length; i++)
            if (i % _shape.Tablets.Count == tablet)
                yield return ((byte)i, _shape.Stones[_order[i]].Rune);
    }
}
