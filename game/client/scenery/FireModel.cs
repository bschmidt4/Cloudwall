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
        LightColor = new Color(1f, 0.62f, 0.3f), OmniRange = LightReach, OmniAttenuation = 0.9f, Position = new Vector3(0, 1.1f, 0),
        DistanceFadeEnabled = true, DistanceFadeBegin = 70f, DistanceFadeLength = 25f,
    };
    private readonly Node3D _flames = new();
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
        for (int i = 0; i < 4; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * 2.4f);
            var flame = Painted("flame", i == 0 ? 0.95f : 0.5f + i * 0.06f, new Color(1.5f, 1.4f, 1.3f));
            flame.Position = i == 0 ? Vector3.Zero : new Vector3(cos * 0.17f, 0, sin * 0.17f);
            _flames.AddChild(flame);
        }
        _flames.Position = new Vector3(0, 0.12f, 0);
        AddChild(_flames);
        AddChild(_light);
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
        // The flames lick around it, rather than through it.
        for (int i = 0; i < _flames.GetChildCount(); i++)
        {
            (float sin, float cos) = MathF.SinCos(i * (_pot == null ? 2.4f : MathF.Tau / 4f));
            ((Node3D)_flames.GetChild(i)).Position = _pot == null && i == 0 ? Vector3.Zero : new Vector3(cos, 0, sin) * (_pot == null ? 0.17f : 0.27f);
        }
    }

    /// <param name="secondsLeft">0 once it is out. It shrinks a little shortly before.</param>
    public void Burn(float secondsLeft)
    {
        _pot?.Heat(secondsLeft > 0f);
        _strength = secondsLeft <= 0f ? 0f : Mathf.Clamp(0.55f + secondsLeft / 130f, 0f, 1f);
        _flames.Visible = _light.Visible = _strength > 0f;
    }

    public override void _Process(double delta)
    {
        if (_strength <= 0f)
            return;
        float t = _start + Time.GetTicksMsec() / 1000f;
        float flicker = 0.9f + 0.06f * MathF.Sin(t * 9.1f) + 0.04f * MathF.Sin(t * 23.7f);
        _light.LightEnergy = 3.2f * _strength * flicker;
        for (int i = 0; i < _flames.GetChildCount(); i++)
        {
            float wave = MathF.Sin(t * (7f + i) + i * 1.9f);
            var flame = (Sprite3D)_flames.GetChild(i);
            // Flips now and then, as if it were another picture
            flame.FlipH = MathF.Sin(t * (11f + i * 2f)) > 0f;
            flame.Scale = new Vector3(1f + wave * 0.12f, 1f + MathF.Sin(t * (6f + i) + i) * 0.15f, 1f);
        }
        _flames.Scale = new Vector3(1f, (0.92f + 0.12f * MathF.Sin(t * 11f)) * (_pot == null ? 1f : 0.55f), 1f) * _strength;
    }
}
