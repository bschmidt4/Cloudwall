using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Art;

/// <summary>Takes the small pictures of finds while the game runs, one after the other, as nobody can paint them beforehand.</summary>
public partial class FindPictures : Node
{
    private const int Side = 128, Most = 256;
    private static FindPictures? _one;
    private static readonly Dictionary<Find, Texture2D> Taken = [];
    private static readonly Dictionary<Find, List<Action<Texture2D>>> Waiting = [];

    private readonly SubViewport _studio = new() { Size = new Vector2I(Side, Side), TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Msaa3D = Viewport.Msaa.Msaa4X };
    private MeshInstance3D? _shown;
    private Find _of;
    private int _frame;

    /// <summary>Its picture, or null if that comes a moment later.</summary>
    /// <param name="later">Is given it then.</param>
    public static Texture2D? Of(in Find find, Action<Texture2D> later)
    {
        if (Taken.TryGetValue(find, out var picture))
            return picture;
        // Nothing is drawn without a screen.
        if (DisplayServer.GetName() == "headless")
            return null;
        if (!IsInstanceValid(_one))
            ((SceneTree)Engine.GetMainLoop()).Root.CallDeferred(Node.MethodName.AddChild, _one = new FindPictures());
        if (!Waiting.TryGetValue(find, out var all))
            Waiting[find] = all = [];
        all.Add(later);
        return null;
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        AddChild(_studio);
        _studio.AddChild(new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2f, Position = new Vector3(0, 0, 10f), CullMask = Scenery.Rays.Studio });
        _studio.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 35, 0), LightEnergy = 0.9f });
        _studio.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.ClearColor, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.8f, 1f), AmbientLightEnergy = 0.65f } });
    }

    public override void _Process(double delta)
    {
        if (_shown == null)
        {
            if (Waiting.Count == 0)
                return;
            _of = Waiting.Keys.First();
            var mesh = Blades.Of(_of);
            // Still growing
            if (mesh.GetSurfaceCount() == 0)
                return;
            _shown = new MeshInstance3D { Mesh = mesh };
            // The shaders of the world ask how much sun there is at a place on the screen, which means nothing in here.
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                if (mesh.SurfaceGetMaterial(i) == People.Cloth.Look)
                    _shown.SetSurfaceOverrideMaterial(i, People.Cloth.Alone);
                else if (mesh.SurfaceGetMaterial(i) is ShaderMaterial brushed && brushed.Shader.ResourcePath.EndsWith("/painted.gdshader"))
                    _shown.SetSurfaceOverrideMaterial(i, Painted.Alone(brushed));
                else if (mesh.SurfaceGetMaterial(i) is ShaderMaterial of && !of.Shader.ResourcePath.EndsWith($"/{Fruits.Skin}.gdshader"))
                {
                    bool painted = of.GetShaderParameter("color").VariantType == Variant.Type.Nil;
                    // A fruit is painted all around, and everything else is of one color.
                    var color = painted ? Colors.White : of.GetShaderParameter("color").AsColor();
                    float glow = of.GetShaderParameter("glow").VariantType == Variant.Type.Nil ? 0f : of.GetShaderParameter("glow").AsSingle();
                    _shown.SetSurfaceOverrideMaterial(i, new StandardMaterial3D
                    {
                        AlbedoTexture = (Texture2D)of.GetShaderParameter("picture"), AlbedoColor = color, Uv1Triplanar = !painted, Uv1Scale = Vector3.One * (painted ? 1f : 2f), CullMode = BaseMaterial3D.CullModeEnum.Disabled, Roughness = 1f, MetallicSpecular = 0f,
                        EmissionEnabled = glow > 0f, Emission = color, EmissionEnergyMultiplier = glow * 0.5f,
                    });
                }
            // From the lower left to the upper right, seen from its side
            var ahead = new Vector3(1f, 1f, 0f).Normalized();
            var turn = new Basis(new Vector3(0, 0, 1), ahead.Cross(new Vector3(0, 0, 1)), -ahead).Orthonormalized() * new Basis(Vector3.Forward, 0.35f);
            // A fruit stands, seen a little from above
            bool stands = _of.ShipPart || _of.Family is FindSort.Fruit or FindSort.Charm or FindSort.Metal or FindSort.Orb or FindSort.Shield or FindSort.Engine or FindSort.Luck || _of.Clothes;
            if (stands)
                turn = _of.Family switch
                {
                    FindSort.Figurehead => new Basis(Vector3.Right, 0.2f) * new Basis(Vector3.Up, -2.2f), FindSort.ShipCannon => new Basis(Vector3.Right, 0.3f) * new Basis(Vector3.Up, -2.1f), FindSort.Helm => new Basis(Vector3.Up, 0.3f), FindSort.Sail => new Basis(Vector3.Forward, -0.5f),
                    FindSort.Luck => _of.Form is BladeForm.Jar ? new Basis(Vector3.Right, 0.3f) : new Basis(Vector3.Right, _of.Form is BladeForm.TwoFates or BladeForm.Deck ? 1.15f : 0.6f) * new Basis(Vector3.Up, 0.5f),
                    FindSort.Charm => new Basis(Vector3.Up, 0.35f), FindSort.Shield => new Basis(Vector3.Up, Mathf.Pi - 0.4f), FindSort.Engine => new Basis(Vector3.Right, 0.3f) * new Basis(Vector3.Up, 1.1f),
                    _ => new Basis(Vector3.Right, 0.35f) * new Basis(Vector3.Up, _of.Family is FindSort.Top or FindSort.Bottom or FindSort.Gloves ? Mathf.Pi + 0.15f : _of.Family == FindSort.Back ? 0.35f : _of.Clothes ? Mathf.Pi + 0.6f : 0.6f),
                };
            var box = new Transform3D(turn, Vector3.Zero) * mesh.GetAabb();
            float scale = 1.95f / Mathf.Max(box.Size.X, box.Size.Y);
            // Thicker than it is, or a thin one could hardly be seen that small.
            _shown.Transform = new Transform3D(turn * Basis.FromScale(new Vector3(1f, stands ? 1f : 1.5f, 1f) * scale), -box.GetCenter() * scale);
            _studio.AddChild(_shown);
            _studio.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
            _frame = 0;
            return;
        }
        if (++_frame < 3)
            return;
        var image = _studio.GetTexture().GetImage();
        image.GenerateMipmaps();
        var picture = ImageTexture.CreateFromImage(image);
        if (Taken.Count >= Most)
            Taken.Clear();
        Taken[_of] = picture;
        Waiting.Remove(_of, out var all);
        foreach (var later in all ?? [])
            later(picture);
        _shown.QueueFree();
        _shown = null;
        _studio.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }
}
