using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using Corner = Cloudwall.Shared.World.Corner;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>Something cut out of a model, in the measures of that model.</summary>
/// <param name="Middle">Where its middle was.</param>
/// <param name="Size">How far it reaches from there, in meters.</param>
public sealed record Chunk(ArrayMesh Mesh, Vector3 Middle, float Size);

/// <summary>Makes trees, trunks, logs and boulders look the way tools left them.</summary>
/// <param name="scars">Tells where tools went into a tree or boulder, or into a trunk or log.</param>
public sealed class Cuts(Func<PropId?, uint, IReadOnlyList<Scar>> scars)
{
    /// <summary>One thing with cuts in it. New ones are cut into what the last ones left.</summary>
    private sealed class Carved(Mesh whole, Vector3 stretch, bool round)
    {
        public readonly Mesh Whole = whole;
        public readonly Vector3 Stretch = stretch;
        public readonly bool Round = round;
        public readonly List<Facet> Start = Real(whole, stretch);
        public readonly List<Scar> Done = [];
        public List<Facet> Left = [];
        public List<Facet> Piece = [];
        public Mesh? Mesh;
        /// <summary>How far its rings go.</summary>
        public float Thick = Prop.TrunkRadius;
    }

    /// <summary>More are not remembered once they are out of sight.</summary>
    private const int Most = 60;
    private readonly Dictionary<(PropId?, uint), Carved> _known = [];

    /// <summary>What a tree or boulder looks like now, or null if nothing was cut out of it.</summary>
    public Mesh? Of(PropId id, in Prop prop, Mesh whole) => Of((id, 0u), whole, Vector3.One * prop.Scale, !prop.IsTree)?.Mesh;

    /// <summary>The same for a trunk or log.</summary>
    /// <param name="stretch">How much larger it is than its model.</param>
    public Mesh? Of(uint item, Mesh whole, Vector3 stretch) => Of((null, item), whole, stretch, false)?.Mesh;

    private Carved? Of((PropId? Prop, uint Item) key, Mesh whole, Vector3 stretch, bool round)
    {
        var all = scars(key.Prop, key.Item);
        if (all.Count == 0)
        {
            _known.Remove(key);
            return null;
        }
        if (!_known.TryGetValue(key, out var known) || known.Whole != whole || !known.Stretch.IsEqualApprox(stretch) || known.Done.Count > all.Count || !known.Done.SequenceEqual(all.Take(known.Done.Count)))
        {
            if (_known.Count >= Most)
                foreach (var old in _known.Keys.Where(k => scars(k.Item1, k.Item2).Count == 0).ToList())
                    _known.Remove(old);
            _known[key] = known = new Carved(whole, stretch, round);
            known.Left = known.Start;
        }
        if (known.Done.Count == all.Count)
            return known;
        for (int i = known.Done.Count; i < all.Count; i++)
        {
            var scar = all[i];
            if (round)
                (known.Left, known.Piece) = Carving.Break(known.Left, scar, stretch.X);
            else
            {
                float thick = Carving.Reach([.. known.Start.Select(f => Lower(f, scar.Height))], scar.Out) ?? Prop.TrunkRadius;
                known.Thick = known.Done.Count == 0 ? thick : MathF.Max(known.Thick, thick);
                (known.Left, known.Piece) = Carving.Chop(known.Left, scar, known.Done, thick);
            }
            known.Done.Add(scar);
        }
        known.Mesh = Build(known, known.Left, true);
        return known;
    }

    private static Facet Lower(in Facet f, float by)
    {
        var down = new NVector3(0f, by, 0f);
        return f with { A = f.A with { At = f.A.At - down }, B = f.B with { At = f.B.At - down }, C = f.C with { At = f.C.At - down } };
    }

    /// <summary>What the last blow took out.</summary>
    public Chunk? LastOf(PropId? prop, uint item) => _known.TryGetValue((prop, item), out var known) && known.Piece.Count > 3 ? Whole(known, known.Piece) : null;

    /// <summary>What a boulder breaks into in the end.</summary>
    public IEnumerable<Chunk> Burst(PropId id, in Prop boulder, Mesh whole)
    {
        var known = Of((id, 0u), whole, Vector3.One * boulder.Scale, true) ?? new Carved(whole, Vector3.One * boulder.Scale, true);
        // What lies in the ground is never seen, so the middle is a little higher.
        var pieces = Carving.Burst(known.Done.Count > 0 ? known.Left : known.Start, new NVector3(0f, boulder.Scale * 0.25f, 0f), new Random(id.Index));
        return pieces.Select(p => Whole(known, p)).ToList();
    }

    private static Chunk Whole(Carved of, List<Facet> facets)
    {
        NVector3 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var f in facets)
            foreach (var at in new[] { f.A.At, f.B.At, f.C.At })
                (low, high) = (NVector3.Min(low, at), NVector3.Max(high, at));
        return new Chunk(Build(of, facets, false), ((low + high) / 2f).ToGodot() / of.Stretch, (high - low).Length() / 2f);
    }

    // --- Between models and what is cut -----------------------------------------------------------

    private static readonly Dictionary<ulong, List<Facet>> Models = [];
    private static readonly Dictionary<(ulong, int), Godot.Collections.Array> Leaves = [];

    /// <summary>How many of its surfaces are solid. The leaves of trees are not.</summary>
    private static int Solid(Mesh mesh) => mesh == Arts.Mesh("log") ? 2 : 1;

    /// <summary>What a model is made of, as large as it stands in the world.</summary>
    private static List<Facet> Real(Mesh mesh, Vector3 stretch)
    {
        if (!Models.TryGetValue(mesh.GetInstanceId(), out var all))
        {
            Models[mesh.GetInstanceId()] = all = [];
            for (byte s = 0; s < Solid(mesh); s++)
            {
                var arrays = mesh.SurfaceGetArrays(s);
                var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var uvs = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
                int[] order = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? [] : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (order.Length == 0)
                    order = [.. Enumerable.Range(0, at.Length)];
                Corner Of(int i) => new(Net(at[i]), Net(normals[i]), new NVector2(uvs[i].X, uvs[i].Y));
                for (int i = 0; i + 2 < order.Length; i += 3)
                    all.Add(new Facet(Of(order[i]), Of(order[i + 1]), Of(order[i + 2]), s));
            }
        }
        Corner Larger(in Corner c) => c with { At = c.At * Net(stretch), Normal = NVector3.Normalize(c.Normal / Net(stretch)) };
        return [.. all.Select(f => new Facet(Larger(f.A), Larger(f.B), Larger(f.C), f.Layer))];
    }

    private static NVector3 Net(Vector3 v) => new(v.X, v.Y, v.Z);

    private static readonly Material FreshWood = Look.Material("trunk", ("picture", Arts.Picture("log-end")), ("color", new Color(0.95f, 0.85f, 0.7f)));
    private static readonly Material FreshRock = Look.Material("boulder", ("picture", Arts.Picture("rock-broken")), ("open", 0f), ("pale", 0.36f));

    /// <summary>A model of these, with everything of the whole one that can't be cut if it is not a piece.</summary>
    private static ArrayMesh Build(Carved of, List<Facet> facets, bool rest)
    {
        var mesh = new ArrayMesh();
        void Add(byte layer, Material material)
        {
            var some = facets.Where(f => f.Layer == layer).ToList();
            if (some.Count == 0)
                return;
            var at = new Vector3[some.Count * 3];
            var normals = new Vector3[at.Length];
            var uvs = new Vector2[at.Length];
            int n = 0;
            foreach (var f in some)
                foreach (var c in new[] { f.A, f.B, f.C })
                {
                    at[n] = c.At.ToGodot() / of.Stretch;
                    normals[n] = (c.Normal.ToGodot() * of.Stretch).Normalized();
                    // Rings go around the middle all the way up, whichever way they are cut.
                    uvs[n++] = layer == Facet.Inside && !of.Round ? new Vector2(0.5f, 0.5f) + new Vector2(c.At.X, c.At.Z) * (0.39f / of.Thick) : new Vector2(c.Uv.X, c.Uv.Y);
                }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = at;
            arrays[(int)Mesh.ArrayType.Normal] = normals;
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            if (rest && mesh.GetSurfaceCount() == 1)
                RayScene.Remember(mesh, at, [.. Enumerable.Range(0, at.Length)]);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        int solid = Solid(of.Whole);
        for (byte s = 0; s < solid; s++)
            Add(s, of.Whole.SurfaceGetMaterial(s));
        Add(Facet.Inside, of.Round ? FreshRock : FreshWood);
        if (rest)
            for (int s = solid; s < of.Whole.GetSurfaceCount(); s++)
            {
                // Asking the graphics card for them takes long, and they never change.
                if (!Leaves.TryGetValue((of.Whole.GetInstanceId(), s), out var leaves))
                    Leaves[(of.Whole.GetInstanceId(), s)] = leaves = of.Whole.SurfaceGetArrays(s);
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, leaves);
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, of.Whole.SurfaceGetMaterial(s));
            }
        return mesh;
    }
}
