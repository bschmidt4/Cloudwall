using System;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The player as they look right now, with nothing around them. They can be turned with the mouse.</summary>
public partial class DollView(ClientSession session) : SubViewportContainer
{
    private readonly SubViewport _studio = new() { TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible, Msaa3D = Viewport.Msaa.Msaa4X, HandleInputLocally = false, GuiDisableInput = true };
    private float _turn = -0.4f;
    private readonly Camera3D _camera = new() { RotationDegrees = new Vector3(0f, 180f, 0f), CullMask = Scenery.Rays.Studio, Current = true };
    /// <summary>How far the camera is away. Close by, everyone would have short legs.</summary>
    private const float Away = 7.2f;

    public DollView() : this(null!) { }

    /// <summary>The person who is shown, or null while nobody can see them.</summary>
    public CharacterView? Person { get; private set; }

    public override void _Ready()
    {
        Stretch = true;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_studio);
        _studio.AddChild(_camera);
        // The light and the colors of a clear day in the world, only that it always comes from the front.
        _studio.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-38f, 222f, 0f), LightEnergy = 1.7f, LightColor = Scenery.Atmosphere.Noon,
            ShadowEnabled = true, DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal, DirectionalShadowMaxDistance = 12f, ShadowBias = 0.03f, ShadowNormalBias = 1f, ShadowBlur = 1.5f,
        });
        _studio.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.ClearColor, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Scenery.Atmosphere.NoonShade, AmbientLightEnergy = 0.95f,
                TonemapMode = Godot.Environment.ToneMapper.Aces, TonemapExposure = 1.05f, TonemapWhite = 4f, AdjustmentEnabled = true, AdjustmentSaturation = 1.12f,
            },
        });
    }

    /// <summary>Whether a place on the screen is where the person stands.</summary>
    public bool Has(Vector2 at) => IsVisibleInTree() && GetGlobalRect().HasPoint(at);

    /// <param name="by">How far the mouse went to the right.</param>
    public void Turn(float by) => _turn = Mathf.Wrap(_turn + by * 0.012f, -Mathf.Pi, Mathf.Pi);

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
        {
            Person?.QueueFree();
            Person = null;
            return;
        }
        // Whoever was in this world before looks like they did then, which is only known after a while.
        if (Person?.Like is { } like && !like.Guise.Equals(session.Guise))
        {
            Person.QueueFree();
            Person = null;
        }
        if (Person == null)
            _studio.AddChild(Person = new CharacterView(session.Guise, "", wait: true) { Still = true });
        // From head to foot, with a little space for hats, and as wide as someone with a shield.
        float tall = session.Guise.Tall, high = MathF.Max(1f, Size.Y);
        float span = MathF.Max(tall + 0.27f, 0.96f * high / MathF.Max(1f, Size.X));
        _camera.Position = new Vector3(0f, tall * 0.5f + 0.01f, -Away);
        _camera.Fov = Mathf.RadToDeg(2f * Mathf.Atan(span * 0.5f / Away));
        Person.Pose(_turn, MoveFlags.Grounded, swings: false);
    }
}
