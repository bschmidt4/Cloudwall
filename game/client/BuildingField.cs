using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws buildings. All pieces of one kind in one building are drawn together.</summary>
/// <param name="ship">Whether its wheel is drawn by itself, because it turns, and its sails can be furled.</param>
public partial class BuildingField(BuildingMap map, bool ship = false, bool pirates = false) : Node3D
{
    private readonly record struct Form(PieceShape Shape, PieceMaterial Material, bool Open, bool Shallow, bool Pirates = false);

    private sealed class Drawn
    {
        public readonly Node3D Root = new();
        public readonly Dictionary<Form, MultiMeshInstance3D> Parts = [];
    }

    private static readonly Dictionary<Form, Mesh> Meshes = [];
    private static readonly Dictionary<(PieceMaterial, int), Material> Tones = [];
    /// <summary>Tones of their own for ships, after the light, dark and darkest ones of each material.</summary>
    private const int Cloth = 3, Seam = 4, Metal = 5, AllTones = 6;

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
    private bool LooksOpen(Piece p) => p.Open || ship && (p.Shape is PieceShape.Helm or PieceShape.Cannon || p.Shape == PieceShape.Sail && _furled);

    public override void _Ready()
    {
        foreach (uint id in map.Buildings.Keys)
            _changed.Add(id);
        map.Added += Note;
        map.Changed += Note;
        map.Removed += Note;
    }

    public override void _ExitTree()
    {
        map.Added -= Note;
        map.Changed -= Note;
        map.Removed -= Note;
    }

    private void Note(Building building, Piece piece) => _changed.Add(building.Id);

    public override void _Process(double delta)
    {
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
        var groups = building.Pieces.GroupBy(p => new Form(p.Shape, p.Kind.Material, LooksOpen(p), p.Shallow, pirates && p.Shape is (PieceShape.Balloon or PieceShape.Sail))).ToDictionary(g => g.Key, g => g.ToList());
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
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = MeshOf(form.Shape, form.Material, form.Open, form.Shallow, form.Pirates) },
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

    /// <summary>What pirates fly under, so that everyone sees from afar who comes.</summary>
    private static readonly Material Dark = Look.Material("cloth", ("color", Scenery.CampModel.Red)), Black = Look.Material("cloth", ("color", new Color(0.13f, 0.12f, 0.13f)));

    private static Material Tone(PieceMaterial material, int tone, bool pirates = false)
    {
        if (pirates && tone is (Cloth or Seam))
            return tone == Cloth ? Dark : Black;
        if (!Tones.TryGetValue((material, tone), out var it))
            Tones[(material, tone)] = it = Look.Material("cloth", ("color", (material, tone) switch
            {
                (_, Cloth) => new Color(0.92f, 0.88f, 0.78f),
                (_, Seam) => new Color(0.80f, 0.42f, 0.30f),
                (_, Metal) => new Color(0.34f, 0.36f, 0.40f),
                (PieceMaterial.Wood, 0) => new Color(0.63f, 0.46f, 0.28f),
                (PieceMaterial.Wood, 1) => new Color(0.55f, 0.39f, 0.23f),
                (PieceMaterial.Wood, _) => new Color(0.36f, 0.25f, 0.17f),
                (_, 0) => new Color(0.56f, 0.58f, 0.60f),
                (_, 1) => new Color(0.48f, 0.50f, 0.53f),
                _ => new Color(0.36f, 0.37f, 0.40f),
            }));
        return it;
    }

    /// <summary>What the wheel of a helm turns around, from the middle of its cell.</summary>
    public static readonly Vector3 Hub = new(0f, 0.95f, PieceForm.Middle(PieceShape.Helm).Z + 0.16f);
    /// <summary>Only the wheel, around its own middle.</summary>
    public static Mesh Wheel => MeshOf(PieceShape.Helm, PieceMaterial.Wood, shallow: true);

    /// <summary>Boards or blocks in the shape of the solid parts, so that what can be seen is also what is there.</summary>
    /// <summary>Only the barrel of a cannon, around what it turns on.</summary>
    public static Mesh Barrel => MeshOf(PieceShape.Cannon, PieceMaterial.Wood, shallow: true);

    /// <param name="open">Doors stand open, sails are furled, helms have no wheel, and cannons no barrel.</param>
    public static Mesh MeshOf(PieceShape shape, PieceMaterial material, bool open = false, bool shallow = false, bool pirates = false)
    {
        var form = new Form(shape, material, open, shallow, pirates);
        if (Meshes.TryGetValue(form, out var done))
            return done;
        var tones = Enumerable.Range(0, AllTones).Select(_ => new SurfaceTool()).ToArray();
        foreach (var tool in tones)
            tool.Begin(Mesh.PrimitiveType.Triangles);
        void Box(int tone, Vector3 center, Vector3 size, Basis? turn = null) => AddBox(tones[tone], center, size, turn ?? Basis.Identity);

        const float half = PieceForm.Grid / 2f;
        if (shape == PieceShape.Chest)
        {
            Vector3 size = PieceForm.ChestSize.ToGodot(), at = PieceForm.Middle(shape).ToGodot();
            Box(0, at - new Vector3(0, 0.12f, 0), size - new Vector3(0, 0.24f, 0));
            Box(1, at + new Vector3(0, size.Y / 2f - 0.11f, 0), new Vector3(size.X + 0.04f, 0.22f, size.Z + 0.04f));
            foreach (float x in new[] { -0.4f, 0.4f })
                Box(2, at + new Vector3(x, 0.005f, 0), new Vector3(0.08f, size.Y + 0.03f, size.Z + 0.06f));
        }
        else if (shape == PieceShape.Bed)
        {
            Vector3 size = PieceForm.BedSize.ToGodot(), at = PieceForm.Middle(shape).ToGodot();
            Box(2, at - new Vector3(0, size.Y / 2f - 0.15f, 0), new Vector3(size.X, 0.3f, size.Z));
            Box(0, at + new Vector3(0.05f, 0.1f, 0), new Vector3(size.X - 0.14f, 0.24f, size.Z - 0.08f));
            Box(1, at + new Vector3(-0.72f, 0.2f, 0), new Vector3(0.4f, 0.14f, size.Z - 0.2f));
            Box(2, at + new Vector3(-size.X / 2f + 0.04f, 0.15f, 0), new Vector3(0.08f, size.Y + 0.3f, size.Z));
        }
        else if (shape == PieceShape.Keel)
        {
            const int boards = 10;
            const float wide = PieceForm.Grid / boards;
            for (int i = 0; i < boards; i++)
                Box(i % 2, new Vector3(-half + (i + 0.5f) * wide, -0.1f - (i % 2) * 0.01f, 0), new Vector3(wide, 0.2f - (i % 2) * 0.02f, PieceForm.Grid));
            // Ribs across, and the beam that they are fixed to, which shows the way that the ship flies.
            foreach (float z in new[] { -1.2f, 0f, 1.2f })
                Box(1, new Vector3(0, -0.3f, z), new Vector3(PieceForm.Grid, 0.2f, 0.25f));
            Box(2, new Vector3(0, -(PieceForm.KeelThick + PieceForm.KeelDepth) / 2f + 0.05f, 0), new Vector3(0.6f, PieceForm.KeelDepth - PieceForm.KeelThick + 0.1f, PieceForm.Grid));
        }
        else if (shape == PieceShape.Balloon)
        {
            const float from = PieceForm.BalloonFrom, tall = (PieceForm.Grid - from) / 2f;
            AddBall(tones[Cloth], tones[Seam], new Vector3(0, from + tall, 0), new Vector3(1.42f, tall, 1.42f));
            foreach (float x in new[] { -1f, 1f })
                foreach (float z in new[] { -1f, 1f })
                {
                    Vector3 foot = new(x * half * 0.97f, 0, z * half * 0.97f), top = new(x * 0.95f, from + tall * 0.95f, z * 0.95f), along = top - foot;
                    Box(2, (foot + top) / 2f, new Vector3(0.05f, along.Length(), 0.05f), new Basis(new Quaternion(Vector3.Up, along.Normalized())));
                }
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
                Box(i == 2 ? Seam : Cloth, new Vector3(0, 0.75f + share * 2.05f, -0.18f - bulge), new Vector3(2.6f, 2.05f / strips * 1.12f, 0.04f), new Basis(Vector3.Right, -Mathf.Atan(slope)));
            }
        }
        else if (shape == PieceShape.Engine)
        {
            Vector3 size = PieceForm.EngineSize.ToGodot();
            Box(1, new Vector3(0, 0.1f, 0), new Vector3(size.X, 0.2f, size.Z));
            Box(Metal, new Vector3(0, 0.7f, 0), new Vector3(size.X - 0.12f, 1f, size.Z - 0.12f));
            foreach (float y in new[] { 0.35f, 1.05f })
                Box(2, new Vector3(0, y, 0), new Vector3(size.X - 0.04f, 0.08f, size.Z - 0.04f));
            // The fire door, at the back
            Box(Seam, new Vector3(0, 0.65f, size.Z / 2f - 0.06f), new Vector3(0.5f, 0.4f, 0.06f));
            Box(Metal, new Vector3(0, 1.8f, -0.4f), new Vector3(0.36f, 1.2f, 0.36f));
            Box(2, new Vector3(0, 2.34f, -0.4f), new Vector3(0.44f, 0.12f, 0.44f));
        }
        else if (shape == PieceShape.Cannon)
        {
            Vector3 size = PieceForm.CannonSize.ToGodot(), at = PieceForm.Middle(shape).ToGodot(), pivot = Cloudwall.Shared.Sim.ShipCannon.Pivot.ToGodot();
            if (!shallow)
            {
                Box(2, new Vector3(0, 0.12f, at.Z), new Vector3(size.X, 0.24f, size.Z));
                foreach (float x in new[] { -0.33f, 0.33f })
                {
                    Box(0, new Vector3(x, 0.7f, at.Z), new Vector3(0.14f, 0.95f, size.Z - 0.3f));
                    Box(1, new Vector3(x, 1.27f, pivot.Z), new Vector3(0.12f, 0.36f, 0.4f));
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
        else if (shape == PieceShape.Post)
        {
            Vector3 size = PieceForm.PostSize.ToGodot();
            Box(1, new Vector3(0, 0.08f, 0), new Vector3(size.X + 0.35f, 0.16f, size.Z + 0.35f));
            Box(0, new Vector3(0, size.Y / 2f, 0), new Vector3(size.X - 0.1f, size.Y, size.Z - 0.1f));
            Box(2, new Vector3(0, size.Y - 0.08f, 0), new Vector3(size.X + 0.05f, 0.16f, size.Z + 0.05f));
            // The rope around it, and a bar to hold it
            foreach (float y in new[] { 0.75f, 0.87f, 0.99f })
                Box(Cloth, new Vector3(0, y, 0), new Vector3(size.X, 0.09f, size.Z), new Basis(Vector3.Up, y));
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
            Vector3 hub = shallow ? Vector3.Zero : Hub;
            if (!open)
                Box(2, hub, new Vector3(0.14f, 0.14f, 0.12f));
            const int parts = 12;
            for (int i = 0; i < parts && !open; i++)
            {
                var turn = new Basis(Vector3.Back, i * Mathf.Tau / parts);
                Box(i % 2, hub + turn * new Vector3(0, 0.36f, 0), new Vector3(0.21f, 0.06f, 0.06f), turn);
                if (i % 2 == 0)
                    Box(2, hub + turn * new Vector3(0, 0.25f, 0), new Vector3(0.04f, 0.5f, 0.04f), turn);
            }
        }
        else if (shape == PieceShape.Stairs)
        {
            // The slope that people walk on runs through the middle of each step.
            const int steps = 10;
            const float step = PieceForm.Grid / steps;
            for (int i = 0; i < steps; i++)
                Box(i % 2, new Vector3(0, (i + 0.5f) * step - 0.1f, half - (i + 0.5f) * step), new Vector3(PieceForm.Grid - 0.1f, step, step + 0.12f));
        }
        else if (shape == PieceShape.Gable)
        {
            const int boards = 10;
            const float wide = PieceForm.Grid / boards;
            for (int i = 0; i < boards; i++)
            {
                float tall = Mathf.Max(0.1f, (i + 0.5f) * wide - 0.1f);
                Box(i % 2, new Vector3(-half + (i + 0.5f) * wide, tall / 2f, 0), new Vector3(wide, tall, i % 2 == 0 ? PieceForm.Thick : 0.16f));
            }
        }
        else
        {
            var random = new Random(7);
            foreach (var box in PieceForm.Boxes(shape, open, shallow))
            {
                var turn = new Basis(new Quaternion(box.Turn.X, box.Turn.Y, box.Turn.Z, box.Turn.W));
                Vector3 size = box.Size.ToGodot(), center = box.Center.ToGodot();
                int across = Mathf.Max(1, Mathf.RoundToInt(size.X / (material == PieceMaterial.Wood ? 0.3f : 0.75f)));
                int rows = material == PieceMaterial.Wood || shape is PieceShape.Floor ? 1 : Mathf.Max(1, Mathf.RoundToInt(size.Y / 0.5f));
                for (int row = 0; row < rows; row++)
                    for (int i = 0; i < across; i++)
                    {
                        int tone = material == PieceMaterial.Wood ? (i + (shape == PieceShape.Door ? 1 : 0)) % 2 : random.Next(2);
                        // Every other one is a little thinner. That side is only ever seen from the front or the back.
                        Vector3 thinner = tone == 0 ? Vector3.Zero : shape is PieceShape.Floor or PieceShape.Foundation or PieceShape.Roof ? new Vector3(0, 0.02f, 0) : new Vector3(0, 0, 0.04f);
                        Vector3 part = new(size.X / across, size.Y / rows, size.Z);
                        Vector3 at = new(-size.X / 2f + (i + 0.5f) * part.X, -size.Y / 2f + (row + 0.5f) * part.Y, 0);
                        Box(tone, center + turn * (at - (shape is PieceShape.Floor or PieceShape.Foundation or PieceShape.Roof ? thinner / 2f : Vector3.Zero)), part - thinner, turn);
                    }
            }
            // A dark frame shows where one piece ends and the next begins.
            if (shape is PieceShape.Wall or PieceShape.Window or PieceShape.Doorway)
                foreach (float y in new[] { 0.06f, PieceForm.Grid - 0.06f })
                    if (shape != PieceShape.Doorway || y > 1f)
                        Box(2, new Vector3(0, y, 0), new Vector3(PieceForm.Grid, 0.12f, PieceForm.Thick + 0.04f));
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
        var mesh = new ArrayMesh();
        for (int i = 0; i < tones.Length; i++)
        {
            int before = mesh.GetSurfaceCount();
            tones[i].Commit(mesh);
            if (mesh.GetSurfaceCount() > before)
                mesh.SurfaceSetMaterial(before, Tone(material, i, pirates));
        }
        return Meshes[form] = mesh;
    }

    /// <summary>A ball of cloth in panels, with every third one in another color.</summary>
    private static void AddBall(SurfaceTool cloth, SurfaceTool seam, Vector3 center, Vector3 radius)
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
                    var tool = i % 3 == 0 ? seam : cloth;
                    tool.SetNormal((on / radius).Normalized());
                    tool.AddVertex(center + on * radius);
                }
    }

    private static void AddBox(SurfaceTool tool, Vector3 center, Vector3 size, Basis turn)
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
