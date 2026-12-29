using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// What an item looks like in the inventory, but in the world. It is only a picture, one meter wide, but looks thick: it turns only halfway toward whoever
/// looks at it, and its shader shows its edge and lets light slide over it as they move.
/// </summary>
public partial class ItemPlate : MeshInstance3D
{
    private static readonly Shader Look = GD.Load<Shader>("res://shaders/item_plate.gdshader");
    private static readonly QuadMesh Sheet = new() { Size = Vector2.One * 1.3f };
    private readonly ShaderMaterial _look = new() { Shader = Look };

    public ItemPlate() { }

    public ItemPlate(ItemKind kind, uint color)
    {
        (Mesh, MaterialOverride, CastShadow) = (Sheet, _look, ShadowCastingSetting.Off);
        ItemPicture.Fetch(kind, color, Put);
    }

    private void Put(Texture2D picture, Color tint)
    {
        if (!IsInstanceValid(this))
            return;
        _look.SetShaderParameter("picture", picture);
        _look.SetShaderParameter("tint", tint);
    }

    /// <summary>Turns it toward the camera, but not quite. Call each frame.</summary>
    /// <param name="turn">Added to that.</param>
    public void Face(Vector3 at, float turn, float wide)
    {
        var eye = GetViewport().GetCamera3D() is { } camera ? GetParentNode3D().ToLocal(camera.GlobalPosition) - at : Vector3.Back;
        float yaw = Mathf.Atan2(eye.X, eye.Z), pitch = Mathf.Atan2(eye.Y, new Vector2(eye.X, eye.Z).Length());
        // All the way from behind, or it would be seen from its edge.
        Transform = new Transform3D(new Basis(Vector3.Up, yaw - 0.55f * Mathf.Sin(yaw) + turn) * new Basis(Vector3.Right, -0.5f * pitch) * Basis.FromScale(Vector3.One * wide), at);
    }
}
