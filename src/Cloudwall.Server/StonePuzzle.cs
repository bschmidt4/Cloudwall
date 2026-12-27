using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Stones that people touch: runes that glow, runes with an order, pillars that turn the wind, and mirrors. It is made up backward from its
/// solution, so there always is one. For each stone the state says whether it glows, when it was touched (from 1), or which way it points.
/// </summary>
public sealed class StonePuzzle : IslandPuzzle
{
    /// <summary>With fewer touches than this it would be solved by accident.</summary>
    private const int LeastTouches = 3;

    /// <summary>What else changes with each stone.</summary>
    private readonly byte[][] _linked;
    /// <summary>Which stones to touch, one after the other.</summary>
    private readonly byte[] _order;

    public StonePuzzle(IslandShape shape, ulong secret, byte[]? saved, bool solved) : base(shape, solved)
    {
        int count = shape.Stones.Count;
        var dice = Dice.Secret(secret, 1);
        _linked = new byte[count][];
        _order = [];
        if (shape.Puzzle == PuzzleKind.Order)
            Order(_order = new byte[IslandShape.OrderLength], count, ref dice);
        else
        {
            do
            {
                Link(ref dice);
                Mix(ref dice);
            }
            while (Touches() < LeastTouches);
        }
        if (saved == null)
            return;
        State = [.. saved];
        // The server may have stopped between the last touch and the opening of the door.
        Solved |= shape.Puzzle == PuzzleKind.Order ? InOrder() : Done(State);
    }

    /// <summary>Picks some of the stones, each only once.</summary>
    internal static void Order(byte[] order, int count, ref Dice dice)
    {
        var stones = Enumerable.Range(0, count).Select(i => (byte)i).ToList();
        for (int i = 0; i < order.Length; i++)
        {
            int pick = dice.Next(stones.Count);
            order[i] = stones[pick];
            stones.RemoveAt(pick);
        }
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
            for (int more = Shape.Puzzle == PuzzleKind.Glow ? 1 + dice.Next(2) : dice.Next(2); more > 0; more--)
                if ((byte)dice.Next(count) is var other && other != i && !others.Contains(other))
                    others.Add(other);
            _linked[i] = [.. others];
        }
    }

    /// <summary>Starts from the end, and touches things at random. Touching any of them often enough undoes that.</summary>
    private void Mix(ref Dice dice)
    {
        if (Shape.Puzzle == PuzzleKind.Glow)
            Array.Fill(State, (byte)1);
        else
            for (int i = 0; i < State.Length; i++)
                State[i] = (byte)dice.Next(Turns);
        if (Shape.Puzzle == PuzzleKind.Wind)
            Aim();
        // There are few enough mirrors to look at every way that they can stand, from any one on.
        if (Shape.Puzzle == PuzzleKind.Beams)
            for (int first = dice.Next(1 << State.Length), n = 0; !Done(State); n++)
            {
                if (n > 1 << State.Length)
                    throw new InvalidOperationException("The light can't reach the crystals.");
                for (int i = 0; i < State.Length; i++)
                    State[i] = (byte)((first + n) >> i & 1);
            }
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
            if (Shape.Trace(State, path))
                return true;
            // The last thing it met is where it went wrong, or anything before that.
            for (int i = 0; i < State.Length && left > 0; i++)
                if (path.Contains(Shape.Stones[i].Cell) && !_aimed.Contains(i))
                {
                    _aimed.Add(i);
                    for (int way = 0; way < 4; way++)
                    {
                        State[i] = (byte)way;
                        if (Try(left - 1))
                            return true;
                        path.Clear();
                        Shape.Trace(State, path);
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
    private int Turns => Shape.Puzzle == PuzzleKind.Wind ? 4 : 2;

    private void Press(byte[] state, int stone)
    {
        state[stone] = (byte)((state[stone] + 1) % Turns);
        foreach (byte other in _linked[stone])
            state[other] = (byte)((state[other] + 1) % Turns);
    }

    private bool Done(byte[] state) => Shape.Puzzle switch { PuzzleKind.Glow => !state.Contains((byte)0), PuzzleKind.Beams => Shape.Shine(state), _ => Shape.Trace(state) };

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

    public override bool Touch(int stone, uint tick, Vector3 feet = default, Element with = Element.None)
    {
        if (Solved || Wrong || (uint)stone >= State.Length)
            return false;
        if (Shape.Puzzle != PuzzleKind.Order)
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
                WrongUntil = tick + WrongTicks;
        }
        return true;
    }

    /// <summary>Lets everyone try again after a mistake. Returns whether anything changed.</summary>
    public override bool Update(uint tick)
    {
        // Also after a restart in the middle of that
        if (!Wrong && (Solved || _order.Length == 0 || State.Count(s => s != 0) < _order.Length) || tick < WrongUntil)
            return false;
        WrongUntil = 0;
        Array.Clear(State);
        return true;
    }

    public override IEnumerable<(byte Place, Rune Rune)> Read(int tablet)
    {
        // If there are more tablets than places, some say the same as others.
        int different = Math.Min(Shape.Tablets.Count, _order.Length);
        for (int i = 0; i < _order.Length; i++)
            if (i % different == tablet % different)
                yield return ((byte)i, Shape.Stones[_order[i]].Rune);
    }
}
