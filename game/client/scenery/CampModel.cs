using Cloudwall.Game.World;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A tent, a row of sharpened stakes or a banner in a camp of hostile people, built from simple shapes.</summary>
public partial class CampModel : Node3D
{
    public CampModel() : this(CampThing.Tent) { }

    /// <summary>What hostile people wear and fly.</summary>
    public static readonly Color Red = new(0.55f, 0.13f, 0.12f);

    public CampModel(CampThing thing)
    {
        var wood = Look.Material("cloth", ("color", new Color(0.36f, 0.25f, 0.17f)));
        var cloth = Look.Material("cloth", ("color", new Color(0.62f, 0.52f, 0.38f)));
        var red = Look.Material("cloth", ("color", Red));
        var dark = Look.Material("cloth", ("color", new Color(0.12f, 0.09f, 0.08f)));
        void Part(Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) =>
            AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });
        Vector3 size = CampShape.SizeOf((byte)thing).ToGodot();
        switch (thing)
        {
            case CampThing.Tent:
                // Open to the front. The cloth goes further down than needed, so that it reaches the ground on a slope.
                Part(new PrismMesh { Size = new Vector3(size.X, size.Y, size.Z) }, cloth, new Vector3(0f, size.Y / 2f, 0f));
                Part(new BoxMesh { Size = new Vector3(size.X, 0.5f, size.Z) }, cloth, new Vector3(0f, -0.25f, 0f));
                foreach (float side in new[] { -1f, 1f })
                    Part(new PrismMesh { Size = new Vector3(size.X * 0.55f, size.Y * 0.72f, 0.04f) }, dark, new Vector3(0f, size.Y * 0.36f, side * size.Z / 2f));
                Part(new BoxMesh { Size = new Vector3(0.14f, 0.1f, size.Z + 0.12f) }, red, new Vector3(0f, size.Y - 0.05f, 0f));
                break;
            case CampThing.Stakes:
                for (int i = 0; i < 7; i++)
                {
                    float x = (i - 3) * size.X / 7f, high = size.Y * (0.92f + 0.12f * Mathf.Sin(i * 2.4f)), lean = 9f * Mathf.Sin(i * 1.7f);
                    Part(new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.085f, Height = high + 0.5f, RadialSegments = 6 }, wood, new Vector3(x, (high - 0.8f) / 2f, 0f), new Vector3(0f, 0f, lean * 0.4f));
                    Part(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.07f, Height = 0.3f, RadialSegments = 6 }, cloth, new Vector3(x - Mathf.Sin(Mathf.DegToRad(lean * 0.4f)) * high / 2f, high, 0f), new Vector3(0f, 0f, lean * 0.4f));
                }
                Part(new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = size.X, RadialSegments = 6 }, wood, new Vector3(0f, size.Y * 0.55f, 0.1f), new Vector3(0f, 0f, 90f));
                break;
            default:
                Part(new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.07f, Height = size.Y + 0.5f, RadialSegments = 6 }, wood, new Vector3(0f, (size.Y - 0.5f) / 2f, 0f));
                Part(new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.03f, Height = 1.1f, RadialSegments = 6 }, wood, new Vector3(0f, size.Y - 0.2f, 0f), new Vector3(0f, 0f, 90f));
                Part(new BoxMesh { Size = new Vector3(0.95f, 1.7f, 0.03f) }, red, new Vector3(0f, size.Y - 1.08f, 0.07f));
                Part(new BoxMesh { Size = new Vector3(0.36f, 0.36f, 0.05f) }, dark, new Vector3(0f, size.Y - 0.95f, 0.07f), new Vector3(0f, 0f, 45f));
                break;
        }
    }
}
