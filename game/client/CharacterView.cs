using Cloudwall.Game.Client.Scenery;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>A stand-in traveler built from simple shapes, until there is a real character model.</summary>
public partial class CharacterView : Node3D
{
    private readonly ShaderMaterial _tunic = null!;
    private float _flash;

    public CharacterView() : this(Colors.White, "") { }

    public CharacterView(Color color, string label)
    {
        _tunic = Look.Material("cloth", ("color", color));
        var skin = Look.Material("cloth", ("color", new Color(0.86f, 0.66f, 0.5f)));
        var dark = Look.Material("cloth", ("color", new Color(0.28f, 0.2f, 0.16f)));
        void Part(Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) =>
            AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });

        foreach (float side in new[] { -0.13f, 0.13f })
        {
            Part(new CapsuleMesh { Radius = 0.1f, Height = 0.75f }, dark, new Vector3(side, 0.37f, 0));
            Part(new CapsuleMesh { Radius = 0.075f, Height = 0.66f }, _tunic, new Vector3(side * 2.3f, 1.08f, 0), new Vector3(0, 0, side * 90f));
        }
        Part(new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.31f, Height = 0.8f }, _tunic, new Vector3(0, 1.0f, 0));
        Part(new CylinderMesh { TopRadius = 0.265f, BottomRadius = 0.275f, Height = 0.08f }, dark, new Vector3(0, 0.94f, 0));
        Part(new SphereMesh { Radius = 0.2f, Height = 0.42f }, skin, new Vector3(0, 1.58f, 0));
        // Hood, open toward the face (-Z)
        Part(new SphereMesh { Radius = 0.245f, Height = 0.5f }, _tunic, new Vector3(0, 1.62f, 0.07f));
        Part(new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.34f, Height = 0.95f }, dark, new Vector3(0, 0.98f, 0.13f), new Vector3(-8, 0, 0));
        if (label != "")
            AddChild(new Label3D
            {
                Text = label, Position = new Vector3(0, 2.2f, 0), FontSize = 48, PixelSize = 0.006f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            });
    }

    public void Flash() => _flash = 1f;

    public override void _Process(double delta)
    {
        if (_flash <= 0f)
            return;
        _flash = Mathf.MoveToward(_flash, 0f, (float)delta * 3f);
        _tunic.SetShaderParameter("flash", _flash);
    }
}
