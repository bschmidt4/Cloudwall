using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws buildings. All pieces of one kind in one building are drawn together.</summary>
/// <param name="ship">Whether its wheel is drawn by itself, because it turns, and its sails can be furled.</param>
public partial class BuildingField(BuildingMap map, bool ship = false) : Node3D
{
    private readonly record struct Form(PieceShape Shape, PieceMaterial Material, bool Open, bool Shallow, int Look = 0);

    /// <summary>How many ways there are to nail the same piece together out of old boards, so that a long wall doesn't repeat itself. Each is drawn by itself, so there are only many of what there is most of.</summary>
    private static int LooksOf(PieceKind kind) => kind.Material != PieceMaterial.Wood ? 1 : kind.Shape switch
    {
        PieceShape.Wall => 4,
        PieceShape.Floor or PieceShape.Roof or PieceShape.Window or PieceShape.Doorway or PieceShape.Gable => 2,
        _ => 1,
    };
    private static int LookOf(Piece p) => (int)((p.Id * 2654435761u >> 24) % (uint)LooksOf(p.Kind));

    private sealed class Drawn
    {
        public readonly Node3D Root = new();
        public readonly Dictionary<Form, MultiMeshInstance3D> Parts = [];
    }

    private static readonly Dictionary<Form, Mesh> Meshes = [];
    private static readonly Dictionary<(PieceMaterial, int), Material> Tones = [];
    /// <summary>What isn't the same as the light, dark and darkest tones of each material.</summary>
    private const int Cloth = 3, Seam = 4, Metal = 5, Tiles = 6, Hull = 7, Linen = 8, Cord = 9, Planks = 10, Deck = 11, AllTones = 12;

    private readonly Dictionary<uint, Drawn> _drawn = [];
    private readonly HashSet<uint> _changed = [];

    public BuildingField() : this(null!) { }

    /// <summary>Whether the sails of a ship are rolled up.</summary>
    public bool Furled
    {
        get => _furled;
        set
        {
            if (_furled == value)
                return;
            _furled = value;
            _changed.UnionWith(map.Buildings.Keys);
        }
    }
    private bool _furled;
    private bool LooksOpen(Piece p) => p.Open || ship && (p.Shape == PieceShape.Helm || PieceForm.IsGun(p.Shape) || PieceForm.IsSail(p.Shape) && _furled);

    public override void _Ready()
    {
        foreach (uint id in map.Buildings.Keys)
            _changed.Add(id);
        map.Added += Note;
        map.Changed += Note;
        map.Removed += Note;
        map.Added += OnAdded;
        map.Changed += OnMoved;
        map.Removed += OnRemoved;
    }

    public override void _ExitTree()
    {
        map.Added -= Note;
        map.Changed -= Note;
        map.Removed -= Note;
        map.Added -= OnAdded;
        map.Changed -= OnMoved;
        map.Removed -= OnRemoved;
    }

    /// <summary>What was built, taken down or opened since the last picture. Whole houses that come into view are not heard.</summary>
    private readonly List<(string Sound, Vector3 At)> _heard = [];
    private void OnAdded(Building building, Piece piece) => _heard.Add(("build", building.MiddleOf(piece).ToGodot()));
    private void OnRemoved(Building building, Piece piece)
    {
        if (!Broken.Remove(piece.Id))
            _heard.Add(("take-down", building.MiddleOf(piece).ToGodot()));
    }
    /// <summary>Pieces that were heard breaking, and need not be heard being taken down as well.</summary>
    internal static HashSet<uint> Broken { get; } = [];
    private void OnMoved(Building building, Piece piece)
    {
        if (piece.Shape is PieceShape.Door or PieceShape.Hatch)
            _heard.Add((piece.Open ? "door-opens" : "door-closes", building.MiddleOf(piece).ToGodot()));
    }

    private void Hear()
    {
        if (_heard.Count is > 0 and < 4 && Sounds.Settled)
            foreach (var (sound, at) in _heard)
                Sounds.At(sound, ToGlobal(at));
        _heard.Clear();
    }

    private void Note(Building building, Piece piece) => _changed.Add(building.Id);

    public override void _Process(double delta)
    {
        Hear();
        foreach (uint id in _changed)
            Redraw(id);
        _changed.Clear();
    }

    private void Redraw(uint id)
    {
        if (!map.Buildings.TryGetValue(id, out var building))
        {
            if (_drawn.Remove(id, out var old))
                old.Root.QueueFree();
            return;
        }
        if (!_drawn.TryGetValue(id, out var drawn))
        {
            _drawn[id] = drawn = new Drawn();
            // Measured from here, because far from the middle of the world small steps get coarse.
            drawn.Root.Position = building.Origin.ToGodot();
            AddChild(drawn.Root);
        }
        // The balloons of ships move by themselves.
        var groups = building.Pieces.Where(p => !ship || p.Shape != PieceShape.Balloon).GroupBy(p => new Form(p.Shape, p.Kind.Material, LooksOpen(p), p.Shallow, LookOf(p))).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var form in drawn.Parts.Keys.Where(f => !groups.ContainsKey(f)).ToList())
        {
            drawn.Parts.Remove(form, out var part);
            part!.QueueFree();
        }
        foreach (var (form, pieces) in groups)
        {
            if (!drawn.Parts.TryGetValue(form, out var part))
            {
                drawn.Parts[form] = part = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = MeshOf(form.Shape, form.Material, form.Open, form.Shallow, form.Look) },
                };
                drawn.Root.AddChild(part);
            }
            part.Multimesh.InstanceCount = pieces.Count;
            for (int i = 0; i < pieces.Count; i++)
            {
                var at = BuildingCollision.PoseOf(building, pieces[i]);
                part.Multimesh.SetInstanceTransform(i, at with { Origin = at.Origin - drawn.Root.Position });
            }
        }
    }

    // --- What they look like --------------------------------------------------------------------

    private static Material Tone(PieceMaterial material, int tone)
    {
        if (!Tones.TryGetValue((material, tone), out var it))
            Tones[(material, tone)] = it = (material, tone) switch
            {
                (_, Cloth) => Arts.Stuff("canvas", meters: 3f),
                (_, Linen) => Arts.Stuff("canvas", meters: 2f),
                (_, Cord) => Arts.Stuff("bark-palm", new Color(1.2f, 1.05f, 0.8f), 0.4f),
                (_, Seam) => Arts.Stuff("canvas", new Color(0.95f, 0.45f, 0.25f), 3f),
                (_, Metal) => Arts.Stuff("iron"),
                (_, Hull) => Arts.Stuff("ship-hull", new Color(1.5f, 1.4f, 1.3f), 3f, turned: true),
                (PieceMaterial.Wood, Tiles) => Arts.Boards("boards", new Color(0.79f, 0.77f, 0.75f)),
                (_, Tiles) => Arts.Stuff("slate"),
                (PieceMaterial.Wood, 0) => Arts.Boards("boards", new Color(0.87f, 0.83f, 0.78f)),
                (PieceMaterial.Wood, 1) => Arts.Boards("boards", new Color(0.8f, 0.71f, 0.62f)),
                (PieceMaterial.Wood, Planks) => Arts.Boards("plank", new Color(0.95f, 0.88f, 0.8f), 2f, loose: true),
                (PieceMaterial.Wood, Deck) => Arts.Boards("boards-floor", new Color(0.76f, 0.73f, 0.7f)),
                (PieceMaterial.Wood, _) => Arts.Boards("timber", new Color(0.86f, 0.77f, 0.68f), 1.5f, loose: true),
                (_, 0) => Arts.Stuff("blocks"),
                (_, 1) => Arts.Stuff("blocks", new Color(0.85f, 0.85f, 0.88f)),
                _ => Arts.Stuff("blocks", new Color(0.62f, 0.62f, 0.66f), 0.75f),
            };
        return it;
    }

    /// <summary>What the wheel of a helm turns around, from the middle of its cell.</summary>
    public static readonly Vector3 Hub = new(0f, 0.95f, PieceForm.Middle(PieceShape.Helm).Z + 0.16f);
    /// <summary>Only the wheel, around its own middle.</summary>
    public static Mesh Wheel => MeshOf(PieceShape.Helm, PieceMaterial.Wood, shallow: true);

    /// <summary>Boards or blocks in the shape of the solid parts, so that what can be seen is also what is there.</summary>
    /// <summary>Only the barrel of a cannon, around what it turns on.</summary>
    public static Mesh Barrel => MeshOf(PieceShape.Cannon, PieceMaterial.Wood, shallow: true);

    /// <summary>The same for a ballista, with its string tight if it is loaded.</summary>
    public static Mesh Arm(bool loaded) => MeshOf(PieceShape.Ballista, PieceMaterial.Wood, open: loaded, shallow: true);

    /// <summary>What balloons are sewn from. Any two of them go together.</summary>
    private static readonly Color[] Dyes =
    [
        new(1.05f, 1.02f, 0.92f), new(0.95f, 0.16f, 0.14f), new(1.05f, 0.5f, 0.1f), new(1.1f, 0.85f, 0.15f), new(0.45f, 0.85f, 0.2f),
        new(0.08f, 0.62f, 0.55f), new(0.3f, 0.75f, 1.1f), new(0.14f, 0.28f, 0.85f), new(0.5f, 0.2f, 0.8f), new(1.1f, 0.42f, 0.7f),
    ];
    private const int Patterns = 5;
    private static readonly Mesh?[] Balls = new Mesh?[Patterns];

    /// <summary>Puts on the balloon of a piece, around its own middle. Each has two colors and a pattern by chance, but always the same ones, and for everyone.</summary>
    public static void Dress(MeshInstance3D ball, uint piece)
    {
        var (pattern, first, second) = Dye(piece);
        if (Balls[pattern] is not { } mesh)
        {
            SurfaceTool cloth = new(), seam = new(), knot = new();
            foreach (var tool in new[] { cloth, seam, knot })
                tool.Begin(Mesh.PrimitiveType.Triangles);
            AddBall(cloth, seam, Vector3.Zero, BallSize, pattern);
            var dice = new Dice(5);
            AddTimber(knot, new Vector3(0, -Balloons.Below - 0.02f, 0), new Vector3(0.3f, 0.16f, 0.3f), Basis.Identity, ref dice);
            var whole = new ArrayMesh();
            foreach (var tool in new[] { cloth, seam, knot })
                Look.Commit(tool, whole);
            whole.SurfaceSetMaterial(2, Tone(PieceMaterial.Wood, 2));
            Balls[pattern] = mesh = whole;
        }
        ball.Mesh = mesh;
        ball.SetSurfaceOverrideMaterial(0, Arts.Stuff("canvas", Dyes[first], 3f));
        ball.SetSurfaceOverrideMaterial(1, Arts.Stuff("canvas", Dyes[second], 3f));
    }

    private static (int Pattern, int First, int Second) Dye(uint piece)
    {
        uint chance = piece * 2654435761u;
        chance ^= chance >> 15;
        int first = (int)(chance / Patterns % (uint)Dyes.Length);
        return ((int)(chance % Patterns), first, (first + 1 + (int)(chance / (uint)(Patterns * Dyes.Length) % (uint)(Dyes.Length - 1))) % Dyes.Length);
    }

    /// <summary>Both colors of the same balloon.</summary>
    public static (Color One, Color Other) DyesOf(uint piece) => Dye(piece) is var (_, one, other) ? (Dyes[one], Dyes[other]) : default;

    private static readonly Vector3 BallSize = new(1.32f, 1.25f, 1.32f);

    /// <param name="open">Doors stand open, sails are furled, helms have no wheel, and cannons no barrel.</param>
    public static Mesh MeshOf(PieceShape shape, PieceMaterial material, bool open = false, bool shallow = false, int look = 0)
    {
        var form = new Form(shape, material, open, shallow, look);
        if (Meshes.TryGetValue(form, out var done))
            return done;
        var whole = new ArrayMesh();
        var tones = Enumerable.Range(0, AllTones).Select(_ => new SurfaceTool()).ToArray();
        bool wood = material == PieceMaterial.Wood;
        var dice = new Dice((uint)(look * 7919 + (int)shape * 104729 + 17));
        // Everything on one piece is cut from the same place in the picture of boards. White stands for its corner.
        var whence = new Color(look * 0.27f % 1f, look * 0.41f % 1f, 1f - look % 3 * 0.03f, 1f);
        foreach (var tool in tones)
        {
            tool.Begin(Mesh.PrimitiveType.Triangles);
            tool.SetColor(whence);
        }
        void Box(int tone, Vector3 center, Vector3 size, Basis? turn = null)
        {
            // Every beam and loose board is another piece of wood, with its grain along it.
            if (wood && tone is 2 or Planks)
            {
                AddTimber(tones[tone], center, size, turn ?? Basis.Identity, ref dice);
                return;
            }
            AddBox(tones[tone], center, size, turn ?? Basis.Identity);
        }
        // Boards that someone nailed over the gaps, on one side of a flat place
        void Nail(Vector3 middle, float wide, float tall, Basis turn, float thick, int count)
        {
            for (int i = 0; i < count && wood; i++)
            {
                bool across = dice.Next(100) < 14 && wide > 0.9f;
                float w = dice.Between(0.15f, 0.27f), far = across ? dice.Between(0.6f, MathF.Min(1.7f, wide * 0.9f)) : tall * dice.Between(0.35f, 0.99f), stands = dice.Between(0.014f, 0.034f);
                float roomX = MathF.Max(0f, (wide - (across ? far : w)) / 2f - 0.05f), roomY = MathF.Max(0f, (tall - (across ? w : far)) / 2f - 0.02f);
                var at = new Vector3(dice.Between(-roomX, roomX), across ? -roomY : dice.Next(100) < 50 ? roomY * (dice.Next(2) * 2 - 1) : dice.Between(-roomY, roomY), thick / 2f + stands / 2f);
                Box(Planks, middle + turn * at, across ? new Vector3(far, w, stands) : new Vector3(w, far, stands), turn * new Basis(Vector3.Back, dice.Between(-0.025f, 0.025f)));
            }
        }
        // The same on both sides of a wall
        void Mend(float x0, float x1, float y0, float y1, int count)
        {
            var middle = new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, 0);
            Nail(middle, x1 - x0, y1 - y0, Basis.Identity, PieceForm.Thick, count);
            Nail(middle, x1 - x0, y1 - y0, new Basis(Vector3.Up, Mathf.Pi), PieceForm.Thick, count);
        }

        const float half = PieceForm.Grid / 2f;
        // Whole models, made to the size of what is solid
        void Whole(string id, Vector3 middle, Vector3 size, float turn = 0f)
        {
            var model = Arts.Mesh(id);
            var box = model.GetAabb();
            var turned = new Basis(Vector3.Up, turn);
            var lies = (turned * box.Size).Abs();
            var fits = Basis.FromScale(size / lies) * turned;
            var tool = new SurfaceTool();
            tool.AppendFrom(model, 0, new Transform3D(fits, middle - fits * box.GetCenter()));
            Look.Commit(tool, whole);
            whole.SurfaceSetMaterial(whole.GetSurfaceCount() - 1, model.SurfaceGetMaterial(0));
        }
        if (shape == PieceShape.Chest)
            Whole("chest-wood", PieceForm.Middle(shape).ToGodot(), PieceForm.ChestSize.ToGodot() * 1.03f);
        else if (shape == PieceShape.Bed)
        {
            // The pillow is at -X.
            Vector3 size = PieceForm.BedSize.ToGodot();
            Whole("bed", PieceForm.Middle(shape).ToGodot() + new Vector3(0, 0.12f, 0), size + new Vector3(0, 0.24f, 0), Mathf.Pi / 2f);
        }
        else if (shape == PieceShape.Keel)
        {
            Box(0, new Vector3(0, -0.1f, 0), new Vector3(PieceForm.Grid, 0.2f, PieceForm.Grid));
            // Ribs across, and the beam that they are fixed to, which shows the way that the ship flies.
            foreach (float z in new[] { -1.2f, 0f, 1.2f })
                Box(Hull, new Vector3(0, -0.3f, z), new Vector3(PieceForm.Grid, 0.2f, 0.25f));
            Box(2, new Vector3(0, -(PieceForm.KeelThick + PieceForm.KeelDepth) / 2f + 0.05f, 0), new Vector3(0.6f, PieceForm.KeelDepth - PieceForm.KeelThick + 0.1f, PieceForm.Grid));
        }
        else if (Prow.Is(shape))
        {
            ProwMesh.Build(shape, shallow, tones[0], (at, size, turn) => Box(2, at, size, turn));
        }
        else if (shape == PieceShape.Balloon)
        {
            Vector3 middle = new(0, shallow ? 0f : Balloons.Reach, 0);
            AddBall(tones[Cloth], tones[Seam], middle, BallSize);
            // The knot that the rope is tied to
            Box(2, middle + new Vector3(0, -Balloons.Below - 0.02f, 0), new Vector3(0.3f, 0.16f, 0.3f));
            if (!shallow)
                Box(2, new Vector3(0, Balloons.Rope / 2f, 0), new Vector3(0.07f, Balloons.Rope, 0.07f));
        }
        else if (shape == PieceShape.Sail)
        {
            Box(1, new Vector3(0, half, 0), new Vector3(0.2f, PieceForm.Grid, 0.2f));
            foreach (float y in new[] { 0.75f, 2.8f })
                Box(2, new Vector3(0, y, -0.13f), new Vector3(2.8f, 0.1f, 0.1f));
            // The cloth hangs ahead of the mast, and the wind has blown it out.
            const int strips = 6;
            if (open)
                Box(Cloth, new Vector3(0, 2.62f, -0.22f), new Vector3(2.6f, 0.26f, 0.24f));
            for (int i = 0; i < strips && !open; i++)
            {
                float share = (i + 0.5f) / strips, bulge = Mathf.Sin(share * Mathf.Pi) * 0.4f, slope = Mathf.Cos(share * Mathf.Pi) * 0.4f * Mathf.Pi / 2.05f;
                Box(Cloth, new Vector3(0, 0.75f + share * 2.05f, -0.18f - bulge), new Vector3(2.6f, 2.05f / strips * 1.12f, 0.04f), new Basis(Vector3.Right, -Mathf.Atan(slope)));
            }
        }
        else if (shape == PieceShape.MastSail)
        {
            // Both poles are tied to the front of the mast, and the wind has blown out the cloth between them.
            foreach (float y in new[] { 0.3f, 2.8f })
            {
                Box(2, new Vector3(0, y, -0.3f), new Vector3(PieceForm.SailWidth, 0.13f, 0.13f));
                Box(Linen, new Vector3(0, y, -0.12f), new Vector3(0.5f, 0.2f, 0.5f));
            }
            const int strips = 8;
            const float tall = 2.42f;
            if (open)
                Box(Cloth, new Vector3(0, 2.6f, -0.36f), new Vector3(PieceForm.SailWidth - 0.3f, 0.3f, 0.28f));
            for (int i = 0; i < strips && !open; i++)
            {
                float share = (i + 0.5f) / strips, bulge = Mathf.Sin(share * Mathf.Pi) * 0.6f, slope = Mathf.Cos(share * Mathf.Pi) * 0.6f * Mathf.Pi / tall;
                Box(Cloth, new Vector3(0, 0.34f + share * tall, -0.36f - bulge), new Vector3(PieceForm.SailWidth - 0.3f, tall / strips * 1.15f, 0.04f), new Basis(Vector3.Right, -Mathf.Atan(slope)));
            }
        }
        else if (shape == PieceShape.Engine)
        {
            Vector3 size = PieceForm.EngineSize.ToGodot();
            Box(1, new Vector3(0, 0.1f, 0), new Vector3(size.X, 0.2f, size.Z));
            Whole("engine", new Vector3(0, 0.2f + (size.Y - 0.2f) / 2f, 0), new Vector3(size.X, size.Y - 0.2f, size.Z));
        }
        else if (shape == PieceShape.Cannon)
        {
            Vector3 size = PieceForm.CannonSize.ToGodot(), at = PieceForm.Middle(shape).ToGodot(), pivot = Cloudwall.Shared.Sim.ShipCannon.Pivot(shape).ToGodot();
            if (!shallow)
            {
                Box(2, new Vector3(0, 0.12f, at.Z), new Vector3(size.X, 0.24f, size.Z));
                foreach (float x in new[] { -0.33f, 0.33f })
                {
                    Box(0, new Vector3(x, 0.8f, at.Z), new Vector3(0.14f, 1.15f, size.Z - 0.3f));
                    Box(1, new Vector3(x, pivot.Y - 0.18f, pivot.Z), new Vector3(0.12f, 0.36f, 0.4f));
                }
            }
            const float muzzle = Cloudwall.Shared.Sim.ShipCannon.Muzzle;
            Vector3 barrel = shallow ? Vector3.Zero : pivot;
            // Eight sides are round enough.
            for (int i = 0; i < 2 && !open; i++)
            {
                var turn = new Basis(Vector3.Back, i * Mathf.Pi / 4f);
                Box(Metal, barrel + new Vector3(0, 0, 0.1f), new Vector3(0.4f, 0.4f, 0.9f), turn);
                Box(Metal, barrel + new Vector3(0, 0, -(muzzle + 0.35f) / 2f), new Vector3(0.3f, 0.3f, muzzle - 0.35f), turn);
                Box(2, barrel + new Vector3(0, 0, 0.1f - muzzle), new Vector3(0.36f, 0.36f, 0.12f), turn);
            }
            if (!open)
                Box(2, barrel + new Vector3(0, 0, -muzzle), new Vector3(0.2f, 0.2f, 0.02f));
        }
        else if (shape == PieceShape.Ballista)
        {
            Vector3 size = PieceForm.CannonSize.ToGodot(), at = PieceForm.Middle(shape).ToGodot(), pivot = Cloudwall.Shared.Sim.ShipCannon.Pivot(shape).ToGodot();
            if (!shallow)
            {
                Box(2, new Vector3(0, 0.1f, at.Z), new Vector3(size.X, 0.2f, size.Z));
                Box(2, new Vector3(0, pivot.Y / 2f, pivot.Z), new Vector3(0.3f, pivot.Y - 0.3f, 0.3f));
                Box(Metal, new Vector3(0, pivot.Y - 0.28f, pivot.Z), new Vector3(0.38f, 0.14f, 0.38f));
                // Struts, and a drum with the rope on it
                foreach (float side in new[] { -1f, 1f })
                {
                    Box(0, new Vector3(0, 0.38f, pivot.Z + side * 0.27f), new Vector3(0.12f, 0.6f, 0.12f), new Basis(Vector3.Right, -side * 0.6f));
                    Box(1, new Vector3(side * 0.34f, 0.38f, pivot.Z + 0.5f), new Vector3(0.08f, 0.46f, 0.42f));
                }
                for (int i = 0; i < 2; i++)
                    Box(Cord, new Vector3(0, 0.42f, pivot.Z + 0.5f), new Vector3(0.58f, 0.32f, 0.32f), new Basis(Vector3.Right, i * Mathf.Pi / 4f));
            }
            // What turns: with a tight string if only that is wanted, and it is loaded
            if (shallow || !open)
            {
                Vector3 arm = shallow ? Vector3.Zero : pivot;
                bool tight = shallow && open;
                Box(2, arm + new Vector3(0, -0.12f, -0.15f), new Vector3(0.24f, 0.18f, 2.3f));
                foreach (float side in new[] { -1f, 1f })
                {
                    Box(0, arm + new Vector3(side * 0.09f, 0f, -0.15f), new Vector3(0.06f, 0.1f, 2.2f));
                    // The bow, which bends back while the string is tight
                    Vector3 root = arm + new Vector3(side * 0.12f, 0f, -0.95f), elbow = root + new Vector3(side * 0.62f, 0f, tight ? 0.2f : 0.04f), tip = elbow + new Vector3(side * 0.42f, 0f, tight ? 0.4f : 0.2f), nock = arm + new Vector3(0f, 0.02f, tight ? 0.72f : -0.5f);
                    void Beam(int tone, Vector3 a, Vector3 b, float thick, float tall) =>
                        Box(tone, (a + b) / 2f, new Vector3(thick, tall, a.DistanceTo(b) + thick * 0.4f), Basis.LookingAt(b - a, Vector3.Up));
                    Beam(2, root, elbow, 0.16f, 0.2f);
                    Beam(0, elbow, tip, 0.1f, 0.15f);
                    Box(Metal, elbow, new Vector3(0.18f, 0.23f, 0.16f));
                    Beam(Cord, tip, nock, 0.035f, 0.035f);
                }
                Box(Metal, arm + new Vector3(0, -0.02f, -0.95f), new Vector3(0.36f, 0.4f, 0.14f));
                Box(Metal, arm + new Vector3(0, -0.1f, 0.85f), new Vector3(0.5f, 0.1f, 0.1f));
            }
        }
        else if (shape == PieceShape.Post)
        {
            Vector3 size = PieceForm.PostSize.ToGodot();
            Whole("mooring-post", new Vector3(0, size.Y / 2f, 0), new Vector3(size.X * 2.1f, size.Y, size.Z * 2.1f));
            Box(Metal, new Vector3(0, 1.18f, 0), new Vector3(0.9f, 0.08f, 0.08f));
        }
        else if (shape == PieceShape.Helm)
        {
            Vector3 size = PieceForm.HelmSize.ToGodot(), at = PieceForm.Middle(shape).ToGodot();
            if (!shallow)
            {
                Box(1, new Vector3(0, 0.05f, at.Z), new Vector3(size.X, 0.1f, size.Z));
                Box(0, new Vector3(0, 0.45f, at.Z), new Vector3(0.24f, 0.9f, 0.24f));
            }
            // The wheel faces whoever stands behind it.
            if (!open)
                Whole("helm-wheel", shallow ? Vector3.Zero : Hub, new Vector3(1f, 1f, 0.14f));
        }
        else if (shape == PieceShape.Stairs)
        {
            // The slope that people walk on runs through the middle of each step.
            const int steps = 10;
            const float step = PieceForm.Grid / steps;
            for (int i = 0; i < steps; i++)
                Box(wood ? Planks : i % 2 == 0 ? 0 : 1, new Vector3(0, (i + 0.5f) * step - 0.1f, half - (i + 0.5f) * step), new Vector3(PieceForm.Grid - 0.1f, step, step + 0.12f));
        }
        else if (shape == PieceShape.Gable)
        {
            const int boards = 10;
            const float wide = PieceForm.Grid / boards;
            for (int i = 0; i < boards; i++)
            {
                float tall = Mathf.Max(0.1f, (i + 0.5f) * wide - 0.1f);
                Box(0, new Vector3(-half + (i + 0.5f) * wide, tall / 2f, 0), new Vector3(wide, tall, PieceForm.Thick));
            }
            if (wood)
            {
                // Beams along the slope and below, and one that carries the ridge
                Box(2, new Vector3(0.05f, half - 0.12f, 0), new Vector3(PieceForm.Grid * 1.36f, 0.27f, PieceForm.Thick + 0.06f), new Basis(Vector3.Back, Mathf.Pi / 4f));
                Box(2, new Vector3(0, 0.07f, 0), new Vector3(PieceForm.Grid, 0.14f, PieceForm.Thick + 0.05f));
                Box(2, new Vector3(half - 0.06f, half - 0.1f, 0), new Vector3(0.12f, PieceForm.Grid - 0.2f, PieceForm.Thick + 0.07f));
                Mend(0.2f, half - 0.15f, 0.2f, 1.5f, 1);
            }
        }
        else
        {
            foreach (var box in PieceForm.Boxes(shape, open, shallow))
                Box(shape switch { PieceShape.Roof => Tiles, PieceShape.Door => 1, PieceShape.Pillar when wood => 2, PieceShape.Floor when wood => Deck, _ => 0 }, box.Center.ToGodot(), box.Size.ToGodot(), new Basis(new Quaternion(box.Turn.X, box.Turn.Y, box.Turn.Z, box.Turn.W)));
            // A dark frame shows where one piece ends and the next begins.
            if (PieceForm.IsLow(shape) || shape is PieceShape.Wall or PieceShape.Window or PieceShape.Doorway)
                foreach (float y in new[] { 0.06f, PieceForm.WallHeight(shape) - 0.06f })
                    if (shape != PieceShape.Doorway || y > 1f)
                        Box(2, new Vector3(0, y, 0), new Vector3(PieceForm.Grid, 0.12f, PieceForm.Thick + 0.04f));
            if (wood)
                Carpentry();
            if (shape == PieceShape.Doorway)
                foreach (float x in new[] { -1f, 1f })
                    Box(2, new Vector3(x * (PieceForm.DoorWidth / 2f + 0.04f), PieceForm.DoorHeight / 2f, 0), new Vector3(0.08f, PieceForm.DoorHeight, PieceForm.Thick + 0.04f));
            if (shape == PieceShape.Door)
            {
                Vector3 across = open ? new Vector3(0, 0, 1) : new Vector3(1, 0, 0), middle = PieceForm.Boxes(shape, open)[0].Center.ToGodot();
                Vector3 thick = open ? new Vector3(0.14f, 0, 0) : new Vector3(0, 0, 0.14f);
                foreach (float y in new[] { 0.4f, 1.8f })
                    Box(2, middle with { Y = y }, across * (PieceForm.DoorWidth - 0.1f) + thick + new Vector3(0, 0.12f, 0));
                Box(2, middle with { Y = 1.1f } + across * 0.45f, across * 0.08f + thick * 1.6f + new Vector3(0, 0.08f, 0));
            }
        }
        // Posts, joists and whatever else holds the boards of a piece together, and those that mend it
        void Carpentry()
        {
            const float thick = PieceForm.Thick;
            if (PieceForm.IsLow(shape) || shape is PieceShape.Wall or PieceShape.Window or PieceShape.Doorway)
            {
                float tall = PieceForm.WallHeight(shape);
                foreach (float x in new[] { -1f, 1f })
                    Box(2, new Vector3(x * (half - 0.06f), tall / 2f, 0), new Vector3(0.12f, tall, thick + 0.075f));
                if (shape == PieceShape.Window)
                {
                    foreach (float x in new[] { -1f, 1f })
                        Box(2, new Vector3(x * 0.55f, 1.6f, 0), new Vector3(0.1f, 1.2f, thick + 0.08f));
                    Box(2, new Vector3(0, 0.96f, 0), new Vector3(1.36f, 0.08f, thick + 0.16f));
                    Box(2, new Vector3(0, 2.25f, 0), new Vector3(1.3f, 0.1f, thick + 0.1f));
                    Mend(-half + 0.12f, half - 0.12f, 0.12f, 0.9f, 2);
                    foreach (float x in new[] { -1f, 1f })
                        Mend(x * 1f - 0.36f, x * 1f + 0.36f, 0.95f, 2.8f, 1);
                }
                else if (shape == PieceShape.Doorway)
                    foreach (float x in new[] { -1f, 1f })
                        Mend(x * 1.05f - 0.33f, x * 1.05f + 0.33f, 0.12f, 2.88f, 1 + look % 2);
                else
                    Mend(-half + 0.12f, half - 0.12f, 0.12f, tall - 0.12f, tall < 1f ? 1 : tall < 2f ? 2 : 4);
            }
            else if (shape == PieceShape.Floor)
                // Joists, as seen from below
                foreach (float z in new[] { -1.1f, 0f, 1.1f })
                    Box(2, new Vector3(0, -thick - 0.05f, z), new Vector3(PieceForm.Grid, 0.1f, 0.15f));
            else if (shape == PieceShape.Foundation)
            {
                float deep = shallow ? PieceForm.ShallowDepth : PieceForm.FoundationDepth;
                foreach (float a in new[] { -1f, 1f })
                {
                    Box(2, new Vector3(0, -0.09f, a * (half - 0.05f)), new Vector3(PieceForm.Grid, 0.17f, 0.16f));
                    Box(2, new Vector3(a * (half - 0.05f), -0.09f, 0), new Vector3(0.16f, 0.17f, PieceForm.Grid));
                    foreach (float b in new[] { -1f, 1f })
                        Box(2, new Vector3(a * (half - 0.07f), -deep / 2f - 0.01f, b * (half - 0.07f)), new Vector3(0.2f, deep, 0.2f));
                }
            }
            else if (shape == PieceShape.Roof)
            {
                var box = PieceForm.Boxes(shape)[0];
                var tilt = new Basis(new Quaternion(box.Turn.X, box.Turn.Y, box.Turn.Z, box.Turn.W));
                Vector3 middle = box.Center.ToGodot(), size = box.Size.ToGodot();
                foreach (float x in new[] { -1f, 1f })
                    Box(2, middle + tilt * new Vector3(x * (half - 0.05f), 0, 0), new Vector3(0.1f, thick + 0.07f, size.Z), tilt);
                foreach (float z in new[] { -1.25f, 0.15f, 1.5f })
                    Box(2, middle + tilt * new Vector3(0, -thick / 2f - 0.04f, z), new Vector3(PieceForm.Grid, 0.08f, 0.14f), tilt);
                Nail(middle, PieceForm.Grid - 0.2f, size.Z, tilt * new Basis(Vector3.Right, Vector3.Forward, Vector3.Up), thick, 6);
            }
        }

        var mesh = whole;
        for (int i = 0; i < tones.Length; i++)
        {
            int before = mesh.GetSurfaceCount();
            Look.Commit(tones[i], mesh);
            if (mesh.GetSurfaceCount() > before)
                mesh.SurfaceSetMaterial(before, Tone(material, i));
        }
        return Meshes[form] = mesh;
    }

    /// <summary>A ball of cloth in two colors.</summary>
    /// <param name="pattern">0 has every third panel in the other color, 1 every second one. 2 has a belt and a cap, 3 winds around, and 4 is a chessboard.</param>
    private static void AddBall(SurfaceTool cloth, SurfaceTool seam, Vector3 center, Vector3 radius, int pattern = 0)
    {
        const int around = 12, up = 8;
        static Vector3 At(int i, int j)
        {
            float a = i * Mathf.Tau / around, b = j * Mathf.Pi / up;
            return new Vector3(Mathf.Sin(b) * Mathf.Cos(a), Mathf.Cos(b), Mathf.Sin(b) * Mathf.Sin(a));
        }
        for (int i = 0; i < around; i++)
            for (int j = 0; j < up; j++)
                foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
                {
                    var on = At(i + x, j + y);
                    var tool = pattern switch { 1 => i % 2 == 0, 2 => j is 0 or 3 or 4, 3 => (i + j) % 4 < 2, 4 => (i / 2 + j / 2) % 2 == 0, _ => i % 3 == 0 } ? seam : cloth;
                    tool.SetNormal((on / radius).Normalized());
                    tool.AddVertex(center + on * radius);
                }
    }

    /// <summary>A beam or a loose board: a box that says for itself where its grain runs, which is along it, and what piece of wood it was cut from. See stuff.gdshader.</summary>
    private static void AddTimber(SurfaceTool tool, Vector3 center, Vector3 size, Basis turn, ref Dice dice)
    {
        int along = (int)size.MaxAxisIndex();
        float shift = dice.Between(0f, 1f), start = dice.Between(0f, 3f), light = dice.Between(0.82f, 1f), brown = dice.Between(0.5f, 1f);
        for (int axis = 0; axis < 3; axis++)
        {
            // Across the grain on this side. The ends are cut off, and show it lying down.
            int grain = axis == along ? (axis + 1) % 3 : along, across = 3 - axis - grain;
            tool.SetColor(new Color(Mathf.Min(size[across] / 2f, 1f), shift, axis == along ? light * 0.8f : light, brown));
            foreach (float sign in new[] { -1f, 1f })
            {
                Vector3 normal = Vector3.Zero, u = Vector3.Zero, v = Vector3.Zero;
                normal[axis] = sign;
                u[(axis + 1) % 3] = size[(axis + 1) % 3] / 2f;
                v[(axis + 2) % 3] = size[(axis + 2) % 3] / 2f * sign;
                foreach (var corner in new[] { -u - v, u + v, u - v, -u - v, -u + v, u + v })
                {
                    tool.SetNormal(turn * normal);
                    tool.SetUV(new Vector2(corner[across], corner[grain] + start + axis * 0.37f));
                    tool.AddVertex(center + turn * (normal * size / 2f + corner));
                }
            }
        }
    }

    public static void AddBox(SurfaceTool tool, Vector3 center, Vector3 size, Basis turn)
    {
        for (int axis = 0; axis < 3; axis++)
            foreach (float sign in new[] { -1f, 1f })
            {
                Vector3 normal = Vector3.Zero, u = Vector3.Zero, v = Vector3.Zero;
                normal[axis] = sign;
                u[(axis + 1) % 3] = size[(axis + 1) % 3] / 2f;
                v[(axis + 2) % 3] = size[(axis + 2) % 3] / 2f * sign;
                Vector3 middle = normal * size / 2f;
                foreach (var corner in new[] { -u - v, u + v, u - v, -u - v, -u + v, u + v })
                {
                    tool.SetNormal(turn * normal);
                    tool.AddVertex(center + turn * (middle + corner));
                }
            }
    }
}
