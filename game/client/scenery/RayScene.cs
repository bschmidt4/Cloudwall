using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Godot;
using Instance = Godot.RDAccelerationStructureInstance;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// Tells <see cref="Rays"/> what stands where. It watches everything that is added to the scene, and takes what is solid and stays in place,
/// on the ground or on an island or ship. That no longer casts ordinary shadows, which are left to people, creatures and what they carry.
/// </summary>
public partial class RayScene : Node3D
{
    /// <summary>Nodes that carry others along: islands and ships. What stands still on them counts as standing still.</summary>
    public const string Carries = "carries";
    /// <summary>Nodes that only rays need to know about, since they are too far away for ordinary shadows.</summary>
    public const string Distant = "distant";
    /// <summary>For what a shader bends out of the shape that it has in memory. Rays would meet it where it isn't, so it keeps its ordinary shadow.</summary>
    public const string Bends = "bends";

    private const double TakeMs = 1.5, SendMs = 2;
    /// <summary>How many meters away things still matter, except the land itself.</summary>
    private const float Range = 420f;

    private sealed class Carrier
    {
        public required Node3D Node;
        public Transform3D At;
        public readonly HashSet<Thing> Things = [];
    }

    private sealed class Thing
    {
        public required GeometryInstance3D Node;
        public Carrier? On;
        public Mesh? Mesh;
        public Rays.Shape? Shape;
        /// <summary>Where it is on whatever carries it, and each of many as seen from there.</summary>
        public Transform3D At;
        public Transform3D[] Each = [];
        public readonly List<Instance> Stands = [];
        public bool Shown;
        public int Moves;
        public GeometryInstance3D.ShadowCastingSetting Cast;
    }

    private readonly Rays _rays;
    private readonly Queue<Node> _new = [];
    private readonly Dictionary<ulong, Thing> _things = [];
    private readonly List<Thing> _order = [];
    private readonly Dictionary<ulong, Carrier> _carriers = [];
    private readonly Dictionary<(ulong Mesh, ulong Material), Rays.Shape?> _shapes = [];
    private readonly Dictionary<ulong, Color> _means = [];
    private readonly Godot.Collections.Array<Instance> _all = [];
    private int _next;
    private bool _changed = true, _moved;
    private ulong _built;

    public RayScene() : this(null!) { }

    public RayScene(Rays rays) => _rays = rays;

    // --- Corners that were just made, so that they needn't be read back from the card ---------------

    /// <summary>How many corners to remember at most.</summary>
    private const int Remembered = 6_000_000;
    private static readonly Dictionary<ulong, (Vector3[] Points, int[] Indices)> Made = [];
    private static readonly Queue<(ulong Mesh, int Corners)> MadeOrder = [];
    private static int _made;
    private static int _watching;

    /// <summary>Remembers what a new mesh is made of until it is needed here.</summary>
    public static void Remember(Mesh mesh, Vector3[] points, int[] indices)
    {
        if (_watching == 0)
            return;
        Made[mesh.GetInstanceId()] = (points, indices);
        MadeOrder.Enqueue((mesh.GetInstanceId(), points.Length));
        _made += points.Length;
        // Most are needed right away. The others can still be read back, which is slow.
        while (_made > Remembered && MadeOrder.TryDequeue(out var oldest))
        {
            Made.Remove(oldest.Mesh);
            _made -= oldest.Corners;
        }
    }

    private static readonly Queue<ulong> Changed = [];

    /// <summary>Tells that something looks different now, such as ground after digging. It would be noticed anyway, but later.</summary>
    public static void Renew(Node node)
    {
        if (_watching > 0)
            Changed.Enqueue(node.GetInstanceId());
    }

    public override void _EnterTree()
    {
        _watching++;
        GetTree().NodeAdded += Added;
        GetTree().NodeRemoved += Removed;
        void All(Node node)
        {
            Added(node);
            foreach (var child in node.GetChildren(true))
                All(child);
        }
        All(GetTree().Root);
    }

    public override void _ExitTree()
    {
        _watching--;
        GetTree().NodeAdded -= Added;
        GetTree().NodeRemoved -= Removed;
        foreach (var thing in _order)
            if (IsInstanceValid(thing.Node))
                thing.Node.CastShadow = thing.Cast;
        _rays.End(_shapes.Values.OfType<Rays.Shape>());
    }

    private void Added(Node node)
    {
        if (node is MeshInstance3D or MultiMeshInstance3D)
            _new.Enqueue(node);
    }

    private void Removed(Node node)
    {
        ulong id = node.GetInstanceId();
        if (_things.Remove(id, out var thing))
        {
            Leave(thing);
            // The last one takes its place.
            int at = _order.IndexOf(thing);
            _order[at] = _order[^1];
            _order.RemoveAt(_order.Count - 1);
        }
        _carriers.Remove(id);
    }

    private void Leave(Thing thing)
    {
        thing.On?.Things.Remove(thing);
        if (IsInstanceValid(thing.Node))
            thing.Node.CastShadow = thing.Cast;
        if (thing.Shape is { } shape && --shape.Users == 0)
            shape.Left = Time.GetTicksMsec();
        thing.Shape = null;
        _changed |= thing.Stands.Count > 0;
        thing.Stands.Clear();
    }

    // --- What things are made of ------------------------------------------------------------------

    /// <summary>What a whole picture looks like from far away, as light.</summary>
    private Color MeanOf(Texture2D picture)
    {
        if (_means.TryGetValue(picture.GetInstanceId(), out var known))
            return known;
        var image = Rays.Small(picture.GetImage(), 32);
        image.Resize(8, 8, Image.Interpolation.Trilinear);
        Vector3 sum = default;
        float all = 0f;
        for (int i = 0; i < 64; i++)
        {
            var c = image.GetPixel(i % 8, i / 8);
            var light = c.SrgbToLinear();
            // Behind holes any color may be left.
            sum += new Vector3(light.R, light.G, light.B) * (c.A + 0.001f);
            all += c.A + 0.001f;
        }
        sum /= all;
        return _means[picture.GetInstanceId()] = new Color(sum.X, sum.Y, sum.Z);
    }

    private static Color Times(Color a, Color b) => new(a.R * b.R, a.G * b.G, a.B * b.B);

    /// <summary>What rays make of a material, or null if they go through it.</summary>
    private (Rays.Kind Kind, Color Tint, int Leaf, byte Mask)? LookOf(Material? material)
    {
        if (material is not ShaderMaterial { Shader: { } shader } look)
            return null;
        Color Mean() => look.GetShaderParameter("picture").As<Texture2D>() is { } picture ? MeanOf(picture) : Colors.Gray;
        Color Tint() => look.GetShaderParameter("color") is { VariantType: Variant.Type.Color } color ? color.AsColor().SrgbToLinear() : Colors.White;
        switch (shader.ResourcePath.GetFile())
        {
            case "ground.gdshader" or "rock.gdshader":
                if (!look.GetShaderParameter("rides").AsBool())
                    return (Rays.Kind.Land, Colors.White, 0, Rays.Solid);
                var turf = look.GetShaderParameter("turf");
                return (Rays.Kind.Plain, turf.VariantType == Variant.Type.Vector4 && turf.AsVector4() is var t ? new Color(t.X, t.Y, t.Z) : new Color(0.20f, 0.17f, 0.14f), 0, Rays.Solid);
            case "boulder.gdshader" or "trunk.gdshader" or "model.gdshader":
                return (Rays.Kind.Plain, Times(Mean(), Tint()), 0, Rays.Solid);
            case "stuff.gdshader":
                float glow = look.GetShaderParameter("glow") is { VariantType: Variant.Type.Float } shines ? shines.AsSingle() : 0f;
                return (glow > 0.3f ? Rays.Kind.Glow : Rays.Kind.Plain, Times(Mean(), Tint()) with { A = 1f + glow }, 0, Rays.Solid);
            case "built.gdshader":
                // Its corners have colors of their own, but light that comes back from it is close enough without them.
                if (look.GetShaderParameter("fine").AsBool())
                    return null;
                float lit = look.GetShaderParameter("glow").AsSingle();
                return (lit > 0.3f ? Rays.Kind.Glow : Rays.Kind.Plain, Mean() with { A = 1f + lit }, 0, Rays.Solid);
            case "leaves.gdshader" or "card.gdshader":
                var leaves = look.GetShaderParameter("picture").As<Texture2D>();
                var mean = MeanOf(leaves);
                // Some islands have leaves of other colors.
                if (look.GetShaderParameter("dyed") is { VariantType: Variant.Type.Float } dyed && dyed.AsSingle() > 0.5f && look.GetShaderParameter("dye").AsVector3() is var dye)
                    mean = new Color(dye.X, dye.Y, dye.Z) * Mathf.Min(1f, (mean.R * 0.3f + mean.G * 0.6f + mean.B * 0.1f) * 4f);
                return (Rays.Kind.Leaf, Times(mean, Tint()), _rays.LeafOf(leaves.GetInstanceId(), leaves.GetImage), Rays.Solid);
            case "water.gdshader":
                return look.GetShaderParameter("falling").AsSingle() > 0.5f ? null : (Rays.Kind.Plain, Colors.Black, 0, Rays.Water);
            default:
                return null;
        }
    }

    private static readonly int[] BoxSides = [0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 3, 7, 1, 7, 5];

    private Rays.Shape? ShapeOf(Mesh mesh, Func<int, Material?> materialOf, ulong look)
    {
        var key = (mesh.GetInstanceId(), look);
        if (_shapes.TryGetValue(key, out var known))
            return known;
        var surfaces = new List<Rays.Surface>();
        byte mask = Rays.Solid;
        for (int i = 0; i < Math.Min(mesh.GetSurfaceCount(), 8); i++)
        {
            if (LookOf(materialOf(i)) is not { } its)
                continue;
            mask = its.Mask;
            if (i == 0 && its.Kind != Rays.Kind.Leaf && Made.Remove(key.Item1, out var made))
            {
                surfaces.Add(new(made.Points, made.Indices, null, its.Kind, its.Tint));
                continue;
            }
            // There are hundreds of these, no two of a size.
            if (mesh is BoxMesh box && its.Kind != Rays.Kind.Leaf)
            {
                surfaces.Add(new([.. Enumerable.Range(0, 8).Select(k => new Vector3((k & 1) - 0.5f, (k >> 1 & 1) - 0.5f, (k >> 2) - 0.5f) * box.Size)], BoxSides, null, its.Kind, its.Tint));
                continue;
            }
            var arrays = Scenery.Look.ArraysOf(mesh, i);
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? [] : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (indices.Length == 0)
                indices = [.. Enumerable.Range(0, points.Length)];
            if (points.Length > 0)
                surfaces.Add(new(points, indices, its.Kind == Rays.Kind.Leaf ? arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array() : null, its.Kind, its.Tint, its.Leaf));
        }
        return _shapes[key] = _rays.Take([.. surfaces], mask);
    }

    // --- What stands where ------------------------------------------------------------------------

    private Carrier? CarrierOf(Node node)
    {
        for (var up = node.GetParent(); up != null; up = up.GetParent())
            if (up is Node3D carrier && carrier.IsInGroup(Carries))
                return _carriers.TryGetValue(up.GetInstanceId(), out var known) ? known : _carriers[up.GetInstanceId()] = new Carrier { Node = carrier, At = carrier.GlobalTransform };
        return null;
    }

    private void Take(Node node)
    {
        if (!IsInstanceValid(node) || !node.IsInsideTree() || node is not GeometryInstance3D drawn || _things.ContainsKey(node.GetInstanceId()) || drawn.GetWorld3D() != GetWorld3D())
            return;
        if (drawn is MeshInstance3D { Skin: not null } || drawn.IsInGroup(Bends))
            return;
        var thing = new Thing { Node = drawn, Cast = drawn.CastShadow, On = CarrierOf(node) };
        bool water = drawn.MaterialOverride is ShaderMaterial { Shader.ResourcePath: "res://shaders/water.gdshader" };
        if (thing.Cast == GeometryInstance3D.ShadowCastingSetting.Off && !water && !drawn.IsInGroup(Distant))
            return;
        _things[node.GetInstanceId()] = thing;
        _order.Add(thing);
        thing.On?.Things.Add(thing);
        Look(thing, first: true);
    }

    private static Mesh? MeshOf(GeometryInstance3D node) => node switch { MeshInstance3D one => one.Mesh, MultiMeshInstance3D many => many.Multimesh?.Mesh, _ => null };

    /// <summary>Whether something has changed since the last time, and takes it on.</summary>
    private void Look(Thing thing, bool first = false)
    {
        var node = thing.Node;
        var mesh = MeshOf(node);
        var at = thing.On is { } on ? on.Node.GlobalTransform.AffineInverse() * node.GlobalTransform : node.GlobalTransform;
        bool other = mesh != thing.Mesh, moved = !at.IsEqualApprox(thing.At), shown = node.IsVisibleInTree();
        if (!first && moved && ++thing.Moves > 3)
        {
            // Something that moves by itself keeps its ordinary shadow.
            Leave(thing);
            thing.Mesh = null;
            return;
        }
        var multi = (node as MultiMeshInstance3D)?.Multimesh;
        int count = multi?.InstanceCount ?? 1;
        if (!other && multi != null && count > 0 && count == thing.Each.Length)
            other = multi.GetInstanceTransform(count - 1) != thing.Each[^1] || multi.GetInstanceTransform(count / 2) != thing.Each[count / 2];
        else if (multi != null)
            other |= count != thing.Each.Length;
        if (other)
        {
            var was = thing.Shape;
            thing.Mesh = mesh;
            var cover = node.MaterialOverride;
            thing.Shape = mesh == null ? null : ShapeOf(mesh, i => cover ?? (node as MeshInstance3D)?.GetSurfaceOverrideMaterial(i) ?? mesh.SurfaceGetMaterial(i), cover?.GetInstanceId() ?? 0);
            if (thing.Shape != null)
                thing.Shape.Users++;
            if (was != null && --was.Users == 0)
                was.Left = Time.GetTicksMsec();
            thing.Each = multi == null ? [Transform3D.Identity] : [.. Enumerable.Range(0, count).Select(multi.GetInstanceTransform)];
            thing.Stands.Clear();
            // What rays go through keeps its ordinary shadow.
            node.CastShadow = thing.Shape != null ? GeometryInstance3D.ShadowCastingSetting.Off : thing.Cast;
            _changed = true;
        }
        if (moved || shown != thing.Shown)
        {
            (thing.At, thing.Shown) = (at, shown);
            _changed |= thing.Shape != null;
            if (moved)
                Put(thing);
        }
    }

    private static Transform3D Where(Thing thing) => thing.On is { } on ? on.At * thing.At : thing.At;

    private static void Put(Thing thing)
    {
        var at = Where(thing);
        for (int i = 0; i < thing.Stands.Count; i++)
            thing.Stands[i].Transform = at * thing.Each[i];
    }

    private void Gather(Vector3 eye)
    {
        _all.Clear();
        foreach (var thing in _order)
        {
            if (thing.Shape is not { } shape || !thing.Shown || thing.Each.Length == 0 || !Rays.Ready(shape))
                continue;
            var at = Where(thing);
            // Land is made in place, so where it is says nothing about how far away it is.
            if (thing.Node is MultiMeshInstance3D && (at * thing.Each[0]).Origin.DistanceTo(eye) > Range)
                continue;
            if (thing.Stands.Count == 0)
                foreach (var each in thing.Each)
                    thing.Stands.Add(Rays.Stand(shape, at * each));
            foreach (var stands in thing.Stands)
                _all.Add(stands);
        }
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not { } camera)
            return;
        var eye = camera.GlobalPosition;
        if (_new.Count > 0)
        {
            using var turn = Pace.Take("rays: what is new", TakeMs);
            while (!turn.Over && _new.TryDequeue(out var node))
                Take(node);
        }
        while (Changed.TryDequeue(out ulong id))
            if (_things.TryGetValue(id, out var changed) && changed.Moves <= 3)
                Look(changed);
        // Everything is looked at again now and then.
        for (int i = Math.Min(_order.Count, Math.Max(20, _order.Count / 30)); i > 0; i--)
        {
            var thing = _order[_next = (_next + 1) % _order.Count];
            if (thing.Moves <= 3)
                Look(thing);
        }
        foreach (var carrier in _carriers.Values)
        {
            var at = carrier.Node.GlobalTransform;
            float away = at.Origin.DistanceTo(eye);
            // Far away a small step makes no difference.
            if (carrier.Things.Count == 0 || at.Basis.IsEqualApprox(carrier.At.Basis) && at.Origin.DistanceTo(carrier.At.Origin) < MathF.Max(0.002f, away * 0.0005f))
                continue;
            carrier.At = at;
            foreach (var thing in carrier.Things)
                Put(thing);
            _moved = true;
        }
        if (_rays.Waiting)
        {
            using var turn = Pace.Take("rays: shapes", SendMs);
            _changed |= turn.Granted && _rays.Send(turn);
        }
        ulong now = Time.GetTicksMsec();
        if (!_moved && !_changed)
            return;
        if (_changed && now - _built > 120)
        {
            Gather(eye);
            foreach (var (key, shape) in _shapes.Where(s => s.Value is { Users: 0, Left: var left } && now - left > 30000).ToList())
            {
                _shapes.Remove(key);
                _rays.Drop(shape!);
            }
            (_changed, _built) = (false, now);
            _rays.Build(_all);
        }
        else if (_moved)
        {
            _rays.Build(_all);
        }
        _moved = false;
    }
}
