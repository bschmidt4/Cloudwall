using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Shared.World;

/// <summary>Where sky pirates have their hideout, on some of the islands far out. It belongs to the shape, because everyone runs into its tents.</summary>
public sealed partial class IslandShape
{
    /// <summary>One in this many islands far out has a seed for a hideout. See <see cref="WantsHideout"/>.</summary>
    public const uint HideoutsEach = 4;
    /// <summary>How large their camp is, see <see cref="CampPlan"/>, and how much higher or lower the ground in it may be than in its middle.</summary>
    public const int HideoutSize = 2;
    private const float HideoutSlope = 2.4f;

    /// <summary>Whether islands with such a seed have a hideout, if they are large enough and there is room for one.</summary>
    public static bool WantsHideout(uint seed) => seed % HideoutsEach == 0;

    private readonly Lazy<(Vector3 At, float Turn)?> _hideout;
    private readonly Lazy<SolidBox[]> _camp;

    /// <summary>The middle of the pirates' camp, and which way it opens. Null on most islands.</summary>
    public (Vector3 At, float Turn)? Hideout => _hideout.Value;

    /// <summary>The solid parts of that camp.</summary>
    public IReadOnlyList<SolidBox> Camp => _camp.Value;

    /// <summary>What stands in the camp, and where.</summary>
    public IEnumerable<(ObjectForm Form, ObjectPose Pose)> CampThings()
    {
        if (Hideout is not var (middle, turn))
            yield break;
        foreach (var (form, off, yaw) in CampPlan.Of(HideoutSize, turn))
        {
            float x = middle.X + off.X, z = middle.Z + off.Y, y = GroundAt(x, z);
            if (!float.IsNaN(y))
                yield return (form, new ObjectPose(new Vector3(x, MathF.Round(y * 256f) / 256f, z), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)));
        }
    }

    /// <summary>Whether an island with a theme is one where pirates would hide: nobody lives there, and there is something to hide behind.</summary>
    public static bool CouldHide(uint seed, float radius) => ThemeOf(seed, radius) == Towns.IslandTheme.Wild && Nature.FullnessOf(seed) >= Fullness.Usual;

    private (Vector3, float)? PlanHideout()
    {
        // Where others live or a vault is they would only be in the way. On islands from before there were themes they are beside it.
        if (!Far || !WantsHideout(_seed) || HasTheme(Radius) && !CouldHide(_seed, Radius))
            return null;
        float room = CampPlan.RoomOf(HideoutSize) + 1f;
        for (int i = 0; i < 300; i++)
        {
            var dice = DiceFor(9, i);
            var at = dice.InDisc(Radius * 0.75f);
            at = new Vector2(MathF.Round(at.X * 4f) / 4f, MathF.Round(at.Y * 4f) / 4f);
            float turn = MathF.Round(dice.Between(0f, MathF.Tau) * 16f) / 16f, y = GroundAt(at.X, at.Y);
            if (float.IsNaN(y) || Sites.Any(s => Vector2.Distance(at, Flat(s.At)) < (s.Kind == SiteKind.Vault ? GridHalf * GridStep * 1.42f : s.Radius) + room)
                || Rooted.Any(p => Vector2.Distance(at, Flat(p.Position)) < p.Radius + room) || !IsLevel(at, y, room)
                || ByStream(at, room + 1f) || Embers?.Squares.Keys.Any(s => Vector2.Distance(Sim.Wildfire.MiddleOf(s), at) < room + 2f) == true)
                continue;
            return (new Vector3(at.X, MathF.Round(y * 256f) / 256f, at.Y), turn);
        }
        return null;
    }

    private bool IsLevel(Vector2 at, float y, float room)
    {
        for (int i = 0; i < 24; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 12f);
            float far = i < 12 ? room : room / 2f;
            // Also not true past the edge
            if (!(MathF.Abs(GroundAt(at.X + sin * far, at.Y + cos * far) - y) < HideoutSlope))
                return false;
        }
        return true;
    }

    private SolidBox[] BuildCamp() => [.. CampThings().Where(t => t.Form.Kind == ObjectKind.Camp).Select(t =>
    {
        Vector3 size = CampShape.SizeOf(t.Form.Variant);
        return new SolidBox(t.Pose.Position + new Vector3(0f, size.Y / 2f, 0f), size, t.Pose.Rotation);
    })];
}
