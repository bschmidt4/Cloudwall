using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.People;

/// <summary>
/// A baked figure without its head, and where the plain head is joined to its neck. Everything here is as the skeleton has it: in meters, looking along +Z.
/// </summary>
public sealed class BaseBody
{
    private static readonly Dictionary<Figure, BaseBody> Known = [];
    private static PlainHead? _plain;

    public static PlainHead Plain => _plain ??= new PlainHead(GD.Load<Mesh>("res://assets/models/head.res"));

    /// <summary>Call this from the main thread. What comes back can be used anywhere.</summary>
    public static BaseBody Of(Figure figure) => Known.TryGetValue(figure, out var known) ? known : Known[figure] = new BaseBody(figure);

    public readonly Figure Figure;
    /// <summary>From the space of the mesh to that of the skeleton, which are nearly the same.</summary>
    public readonly Transform3D Up;

    /// <summary>From here to where it stands in the game, looking along -Z.</summary>
    public readonly Transform3D Stand;

    // The body below the neck
    public readonly Vector3[] Points;
    public readonly Vector2[] Uv;
    public readonly int[] Bones, Corners, Same;
    public readonly float[] Weights;
    public readonly BodyShape.Parts[] Parts;
    public readonly BodyShape.Joints Left, Right;
    public readonly Measures Measures;

    // The head
    /// <summary>How large the plain head is here, and where its origin lies.</summary>
    public readonly float Size = 0.325f;
    public readonly Vector3 Origin;
    /// <summary>The middle of the neck where head and body meet.</summary>
    public readonly Vector3 Neck;
    /// <summary>How much each point of the head belongs to the neck, and where it lies then.</summary>
    public readonly float[] Joined;
    public readonly Vector3[] Joint;
    public readonly int[] HeadBones;
    public readonly float[] HeadWeights;
    public readonly int HeadBind, NeckBind, BackBind, HipBind, LeftLegBind, RightLegBind, LeftShinBind, RightShinBind;

    /// <summary>How much lower the seam is in front than behind</summary>
    private const float Slope = 0.25f;

    private float Above(Vector3 p) => p.Y - (Neck.Y - Slope * (p.Z - Neck.Z));

    /// <summary>Which way the skin faces where head and body meet, or its own way further from there. Both get the same, so that no light shows where that is.</summary>
    /// <param name="rest">Where it is before anything was moved.</param>
    public Vector3 Even(Vector3 rest, Vector3 own)
    {
        float above = Above(rest), share = above > 0f ? HeadShape.Step(0.035f, 0.004f, above) : HeadShape.Step(-0.045f, -0.004f, above);
        if (share <= 0f || MathF.Abs(rest.X) > 0.14f)
            return own;
        var way = new Vector3(rest.X - Neck.X, 0f, rest.Z - Neck.Z).Normalized();
        return own.Lerp((way + Vector3.Up * (0.15f + 0.45f * MathF.Abs(way.X) + 0.25f * MathF.Max(0f, -way.Z))).Normalized(), share).Normalized();
    }

    private BaseBody(Figure figure)
    {
        Figure = figure;
        bool woman = figure == Figure.Woman;
        (Origin, Neck) = woman ? (new Vector3(0f, 1.6185f, 0.022f), new Vector3(0f, 1.513f, -0.022f)) : (new Vector3(0f, 1.615f, -0.006f), new Vector3(0f, 1.508f, -0.056f));

        var root = GD.Load<PackedScene>($"res://assets/models/{(woman ? "woman" : "man")}.scn").Instantiate<Node3D>();
        var bones = (Skeleton3D)root.FindChild("Skeleton3D", true, false);
        var skin = root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().First();
        // Without the turn and the size of the whole scene
        Transform3D up = Transform3D.Identity, toBones = Transform3D.Identity;
        for (Node3D at = skin; at != root; at = (Node3D)at.GetParent())
            up = at.Transform * up;
        for (Node3D at = bones; at != root; at = (Node3D)at.GetParent())
            toBones = at.Transform * toBones;
        (Up, Stand) = (up, root.Transform);
        string Name(int bind) => skin.Skin.GetBindName(bind) is var n && n != "" ? n : bones.GetBoneName(skin.Skin.GetBindBone(bind));
        string[] names = [.. Enumerable.Range(0, skin.Skin.GetBindCount()).Select(b => Name(b).ToString().Replace("mixamorig_", ""))];
        Vector3 Place(string bone) => toBones * bones.GetBoneGlobalRest(bones.FindBone("mixamorig_" + bone)).Origin;
        BodyShape.Joints On(string side) => new(Place(side + "Arm"), Place(side + "ForeArm"), Place(side + "Hand"), Place(side + "UpLeg"), Place(side + "Leg"), Place(side + "Foot"));
        (Left, Right) = (On("Left"), On("Right"));
        Measures = new(Left, Neck, woman);
        (HeadBind, NeckBind, BackBind) = (Array.IndexOf(names, "Head"), Array.IndexOf(names, "Neck"), Array.IndexOf(names, "Spine2"));
        (HipBind, LeftLegBind, RightLegBind) = (Array.IndexOf(names, "Hips"), Array.IndexOf(names, "LeftUpLeg"), Array.IndexOf(names, "RightUpLeg"));
        (LeftShinBind, RightShinBind) = (Array.IndexOf(names, "LeftLeg"), Array.IndexOf(names, "RightLeg"));

        var arrays = skin.Mesh.SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var uv = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
        var b = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var w = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        var corners = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        root.Free();
        int per = b.Length / points.Length;

        var all = new List<(Vector3 At, Vector2 Uv, int[] Bones, float[] Weights)>();
        for (int i = 0; i < points.Length; i++)
        {
            // The four bones that count most
            var top = Enumerable.Range(i * per, per).OrderByDescending(k => w[k]).Take(4).ToArray();
            float sum = Math.Max(1e-6f, top.Sum(k => w[k]));
            all.Add((up * points[i], uv[i], [.. top.Select(k => b[k])], [.. top.Select(k => w[k] / sum)]));
        }
        // How far it is from the middle of the neck to its skin where it will be cut
        const int turns = 64;
        var rim = new float[turns];
        for (int t = 0; t < turns; t++)
        {
            var way = new Vector3(MathF.Sin(t * MathF.Tau / turns), 0f, MathF.Cos(t * MathF.Tau / turns));
            way.Y = -Slope * way.Z;
            float best = 0.055f, nearest = float.MaxValue;
            for (int i = 0; i < corners.Length; i += 3)
                if (PlainHead.Hit(Neck, way, all[corners[i]].At, all[corners[i + 1]].At, all[corners[i + 2]].At) is { } far && far > 0.02f && far < nearest)
                    best = nearest = far;
            rim[t] = MathF.Min(best, 0.10f);
        }
        // Without the ends of what was cut off there
        for (int round = 0; round < 2; round++)
        {
            var was = rim.ToArray();
            for (int t = 0; t < turns; t++)
            {
                float[] near = [.. Enumerable.Range(-3, 7).Select(k => was[(t + k + turns) % turns]).Order()];
                rim[t] = (near[2] + near[3] + near[4]) / 3f;
            }
        }
        float Rim(Vector3 way)
        {
            float t = Mathf.PosMod(MathF.Atan2(way.X, way.Z) / MathF.Tau, 1f) * turns;
            return Mathf.Lerp(rim[(int)t % turns], rim[((int)t + 1) % turns], t - MathF.Floor(t));
        }

        // Everything above the neck goes, and also what hung down from there.
        var kept = new List<int>();
        var cuts = new Dictionary<(int, int), int>();
        int Cut(int i, int j)
        {
            if (cuts.TryGetValue(i < j ? (i, j) : (j, i), out int there))
                return there;
            float hi = Above(all[i].At), hj = Above(all[j].At), k = hi / (hi - hj);
            var near = k < 0.5f ? all[i] : all[j];
            all.Add((all[i].At.Lerp(all[j].At, k), all[i].Uv.Lerp(all[j].Uv, k), near.Bones, near.Weights));
            return cuts[i < j ? (i, j) : (j, i)] = all.Count - 1;
        }
        for (int i = 0; i < corners.Length; i += 3)
        {
            int[] t = corners[i..(i + 3)];
            if (t.Any(c => all[c].At.Y > 1.49f && (all[c].At.Z < Neck.Z - 0.095f || MathF.Abs(all[c].At.X) > 0.12f && all[c].At.Y > 1.52f)))
                continue;
            var left = new List<int>();
            for (int k = 0; k < 3; k++)
            {
                int c = t[k], next = t[(k + 1) % 3];
                bool inside = Above(all[c].At) <= 0f, then = Above(all[next].At) <= 0f;
                if (inside)
                    left.Add(c);
                if (inside != then)
                    left.Add(Cut(c, next));
            }
            for (int k = 2; k < left.Count; k++)
                kept.AddRange([left[0], left[k - 1], left[k]]);
        }
        // Only the points that are still used
        var number = new Dictionary<int, int>();
        foreach (int c in kept)
            number.TryAdd(c, number.Count);
        var used = number.OrderBy(n => n.Value).Select(n => all[n.Key]).ToArray();
        Points = [.. used.Select(u =>
        {
            // Right below the cut nothing stands out from the neck.
            var way = new Vector3(u.At.X - Neck.X, 0f, u.At.Z - Neck.Z);
            float above = Above(u.At), most = Rim(way) - above * 4f;
            return above < -0.015f || above > 0.001f || way.Length() <= most ? u.At : new Vector3(Neck.X, u.At.Y, Neck.Z) + way.Normalized() * most;
        })];
        Uv = [.. used.Select(u => u.Uv)];
        Bones = [.. used.SelectMany(u => u.Bones)];
        Weights = [.. used.SelectMany(u => u.Weights)];
        Corners = [.. kept.Select(c => number[c])];
        Same = PlainHead.Weld(Points);
        Parts = [.. used.Select(u =>
        {
            float Of(params string[] ends) => Enumerable.Range(0, 4).Where(k => ends.Any(e => names[u.Bones[k]].EndsWith(e))).Sum(k => u.Weights[k]);
            return new BodyShape.Parts(Of("LeftArm", "RightArm"), Of("ForeArm"), Of("Hand", "Middle4", "Fingers1", "Fingers2", "Thumb1", "Thumb2"), Of("UpLeg"), Of("LeftLeg", "RightLeg"), Of("Foot", "ToeBase", "Toe_End"));
        })];

        // The neck of the plain head narrows or widens towards that rim, and goes on a little inside of it.
        var plain = Plain;
        Joined = new float[plain.Points.Length];
        Joint = new Vector3[plain.Points.Length];
        HeadBones = new int[plain.Points.Length * 4];
        HeadWeights = new float[plain.Points.Length * 4];
        for (int i = 0; i < plain.Points.Length; i++)
        {
            var raw = plain.Points[i];
            var p = Origin + raw * Size;
            float above = Above(p), neck = HeadShape.OnNeck(raw), chin = HeadShape.Step(0.13f, 0.09f, raw.Z);
            float share = Joined[i] = HeadShape.Step(0.075f, 0.006f, above) * MathF.Max(chin, HeadShape.Step(0.004f, -0.004f, above)) * MathF.Max(neck, HeadShape.Step(0.01f, 0f, above));
            var way = new Vector3(p.X - Neck.X, 0f, p.Z - Origin.Z + 0.028f);
            way = way.LengthSquared() > 1e-8f ? way.Normalized() : Vector3.Back;
            float far = Rim(way) + (above >= 0f ? 0.0006f : -0.010f * MathF.Min(1f, -above / 0.012f));
            Joint[i] = new Vector3(Neck.X + way.X * far, p.Y, Neck.Z + way.Z * far);
            // It bends with the body there, and with the head everywhere else.
            var sum = new Dictionary<int, float> { [HeadBind] = 1f - share };
            if (share > 0f)
            {
                int near = 0;
                for (int k = 1; k < Points.Length; k++)
                    if (Points[k].DistanceSquaredTo(Joint[i]) < Points[near].DistanceSquaredTo(Joint[i]))
                        near = k;
                for (int k = 0; k < 4; k++)
                    sum[Bones[near * 4 + k]] = sum.GetValueOrDefault(Bones[near * 4 + k]) + Weights[near * 4 + k] * share;
            }
            var most = sum.OrderByDescending(s => s.Value).Take(4).ToArray();
            float whole = most.Sum(m => m.Value);
            for (int k = 0; k < most.Length; k++)
                (HeadBones[i * 4 + k], HeadWeights[i * 4 + k]) = (most[k].Key, most[k].Value / whole);
        }
    }

    /// <summary>Where a point of the plain head, moved or not, is on this body.</summary>
    public Vector3 Seat(Vector3 raw) => Origin + raw * Size;
}
