using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;

namespace Cloudwall.Game.Client;

/// <summary>Draws the cloth of all sails of one ship, which moves in the wind. Those that were found are whole models of their own. A child of what carries the ship. The poles belong to <see cref="BuildingField"/>.</summary>
public partial class SailField(BuildingMap hull) : Node3D
{
    private sealed class Sheet(MeshInstance3D node, Piece piece)
    {
        public readonly MeshInstance3D Node = node;
        public readonly Piece Piece = piece;
        public SailCloth? Cloth;
        public int Row = -1;
    }

    /// <summary>How many sails move at the same time, and how near they have to be. All others stay as they are cut.</summary>
    private const int Rows = 48;
    private const float Near = 110f;
    private static readonly NVector4[] Points = new NVector4[Rows * SailCloth.Count];
    private static readonly Stack<int> Idle = new(Enumerable.Range(0, Rows).Reverse());
    private static readonly Dictionary<PieceShape, Mesh> Meshes = [];
    private static readonly List<(Sheet Sheet, NVector3 Wind, NVector3 Hurries)> Due = [];
    private static ImageTexture? _picture;
    private static float _passed;

    private readonly List<Sheet> _sheets = [];
    private bool _changed = true, _furled = true, _seen;
    private NVector3 _speed;

    public SailField() : this(null!) { }

    public override void _Ready()
    {
        hull.Added += Note;
        hull.Removed += Note;
    }

    public override void _ExitTree()
    {
        hull.Added -= Note;
        hull.Removed -= Note;
        foreach (var sheet in _sheets)
            Rest(sheet);
    }

    private void Note(Building building, Piece piece) => _changed |= PieceForm.IsSail(piece.Shape);

    private static void Rest(Sheet sheet)
    {
        if (sheet.Row >= 0)
            Idle.Push(sheet.Row);
        (sheet.Row, sheet.Cloth) = (-1, null);
        if (IsInstanceValid(sheet.Node))
            sheet.Node.SetInstanceShaderParameter("row", -1);
    }

    /// <summary>White cloth, whose moving points are all in one picture.</summary>
    public static Material White
    {
        get
        {
            if (_white != null)
                return _white;
            _picture = ImageTexture.CreateFromImage(Image.CreateFromData(SailCloth.Count, Rows, false, Image.Format.Rgbaf, MemoryMarshal.AsBytes(Points.AsSpan())));
            return _white = Look.Material("sail", ("points", _picture));
        }
    }
    private static Material? _white;

    /// <summary>One corner for each point of the cloth, in the same order.</summary>
    private static Mesh MeshOf(PieceShape shape)
    {
        if (Meshes.TryGetValue(shape, out var known))
            return known;
        const int side = SailCloth.Side;
        var points = new Vector3[SailCloth.Count];
        var normals = new Vector3[SailCloth.Count];
        var cloth = new SailCloth(shape, 0).Points;
        for (int i = 0; i < points.Length; i++)
            points[i] = cloth[i].ToGodot();
        var corners = new List<int>();
        for (int j = 0; j < side; j++)
            for (int i = 0; i < side; i++)
            {
                int here = j * side + i;
                var normal = (points[j * side + Math.Min(i + 1, side - 1)] - points[j * side + Math.Max(i - 1, 0)]).Cross(points[Math.Min(j + 1, side - 1) * side + i] - points[Math.Max(j - 1, 0) * side + i]);
                normals[here] = normal.LengthSquared() > 1e-10f ? normal.Normalized() : shape == PieceShape.MastSail ? Vector3.Back : Vector3.Left;
                // The side that is seen from the front is the one its corners go around clockwise.
                if (i + 1 < side && j + 1 < side)
                    corners.AddRange([here, here + side + 1, here + 1, here, here + side, here + side + 1]);
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Index] = corners.ToArray();
        var mesh = new ArrayMesh();
        Look.Keep(mesh, arrays);
        mesh.SurfaceSetMaterial(0, White);
        // It can blow out to either side.
        var box = mesh.GetAabb();
        mesh.CustomAabb = box.Grow(1.5f);
        return Meshes[shape] = mesh;
    }

    /// <param name="on">Where the ship is drawn.</param>
    /// <param name="passed">Seconds since the last time.</param>
    /// <param name="blows">How hard the wind blows there, from 0 to 1.</param>
    public void Draw(in Placed on, float passed, float blows, bool furled, Vector3 eye)
    {
        if (_changed)
        {
            _changed = false;
            var here = hull.Buildings.Values.SelectMany(b => b.Pieces.Where(p => PieceForm.IsSail(p.Shape) && !p.Kind.Find.Made).Select(p => (Building: b, Piece: p))).ToDictionary(s => s.Piece.Id);
            foreach (var gone in _sheets.Where(s => !here.ContainsKey(s.Piece.Id)).ToList())
            {
                Rest(gone);
                gone.Node.QueueFree();
                _sheets.Remove(gone);
            }
            foreach (var (building, piece) in here.Values)
                if (!_sheets.Exists(s => s.Piece.Id == piece.Id))
                {
                    var node = new MeshInstance3D { Mesh = MeshOf(piece.Shape), Transform = BuildingCollision.PoseOf(building, piece), Visible = !_furled };
                    // The shader moves it away from where rays would look for it.
                    node.AddToGroup(RayScene.Bends);
                    AddChild(node);
                    _sheets.Add(new Sheet(node, piece));
                }
        }
        bool let = _furled && !furled && _seen;
        if (_furled != furled)
        {
            _furled = furled;
            foreach (var sheet in _sheets)
            {
                sheet.Node.Visible = !furled;
                Rest(sheet);
            }
        }
        var hurries = passed > 1e-4f && _seen ? (on.Speed - _speed) / passed : default;
        (_speed, _seen) = (on.Speed, true);
        if (furled || _sheets.Count == 0)
            return;
        var wind = on.In(new NVector3(SkyState.WindWay.X, 0f, SkyState.WindWay.Y) * (4f + 8f * blows));
        hurries = on.In(hurries);
        _passed = passed;
        foreach (var sheet in _sheets)
        {
            if (on.ToWorld(sheet.Node.Position.ToShared()).ToGodot().DistanceSquaredTo(eye) > Near * Near)
            {
                Rest(sheet);
                continue;
            }
            if (sheet.Cloth == null)
            {
                if (!Idle.TryPop(out sheet.Row))
                {
                    sheet.Row = -1;
                    continue;
                }
                sheet.Cloth = new SailCloth(sheet.Piece.Shape, sheet.Piece.Id, unrolls: let);
                sheet.Node.SetInstanceShaderParameter("row", sheet.Row);
            }
            var back = sheet.Node.Basis.Inverse();
            Due.Add((sheet, (back * wind.ToGodot()).ToShared(), (back * hurries.ToGodot()).ToShared()));
        }
    }

    /// <summary>Moves the cloth of all ships that were drawn. Call once after the last of them.</summary>
    public static void Finish()
    {
        if (Due.Count == 0)
            return;
        Parallel.For(0, Due.Count, i =>
        {
            var (sheet, wind, hurries) = Due[i];
            // Taken down since
            if (sheet.Cloth is not { } cloth)
                return;
            cloth.Move(_passed, wind, hurries);
            var to = Points.AsSpan(sheet.Row * SailCloth.Count, SailCloth.Count);
            for (int k = 0; k < to.Length; k++)
                to[k] = new NVector4(cloth.Points[k], 1f);
        });
        Due.Clear();
        var image = Image.CreateFromData(SailCloth.Count, Rows, false, Image.Format.Rgbaf, MemoryMarshal.AsBytes(Points.AsSpan()));
        _picture!.Update(image);
        // Otherwise it may be cleaned up while the engine still reads it.
        GC.KeepAlive(image);
    }
}
