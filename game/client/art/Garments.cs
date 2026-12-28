using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Clothes cut out of the body that wears them: a layer of its own skin, a little thicker, with another picture on it. So they fit everyone and bend along.
/// </summary>
public static class Garments
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, ArrayMesh?[]> Known = [];

    /// <summary>One corner of a triangle, with the bones that move it.</summary>
    private readonly record struct Corner(Vector3 At, Vector3 Normal, int[] Bones, float[] Weights)
    {
        public Corner To(in Corner other, float k) => new(At.Lerp(other.At, k), Normal.Lerp(other.Normal, k).Normalized(), k < 0.5f ? Bones : other.Bones, k < 0.5f ? Weights : other.Weights);
    }

    /// <param name="cloak">Covers the shoulders and hangs down the back, instead of ending at the hips.</param>
    public static ArrayMesh Cut(Puppet on, bool cloak)
    {
        var skin = on.Skins[0];
        // Each body is only cut once, and forgotten along with its clothes.
        var cuts = Known.GetValue(skin.Mesh, _ => new ArrayMesh?[2]);
        if (cuts[cloak ? 1 : 0] is { } done)
            return done;
        // From the space of the mesh to that of the model at rest
        Transform3D up = Transform3D.Identity;
        for (Node3D at = skin; at != on; at = (Node3D)at.GetParent())
            up = at.Transform * up;
        Vector3 Joint(string name) => on.RestOf(on.Bone("mixamorig_" + name)).Origin;
        float hips = Joint("Hips").Y, neck = Joint("Neck").Y, arm = Mathf.Abs(Joint("RightArm").X), chest = Joint("Spine2").Y;
        float low = cloak ? hips + 0.02f : hips - 0.1f, high = neck + (cloak ? 0.045f : 0.02f), wide = arm + (cloak ? 0.13f : 0.02f), thick = cloak ? 0.045f : 0.022f;

        var arrays = ((ArrayMesh)skin.Mesh).SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        int per = bones.Length / points.Length;
        // Corners of the skin are split where its picture is, and would come apart there, so they share the way that they point.
        var smooth = new Dictionary<Vector3I, Vector3>();
        Vector3I Key(int i) => (Vector3I)(points[i] * 2000f).Round();
        for (int i = 0; i < points.Length; i++)
            smooth[Key(i)] = smooth.GetValueOrDefault(Key(i)) + normals[i];
        Corner Of(int i) => new(up * points[i], (up.Basis * smooth[Key(i)]).Normalized(), bones[(i * per)..((i + 1) * per)], weights[(i * per)..((i + 1) * per)]);
        var hands = new HashSet<int>(Enumerable.Range(0, skin.Skin.GetBindCount()).Where(b => Name(b) is var n && (n.Contains("Hand") || n.Contains("ForeArm"))));
        string Name(int bind) => skin.Skin.GetBindName(bind) is var n && n != "" ? n : on.Bones.GetBoneName(skin.Skin.GetBindBone(bind));

        var tool = new SurfaceTool();
        tool.SetSkinWeightCount(per == 8 ? SurfaceTool.SkinWeightCount.Skin8Weights : SurfaceTool.SkinWeightCount.Skin4Weights);
        tool.Begin(Mesh.PrimitiveType.Triangles);
        var down = up.AffineInverse();
        void Add(Vector3 at, Vector3 normal, Vector2 uv, int[] b, float[] w)
        {
            tool.SetNormal((down.Basis * normal).Normalized());
            tool.SetUV(uv);
            tool.SetBones(b);
            tool.SetWeights(w);
            tool.AddVertex(down * at);
        }
        foreach (int[] t in arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Chunk(3))
        {
            // Hands hang beside the hips, but wear no vest.
            if (t.Any(i => hands.Contains(bones[i * per + Array.IndexOf(weights, weights[(i * per)..((i + 1) * per)].Max(), i * per) - i * per])))
                continue;
            List<Corner> piece = [Of(t[0]), Of(t[1]), Of(t[2])];
            piece = Clip(piece, c => c.At.Y - low);
            piece = Clip(piece, c => high - c.At.Y);
            piece = Clip(piece, c => wide - c.At.X);
            piece = Clip(piece, c => wide + c.At.X);
            for (int i = 2; i < piece.Count; i++)
            {
                float around = Mathf.Atan2(piece[0].At.X, piece[0].At.Z);
                foreach (var c in new[] { piece[0], piece[i - 1], piece[i] })
                {
                    // Wound around the body, without tearing where it comes full circle
                    float turn = Mathf.Atan2(c.At.X, c.At.Z);
                    turn += turn - around > Mathf.Pi ? -Mathf.Tau : turn - around < -Mathf.Pi ? Mathf.Tau : 0f;
                    float flare = cloak ? 0.05f * Mathf.Clamp((chest - c.At.Y) / (chest - low), 0f, 1f) : 0.012f * Mathf.Clamp((hips + 0.08f - c.At.Y) / 0.15f, 0f, 1f);
                    Add(c.At + c.Normal * (thick + flare), c.Normal, new Vector2(turn / Mathf.Tau * 4f, -c.At.Y * 3f), c.Bones, c.Weights);
                }
            }
        }
        if (cloak)
            Back();
        done = tool.Commit();
        cuts[cloak ? 1 : 0] = done;
        return done;

        // A sheet from the shoulders to the calves
        void Back()
        {
            const int across = 6, rows = 7;
            int Bind(string bone) => Enumerable.Range(0, skin.Skin.GetBindCount()).First(b => Name(b) == "mixamorig_" + bone);
            int spine = Bind("Spine2"), middle = Bind("Spine"), hip = Bind("Hips");
            (Vector3, Vector2, int[], float[]) Knot(int x, int y)
            {
                float u = x / (float)across * 2f - 1f, v = y / (float)rows;
                float half = Mathf.Lerp(arm + 0.05f, arm + 0.17f, v), tall = Mathf.Lerp(neck + 0.01f, 0.38f, v);
                // Folds that get deeper further down
                float fold = Mathf.Sin(u * 9f) * 0.03f * v, back = Mathf.Lerp(0.13f, 0.34f, v) - u * u * Mathf.Lerp(0.1f, 0.2f, v);
                var b = new int[per];
                var w = new float[per];
                (b[0], b[1]) = v < 0.4f ? (spine, middle) : (middle, hip);
                (w[0], w[1]) = v < 0.4f ? (1f - v * 1.6f, v * 1.6f) : (Mathf.Max(0f, 0.6f - (v - 0.4f)), Mathf.Min(1f, 0.4f + v - 0.4f));
                return (new Vector3(u * half, tall, back + fold), new Vector2(u * 1.1f, v * 3f), b, w);
            }
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < across; x++)
                {
                    var (a, b, c, d) = (Knot(x, y), Knot(x + 1, y), Knot(x, y + 1), Knot(x + 1, y + 1));
                    var normal = (b.Item1 - a.Item1).Cross(c.Item1 - a.Item1).Normalized();
                    normal = normal.Z < 0f ? -normal : normal;
                    foreach (var k in new[] { a, c, b, b, c, d })
                        Add(k.Item1, normal, k.Item2, k.Item3, k.Item4);
                }
        }
    }

    /// <summary>What is left of a flat shape on the side of a plane where this isn't negative.</summary>
    private static List<Corner> Clip(List<Corner> shape, Func<Corner, float> inside)
    {
        var left = new List<Corner>();
        for (int i = 0; i < shape.Count; i++)
        {
            Corner a = shape[i], b = shape[(i + 1) % shape.Count];
            float da = inside(a), db = inside(b);
            if (da >= 0f)
                left.Add(a);
            if (da >= 0f != db >= 0f)
                left.Add(a.To(b, da / (da - db)));
        }
        return left;
    }
}
