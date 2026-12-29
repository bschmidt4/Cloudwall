using System.Numerics;
using System.Runtime.InteropServices;

namespace Cloudwall.Shared.Building;

/// <summary>
/// Balloons float above what they were tied to, each on one rope, and push each other aside. Everyone works out the same place in which one
/// comes to rest, which is where shots hit it. How it sways around that is only for the eye.
/// </summary>
public static class Balloons
{
    /// <summary>How long the rope is, how far below its middle a balloon ends, and how close to its middle others come.</summary>
    public const float Rope = 1.6f, Below = 1.2f, Radius = 1.3f;
    /// <summary>How far the middle of one can get from where it is tied.</summary>
    public const float Reach = Rope + Below;
    private const int Rounds = 90;
    private const float Rises = 0.08f;

    /// <summary>Moves balloons apart, out of whatever is solid, and back to where their ropes let them be.</summary>
    /// <param name="near">What is solid close to each of them.</param>
    public static void Settle(Span<Vector3> balls, ReadOnlySpan<Vector3> ties, IReadOnlyList<SolidBox[]> near)
    {
        for (int i = 0; i < balls.Length; i++)
            for (int j = i + 1; j < balls.Length; j++)
            {
                Vector3 apart = balls[j] - balls[i];
                float far = apart.Length();
                if (far >= 2f * Radius)
                    continue;
                // Two in the same place have to begin somewhere.
                Vector3 way = far > 1e-3f ? apart / far : Vector3.Normalize(new Vector3(1f, 0f, 0.3f * (j - i)));
                Vector3 push = way * ((2f * Radius - far) / 2f);
                (balls[i], balls[j]) = (balls[i] - push, balls[j] + push);
            }
        for (int i = 0; i < balls.Length; i++)
        {
            foreach (var box in near[i])
            {
                Vector3 off = balls[i] - box.Nearest(balls[i]);
                float far = off.Length();
                if (far < Radius)
                    balls[i] += far > 1e-3f ? off * (Radius / far - 1f) : new Vector3(0f, 0.2f, 0f);
            }
            Vector3 rope = balls[i] - ties[i];
            if (rope.Length() is var length && length > Reach)
                balls[i] = ties[i] + rope * (Reach / length);
        }
    }

    /// <summary>Where they end up when nothing moves.</summary>
    internal static Vector3[] AtRest(ReadOnlySpan<Vector3> ties, ReadOnlySpan<Vector3> cells, IReadOnlyList<SolidBox[]> near)
    {
        var balls = new Vector3[ties.Length];
        for (int i = 0; i < balls.Length; i++)
            // Leaning toward its own cell, so that those on one pillar go different ways
            balls[i] = ties[i] + (cells[i] - ties[i]) * 0.4f + new Vector3(0f, Reach * 0.8f, 0f);
        for (int round = 0; round < Rounds; round++)
        {
            foreach (ref var ball in balls.AsSpan())
                ball.Y += Rises;
            Settle(balls, ties, near);
        }
        return balls;
    }
}

public sealed partial class Building
{
    private Dictionary<uint, (Vector3 Tie, Vector3 Middle)>? _balloons;
    private Dictionary<uint, Piece> _afloat = [];
    private int _balloonsHere;

    /// <summary>Where each balloon is tied, and where its middle rests.</summary>
    public IReadOnlyDictionary<uint, (Vector3 Tie, Vector3 Middle)> Floating => _balloons ??= Float();

    /// <summary>What is solid close to where something is tied, other than balloons.</summary>
    public SolidBox[] SolidNear(Vector3 tie) => [.. Standing(tie, Balloons.Reach + Balloons.Radius).Where(p => p.Shape != PieceShape.Balloon).SelectMany(BoxesOf)
        .Where(b => b.DistanceTo(tie) < Balloons.Reach + Balloons.Radius)];

    private Dictionary<uint, (Vector3, Vector3)> Float()
    {
        // In an order that doesn't depend on who built what first.
        var all = _slots.Values.Where(p => p.Shape == PieceShape.Balloon).OrderBy(p => (p.At.Level, p.At.Z, p.At.X)).ToList();
        _afloat = all.ToDictionary(p => p.Id);
        var used = new Dictionary<Vector3, int>();
        var ties = new Vector3[all.Count];
        var cells = new Vector3[all.Count];
        for (int i = 0; i < ties.Length; i++)
        {
            Vector3 tie = TieOf(all[i].At, used);
            used[tie] = used.GetValueOrDefault(tie) + 1;
            (ties[i], cells[i]) = (ToWorld(tie), PoseOf(PieceShape.Balloon, all[i].At).At);
        }
        var rest = Balloons.AtRest(ties, cells, [.. ties.Select(SolidNear)]);
        return all.Select((p, i) => (p.Id, ties[i], rest[i])).ToDictionary(b => b.Id, b => (b.Item2, b.Item3));
    }

    /// <summary>Where a new balloon would be tied.</summary>
    public Vector3 TieOf(in Place place) => ToWorld(TieOf(place, null));

    /// <summary>To the middle of the floor it is on, or else to one of the walls and pillars around it, best where there is no other rope yet.</summary>
    private Vector3 TieOf(Place p, Dictionary<Vector3, int>? used)
    {
        Vector3 middle = PieceForm.Pose(PieceShape.Balloon, p).At;
        if (At(new Slot(SlotKind.Cell, p.X, p.Level, p.Z)) != null)
            return middle;
        used ??= Floating.Values.GroupBy(f => ToLocal(f.Tie)).ToDictionary(g => g.Key, g => g.Count());
        var best = (Uses: int.MaxValue, Rank: 0, Side: 0, X: 0, Z: 0);
        Vector3 tie = middle;
        foreach (var (joint, _) in JointsOf(PieceShape.Balloon, p))
            foreach (var (holder, _) in CollectionsMarshal.AsSpan(_joints.GetValueOrDefault(joint)))
            {
                if (holder.Shape == PieceShape.Balloon)
                    continue;
                Vector3 at = new Vector3(joint.X, joint.Level, joint.Z) * PieceForm.Grid
                    + (joint.Corner ? joint.Side == Middling ? new Vector3(PieceForm.Grid / 2f, 0f, PieceForm.Grid / 2f) : default : joint.Side == 0 ? new Vector3(PieceForm.Grid / 2f, 0f, 0f) : new Vector3(0f, 0f, PieceForm.Grid / 2f));
                // The middle of an edge looks better than its ends, unless there is only a pillar.
                var its = (used.GetValueOrDefault(at), holder.Shape == PieceShape.Pillar ? 0 : joint.Corner ? 2 : 1, joint.Side, joint.X, joint.Z);
                if (its.CompareTo(best) < 0)
                    (best, tie) = (its, at);
            }
        return tie;
    }

    /// <summary>Where a piece is that has been built. The same as its place in the grid, unless it floats.</summary>
    public (Vector3 At, Quaternion Turn) PoseOf(Piece piece) => piece.Shape == PieceShape.Balloon && Floating.TryGetValue(piece.Id, out var it)
        ? (it.Middle - new Vector3(0f, Balloons.Reach, 0f), Turn) : PoseOf(piece.Shape, piece.At);

    /// <summary>Where a new piece would show: a balloon straight above where it would be tied.</summary>
    public (Vector3 At, Quaternion Turn) PoseOfNew(PieceShape shape, in Place place) => shape == PieceShape.Balloon ? (TieOf(place), Turn) : PoseOf(shape, place);

    /// <summary>The middle of a piece that has been built.</summary>
    public Vector3 MiddleOf(Piece piece)
    {
        if (piece.Shape == PieceShape.Balloon && Floating.TryGetValue(piece.Id, out var it))
            return it.Middle;
        return MiddleOf(piece.Shape, piece.At);
    }
}
