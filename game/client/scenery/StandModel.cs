using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World.Towns;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Something that a trader moves with their hands, and where those have hold of it.</summary>
public interface IHandled
{
    /// <summary>Where both hands go, in the world. Null for one that isn't needed.</summary>
    (Vector3? A, Vector3? B) Holds { get; }
    Vector3 GlobalPosition { get; }
    /// <summary>Whether something is in the way above, so that they have to go down on their knees rather than bend over it.</summary>
    bool Under => false;
}

public static class Handled
{
    /// <summary>Everything that is being moved at the moment.</summary>
    public static readonly List<IHandled> All = [];

    /// <summary>What someone's left and right hand are busy with.</summary>
    /// <param name="under">Whether they have to reach under something.</param>
    public static (Vector3? Left, Vector3? Right) By(Node3D who, out bool under)
    {
        under = false;
        All.RemoveAll(h => h is GodotObject thing && !GodotObject.IsInstanceValid(thing));
        if (All.Where(h => h.GlobalPosition.DistanceTo(who.GlobalPosition) < 2.8f).MinBy(h => h.GlobalPosition.DistanceSquaredTo(who.GlobalPosition)) is not { } thing)
            return default;
        under = thing.Under;
        var (a, b) = thing.Holds;
        float Right(Vector3 at) => (at - who.GlobalPosition).Dot(who.GlobalBasis.X);
        return a is { } one && b is { } two ? Right(one) < Right(two) ? (a, b) : (b, a) : (a ?? b) is { } only ? Right(only) < 0f ? (only, null) : (null, only) : default;
    }
}

/// <summary>
/// The stand of a trader, which folds into a case. The table opens in the middle, and its legs, the board for notes and the poles with the roof
/// swing out of it. Nothing but cloth ever changes its shape. Its front is +Z, and the trader is behind it.
/// </summary>
public partial class StandModel : Node3D, IHandled
{
    /// <summary>How long it takes to put it up, in seconds.</summary>
    public static float Seconds => StandMotion.Unfolds;
    /// <summary>How high the hinge in the middle is, when it is open and when it is a case.</summary>
    private const float HingeOpen = 0.75f, HingeClosed = 0.955f;
    private const float Quarter = Mathf.Pi / 2f, Slope = 0.15f, Deep = 0.965f;

    /// <summary>One side of it. The left one is a mirror image.</summary>
    private sealed class Half
    {
        public required Node3D Root, Drape, Legs, Board, Pole, Top, Bar, Arm, Cloth, Roll, Edge, Front, Back;
    }

    private readonly Half _right, _left;
    private readonly Node3D _plate, _lantern;
    private readonly Node3D[] _straps;
    private float _at = Seconds;
    private (Vector3? A, Vector3? B) _holds;

    public StandModel() : this(0, 9) { }

    public StandModel(int main, int second)
    {
        // Which pattern the roof has goes with the colors.
        int pattern = (main * 5 + second) % 3;
        Node3D Part(Node3D to, Kit kit, Vector3 at)
        {
            var node = new Node3D { Position = at };
            foreach (var (mesh, material) in CampModel.Known(kit, main, second))
                node.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material });
            to.AddChild(node);
            return node;
        }
        Half Side(float side)
        {
            var mirror = new Node3D { Scale = new Vector3(side, 1f, 1f) };
            AddChild(mirror);
            var root = Part(mirror, Kit.StandTop, Vector3.Zero);
            var pole = Part(root, Kit.StandPole, new Vector3(0.93f, 0.06f, -0.385f));
            var top = Part(pole, Kit.StandPoleTop, Vector3.Zero);
            var bar = Part(top, Kit.StandBar, new Vector3(0f, 0.85f, -0.07f));
            return new Half
            {
                Root = root, Pole = pole, Top = top, Bar = bar, Drape = Part(root, Kit.StandDrape, new Vector3(0.953f, 0.113f, 0f)), Legs = Part(root, Kit.StandLegs, new Vector3(0.87f, 0.022f, 0f)),
                Board = Part(root, Kit.StandBoard, new Vector3(0f, 0.058f, 0.31f)), Arm = Part(top, Kit.StandArm, new Vector3(0f, 0.85f, 0.03f)), Cloth = Part(bar, pattern switch { 0 => Kit.StandCloth, 1 => Kit.StandClothPlain, _ => Kit.StandClothBands }, new Vector3(0f, 0.016f, 0f)), Roll = Part(bar, pattern == 0 ? Kit.StandRoll : Kit.StandRollPlain, Vector3.Zero),
                Edge = Part(bar, Kit.StandEdge, Vector3.Zero), Front = Part(bar, Kit.StandValance, Vector3.Zero), Back = Part(bar, Kit.StandValance, new Vector3(0f, 0.01f, -0.02f)),
            };
        }
        (_right, _left) = (Side(1f), Side(-1f));
        _plate = Part(this, Kit.StandPlate, Vector3.Zero);
        _lantern = Part(this, Kit.StandLantern, Vector3.Zero);
        _straps = [Part(this, Kit.StandStrap, Vector3.Zero), Part(this, Kit.StandStrap, Vector3.Zero)];
        Pose(Seconds);
        (_boardRight, _boardLeft) = (Within(_right.Board), Within(_left.Board));
    }

    public (Vector3? A, Vector3? B) Holds => (_holds.A is { } a ? ToGlobal(a) : null, _holds.B is { } b ? ToGlobal(b) : null);

    public bool Under => _at > StandMotion.Open.To + 0.1f && _at < StandMotion.LegB.To + 0.1f;

    /// <summary>Whether someone is busy putting it up or away.</summary>
    public bool Moves
    {
        set
        {
            Handled.All.Remove(this);
            if (value)
                Handled.All.Add(this);
        }
    }

    public override void _ExitTree() => Handled.All.Remove(this);

    /// <summary>What can be heard, and when.</summary>
    private static readonly (float At, string Sound, float Loud, float Pitch)[] Heard =
    [
        (StandMotion.StrapA.From, "sail-flaps", -16f, 1.7f), (StandMotion.StrapB.From, "sail-flaps", -16f, 1.6f), (StandMotion.Open.From, "take-wood", -6f, 0.9f), (StandMotion.Open.To, "put-down", -8f, 1f), (StandMotion.LegA.To, "put-down", -4f, 1.3f), (StandMotion.LegB.To, "put-down", -4f, 1.25f),
        .. HeardAt(StandMotion.Right), .. HeardAt(StandMotion.Left), (StandMotion.Roof.From + 0.1f, "sail-flaps", -9f, 1.15f), ((StandMotion.Roof.From + StandMotion.Roof.To) / 2f, "sail-flaps", -11f, 1.05f), (StandMotion.Plate.To, "put-down", -8f, 1.6f), (StandMotion.Lantern.To, "put-down", -12f, 1.9f),
    ];

    private static (float, string, float, float)[] HeardAt(StandMotion.Side side) => [(side.Swing.From, "take-wood", -9f, 1.2f), (side.Draw.To, "put-down", -6f, 1.7f), (side.Bar.To, "put-down", -8f, 1.8f), (side.Arm.To, "put-down", -10f, 1.9f)];

    /// <summary>How far something got that hands move.</summary>
    private float Part(StandMotion.Span span) => HandMotion.Smooth((_at - span.From) / (span.To - span.From));

    /// <summary>The same for what falls open by itself, and swings a little until it hangs still. When it is put away, hands lift it.</summary>
    private float Falls(float from, float takes)
    {
        float k = (_at - from) / takes;
        if (_folds)
            return HandMotion.Smooth(k);
        const float hits = 0.45f;
        return k <= 0f ? 0f : k < hits ? k * k / (hits * hits) : k >= 1f ? 1f : 1f - 0.16f * Mathf.Sin((k - hits) / (1f - hits) * Mathf.Tau) * (1f - (k - hits) / (1f - hits)) * (1f - (k - hits) / (1f - hits));
    }

    private bool _folds;
    /// <summary>How each half of the board hangs once everything stands.</summary>
    private readonly Transform3D _boardRight, _boardLeft;

    /// <summary>How far from there a half of the board is now, as seen from the stand. What is pinned to it goes along.</summary>
    public Transform3D BoardAt(bool right) => Within((right ? _right : _left).Board) * (right ? _boardRight : _boardLeft).AffineInverse();

    private Transform3D Within(Node3D part)
    {
        var all = part.Transform;
        for (var node = part.GetParentNode3D(); node != this; node = node.GetParentNode3D())
            all = node.Transform * all;
        return all;
    }

    /// <summary>Shows it as it is so many seconds after someone began to put it up.</summary>
    public void Pose(float seconds)
    {
        if (seconds != _at)
            _folds = seconds < _at;
        if (IsInsideTree())
            foreach (var (at, sound, loud, pitch) in Heard)
                if (at > Mathf.Min(_at, seconds) && at <= Mathf.Max(_at, seconds))
                    Sounds.At(sound, GlobalPosition + Vector3.Up, loud, pitch);
        _at = seconds;
        // The case stands on its end. Both halves of the table swing apart, first sliding over the ground and then lifted.
        float open = Part(StandMotion.Open) * Quarter;
        float hinge = Mathf.Max(HingeOpen, HingeClosed * Mathf.Cos(open) + 0.115f * Mathf.Sin(open) * Mathf.Cos(open));
        foreach (var half in (System.ReadOnlySpan<Half>)[_right, _left])
        {
            // They push one leg out and then the other. The board behind it is free then and falls open.
            bool right = half == _right;
            var leg = right ? StandMotion.LegA : StandMotion.LegB;
            var side = right ? StandMotion.Right : StandMotion.Left;
            half.Root.Position = new Vector3(0f, hinge, 0f);
            half.Root.Rotation = new Vector3(0f, 0f, open - Quarter);
            half.Drape.Rotation = new Vector3(0f, 0f, 1.5f * Mathf.Pi * (1f - Falls(Mathf.Lerp(StandMotion.Open.From, StandMotion.Open.To, 0.62f), 1.6f)));
            half.Legs.Rotation = new Vector3(0f, 0f, -Quarter * (1f - Part(leg)));
            half.Board.Rotation = new Vector3(Quarter * (1f - Falls(Mathf.Lerp(leg.From, leg.To, 0.5f), 1.3f)), 0f, 0f);
            // Each pole swings up, is drawn out, and then its bar is swung to the middle.
            half.Pole.Rotation = new Vector3(0f, 0f, Quarter * (1f - Part(side.Swing)));
            half.Top.Position = new Vector3(0f, Mathf.Lerp(0.05f, 0.33f, Part(side.Draw)), 0f);
            half.Bar.Rotation = new Vector3(0f, 0f, Quarter * (1f - Part(side.Bar)));
            half.Arm.Rotation = new Vector3(Mathf.Lerp(Quarter, Slope, Part(side.Arm)), 0f, 0f);
            // The cloth is wound on a roller at the back. They turn that, and its edge slides forward along the arms.
            float far = Rolled, thick = Mathf.Sqrt(1f - 0.88f * far), falls = Mathf.SmoothStep(0f, 1f, Mathf.Clamp(far / 0.22f, 0f, 1f));
            var out_ = new Basis(Vector3.Right, Slope);
            half.Cloth.Visible = far > 0.01f;
            half.Cloth.Basis = out_ * Basis.FromScale(new Vector3(1f, far, Mathf.Max(0.01f, far * Deep)));
            Vector3 end = out_ * new Vector3(0f, 0f, far * Deep);
            half.Roll.Transform = new Transform3D(new Basis(Vector3.Right, far * Turns) * Basis.FromScale(new Vector3(1f, thick, thick)), Vector3.Zero);
            (half.Edge.Position, half.Front.Position) = (end, end + new Vector3(0f, 0.012f, 0.012f));
            half.Front.Visible = half.Back.Visible = falls > 0f;
            half.Front.Scale = half.Back.Scale = new Vector3(1f, Mathf.Max(0.02f, falls), 1f);
        }
        for (int i = 0; i < 2; i++)
        {
            // Pushed up over the end
            float off = Part(i == 1 ? StandMotion.StrapA : StandMotion.StrapB);
            _straps[i].Position = new Vector3(0f, Mathf.Lerp(i == 0 ? 0.26f : 0.7f, 1.12f, off), 0f);
            _straps[i].Scale = Vector3.One * (1f - 0.95f * Mathf.Clamp((off - 0.7f) / 0.3f, 0f, 1f));
            _straps[i].Visible = off < 1f;
        }
        // Small things come from the ground under the table.
        void Brings(Node3D thing, Vector3 from, Vector3 to, StandMotion.Span span)
        {
            float k = Part(span);
            // It is taken out while they are down there anyway, and then comes up behind the edge of the table.
            thing.Visible = _at > StandMotion.LegB.From;
            thing.Position = from.Lerp(to, k) + new Vector3(0f, 0.1f * Mathf.Sin(k * Mathf.Pi), -0.3f * Mathf.Sin(Mathf.Min(1f, k * 1.35f) * Mathf.Pi));
        }
        Brings(_plate, new Vector3(0.3f, 0.02f, -0.3f), new Vector3(0.66f, ShopShape.High + 0.004f, 0.03f), StandMotion.Plate);
        Brings(_lantern, new Vector3(-0.2f, 0.37f, -0.3f), new Vector3(-0.45f, 1.975f, -0.455f), StandMotion.Lantern);
        // It swings until it hangs still.
        float hung = _at - StandMotion.Lantern.To;
        _lantern.Rotation = new Vector3(0f, 0f, hung <= 0f ? 0f : 0.16f * Mathf.Exp(-2.2f * hung) * Mathf.Sin(hung * 7f) * Mathf.Clamp((Seconds - _at) / 0.4f, 0f, 1f));

        Vector3 On(Half half, Node3D part, Vector3 at)
        {
            var to = at;
            for (Node3D node = part; node != this; node = node.GetParentNode3D())
                to = node.Transform * to;
            return to;
        }
        (Vector3?, Vector3?) Both(System.Func<Half, Vector3> at) => (at(_right), at(_left));
        Vector3 Strap(int i, float side) => _straps[i].Position + new Vector3(side * 0.13f, 0f, -0.3f);
        // What the hands have hold of during each step. In between they go from one to the next.
        (StandMotion.Span During, System.Func<(Vector3?, Vector3?)> Holds)[] steps =
        [
            (StandMotion.StrapA, () => (Strap(1, 1f), Strap(1, -1f))), (StandMotion.StrapB, () => (Strap(0, 1f), Strap(0, -1f))),
            (StandMotion.Open, () => Both(h => On(h, h.Root, new Vector3(0.36f, 0.05f, -0.36f)))),
            (StandMotion.LegA, () => (On(_right, _right.Legs, new Vector3(0f, -0.24f, -0.17f)), On(_right, _right.Root, new Vector3(0.3f, 0.05f, -0.36f)))),
            (StandMotion.LegB, () => (On(_left, _left.Root, new Vector3(0.3f, 0.05f, -0.36f)), On(_left, _left.Legs, new Vector3(0f, -0.24f, -0.17f)))),
            .. Raises(_right, StandMotion.Right), .. Raises(_left, StandMotion.Left),
            (StandMotion.Roof, () => (Turning(0), Turning(1))),
            (StandMotion.Plate, () => (_plate.Position + new Vector3(-0.17f, 0.02f, -0.06f), null)), (StandMotion.Lantern, () => (_lantern.Position + new Vector3(0f, -0.1f, -0.03f), null)),
        ];
        const float stays = 0.1f;
        int step = _folds ? System.Array.FindLastIndex(steps, s => s.During.From - stays <= _at) : System.Array.FindIndex(steps, s => s.During.To + stays > _at);
        _holds = step < 0 || (_folds ? _at - steps[step].During.To : steps[step].During.From - _at) > 1.5f ? default : steps[step].Holds();

        (StandMotion.Span, System.Func<(Vector3?, Vector3?)>)[] Raises(Half half, StandMotion.Side side) =>
        [
            (side.Swing with { To = side.Draw.To }, () => (On(half, half.Pole, new Vector3(0f, 0.26f, 0f)), On(half, half.Top, new Vector3(0f, 0.5f, 0f)))),
            (side.Bar, () => (On(half, half.Pole, new Vector3(0f, 0.45f, 0f)), On(half, half.Bar, new Vector3(-0.4f, 0f, 0f)))),
            (side.Arm, () => (On(half, half.Pole, new Vector3(0f, 0.45f, 0f)), On(half, half.Arm, new Vector3(0f, 0f, 0.36f)))),
        ];

        // Each hand goes over the roller with the cloth, and back to take hold of it again while the other one turns it.
        Vector3 Turning(int hand)
        {
            float p = Mathf.PosMod(Rolled * Strokes + hand * 0.5f, 1f);
            bool turns = p < 0.55f;
            float k = turns ? p / 0.55f : (p - 0.55f) / 0.45f, z = Mathf.Lerp(-0.08f, 0.07f, turns ? k : 1f - Mathf.SmoothStep(0f, 1f, k));
            return On(_right, _right.Bar, new Vector3(-0.925f, -0.01f + (turns ? 0f : 0.05f * Mathf.Sin(k * Mathf.Pi)), z)) + new Vector3(hand == 0 ? 0.2f : -0.2f, 0f, 0f);
        }
    }

    /// <summary>How far the roller turns in all, in radians, and how often hands take hold of it for that.</summary>
    private const float Turns = 24f, Strokes = 4f;

    /// <summary>How much of the roof has come off its roller.</summary>
    private float Rolled
    {
        get
        {
            // Evenly, but for the beginning and the end
            float k = Mathf.Clamp((_at - StandMotion.Roof.From) / (StandMotion.Roof.To - StandMotion.Roof.From), 0f, 1f);
            return Mathf.Lerp(k, HandMotion.Smooth(k), 0.55f);
        }
    }
}

/// <summary>
/// The stand as a case, that someone or an animal carries, or that lies on the ground. Its length is along X, and its middle is the origin. It comes
/// from wherever it was before, instead of being there at once.
/// </summary>
public partial class CaseModel : Node3D, IHandled
{
    /// <summary>Where the case of each caravan was last.</summary>
    private static readonly Dictionary<uint, Transform3D> Last = [];
    /// <summary>How the stand lies in it.</summary>
    private static readonly Transform3D Inside = new(new Basis(new Vector3(0f, 0f, -1f), new Vector3(1f, 0f, 0f), new Vector3(0f, -1f, 0f)), new Vector3(-0.4775f, -0.08f, 0f));

    private readonly uint _whose;
    private Transform3D _to, _from;
    private float _way = 1f;

    public CaseModel() : this(0, 0, 9) { }

    /// <param name="whose">The number of the caravan.</param>
    public CaseModel(uint whose, int main, int second)
    {
        _whose = whose;
        var stand = new StandModel(main, second) { Transform = Inside };
        stand.Pose(0f);
        AddChild(stand);
    }

    /// <summary>Where the case is when the stand that it becomes is there.</summary>
    public static Transform3D Under(Transform3D stand) => stand * Inside.AffineInverse();

    /// <summary>Under its lower edge, or at both sides near the top while it stands on its end.</summary>
    public (Vector3? A, Vector3? B) Holds
    {
        get
        {
            float stands = Mathf.SmoothStep(0.2f, 0.95f, Mathf.Abs(GlobalBasis.X.Normalized().Y));
            Vector3 At(Vector3 lies, Vector3 up) => ToGlobal(lies.Lerp(up, stands));
            return (At(new Vector3(0.28f, 0.33f, 0f), new Vector3(0.27f, 0.3f, 0.12f)), At(new Vector3(-0.28f, 0.33f, 0f), new Vector3(0.27f, 0.3f, -0.12f)));
        }
    }

    public override void _Ready()
    {
        _to = Transform;
        if (!Last.TryGetValue(_whose, out _from) || _from.Origin.DistanceTo(GlobalPosition) is < 0.05f or > 3.5f)
            return;
        _way = 0f;
        GlobalTransform = _from;
        Handled.All.Add(this);
        Sounds.At("take-wood", _from.Origin, -5f, 0.8f);
    }

    public override void _ExitTree() => Handled.All.Remove(this);

    public override void _Process(double delta)
    {
        if (_way < 1f)
        {
            // Hands get there first, and it is heavy.
            _way = Mathf.Min(1f, _way + (float)delta / (HandMotion.CaseGrip + HandMotion.CaseTakes));
            float k = HandMotion.Smooth((_way * (HandMotion.CaseGrip + HandMotion.CaseTakes) - HandMotion.CaseGrip) / HandMotion.CaseTakes);
            var there = GetParentNode3D().GlobalTransform * _to;
            var now = _from.InterpolateWith(there, k);
            now.Origin += Vector3.Up * (0.14f * Mathf.Sin(k * Mathf.Pi));
            GlobalTransform = now;
            if (_way >= 1f)
            {
                Transform = _to;
                Handled.All.Remove(this);
                Sounds.At("put-down", GlobalPosition, -2f, 0.8f);
            }
        }
        Last[_whose] = GlobalTransform;
    }
}
