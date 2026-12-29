using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>
/// Gives people hands that close. Their models come with one stiff piece from the wrist to the fingertips, though the fingers are there to be seen. This adds
/// bones for the knuckles, the middle of the fingers and the thumb, hands the skin over to them, and marks where a handle lies in the palm.
/// Run for models that are baked already with: -- --fingers
/// </summary>
public static class Fingers
{
    public static readonly string[] People = ["man", "woman", "bandit", "guard", "chief", "trader", "archer"];

    /// <summary>How far down the hand the fingers begin and bend, as a share of its length.</summary>
    private static (float Knuckles, float Middle) Joints(string model) => model switch
    {
        "man" => (0.455f, 0.695f), "woman" => (0.48f, 0.73f), "bandit" => (0.5f, 0.715f), "guard" => (0.48f, 0.74f), "chief" => (0.53f, 0.75f), "trader" => (0.55f, 0.74f), "archer" => (0.47f, 0.78f), _ => (0.49f, 0.73f),
    };

    /// <summary>All the baked models of people once more, with fingers.</summary>
    public static void All()
    {
        foreach (string model in People)
        {
            string path = $"res://assets/models/{model}.scn";
            var root = GD.Load<PackedScene>(path).Instantiate<Node3D>();
            if (!Grow(root, model))
            {
                GD.Print($"[fingers] {model} has them already");
                root.Free();
                continue;
            }
            var packed = new PackedScene();
            packed.Pack(root);
            var said = ResourceSaver.Save(packed, path, ResourceSaver.SaverFlags.Compress);
            GD.Print($"[fingers] {model}: {said}");
            root.Free();
        }
    }

    /// <returns>Whether there was anything to do.</returns>
    public static bool Grow(Node3D root, string model)
    {
        var bones = (Skeleton3D)root.FindChild("Skeleton3D", true, false);
        var on = root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().First();
        if (bones.FindBone("mixamorig_RightHandGrip") >= 0 || bones.FindBone("mixamorig_RightHand") < 0)
            return false;
        Transform3D UpTo(Node3D node)
        {
            var all = Transform3D.Identity;
            for (Node3D? at = node; at != null; at = at == root ? null : at.GetParent() as Node3D)
                all = at.Transform * all;
            return all;
        }
        Transform3D up = UpTo(bones), upSkin = UpTo(on);
        var mesh = (ArrayMesh)on.Mesh;
        var skin = (Godot.Skin)on.Skin.Duplicate();
        var arrays = mesh.SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var binds = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        var corners = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        int per = binds.Length / points.Length;
        Vector3[] at = [.. points.Select(p => upSkin * p)];

        foreach (string side in new[] { "Right", "Left" })
        {
            int hand = bones.FindBone($"mixamorig_{side}Hand"), bind = Enumerable.Range(0, skin.GetBindCount()).First(b => skin.GetBindBone(b) == hand || skin.GetBindName(b) == $"mixamorig_{side}Hand");
            Vector3 wrist = up * bones.GetBoneGlobalRest(hand).Origin;
            float Held(int i)
            {
                float sum = 0f;
                for (int k = 0; k < per; k++)
                    if (binds[i * per + k] == bind)
                        sum += weights[i * per + k];
                return sum;
            }
            float[] held = [.. Enumerable.Range(0, points.Length).Select(Held)];
            int[] mine = [.. Enumerable.Range(0, points.Length).Where(i => held[i] > 0.5f)];
            // Along the fingers, to the thumb, and out of the palm
            Vector3 far = (mine.Aggregate(Vector3.Zero, (s, i) => s + at[i]) / mine.Length - wrist).Normalized(), thumb = Widest(mine.Select(i => at[i] - wrist), far);
            if (thumb.Z > 0f)
                thumb = -thumb;
            var palm = far.Cross(thumb).Normalized();
            if (palm.X * (side == "Right" ? 1f : -1f) > 0f)
                palm = -palm;
            Vector3 Of(int i) => new((at[i] - wrist).Dot(far), (at[i] - wrist).Dot(thumb), (at[i] - wrist).Dot(palm));
            float length = mine.Max(i => Of(i).X);
            var (knuckles, middle) = Joints(model);
            (knuckles, middle) = (knuckles * length, middle * length);

            var thumbs = Thumb(mine, Of, points, corners, length);
            Vector3 Mean(IEnumerable<int> which)
            {
                var all = which.ToArray();
                return all.Aggregate(Vector3.Zero, (s, i) => s + Of(i)) / Math.Max(1, all.Length);
            }
            float begins = thumbs.Min(i => Of(i).X), ends = thumbs.Max(i => Of(i).X);
            // What belongs to it, but hangs together with the hand
            float within = thumbs.Min(i => Of(i).Y) - 0.003f, upTo = begins - 0.06f * length / 0.22f;
            int[] down = [.. thumbs.Concat(mine.Where(i => Of(i).X <= begins && Of(i).X > upTo && Of(i).Y > within)).Distinct().OrderBy(i => Of(i).X)];
            int third = Math.Max(1, down.Length / 3);
            // The part of it above where it comes loose is thumb as well, and not finger.
            thumbs.UnionWith(down.Where(i => Of(i).X > knuckles - 0.03f && Of(i).Y > within + 0.008f));
            Vector3 tip = Mean(down[^third..]), root2 = Mean(down[..third]), along = (tip - root2).Normalized();
            // It turns in the ball of the thumb, a good deal before it leaves the hand.
            Vector3 ball = root2 - along * 0.03f * (length / 0.22f), bend = root2.Lerp(tip, 0.35f);
            ball.Y *= 0.85f;

            Vector3 Real(Vector3 v) => far * v.X + thumb * v.Y + palm * v.Z;
            Vector3[] fingers = [.. mine.Where(i => !thumbs.Contains(i)).Select(Of)];
            Vector3 Middle(float x) => fingers.Where(f => MathF.Abs(f.X - x) < 0.03f).DefaultIfEmpty(new Vector3(x, 0f, 0f)).Aggregate(Vector3.Zero, (s, f) => s + f) is var s ? s / Math.Max(1, fingers.Count(f => MathF.Abs(f.X - x) < 0.03f)) : default;
            // What the palm is like where the handle lies: the skin there that looks out of it
            float skinAt = fingers.Where(f => MathF.Abs(f.X - knuckles) < 0.035f && MathF.Abs(f.Y) < 0.045f).Select(f => f.Z).DefaultIfEmpty(0.02f).Max();
            Vector3 first = new(knuckles, 0f, Middle(knuckles).Z), second = new(middle, 0f, Middle(middle).Z);

            int Add(string name, int parent, Vector3 origin, Vector3 x, Vector3 y, Vector3 z)
            {
                int bone = bones.AddBone($"mixamorig_{side}Hand{name}");
                bones.SetBoneParent(bone, parent);
                var turn = new Basis(up.Basis.GetRotationQuaternion().Inverse()) * new Basis(x, y, z).Orthonormalized();
                var global = new Transform3D(turn, up.AffineInverse() * (wrist + Real(origin)));
                bones.SetBoneRest(bone, bones.GetBoneGlobalRest(parent).AffineInverse() * global);
                bones.ResetBonePose(bone);
                return bone;
            }
            // Turned around their X, all of them close.
            var across = far.Cross(palm);
            int knuckle = Add("Fingers1", hand, first, across, far, palm), finger = Add("Fingers2", knuckle, second, across, far, palm);
            Vector3 points2 = Real(along).Normalized(), closes = (palm * 0.75f - thumb * 0.65f).Normalized(), hinge = points2.Cross(closes).Normalized();
            int thumb1 = Add("Thumb1", hand, ball, hinge, points2, hinge.Cross(points2)), thumb2 = Add("Thumb2", thumb1, bend, hinge, points2, hinge.Cross(points2));
            // The same way as what is in the hand: its X is the flat of a blade, and it points along -Z past the thumb.
            var flat = side == "Right" ? -palm : palm;
            Add("Grip", hand, new Vector3(knuckles - 0.012f, 0f, skinAt + 0.006f), flat, (-thumb).Cross(flat), -thumb);

            var inHand = bones.GetBoneGlobalRest(hand) * skin.GetBindPose(bind);
            int Bound(int bone)
            {
                // The same way as the others are bound
                skin.AddBind(bone, bones.GetBoneGlobalRest(bone).AffineInverse() * inHand);
                return skin.GetBindCount() - 1;
            }
            int[] bound = [Bound(knuckle), Bound(finger), Bound(thumb1), Bound(thumb2)];
            float thumbLong = (tip - ball).Length(), turnsAt = (bend - ball).Length();
            for (int i = 0; i < points.Length; i++)
            {
                if (held[i] <= 0f)
                    continue;
                var p = Of(i);
                float[] shares = new float[4];
                bool isThumb = thumbs.Contains(i);
                float s = (p - ball).Dot(along), off = (p - ball - along * s).Length();
                float t = isThumb ? 1f : Step(0f, 0.04f, s) * Step(0.034f, 0.012f, off) * Step(knuckles + 0.005f, knuckles - 0.02f, p.X) * 0.8f;
                if (t > 0f)
                {
                    float t2 = isThumb ? Step(turnsAt - 0.012f, turnsAt + 0.012f, s) : 0f;
                    (shares[2], shares[3]) = (t * (1f - t2), t * t2);
                }
                // The little finger begins further up.
                float less = MathF.Max(0f, -p.Y - 0.02f) * 0.35f, f1 = isThumb ? 0f : Step(knuckles - less - 0.016f, knuckles - less + 0.016f, p.X), f2 = isThumb ? 0f : Step(middle - less - 0.012f, middle - less + 0.012f, p.X);
                (shares[0], shares[1]) = ((1f - t) * (f1 - f2), (1f - t) * f2);
                Share(i, shares);
            }

            void Share(int i, float[] shares)
            {
                var all = new Dictionary<int, float>();
                for (int k = 0; k < per; k++)
                    if (weights[i * per + k] > 0f)
                        all[binds[i * per + k]] = all.GetValueOrDefault(binds[i * per + k]) + weights[i * per + k];
                for (int k = 0; k < 4; k++)
                    if (shares[k] > 0.001f)
                        all[bound[k]] = held[i] * shares[k];
                all[bind] = held[i] * MathF.Max(0f, 1f - shares.Sum());
                var top = all.Where(a => a.Value > 0f).OrderByDescending(a => a.Value).Take(4).ToArray();
                float sum = top.Sum(a => a.Value);
                for (int k = 0; k < per; k++)
                    (binds[i * per + k], weights[i * per + k]) = k < top.Length ? (top[k].Key, top[k].Value / sum) : (0, 0f);
            }
            GD.Print($"[fingers] {model} {side}: long {length:0.000}, thumb {thumbs.Count} points from {begins:0.000} to {ends:0.000}, handle {skinAt:0.000} out of the palm");
        }

        arrays[(int)Mesh.ArrayType.Bones] = binds;
        arrays[(int)Mesh.ArrayType.Weights] = weights;
        var look = mesh.SurfaceGetMaterial(0);
        var flags = (Mesh.ArrayFormat)((long)mesh.SurfaceGetFormat(0) & (long)Mesh.ArrayFormat.FlagUse8BoneWeights);
        var made = new ArrayMesh();
        made.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: flags);
        made.SurfaceSetMaterial(0, look);
        (on.Mesh, on.Skin) = (made, skin);
        return true;
    }

    /// <summary>The way across in which a hand is widest.</summary>
    private static Vector3 Widest(IEnumerable<Vector3> points, Vector3 along)
    {
        Vector3[] flat = [.. points.Select(p => p - along * p.Dot(along))];
        var middle = flat.Aggregate(Vector3.Zero, (s, p) => s + p) / flat.Length;
        Vector3 a = along.Cross(MathF.Abs(along.X) < 0.7f ? Vector3.Right : Vector3.Up).Normalized(), b = along.Cross(a), best = a;
        float most = 0f;
        for (int i = 0; i < 180; i++)
        {
            var way = a * MathF.Cos(i * MathF.PI / 180f) + b * MathF.Sin(i * MathF.PI / 180f);
            float sum = flat.Sum(p => MathF.Pow((p - middle).Dot(way), 2f));
            if (sum > most)
                (most, best) = (sum, way);
        }
        return best;
    }

    /// <summary>The thumb is the piece at the side that comes loose first, when the hand is cut off further and further down.</summary>
    private static HashSet<int> Thumb(int[] mine, Func<int, Vector3> of, Vector3[] points, int[] corners, float length)
    {
        // Points that are at the same place belong together, though the picture is cut there.
        var place = new Dictionary<Vector3I, int>();
        int[] same = new int[points.Length];
        float fine = 4000f / MathF.Max(0.01f, 1f);
        for (int i = 0; i < points.Length; i++)
        {
            var key = (Vector3I)(points[i] * fine).Round();
            if (!place.TryGetValue(key, out same[i]))
                place[key] = same[i] = i;
        }
        var inside = mine.ToHashSet();
        for (float cut = 0.34f * length; cut < 0.62f * length; cut += 0.004f)
        {
            var next = new Dictionary<int, int>();
            int Top(int i)
            {
                while (next.GetValueOrDefault(i, i) is var up && up != i)
                    i = up;
                return i;
            }
            foreach (int[] t in corners.Chunk(3))
                for (int k = 0; k < 3; k++)
                {
                    int a = t[k], b = t[(k + 1) % 3];
                    if (inside.Contains(a) && inside.Contains(b) && of(a).X > cut && of(b).X > cut && Top(same[a]) is var x && Top(same[b]) is var y && x != y)
                        next[x] = y;
                }
            var pieces = mine.Where(i => of(i).X > cut).GroupBy(i => Top(same[i])).Where(g => g.Count() >= 3).ToArray();
            if (pieces.Length < 2)
                continue;
            var side = pieces.MaxBy(g => g.Average(i => of(i).Y))!;
            if (side.Max(i => of(i).X) < 0.86f * length)
                return [.. side];
        }
        throw new InvalidOperationException("This hand has no thumb.");
    }

    private static float Step(float from, float to, float at)
    {
        float t = Math.Clamp((at - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
