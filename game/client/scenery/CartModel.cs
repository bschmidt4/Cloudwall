using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A cart built from simple shapes, with whatever is in it.</summary>
public partial class CartModel : Node3D
{
    private readonly Node3D _cargo = new();
    private ItemStack[]? _shown;

    public CartModel()
    {
        var wood = Look.Material("cloth", ("color", new Color(0.5f, 0.35f, 0.22f)));
        var dark = Look.Material("cloth", ("color", new Color(0.3f, 0.21f, 0.15f)));
        void Box(Vector3 size, Vector3 at, Material material) => AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = material });
        const float floor = 0.6f, side = CartShape.Width / 2f;
        Box(new Vector3(CartShape.Width, 0.08f, CartShape.Length), new Vector3(0, floor, 0), wood);
        foreach (float x in new[] { -side, side })
        {
            Box(new Vector3(0.06f, 0.45f, CartShape.Length), new Vector3(x, floor + 0.25f, 0), wood);
            Box(new Vector3(0.07f, 0.07f, CartShape.Longest - CartShape.Length / 2f + 0.3f), new Vector3(x * 0.6f, floor + 0.2f, -(CartShape.Longest + CartShape.Length / 2f - 0.3f) / 2f), dark);
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.1f, RadialSegments = 16 }, MaterialOverride = dark,
                Position = new Vector3(x * 1.12f, 0.5f, 0), RotationDegrees = new Vector3(0, 0, 90),
            });
        }
        AddChild(_cargo);
    }

    public void Show(ItemStack[] cargo, GameData data)
    {
        if (ReferenceEquals(cargo, _shown))
            return;
        _shown = cargo;
        foreach (var child in _cargo.GetChildren())
            child.QueueFree();
        int n = 0;
        foreach (var stack in cargo)
            for (int i = 0; i < stack.Count && n < 50; i++, n++)
            {
                // Two side by side, then the next row on top
                var view = Large(data.Items[stack.Item], data);
                view.Position = new Vector3(n % 2 == 0 ? -0.32f : 0.32f, 0.9f + n / 2 * 0.5f, 0);
                _cargo.AddChild(view);
            }
    }

    /// <summary>Something large lying along Z: a log, or a long box in its own color.</summary>
    public static Node3D Large(ItemKind kind, GameData data) => new MeshInstance3D
    {
        Mesh = kind == data.Gathering?.Log
            ? new CylinderMesh { Height = LogShape.Length, TopRadius = 0.25f, BottomRadius = 0.25f, RadialSegments = 10, Rings = 1 }
            : new BoxMesh { Size = new Vector3(0.5f, 1.8f, 0.3f) },
        MaterialOverride = Look.Material("cloth", ("color", new Color(kind.Color << 8 | 0xFF))), RotationDegrees = new Vector3(90, 0, 0),
    };
}
