using Cloudwall.Game.Client.Art;
using Cloudwall.Game.World;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A tent, a row of sharpened stakes or a banner in a camp of hostile people.</summary>
public partial class CampModel : Node3D
{
    public CampModel() : this(CampThing.Tent) { }

    /// <summary>What hostile people wear and fly.</summary>
    public static readonly Color Red = new(0.55f, 0.13f, 0.12f);

    public CampModel(CampThing thing)
    {
        Vector3 size = CampShape.SizeOf((byte)thing).ToGodot();
        // Everything goes further down than needed, so that it reaches the ground on a slope.
        switch (thing)
        {
            case CampThing.Tent:
                var tent = Arts.Fit("tent", new Vector3(size.X * 1.12f, size.Y * 1.25f, size.Z * 1.05f));
                tent.Position -= new Vector3(0, 0.12f, 0);
                AddChild(tent);
                break;
            case CampThing.Stakes:
                var stakes = Arts.Fit("stakes", new Vector3(size.X, size.Y + 0.4f, 0.34f));
                stakes.Position -= new Vector3(0, 0.32f, 0);
                AddChild(stakes);
                break;
            default:
                var banner = Arts.Fit("banner", new Vector3(1.45f, size.Y + 0.4f, 0.12f));
                banner.Position -= new Vector3(0, 0.35f, 0);
                AddChild(banner);
                break;
        }
    }
}
