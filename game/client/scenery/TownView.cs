using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.World.Towns;
using Godot;
using NVector3 = System.Numerics.Vector3;
using NQuaternion = System.Numerics.Quaternion;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Draws the buildings of an island. They are made of tens of thousands of simple shapes, so all that are of the same stuff and near each
/// other become one mesh, and small things are only there while someone is close.
/// </summary>
public partial class TownView : Node3D
{
    /// <summary>How large the squares are that are drawn or left out together.</summary>
    private const float Cell = 32f;
    /// <summary>How far away things of each size are drawn. 0 for always.</summary>
    private static readonly float[] SeenFrom = [0f, 190f, 75f];
    /// <summary>Models that belong to a wall, which is still there when they are too small to be seen.</summary>
    private static readonly HashSet<Kit> Trims = [Kit.Leaf, Kit.DoorWood, Kit.DoorStone, Kit.WindowWood, Kit.WindowStone, Kit.Slit, Kit.Shutter, Kit.Portcullis, Kit.ChimneyTop, Kit.Sign, Kit.Post, Kit.Rail, Kit.Dormer, Kit.FlowerBox, Kit.Balcony, Kit.Ivy];

    /// <summary>What one mesh is made of. All of it can be worked out on the side.</summary>
    internal sealed class Heap
    {
        public readonly List<Vector3> Points = [], Normals = [];
        public readonly List<Vector2> At = [];
        public readonly List<Color> Colors = [];
        public readonly List<int> Corners = [];
    }

    /// <summary>All that a town is drawn with, ready to be put on the graphics card.</summary>
    public sealed class Plan
    {
        internal readonly Dictionary<(Stuff Stuff, int Size, int X, int Z), Heap> Heaps = [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Town, Plan> Plans = new();
    private static readonly Dictionary<(Stuff, bool), Material> Materials = [];
    private readonly List<(Node3D Hub, float Speed)> _sails = [];

    public TownView() { }

    public TownView(Town town)
    {
        // The largest things first
        _coming = new(PlanOf(town).Heaps.OrderBy(h => h.Key.Size).Select(h => (h.Key.Stuff, h.Key.Size, h.Key.X, h.Key.Z, h.Value)));
        foreach (var (at, reach) in town.Fires)
            AddChild(new OmniLight3D { Position = at.ToGodot(), LightColor = Flames.Light, OmniRange = reach, LightEnergy = reach / 9f, DistanceFadeEnabled = true, DistanceFadeBegin = 180f });
        foreach (var (at, yaw, reach, tint) in town.Sails)
            AddChild(Sails(at, yaw, reach, tint));
        foreach (var gun in town.Guns)
            AddChild(Mounted(gun, town));
    }

    /// <summary>What is not on the graphics card yet. A whole city at once would hold up the picture.</summary>
    private Queue<(Stuff Stuff, int Size, int X, int Z, Heap Heap)> _coming = [];
    private bool _sorted;

    private void Bring()
    {
        using var turn = Pace.Take("towns", 4, this);
        if (!turn.Granted)
            return;
        if (!_sorted && GetViewport().GetCamera3D() is { } camera)
        {
            // Of each size, first what is nearest
            var eye = ToLocal(camera.GlobalPosition) / Cell;
            _coming = new(_coming.OrderBy(c => c.Size).ThenBy(c => new Vector2(c.X + 0.5f - eye.X, c.Z + 0.5f - eye.Z).LengthSquared()));
            _sorted = true;
        }
        while (!turn.Over && _coming.TryDequeue(out var next))
        {
            var (stuff, size, x, z, heap) = next;
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            Vector3[] points = [.. heap.Points];
            int[] corners = [.. heap.Corners];
            // Measured from the middle of its square, because from there it is decided how far away it is.
            var middle = new Vector3((x + 0.5f) * Cell, 0f, (z + 0.5f) * Cell);
            for (int i = 0; i < points.Length; i++)
                points[i] -= middle;
            arrays[(int)Mesh.ArrayType.Vertex] = points;
            arrays[(int)Mesh.ArrayType.Normal] = heap.Normals.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = heap.At.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = heap.Colors.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = corners;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            if (size == 0 && stuff != Stuff.Crop)
                RayScene.Remember(mesh, points, corners);
            var view = new MeshInstance3D { Mesh = mesh, MaterialOverride = MaterialOf(stuff, size > 0), Position = middle, VisibilityRangeEnd = SeenFrom[size] };
            if (size > 0)
                view.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            if (stuff == Stuff.Crop)
                view.AddToGroup(RayScene.Bends);
            AddChild(view);
        }
    }

    /// <summary>Works out all corners. That takes a while for a city, so it is best done on the side.</summary>
    public static Plan PlanOf(Town town) => Plans.GetValue(town, static town =>
    {
        var plan = new Plan();
        foreach (var part in town.Parts)
        {
            if (part.Form == Form.Drape)
            {
                Drape(HeapOf(part.Stuff, 0, part.Center), part, town.Ground);
                continue;
            }
            // Trims are thin in two directions, and nobody sees them from afar.
            float[] sizes = [part.Size.X, part.Size.Y, part.Size.Z];
            Array.Sort(sizes);
            int size = part.Fine ? 2 : sizes[1] < 0.35f || sizes[0] < 0.08f && sizes[1] < 1.2f ? 1 : 0;
            if (part.Form == Form.Model)
            {
                foreach (var piece in KitModels.Of(part.Kit))
                {
                    var (stuff, tint) = part.Style?.In(piece.Stuff, piece.Paint) ?? (piece.Stuff, NVector3.One);
                    Add(HeapOf(stuff, part.Fine ? 2 : Trims.Contains(part.Kit) ? 1 : 0, part.Center), part, piece, stuff, tint);
                }
                continue;
            }
            Add(HeapOf(part.Stuff, size, part.Center), part);
        }
        return plan;
        Heap HeapOf(Stuff stuff, int size, NVector3 at)
        {
            var key = (stuff, size, (int)MathF.Floor(at.X / Cell), (int)MathF.Floor(at.Z / Cell));
            if (!plan.Heaps.TryGetValue(key, out var heap))
                plan.Heaps[key] = heap = new Heap();
            return heap;
        }
    });

    private static Material MaterialOf(Stuff stuff, bool fine)
    {
        if (Materials.TryGetValue((stuff, fine), out var known))
            return known;
        if (stuff is Stuff.Planks or Stuff.Timber)
            return Materials[(stuff, fine)] = Arts.Boarded(stuff == Stuff.Timber, stuff == Stuff.Timber ? 1f : 1.2f, fine);
        var (picture, meters, glow) = stuff switch
        {
            Stuff.Stone => ("blocks", 2f, 0f), Stuff.Carved => ("ruin", 2.4f, 0f), Stuff.Plaster => ("plaster", 2.5f, 0f), Stuff.Adobe => ("adobe", 2.5f, 0f), Stuff.Timber => ("beam", 1f, 0f),
            Stuff.Planks => ("planks", 1.5f, 0f), Stuff.Thatch or Stuff.Straw => ("thatch", 1.8f, 0f), Stuff.Shingles => ("shingles", 1.5f, 0f), Stuff.Slate => ("slate", 2f, 0f), Stuff.Tiles => ("roof-tiles", 1.8f, 0f),
            Stuff.Canvas => ("canvas", 1.5f, 0f), Stuff.Iron => ("iron", 1f, 0f), Stuff.Cobbles => ("cobbles", 2.2f, 0f), Stuff.Soil => ("ground-soil", 2.5f, 0f), Stuff.Water => ("water", 2f, 0.1f),
            Stuff.Glass => ("canvas", 1f, 0.18f), Stuff.Glow => ("canvas", 1f, 2.4f), Stuff.Gem => ("canvas", 1f, 0.55f), Stuff.Hedge => ("ground-meadow", 1.6f, 0f), _ => ("planks", 1.5f, 0f),
        };
        return Materials[(stuff, fine)] = stuff == Stuff.Crop ? Look.Material("card", ("picture", Arts.Picture("card-grain"))) : Arts.Built(picture, meters, glow, fine);
    }

    // --- Shapes ---------------------------------------------------------------------------------

    /// <summary>A color as the shader wants it: half as bright.</summary>
    private static Color Toned(Stuff stuff, NVector3 tint)
    {
        if (stuff == Stuff.Glow)
            tint = new NVector3(1f, 0.72f, 0.35f);
        if (stuff == Stuff.Hedge)
            tint *= new NVector3(0.75f, 1.1f, 0.7f);
        // Some pictures are so bright that all color would be lost in the sun.
        tint *= stuff switch { Stuff.Cobbles => 0.52f, Stuff.Tiles or Stuff.Slate or Stuff.Shingles => 0.72f, Stuff.Straw => 0.62f, Stuff.Thatch => 0.75f, Stuff.Plaster or Stuff.Canvas => 0.82f, Stuff.Timber => 1.7f, _ => 1f };
        return new Color(Mathf.Min(1f, tint.X / 2f), Mathf.Min(1f, tint.Y / 2f), Mathf.Min(1f, tint.Z / 2f));
    }

    private static void Add(Heap heap, in Part part, KitModels.Piece piece, Stuff stuff, NVector3 tint)
    {
        int first = heap.Points.Count;
        var color = Toned(stuff, tint);
        Vector3 size = part.Size.ToGodot(), at = part.Center.ToGodot();
        var turn = new Basis(new Quaternion(part.Turn.X, part.Turn.Y, part.Turn.Z, part.Turn.W));
        // These become so much larger that their pictures would be stretched.
        var often = part.Kit == Kit.Spire ? new Vector2(size.X, size.Y) : Vector2.One;
        for (int i = 0; i < piece.Points.Length; i++)
        {
            heap.Points.Add(at + turn * (piece.Points[i] * size));
            heap.Normals.Add((turn * (piece.Normals[i] / size)).Normalized());
            heap.At.Add(piece.At[i] * often);
            heap.Colors.Add(piece.Colors[i] * color);
        }
        foreach (int corner in piece.Corners)
            heap.Corners.Add(first + corner);
    }

    /// <summary>Lays something flat on the ground, in pieces small enough to follow it.</summary>
    private static void Drape(Heap heap, in Part part, Func<float, float, float> ground)
    {
        const float each = 0.75f;
        var color = Toned(part.Stuff, part.Tint);
        var turn = part.Turn;
        var (center, half, above) = (part.Center, part.Size / 2f, part.Size.Y / 2f);
        int first = heap.Points.Count;
        void Point(float x, float z)
        {
            var at = center + NVector3.Transform(new NVector3(x * half.X, 0f, z * half.Z), turn);
            float High(float dx, float dz) => ground(at.X + dx, at.Z + dz);
            heap.Points.Add(new Vector3(at.X, High(0f, 0f) + above, at.Z));
            heap.Normals.Add(new Vector3(High(-0.4f, 0f) - High(0.4f, 0f), 0.8f, High(0f, -0.4f) - High(0f, 0.4f)).Normalized());
            heap.At.Add(new Vector2(at.X, at.Z));
            heap.Colors.Add(color);
        }
        if (part.Ridge > 0f)
        {
            float reach = MathF.Max(half.X, half.Z);
            int sides = Math.Clamp((int)(reach * 5f), 8, 40), rings = Math.Max(1, (int)MathF.Ceiling(reach / each));
            float hole = part.Ridge < 1f ? part.Ridge : 0f;
            if (hole > 0f)
                rings = Math.Max(1, (int)MathF.Ceiling(reach * (1f - hole) / each));
            Point(0f, 0f);
            // A ring with a hole has one more, along its inner edge.
            int from = hole > 0f ? 0 : 1;
            for (int ring = from; ring <= rings; ring++)
                for (int i = 0; i < sides; i++)
                {
                    float far = hole + (1f - hole) * ring / rings;
                    Point(MathF.Sin(i * MathF.Tau / sides) * far, MathF.Cos(i * MathF.Tau / sides) * far);
                }
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                if (from == 1)
                    heap.Corners.AddRange([first, first + 1 + next, first + 1 + i]);
                for (int ring = from; ring < rings; ring++)
                {
                    int a = first + 1 + (ring - from) * sides, b = a + sides;
                    heap.Corners.AddRange([a + i, a + next, b + next, a + i, b + next, b + i]);
                }
            }
            return;
        }
        int wide = Math.Max(1, (int)MathF.Ceiling(part.Size.X / each)), deep = Math.Max(1, (int)MathF.Ceiling(part.Size.Z / each));
        for (int z = 0; z <= deep; z++)
            for (int x = 0; x <= wide; x++)
                Point(2f * x / wide - 1f, 2f * z / deep - 1f);
        for (int z = 0; z < deep; z++)
            for (int x = 0; x < wide; x++)
            {
                int a = first + z * (wide + 1) + x, b = a + wide + 1;
                heap.Corners.AddRange([a, a + 1, b + 1, a, b + 1, b]);
            }
    }

    private static void Add(Heap heap, in Part part)
    {
        var (center, size, turn) = (part.Center, part.Size / 2f, part.Turn);
        var color = Toned(part.Stuff, part.Tint);
        bool grained = part.Stuff is Stuff.Timber or Stuff.Planks;
        NVector3 At(float x, float y, float z) => center + NVector3.Transform(new NVector3(x, y, z) * size, turn);
        // Corners go around clockwise as seen from outside. The first two are along the upper edge, or the first of three is on top.
        void Side(ReadOnlySpan<NVector3> corners, NVector3? smooth = null)
        {
            // A roof over a square comes to a point.
            if (corners.Length == 4 && NVector3.DistanceSquared(corners[0], corners[1]) < 1e-6f)
                corners = corners[1..];
            var normal = NVector3.Normalize(NVector3.Cross(corners[2] - corners[0], corners[1] - corners[0]));
            // Pictures go on across the joints of whatever lies in the same plane.
            NVector3 right = NVector3.Normalize(corners.Length == 3 ? corners[1] - corners[2] : corners[1] - corners[0]), down = NVector3.Normalize(NVector3.Cross(right, normal));
            if (NVector3.Dot(down, corners[2] - corners[0]) < 0f)
                down = -down;
            if (grained && corners.Length == 4 && (corners[1] - corners[0]).LengthSquared() > (corners[3] - corners[0]).LengthSquared())
                (right, down) = (down, right);
            int first = heap.Points.Count;
            foreach (var corner in corners)
            {
                heap.Points.Add(corner.ToGodot());
                heap.Normals.Add((smooth is { } axis ? NVector3.Normalize(corner - axis with { Y = corner.Y }) : normal).ToGodot());
                heap.At.Add(new Vector2(NVector3.Dot(corner, right), NVector3.Dot(corner, down)));
                heap.Colors.Add(color);
            }
            for (int i = 2; i < corners.Length; i++)
                heap.Corners.AddRange([first, first + i - 1, first + i]);
        }
        switch (part.Form)
        {
            case Form.Box:
                Side([At(-1, 1, 1), At(1, 1, 1), At(1, -1, 1), At(-1, -1, 1)]);
                Side([At(1, 1, -1), At(-1, 1, -1), At(-1, -1, -1), At(1, -1, -1)]);
                Side([At(1, 1, 1), At(1, 1, -1), At(1, -1, -1), At(1, -1, 1)]);
                Side([At(-1, 1, -1), At(-1, 1, 1), At(-1, -1, 1), At(-1, -1, -1)]);
                Side([At(-1, 1, -1), At(1, 1, -1), At(1, 1, 1), At(-1, 1, 1)]);
                // What lies on the ground has no lower side that anyone could see.
                if (part.Stuff is not (Stuff.Cobbles or Stuff.Soil))
                    Side([At(-1, -1, 1), At(1, -1, 1), At(1, -1, -1), At(-1, -1, -1)]);
                break;
            case Form.Gable:
                Side([At(0, 1, 1), At(1, -1, 1), At(-1, -1, 1)]);
                Side([At(0, 1, -1), At(-1, -1, -1), At(1, -1, -1)]);
                break;
            case Form.Hip:
            {
                float ridge = part.Size.X > 0f ? part.Ridge / part.Size.X : 0f;
                Side([At(-ridge, 1, 0), At(ridge, 1, 0), At(1, -1, 1), At(-1, -1, 1)]);
                Side([At(ridge, 1, 0), At(-ridge, 1, 0), At(-1, -1, -1), At(1, -1, -1)]);
                Side([At(ridge, 1, 0), At(1, -1, -1), At(1, -1, 1)]);
                Side([At(-ridge, 1, 0), At(-1, -1, 1), At(-1, -1, -1)]);
                Side([At(-1, -1, 1), At(1, -1, 1), At(1, -1, -1), At(-1, -1, -1)]);
                break;
            }
            case Form.Drum or Form.Cone:
            {
                const int sides = 8;
                float far = 1f / MathF.Cos(MathF.PI / sides);
                Span<NVector3> high = stackalloc NVector3[sides], low = stackalloc NVector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    (float sin, float cos) = MathF.SinCos((i - 0.5f) * MathF.Tau / sides);
                    (high[i], low[i]) = (At(sin * far, 1, cos * far), At(sin * far, -1, cos * far));
                }
                var top = At(0, 1, 0);
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    if (part.Form == Form.Cone)
                        Side([top, low[next], low[i]]);
                    else
                        Side([high[i], high[next], low[next], low[i]], smooth: center);
                }
                if (part.Form == Form.Drum)
                {
                    Span<NVector3> lid = stackalloc NVector3[sides];
                    for (int i = 0; i < sides; i++)
                        lid[i] = high[sides - 1 - i];
                    Side(lid);
                }
                else
                    Side(low);
                break;
            }
            case Form.Sheet:
            {
                int first = heap.Points.Count;
                var normal = NVector3.Transform(NVector3.UnitZ, turn).ToGodot();
                // In several pictures beside each other, or a long row would be stretched.
                int times = Math.Max(1, (int)MathF.Round(part.Size.X / MathF.Max(0.3f, part.Size.Y)));
                for (int i = 0; i < times; i++, first += 4)
                {
                    float a = -1f + 2f * i / times, b = -1f + 2f * (i + 1) / times;
                    foreach (var (x, y) in (ReadOnlySpan<(float, float)>)[(a, 1), (b, 1), (b, -1), (a, -1)])
                    {
                        heap.Points.Add(At(x, y, 0f).ToGodot());
                        heap.Normals.Add(normal);
                        heap.At.Add(new Vector2(x == a ? 0f : 1f, y > 0 ? 0f : 1f));
                        heap.Colors.Add(color);
                    }
                    heap.Corners.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
                }
                break;
            }
        }
    }

    // --- Guns -----------------------------------------------------------------------------------

    /// <summary>A gun that can be turned.</summary>
    private sealed class Turning(Node3D mount, Node3D barrel, float yaw)
    {
        public readonly Node3D Mount = mount, Barrel = barrel;
        public float Yaw = yaw, Pitch, ToYaw = yaw, ToPitch, Kick;
    }

    private readonly List<Turning> _guns = [];
    /// <summary>How fast guns are turned, in radians a second, and how far they jump back when they fire.</summary>
    private const float Turns = 2.4f, Jumps = 0.42f;

    /// <summary>Points one of the guns somewhere.</summary>
    public void Aim(int gun, float yaw, float pitch, bool fires)
    {
        if (gun >= _guns.Count)
            return;
        var its = _guns[gun];
        (its.ToYaw, its.ToPitch) = (yaw, pitch);
        if (fires)
            (its.Yaw, its.Pitch, its.Kick) = (yaw, pitch, 1f);
    }

    private Node3D Mounted(in GunSpot gun, Town town)
    {
        var style = town.Parts.FirstOrDefault(p => p.Style != null).Style;
        var mount = new Node3D { Position = gun.At.ToGodot(), Rotation = new Vector3(0, gun.Yaw, 0) };
        var barrel = new Node3D { Position = new Vector3(0, GunSpot.Pivot, 0) };
        foreach (var mesh in Alone(gun.Bolts ? Kit.BolterMount : Kit.GunMount, style))
            mount.AddChild(mesh);
        foreach (var mesh in Alone(gun.Bolts ? Kit.BolterArm : Kit.GunBarrel, style))
            barrel.AddChild(mesh);
        mount.AddChild(barrel);
        _guns.Add(new Turning(mount, barrel, gun.Yaw));
        return mount;
    }

    /// <summary>A model on its own, for what doesn't stay where it is.</summary>
    public static IEnumerable<MeshInstance3D> Alone(Kit kit, Style? style)
    {
        var heaps = new Dictionary<Stuff, Heap>();
        var part = new Part(Form.Model, NVector3.Zero, NVector3.One, NQuaternion.Identity, Stuff.Stone, NVector3.One, Kit: kit, Style: style);
        foreach (var piece in KitModels.Of(kit))
        {
            var (stuff, tint) = style?.In(piece.Stuff, piece.Paint) ?? (piece.Stuff, NVector3.One);
            if (!heaps.TryGetValue(stuff, out var heap))
                heaps[stuff] = heap = new Heap();
            Add(heap, part, piece, stuff, tint);
        }
        foreach (var (stuff, heap) in heaps.Where(h => h.Value.Points.Count > 0))
            yield return new MeshInstance3D { Mesh = MeshOf(heap), MaterialOverride = MaterialOf(stuff, true), VisibilityRangeEnd = 260f };
    }

    private static ArrayMesh MeshOf(Heap heap)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = heap.Points.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = heap.Normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = heap.At.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = heap.Colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = heap.Corners.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private void TurnGuns(float delta)
    {
        foreach (var gun in _guns)
        {
            if (gun.Kick == 0f && gun.Yaw == gun.ToYaw && gun.Pitch == gun.ToPitch)
                continue;
            gun.Yaw += Math.Clamp(Mathf.AngleDifference(gun.Yaw, gun.ToYaw), -Turns * delta, Turns * delta);
            if (MathF.Abs(Mathf.AngleDifference(gun.Yaw, gun.ToYaw)) < 0.001f)
                gun.Yaw = gun.ToYaw;
            gun.Pitch = Mathf.MoveToward(gun.Pitch, gun.ToPitch, Turns * 0.5f * delta);
            gun.Kick = Mathf.MoveToward(gun.Kick, 0f, delta * 1.1f);
            gun.Mount.Rotation = new Vector3(0, gun.Yaw, 0);
            gun.Barrel.Rotation = new Vector3(-gun.Pitch, 0, 0);
            gun.Barrel.Position = new Vector3(0, GunSpot.Pivot, 0) - new Vector3(0, MathF.Sin(gun.Pitch), MathF.Cos(gun.Pitch)) * Jumps * gun.Kick * gun.Kick;
        }
    }

    // --- Sails ----------------------------------------------------------------------------------

    private Node3D Sails(NVector3 at, float yaw, float reach, NVector3 tint)
    {
        var stand = new Node3D { Position = at.ToGodot(), Rotation = new Vector3(0, yaw, 0) };
        var hub = new Node3D();
        stand.AddChild(hub);
        var heaps = new Dictionary<Stuff, Heap> { [Stuff.Timber] = new(), [Stuff.Canvas] = new() };
        for (int i = 0; i < 4; i++)
        {
            var vane = new Part(Form.Model, NVector3.Zero, new NVector3(reach / 6f), NQuaternion.CreateFromAxisAngle(NVector3.UnitZ, i * MathF.PI / 2f), Stuff.Stone, NVector3.One, Kit: Kit.Vane);
            foreach (var piece in KitModels.Of(Kit.Vane))
                Add(heaps[piece.Stuff], vane, piece, piece.Stuff, piece.Stuff != Stuff.Canvas ? new NVector3(0.9f) : i % 2 == 0 ? tint : NVector3.One);
        }
        foreach (var (stuff, heap) in heaps.Where(h => h.Value.Points.Count > 0))
            hub.AddChild(new MeshInstance3D { Mesh = MeshOf(heap), MaterialOverride = MaterialOf(stuff, true) });
        _sails.Add((hub, 0.35f + 0.1f * MathF.Sin(at.X)));
        return stand;
    }

    public override void _Process(double delta)
    {
        if (_coming.Count > 0)
            Bring();
        TurnGuns((float)delta);
        foreach (var (hub, speed) in _sails)
            hub.RotateZ(-speed * (float)delta);
    }
}
