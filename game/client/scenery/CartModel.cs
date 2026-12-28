using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A cart on two wheels with shafts to pull it by, and with whatever is in it.</summary>
public partial class CartModel : Node3D
{
    private readonly Node3D _cargo = new();
    private readonly Node3D[] _wheels = new Node3D[2];
    private ItemStack[]? _shown;
    private Vector3? _last;

    public CartModel()
    {
        var wood = Arts.Stuff("planks", new Color(0.85f, 0.75f, 0.68f));
        var beam = Arts.Stuff("beam", new Color(1.4f, 1.2f, 1.05f));
        void Box(Vector3 size, Vector3 at, Material material) => AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = material });
        const float floor = 0.6f, side = CartShape.Width / 2f;
        Box(new Vector3(CartShape.Width, 0.08f, CartShape.Length), new Vector3(0, floor, 0), wood);
        Box(new Vector3(CartShape.Width, 0.42f, 0.06f), new Vector3(0, floor + 0.24f, CartShape.Length / 2f - 0.03f), wood);
        Box(new Vector3(CartShape.Width + 0.2f, 0.1f, 0.12f), new Vector3(0, 0.5f, 0), beam);
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? -side : side;
            Box(new Vector3(0.06f, 0.45f, CartShape.Length), new Vector3(x, floor + 0.25f, 0), wood);
            foreach (float z in new[] { -1.35f, -0.45f, 0.45f, 1.35f })
                Box(new Vector3(0.05f, 0.55f, 0.09f), new Vector3(x * 1.05f, floor + 0.24f, z), beam);
            Box(new Vector3(0.07f, 0.07f, CartShape.Longest - CartShape.Length / 2f + 0.3f), new Vector3(x * 0.6f, floor + 0.2f, -(CartShape.Longest + CartShape.Length / 2f - 0.3f) / 2f), beam);
            AddChild(_wheels[i] = Arts.Model("wheel", new Vector3(x * 1.14f, 0.5f, 0)));
        }
        AddChild(_cargo);
    }

    public override void _Process(double delta)
    {
        Vector3 at = GlobalPosition;
        if (_last is { } last && at != last)
        {
            float moved = (at - last).Dot(-GlobalBasis.Z);
            if (Mathf.Abs(moved) < 2f)
                foreach (var wheel in _wheels)
                    wheel.RotateX(-moved / 0.5f);
        }
        _last = at;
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

    /// <summary>Something large lying along Z: a log, a bundle of planks, or a sack for everything else.</summary>
    public static Node3D Large(ItemKind kind, GameData data)
    {
        if (kind == data.Gathering?.Log)
            return new MeshInstance3D { Mesh = Arts.Mesh("log"), Scale = new Vector3(0.5f, LogShape.Length, 0.5f), RotationDegrees = new Vector3(90, 0, 0) };
        var all = new Node3D();
        if (kind.Find.ShipPart)
            all.AddChild(new MeshInstance3D { Mesh = Fittings.Of(kind.Find, Pose.Loose), RotationDegrees = new Vector3(0, 0, 0) });
        else if (kind.Id == "workbench")
            all.AddChild(Arts.Fit("workbench", new Vector3(1.3f, 0.7f, 0.6f)));
        else if (kind.Form is { Kind: ObjectKind.Boat } boat)
            all.AddChild(boat.Boat switch { BoatKind.Canoe => Arts.Fit("canoe", new Vector3(0.65f, 0.42f, 2.9f)), BoatKind.Raft => Arts.Fit("raft", new Vector3(1.4f, 0.25f, 1.8f)), _ => Arts.Fit("longboat", new Vector3(0.85f, 0.7f, 2.9f)) });
        else
        {
            // Everything else is carried in parts: beams, and wheels on top.
            all.AddChild(new MeshInstance3D { Mesh = Handmade.Box(0.5f, 0.22f, 1.8f), MaterialOverride = Arts.Stuff("planks", new Color(0.85f, 0.75f, 0.68f)) });
            all.AddChild(Arts.Model("wheel", new Vector3(0, 0.16f, 0.35f), new Vector3(0, 0, 90)));
            all.AddChild(Arts.Model("wheel", new Vector3(0, 0.27f, 0.2f), new Vector3(0, 0, 90)));
        }
        return all;
    }
}
