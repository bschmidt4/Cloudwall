using System;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A campfire: a ring of stones and some wood, with flames and light while it burns.</summary>
public partial class FireModel : Node3D
{
    private const float LightReach = 14f;
    private readonly OmniLight3D _light = new()
    {
        LightColor = Flames.Light, OmniRange = LightReach, OmniAttenuation = 0.9f, Position = new Vector3(0, 1.1f, 0),
        DistanceFadeEnabled = true, DistanceFadeBegin = 70f, DistanceFadeLength = 25f,
    };
    private readonly Node3D _flames = new();
    /// <summary>A large one in the middle and smaller ones around it.</summary>
    private readonly MeshInstance3D[] _tongues = new MeshInstance3D[9];
    private readonly MeshInstance3D _embers = Flames.Embers(16), _smoke = Flames.Embers(4, smoke: true);
    private readonly CpuParticles3D _rising = Flames.Rising(0.3f, 7, 3f, rides: true);
    private readonly float _start = GD.Randf() * 100f;
    private float _strength = 1f;

    /// <summary>A painted flame or puff that always faces the camera.</summary>
    public static Sprite3D Painted(string picture, float tall, Color? tint = null) => Arts.Picture(picture) is var it ? new Sprite3D
    {
        Texture = it, PixelSize = tall / it.GetHeight(), Billboard = BaseMaterial3D.BillboardModeEnum.FixedY, Shaded = false, AlphaCut = SpriteBase3D.AlphaCutMode.Discard, Modulate = tint ?? Colors.White,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Offset = new Vector2(0, it.GetHeight() / 2f),
    } : null!;

    public FireModel()
    {
        AddChild(Arts.Fit("campfire", new Vector3(FireShape.Width * 1.25f, 0.24f, FireShape.Width * 1.25f)));
        for (int i = 0; i < 4; i++)
            AddChild(new MeshInstance3D
            {
                Mesh = Handmade.Rod(0.05f, 0.62f, 0.035f), MaterialOverride = Arts.Stuff("bark-oak", meters: 0.6f),
                Position = new Vector3(0, 0.17f, 0), Basis = new Basis(Vector3.Up, i * MathF.Tau / 4f) * new Basis(Vector3.Right, 1.05f),
            });
        for (int i = 0; i < _tongues.Length; i++)
            _flames.AddChild(_tongues[i] = Flames.Flame(1f));
        Place();
        _flames.AddChild(_embers);
        _flames.AddChild(_smoke);
        _flames.Position = new Vector3(0, 0.1f, 0);
        AddChild(_flames);
        AddChild(_light);
        _rising.Position = new Vector3(0f, 1.3f, 0f);
        _rising.VisibilityRangeEnd = 45f;
        AddChild(_rising);
        Burn(0f);
    }

    private PotModel? _pot;

    /// <summary>Shows what stands on it.</summary>
    /// <param name="from">Where in the world whoever throws something in stands, or null if nobody just did.</param>
    public void Cook(Shared.Items.PotView? pot, Shared.Items.GameData data, Vector3? from)
    {
        if (_pot != null && _pot.Item != pot?.Vessel)
        {
            _pot.QueueFree();
            _pot = null;
        }
        if (pot != null)
        {
            if (_pot == null)
                AddChild(_pot = new PotModel(data, pot.Vessel) { Position = new Vector3(0, 0.27f, 0) });
            _pot.Show(pot, _strength > 0f, from is { } at ? _pot.ToLocal(at) : null);
        }
        Place();
    }

    /// <summary>With a pot on the fire, the flames lick around it rather than through it.</summary>
    private void Place()
    {
        for (int i = 0; i < _tongues.Length; i++)
        {
            bool first = i == 0 && _pot == null;
            // Around the middle by the golden angle, the further out the smaller, and no two of a size
            (float sin, float cos) = MathF.SinCos(i * 2.4f + 0.6f);
            float luck = i * 0.618f % 1f, tall = first ? 1.0f : _pot == null ? 0.3f + 0.42f * luck : 0.24f + 0.26f * luck;
            _tongues[i].Position = first ? Vector3.Zero : new Vector3(cos, 0, sin) * (_pot == null ? 0.08f + 0.17f * (i / 8f) : 0.27f + 0.05f * luck);
            _tongues[i].Scale = new Vector3(tall * (first ? 0.72f : 0.55f + 0.35f * (i * 0.41f % 1f)), tall, 1f);
        }
        _smoke.Position = new Vector3(0, _pot == null ? 1f : 0.7f, 0);
    }

    /// <param name="secondsLeft">0 once it is out. It shrinks a little shortly before.</param>
    public void Burn(float secondsLeft)
    {
        _pot?.Heat(secondsLeft > 0f);
        _strength = secondsLeft <= 0f ? 0f : Mathf.Clamp(0.55f + secondsLeft / 130f, 0f, 1f);
        _flames.Visible = _light.Visible = _rising.Visible = _rising.Emitting = _strength > 0f;
        foreach (var tongue in _tongues)
            Flames.Tell(tongue, _strength);
        Flames.Tell(_embers, _strength);
        Flames.Tell(_smoke, _strength);
    }

    public override void _Process(double delta)
    {
        if (_strength <= 0f)
            return;
        float t = _start + Time.GetTicksMsec() / 1000f;
        float flicker = 0.9f + 0.06f * MathF.Sin(t * 9.1f) + 0.04f * MathF.Sin(t * 23.7f);
        _light.LightEnergy = 3.2f * _strength * flicker;
    }
}
