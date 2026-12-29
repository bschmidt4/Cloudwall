using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World.Towns;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// A tent, a row of sharpened stakes or a banner in a camp of hostile people, or what traders put up in their colors: a stand, a rug, a pack or a
/// small tent. Those unfold before the eyes of whoever is near, and are folded up again.
/// </summary>
public partial class CampModel : Node3D, IHandled
{
    /// <summary>They push the roll of a rug away from them, and take a pack off their back by its straps.</summary>
    public (Vector3? A, Vector3? B) Holds => _roll is { } roll ? _up is > 0.02f and < 0.98f ? (ToGlobal(roll.Position + new Vector3(_wide * 0.3f, 0.06f, -0.06f)), ToGlobal(roll.Position + new Vector3(_wide * -0.3f, 0.06f, -0.06f))) : default
        : (_first.ToGlobal(new Vector3(0.15f, 0.42f, -0.24f)), _first.ToGlobal(new Vector3(-0.15f, 0.42f, -0.24f)));

    public CampModel() : this(ObjectForm.CampOf(CampThing.Tent)) { }

    /// <summary>What hostile people wear and fly.</summary>
    public static readonly Color Red = new(0.55f, 0.13f, 0.12f);
    /// <summary>How long it takes to put something up or away.</summary>
    private const float Seconds = 2.6f;
    /// <summary>The same for a pack.</summary>
    public static float PackSeconds => HandMotion.PackAll;

    private readonly CampThing _thing;
    private readonly Node3D _first = new();
    private MeshInstance3D? _roll;
    /// <summary>How much of its width the roll has.</summary>
    private float _wide = 1f;
    /// <summary>Where the rolled blanket on the pack beside them is, as seen from the rug.</summary>
    private static readonly Vector3 OnPack = new(-0.72f, 0.56f, -ShopShape.BehindRug);
    private readonly StandModel? _stand;
    /// <summary>From 0 for not there to 1 for ready.</summary>
    private float _up = 1f;
    private bool _goes;

    /// <summary>Whether it takes time to put this up.</summary>
    public bool Unfolds => CampShape.IsDyed((byte)_thing);

    public CampModel(ObjectForm form)
    {
        _thing = (CampThing)form.Variant;
        Vector3 size = CampShape.SizeOf(form.Variant).ToGodot();
        AddChild(_first);
        SetProcess(false);
        var style = StyleOf(form.Size & 15, form.Size >> 4);
        // Everything goes further down than needed, so that it reaches the ground on a slope.
        switch (_thing)
        {
            case CampThing.Stand:
                AddChild(_stand = new StandModel(form.Size & 15, form.Size >> 4));
                break;
            case CampThing.Rug:
                Add(_first, Kit.TradeRug, style);
                _roll = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 1f, BottomRadius = 1f, Height = 1.8f, RadialSegments = 14, Rings = 1 }, MaterialOverride = Arts.Stuff("canvas", Blades.ColorOf(Find.PaintOf(form.Size & 15)), 0.8f), Visible = false };
                AddChild(_roll);
                break;
            case CampThing.Pack:
                Add(_first, Kit.TradePack, style);
                break;
            case CampThing.Shelter:
                Add(_first, Kit.TradeTent, style);
                break;
            case CampThing.Tent:
                var tent = Arts.Fit("tent", new Vector3(size.X * 1.12f, size.Y * 1.25f, size.Z * 1.05f));
                tent.Position -= new Vector3(0, 0.12f, 0);
                AddChild(tent);
                break;
            case CampThing.Stakes:
                var stakes = Arts.Fit("stakes", new Vector3(size.X, size.Y + 0.4f, 0.34f));
                stakes.Position -= new Vector3(0, 0.32f, 0);
                AddChild(stakes);
                break;
            default:
                var banner = Arts.Fit("banner", new Vector3(1.45f, size.Y + 0.4f, 0.12f));
                banner.Position -= new Vector3(0, 0.35f, 0);
                AddChild(banner);
                break;
        }
    }

    /// <summary>Cloth in two of the colors that things found are painted in.</summary>
    public static Shared.World.Towns.Style StyleOf(int main, int second)
    {
        NVector3 Of(int paint) => Blades.ColorOf(Find.PaintOf(paint)) is var c ? new NVector3(c.R, c.G, c.B) * 1.25f : default;
        return new Shared.World.Towns.Style(Shared.World.Towns.Stuff.Canvas, Of(second), Shared.World.Towns.Stuff.Canvas, Of(main), false, new NVector3(1.25f), NVector3.One, Of(main), 1f, false);
    }

    private static void Add(Node3D to, Kit kit, Shared.World.Towns.Style style)
    {
        foreach (var mesh in TownView.Alone(kit, style))
            to.AddChild(mesh);
    }

    /// <summary>Shows how it is put up, instead of having it there at once.</summary>
    public void Unfold()
    {
        _up = 0f;
        Moves();
        Shape();
    }

    /// <summary>Shows how it is put away. Then it is gone for good.</summary>
    public void Fold()
    {
        _goes = true;
        Moves();
        if (IsInsideTree() && _stand == null)
            Sounds.At("sail-flaps", GlobalPosition + Vector3.Up * 0.6f, -10f, 1.3f);
    }

    private static readonly List<CampModel> There = [];

    /// <summary>
    /// Where a note is that hangs on a stand or lies on a rug, while that is put up or away. Null if it can't be seen yet.
    /// </summary>
    /// <param name="at">Where the stand or rug is.</param>
    /// <param name="hangs">Where the note is once everything is ready.</param>
    public static Transform3D? NoteAt(Vector3 at, bool rug, Transform3D hangs)
    {
        foreach (var one in There)
        {
            if (one._thing != (rug ? CampThing.Rug : CampThing.Stand) || one.GlobalPosition.DistanceTo(at) > 0.7f)
                continue;
            var seen = one.GlobalTransform.AffineInverse() * hangs;
            if (one._stand is { } stand)
                return one.GlobalTransform * stand.BoardAt(seen.Origin.X > 0f) * seen;
            // The roll passes over it.
            return one._roll is not { Visible: true } roll ? one._up > 0.5f ? hangs : null : one._first.Visible && roll.Position.Z > seen.Origin.Z + 0.12f ? hangs : null;
        }
        return null;
    }

    public override void _EnterTree() => There.Add(this);

    private void Moves()
    {
        if (_stand != null)
            _stand.Moves = true;
        else if (_thing is CampThing.Rug or CampThing.Pack && !Handled.All.Contains(this))
            Handled.All.Add(this);
        SetProcess(true);
    }

    public override void _ExitTree()
    {
        Handled.All.Remove(this);
        There.Remove(this);
    }

    public override void _Process(double delta)
    {
        float before = _up;
        _up = Mathf.MoveToward(_up, _goes ? 0f : 1f, (float)delta / (_thing == CampThing.Pack ? PackSeconds : _stand != null ? StandModel.Seconds / (_goes ? StandMotion.Faster : 1f) : _thing == CampThing.Rug ? HandMotion.RugAll : Seconds));
        // Wood on wood, then the cloth
        if (!_goes && before == 0f && _stand == null)
            Sounds.At(_thing is CampThing.Rug or CampThing.Shelter ? "sail-flaps" : "put-down", GlobalPosition + Vector3.Up * 0.5f, -6f, 1.2f);
        Shape();
        if (_up <= 0f && _goes)
            QueueFree();
        else if (_up >= 1f && !_goes)
        {
            if (_stand != null)
                _stand.Moves = false;
            Handled.All.Remove(this);
            SetProcess(false);
        }
    }

    private void Shape()
    {
        // Each part of the way as a number from 0 to 1, a little past the end and back, as cloth and wood do
        float Part(float from, float to)
        {
            float k = Mathf.Clamp((_up - from) / (to - from), 0f, 1f);
            return _goes ? Mathf.SmoothStep(0f, 1f, k) : 1f + 1.9f * Mathf.Pow(k - 1f, 3f) + 0.9f * (k - 1f) * (k - 1f);
        }
        const float least = 0.02f;
        // Hands get there first, whichever way it goes.
        float Moved(float grip, float takes) => HandMotion.Smooth((_up * (grip + takes) - (_goes ? 0f : grip)) / takes);
        switch (_thing)
        {
            case CampThing.Stand:
                _stand!.Pose(_up * StandModel.Seconds);
                break;
            case CampThing.Rug:
                // It comes off the pack, and is unfolded to its width as they lay it down.
                float since = _up * HandMotion.RugAll - (_goes ? 0f : HandMotion.RugGrip), brought = HandMotion.Smooth(since / HandMotion.RugBrings);
                float open = Mathf.Max(least, HandMotion.Smooth((since - HandMotion.RugBrings) / HandMotion.RugTakes));
                float spread = HandMotion.Smooth((brought - 0.35f) / 0.65f);
                _wide = Mathf.Lerp(0.28f, 1f, spread);
                _first.Visible = brought >= 1f;
                // Away from whoever kneels behind it
                _first.Scale = new Vector3(1f, 1f, open);
                _first.Position = new Vector3(0, 0, -0.6f * (1f - open));
                if (_roll is { } roll)
                {
                    float thick = Mathf.Lerp(0.085f, 0.02f + 0.13f * Mathf.Sqrt(1f - open), spread);
                    roll.Visible = open < 0.985f && brought > 0f;
                    roll.Basis = new Basis(Vector3.Right, open * 9f) * Basis.FromEuler(new Vector3(0, 0, Mathf.Pi / 2f)) * Basis.FromScale(new Vector3(thick, _wide, thick));
                    roll.Position = OnPack.Lerp(new Vector3(0, thick, -0.6f + 1.2f * open), brought) + Vector3.Up * (0.14f * Mathf.Sin(brought * Mathf.Pi));
                }
                break;
            case CampThing.Pack:
                // Off their back, around their side and down. They stand at +X of it.
                float down = Moved(HandMotion.PackGrip, HandMotion.PackTakes);
                _first.Position = new Vector3(1.02f * (1f - down), 0.93f * (1f - down * down), -0.4f * Mathf.Sin(down * Mathf.Pi));
                _first.Rotation = new Vector3(0, Mathf.Pi / 2f * (1f - down), 0);
                break;
            case CampThing.Shelter:
                float high = Mathf.Max(0.05f, Part(0.35f, 1f));
                _first.Scale = new Vector3(Mathf.Max(0.12f, Part(0f, 0.4f)), high, Mathf.Max(0.3f, Part(0.1f, 0.6f)));
                break;
        }
    }

    private static readonly Dictionary<(Kit, int, int), List<(Mesh, Material)>> Backs = [];

    /// <summary>What someone without an animal has on their back. Its back is at -Z.</summary>
    public static Node3D OnBack(int main, int second) => Loose(Kit.TradePack, main, second);

    /// <summary>What a model in these colors is made of. Everyone shares it.</summary>
    public static List<(Mesh Mesh, Material Material)> Known(Kit kit, int main, int second)
    {
        if (!Backs.TryGetValue((kit, main, second), out var known))
        {
            known = [];
            foreach (var part in TownView.Alone(kit, StyleOf(main, second)))
            {
                known.Add((part.Mesh, part.MaterialOverride));
                part.Free();
            }
            Backs[(kit, main, second)] = known;
        }
        return known;
    }

    private static Node3D Loose(Kit kit, int main, int second)
    {
        var all = new Node3D();
        foreach (var (mesh, material) in Known(kit, main, second))
            all.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material });
        return all;
    }
}
