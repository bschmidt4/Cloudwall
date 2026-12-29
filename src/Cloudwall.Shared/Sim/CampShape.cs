using System.Numerics;

namespace Cloudwall.Shared.Sim;

/// <summary>What stands in the camps of hostile people, and what traders put up where they are. The position is the middle of its foot.</summary>
public enum CampThing : byte
{
    Tent, Stakes, Banner,
    /// <summary>A folding table on which a trader lays what they sell. Its front, where others stand, is +Z.</summary>
    Stand,
    /// <summary>The same for one who has no animal and sits behind it.</summary>
    Rug,
    /// <summary>What such a trader carries on their back.</summary>
    Pack,
    /// <summary>A small tent for one, open toward +Z. Only its back is solid, so whoever sleeps in it can be reached.</summary>
    Shelter,
}

public static class CampShape
{
    public const int Things = 7;

    /// <summary>Across, up and along.</summary>
    public static Vector3 SizeOf(byte thing) => (CampThing)thing switch
    {
        CampThing.Tent => new Vector3(2.8f, 2f, 3.4f), CampThing.Stakes => new Vector3(3f, 1.5f, 0.5f), CampThing.Banner => new Vector3(0.2f, 4.2f, 0.2f),
        CampThing.Stand => new Vector3(1.9f, 0.86f, 0.75f), CampThing.Rug => new Vector3(1.9f, 0.03f, 1.2f), CampThing.Pack => new Vector3(0.42f, 0.6f, 0.34f), _ => new Vector3(2.1f, 1.1f, 0.7f),
    };

    /// <summary>Whether it is made of cloth that has the colors of a trader.</summary>
    public static bool IsDyed(byte thing) => (CampThing)thing is CampThing.Stand or CampThing.Rug or CampThing.Pack or CampThing.Shelter;

    /// <summary>How far a point is from the outside of a box that stands somewhere.</summary>
    public static float DistanceTo(Vector3 size, in ObjectPose pose, Vector3 point)
    {
        Vector3 local = Vector3.Transform(point - pose.Position, Quaternion.Conjugate(pose.Rotation)), half = size / 2f;
        return new Vector3(MathF.Max(0f, MathF.Abs(local.X) - half.X), MathF.Max(0f, MathF.Abs(local.Y - half.Y) - half.Y), MathF.Max(0f, MathF.Abs(local.Z) - half.Z)).Length();
    }
}

/// <summary>Where everything in a camp stands, measured from its middle.</summary>
public static class CampPlan
{
    /// <summary>How far from the middle the stakes stand.</summary>
    public static float RadiusOf(int size) => 8f + size * 2f;
    /// <summary>Within this distance the ground must be level and free.</summary>
    public static float RoomOf(int size) => RadiusOf(size) + 1.5f;

    /// <summary>A fire and a chest, for some who won't stay long.</summary>
    public static List<(ObjectForm Form, Vector2 At, float Yaw)> Halt(float turn) =>
        [(ObjectForm.Campfire, Vector2.Zero, turn), (ObjectForm.Cache, new Vector2(MathF.Sin(turn), MathF.Cos(turn)) * -2.2f, turn), (ObjectForm.CampOf(CampThing.Banner), new Vector2(MathF.Sin(turn), MathF.Cos(turn)) * -3.4f, turn)];

    /// <summary>Always the same for the same camp.</summary>
    /// <param name="turn">Which way it opens.</param>
    public static List<(ObjectForm Form, Vector2 At, float Yaw)> Of(int size, float turn)
    {
        var all = new List<(ObjectForm, Vector2, float)>();
        // An angle of 0 is where it opens. Yaw is that of someone who looks at the middle from there.
        (Vector2 At, float Yaw) On(float angle, float away)
        {
            (float sin, float cos) = MathF.SinCos(angle + turn);
            return (new Vector2(sin, cos) * away, angle + turn);
        }
        var (chest, facing) = On(MathF.PI, 2.6f + size);
        all.Add((ObjectForm.Campfire, Vector2.Zero, turn));
        all.Add((ObjectForm.Cache, chest, facing + MathF.PI));
        int tents = 2 + size;
        for (int i = 0; i < tents; i++)
        {
            var (at, yaw) = On(MathF.PI + (i - (tents - 1) / 2f) * (tents < 4 ? 1.35f : 1.15f) + (tents % 2 == 1 && i == tents / 2 ? 0.001f : 0f), 5.4f + size * 1.6f);
            all.Add((ObjectForm.CampOf(CampThing.Tent), at, yaw));
        }
        float radius = RadiusOf(size);
        int around = (int)(MathF.Tau * radius / 3.6f);
        for (int i = 0; i < around; i++)
        {
            float angle = (i + 0.5f) * MathF.Tau / around;
            // Two ways in, a wide one in front and a narrow one at the side
            if (MathF.Abs(MathF.IEEERemainder(angle, MathF.Tau)) < 0.55f || i == around / 3)
                continue;
            var (at, yaw) = On(angle, radius);
            all.Add((ObjectForm.CampOf(CampThing.Stakes), at, yaw));
        }
        foreach (float side in new[] { -0.62f, 0.62f })
            all.Add((ObjectForm.CampOf(CampThing.Banner), On(side, radius + 1f).At, turn + side));
        return all;
    }
}
