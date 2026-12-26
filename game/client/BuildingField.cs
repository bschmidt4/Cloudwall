using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws buildings. All pieces of one kind in one building are drawn together.</summary>
public partial class BuildingField(BuildingMap map) : Node3D
{
    private readonly record struct Form(PieceShape Shape, PieceMaterial Material, bool Open, bool Shallow);

    private sealed class Drawn
    {
        public readonly Node3D Root = new();
        public readonly Dictionary<Form, MultiMeshInstance3D> Parts = [];
    }

    private static readonly Dictionary<Form, Mesh> Meshes = [];
    private static readonly Dictionary<(PieceMaterial, int), Material> Tones = [];

    private readonly Dictionary<uint, Drawn> _drawn = [];
    private readonly HashSet<uint> _changed = [];

    public BuildingField() : this(null!) { }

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
        var groups = building.Pieces.GroupBy(p => new Form(p.Shape, p.Kind.Material, p.Open, p.Shallow)).ToDictionary(g => g.Key, g => g.ToList());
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
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = MeshOf(form.Shape, form.Material, form.Open, form.Shallow) },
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
            Tones[(material, tone)] = it = Look.Material("cloth", ("color", (material, tone) switch
            {
                (PieceMaterial.Wood, 0) => new Color(0.63f, 0.46f, 0.28f),
                (PieceMaterial.Wood, 1) => new Color(0.55f, 0.39f, 0.23f),
                (PieceMaterial.Wood, _) => new Color(0.36f, 0.25f, 0.17f),
                (_, 0) => new Color(0.56f, 0.58f, 0.60f),
                (_, 1) => new Color(0.48f, 0.50f, 0.53f),
                _ => new Color(0.36f, 0.37f, 0.40f),
            }));
        return it;
    }

    /// <summary>Boards or blocks in the shape of the solid parts, so that what can be seen is also what is there.</summary>
    public static Mesh MeshOf(PieceShape shape, PieceMaterial material, bool open = false, bool shallow = false)
    {
        var form = new Form(shape, material, open, shallow);
        if (Meshes.TryGetValue(form, out var done))
            return done;
        var tones = new[] { new SurfaceTool(), new SurfaceTool(), new SurfaceTool() };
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
                mesh.SurfaceSetMaterial(before, Tone(material, i));
        }
        return Meshes[form] = mesh;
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
