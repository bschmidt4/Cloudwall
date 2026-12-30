using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// How much room the body of someone takes up, so that arms stay out of it. It is a stack of rings from the hips to the top of the head, measured on
/// their own skin, and every ring goes along with the bone that it is on. Between two of them it is something in the middle.
/// </summary>
public sealed class Trunk
{
    private readonly record struct Ring(int Bone, Transform3D Rest, float Wide, float Deep);

    private readonly Ring[] _rings;
    private readonly (Vector3 At, Vector3 Side, Vector3 Ahead, float Wide, float Deep)[] _now;
    /// <summary>How thick arms are above and below the elbow.</summary>
    public readonly float Upper, Lower;
    /// <summary>Half of how thick and how wide they are at most, below the arms.</summary>
    public float Belly => _rings.Take(_rings.Length / 2 + 1).Max(r => r.Deep);
    public float Waist => _rings.Take(_rings.Length / 2 + 1).Max(r => r.Wide);

    private static readonly Dictionary<Mesh, Trunk> Known = [];

    /// <param name="mesh">Their body with nothing on, or it would not all be there.</param>
    /// <param name="head">What is on top of it, if that is not part of it.</param>
    public static Trunk? Of(Puppet body, Mesh mesh, Mesh? head)
    {
        if (body.Skins.Count == 0 || mesh.GetSurfaceCount() == 0)
            return null;
        if (!Known.TryGetValue(mesh, out var made))
        {
            // Everyone who made a character has a mesh of their own, and most of them leave again.
            if (Known.Count > 200)
                Known.Clear();
            Known[mesh] = made = new Trunk(body, head == null ? [mesh] : [mesh, head]);
        }
        // What moves belongs to one of them only.
        return new Trunk(made);
    }

    private Trunk(Trunk like) => (_rings, _now, Upper, Lower) = (like._rings, new (Vector3, Vector3, Vector3, float, float)[like._rings.Length], like.Upper, like.Lower);

    private Trunk(Puppet body, Mesh[] meshes)
    {
        var skin = body.Skins[0];
        Transform3D up = Transform3D.Identity;
        for (Node3D at = skin; at != body; at = (Node3D)at.GetParent())
            up = at.Transform * up;
        string[] names = [.. Enumerable.Range(0, skin.Skin.GetBindCount()).Select(b => skin.Skin.GetBindName(b) is var n && n != "" ? n.ToString() : body.Bones.GetBoneName(skin.Skin.GetBindBone(b)))];
        string[] trunk = ["Hips", "Spine", "Spine1", "Spine2", "Neck", "Head"];
        string[] shoulders3 = ["mixamorig_RightShoulder", "mixamorig_LeftShoulder"];
        List<Vector3> corners = [];
        List<float> shares = [];
        List<int> faces = [];
        var arms = (Upper: new List<float>(), Lower: new List<float>());
        foreach (var mesh in meshes)
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
            {
                var arrays = mesh.SurfaceGetArrays(surface);
                if (arrays[(int)Mesh.ArrayType.Bones].VariantType == Variant.Type.Nil)
                    continue;
                var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var binds = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                int per = binds.Length / Math.Max(1, points.Length), first = corners.Count;
                faces.AddRange((arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? Enumerable.Range(0, points.Length) : arrays[(int)Mesh.ArrayType.Index].AsInt32Array()).Select(f => f + first));
                for (int i = 0; i < points.Length; i++)
                {
                    int most = i * per;
                    float inTrunk = 0f;
                    for (int k = i * per; k < (i + 1) * per; k++)
                    {
                        if (weights[k] > weights[most])
                            most = k;
                        if (weights[k] > 0f && (trunk.Any(t => names[binds[k]] == "mixamorig_" + t) || shoulders3.Contains(names[binds[k]])))
                            inTrunk += weights[k];
                    }
                    var p = up * points[i];
                    corners.Add(p);
                    shares.Add(inTrunk);
                    foreach (var (bone, next, all) in new[] { ("Arm", "ForeArm", arms.Upper), ("ForeArm", "Hand", arms.Lower) })
                        if (names[binds[most]] == "mixamorig_Right" + bone)
                        {
                            Vector3 from = body.RestOf(body.Bone("mixamorig_Right" + bone)).Origin, to = body.RestOf(body.Bone("mixamorig_Right" + next)).Origin, way = (to - from).Normalized();
                            if ((p - from).Dot(way) is var along && along > 0.25f * from.DistanceTo(to) && along < 0.95f * from.DistanceTo(to))
                                all.Add((p - from - way * along).Length());
                        }
                }
            }
        static float Middle(List<float> all, float usual) => all.Count < 4 ? usual : all.Order().ElementAt(all.Count / 2);
        // Without wide sleeves
        (Upper, Lower) = (Mathf.Min(0.07f, Middle(arms.Upper, 0.05f)), Mathf.Min(0.06f, Middle(arms.Lower, 0.042f)));

        (int Bone, Vector3 At)[] bones = [.. trunk.Select(t => body.Bone("mixamorig_" + t)).Where(b => b >= 0).Select(b => (b, body.RestOf(b).Origin))];
        float low = bones[0].At.Y - 0.1f, high = 0f;
        for (int i = 0; i < corners.Count; i++)
            high = shares[i] > 0.6f ? Mathf.Max(high, corners[i].Y) : high;
        // Where the skin of the body goes through some height, whether it has a corner there or not
        List<Vector3> Through(float y)
        {
            var all = new List<Vector3>();
            for (int i = 0; i < faces.Count; i++)
            {
                int a = faces[i], b = faces[i % 3 == 2 ? i - 2 : i + 1];
                if (corners[a].Y < y == corners[b].Y < y)
                    continue;
                float t = (y - corners[a].Y) / (corners[b].Y - corners[a].Y);
                if (Mathf.Lerp(shares[a], shares[b], t) > 0.6f)
                    all.Add(corners[a].Lerp(corners[b], t));
            }
            return all;
        }
        var rings = new List<Ring>();
        const int count = 14;
        for (int i = 0; i < count; i++)
        {
            float y = Mathf.Lerp(low, high - 0.02f, i / (count - 1f));
            var near = Through(y);
            if (near.Count < 6)
                continue;
            // Without what only a few points of it are, such as a belt or a nose
            static float At(IEnumerable<float> all, float share) => all.Order().ToArray() is var a ? a[(int)(share * (a.Length - 1))] : 0f;
            float left = At(near.Select(p => p.X), 0.04f), right = At(near.Select(p => p.X), 0.96f), front = At(near.Select(p => p.Z), 0.06f), back = At(near.Select(p => p.Z), 0.94f);
            int bone = bones.LastOrDefault(b => b.At.Y <= y + 0.03f, bones[0]).Bone;
            var rest = body.RestOf(bone).Orthonormalized();
            // Without the brim of a hat
            bool isHead = bone == bones[^1].Bone && y > bones[^1].At.Y + 0.06f;
            // Below the arms only: the shoulders are where they begin.
            float shoulders = Mathf.Abs(body.RestOf(body.Bone("mixamorig_RightArm")).Origin.X) - 0.02f;
            rings.Add(new Ring(bone, rest.AffineInverse() * new Transform3D(Basis.Identity, new Vector3((left + right) / 2f, y, (front + back) / 2f)), Mathf.Min((right - left) / 2f, isHead ? 0.11f : shoulders), Mathf.Min((back - front) / 2f, isHead ? 0.13f : 0.22f)));
        }
        _rings = [.. rings];
        _now = new (Vector3, Vector3, Vector3, float, float)[_rings.Length];
    }

    public bool Empty => _rings.Length < 3;

    /// <summary>Has to be told whenever the back moved.</summary>
    public void Follow(Puppet body)
    {
        int bone = -1;
        var pose = Transform3D.Identity;
        for (int i = 0; i < _rings.Length; i++)
        {
            if (_rings[i].Bone != bone)
                pose = body.PoseOf(bone = _rings[i].Bone).Orthonormalized();
            var stands = pose * _rings[i].Rest;
            _now[i] = (stands.Origin, stands.Basis.X, stands.Basis.Z, _rings[i].Wide, _rings[i].Deep);
        }
    }

    /// <summary>How far something has to move to be out of the body, and where to. Nothing if it is outside already.</summary>
    /// <param name="thick">Half of how thick it is.</param>
    public Vector3 Out(Vector3 p, float thick)
    {
        // Between which rings it is
        int best = 0;
        float nearest = float.MaxValue, share = 0f;
        for (int i = 0; i < _now.Length - 1; i++)
        {
            Vector3 a = _now[i].At, way = _now[i + 1].At - a;
            float t = Mathf.Clamp((p - a).Dot(way) / way.LengthSquared(), 0f, 1f), far = (a + way * t).DistanceSquaredTo(p);
            if (far < nearest)
                (nearest, best, share) = (far, i, t);
        }
        var (from, to) = (_now[best], _now[best + 1]);
        Vector3 middle = from.At.Lerp(to.At, share), side = from.Side.Lerp(to.Side, share).Normalized(), ahead = from.Ahead.Lerp(to.Ahead, share).Normalized(), off = p - middle;
        float wide = Mathf.Lerp(from.Wide, to.Wide, share) + thick, deep = Mathf.Lerp(from.Deep, to.Deep, share) + thick;
        // Above the head and below the hips it is round.
        var along = off - side * off.Dot(side) - ahead * off.Dot(ahead);
        float x = off.Dot(side) / wide, z = off.Dot(ahead) / deep, y = along.Length() / Mathf.Max(0.04f, thick + 0.03f), inside = Mathf.Sqrt(x * x + z * z + (best == 0 && share <= 0f || best == _now.Length - 2 && share >= 1f ? y * y : 0f));
        if (inside >= 1f)
            return Vector3.Zero;
        if (inside < 0.05f)
            return -ahead * deep;
        return (side * (x * wide) + ahead * (z * deep)) * (1f / inside - 1f);
    }

    public float Depth(Vector3 p, float thick) => Out(p, thick).Length();
}
