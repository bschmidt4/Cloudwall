using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>A stand-in character: a capsule with a visor to show which way it faces.</summary>
public partial class CharacterView : Node3D
{
    private readonly StandardMaterial3D _body = new() { Roughness = 0.9f };
    private Color _color;
    private float _flash;

    public CharacterView() : this(Colors.White, "") { }

    public CharacterView(Color color, string label)
    {
        _color = color;
        AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = Locomotion.CapsuleRadius, Height = Locomotion.CapsuleHeight },
            MaterialOverride = _body,
            Position = new Vector3(0, Locomotion.CapsuleHeight / 2f, 0),
        });
        AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.45f, 0.16f, 0.2f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.1f, 0.12f, 0.2f) },
            Position = new Vector3(0, 1.5f, -0.28f),
        });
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
        _flash = Mathf.MoveToward(_flash, 0f, (float)delta * 3f);
        _body.AlbedoColor = _color.Lerp(Colors.Red, _flash);
    }
}
