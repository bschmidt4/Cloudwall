using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Items;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>A pot or pan on a fire with whatever cooks in it, which gets darker the longer it does.</summary>
public partial class PotModel : Node3D
{
    private const float FlySeconds = 0.45f;
    private const int Puffs = 4;

    private readonly VesselKind _vessel;
    private readonly GameData _data;
    private readonly MeshInstance3D _water;
    private readonly List<(ushort Item, Sprite3D View)> _foods = [];
    private readonly List<(Sprite3D View, Vector3 From, Vector3 To, float Since)> _flying = [];
    private readonly Sprite3D[] _steam = new Sprite3D[Puffs];
    private readonly Sprite3D _served;
    private readonly float _start = GD.Randf() * 100f;
    private bool _hot, _bare = true, _burnt;
    private float _time;

    public ushort Item { get; }

    public PotModel() : this(null!, 0) { }

    public PotModel(GameData data, ushort item)
    {
        (_data, Item, _vessel) = (data, item, data?.Items[item].Vessel ?? new VesselKind(1));
        AddChild(Arts.Model(Deep ? "pot" : "pan", new Vector3(Deep ? 0f : 0.19f, 0, 0)));
        AddChild(_water = new MeshInstance3D { Mesh = Handmade.Rod(Rim, 0.02f, Rim), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        AddChild(_served = new Sprite3D());
        _served.Visible = false;
        for (int i = 0; i < Puffs; i++)
        {
            _steam[i] = FireModel.Painted("smoke", 0.34f);
            _steam[i].Visible = false;
            AddChild(_steam[i]);
        }
    }

    private bool Deep => _vessel.Sips > 0;
    /// <summary>How wide the inside is from its middle, and how high things lie in it.</summary>
    private float Rim => Deep ? 0.2f : 0.17f;
    private float Bed => Deep ? 0.25f : 0.05f;

    private static Color Tint(Stage stage) => stage switch
    {
        Stage.Raw => Colors.White, Stage.Browning => new Color(0.76f, 0.72f, 0.6f), Stage.Done => new Color(0.44f, 0.42f, 0.3f), Stage.Dark => new Color(0.2f, 0.17f, 0.14f), _ => new Color(0.06f, 0.05f, 0.05f),
    };

    private static Color ColorOf(uint rgb) => new(rgb << 8 | 0xFF);

    private Vector3 SpotOf(int i)
    {
        // Around a spiral, so that every number of pieces lies evenly.
        (float sin, float cos) = MathF.SinCos(i * 2.4f);
        float out_ = Rim * 0.8f * MathF.Sqrt((i % 6 + 0.4f) / 6f);
        return new Vector3(cos * out_, Bed + (i / 6) * 0.035f, sin * out_);
    }

    private Sprite3D Piece(ushort item)
    {
        var icon = Arts.Icon(_data.Items[item]);
        return new Sprite3D
        {
            Texture = icon, PixelSize = 0.17f / (icon?.GetWidth() ?? 64), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, AlphaCut = SpriteBase3D.AlphaCutMode.Discard, Shaded = true,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    /// <param name="hot">Whether the fire burns.</param>
    /// <param name="from">Where new things come flying from, in here, or null if they were there before.</param>
    public void Show(PotView pot, bool hot, Vector3? from)
    {
        // Things are only ever added, or all gone at once.
        if (pot.In.Count < _foods.Count || _foods.Where((f, i) => pot.In[i].Item != f.Item).Any())
        {
            foreach (var (_, view) in _foods)
                view.QueueFree();
            _foods.Clear();
            _flying.Clear();
        }
        for (int i = _foods.Count; i < pot.In.Count; i++)
        {
            var piece = Piece(pot.In[i].Item);
            piece.Position = SpotOf(i);
            AddChild(piece);
            _foods.Add((pot.In[i].Item, piece));
            if (from is { } hand)
                _flying.Add((piece, hand, piece.Position, _time));
        }
        for (int i = 0; i < pot.In.Count; i++)
            _foods[i].View.Modulate = Tint(pot.In[i].Stage);
        bool ready = !pot.Ready.Empty;
        _served.Visible = false;
        _water.Visible = pot.Sips > 0 || ready && Deep;
        if (_water.Visible)
        {
            var broth = new Color(0.32f, 0.5f, 0.55f);
            if (ready)
                broth = ColorOf(_data.ColorOf(pot.Ready));
            else
                // It takes on the colors of what cooks in it.
                foreach (var (item, stage) in pot.In)
                    broth = broth.Lerp(ColorOf(_data.Items[item].Color).Darkened(0.2f), stage == Stage.Raw ? 0.02f : 0.12f);
            // Each color stays for good, so there are only so many.
            _water.MaterialOverride = Arts.Stuff("canvas", new Color(Mathf.Snapped(broth.R, 0.04f), Mathf.Snapped(broth.G, 0.04f), Mathf.Snapped(broth.B, 0.04f)), 0.6f);
            _water.Position = new Vector3(0, Bed - 0.02f + (ready ? 0.03f : 0.012f * pot.Sips), 0);
        }
        if (ready && !Deep)
        {
            var icon = Arts.Icon(_data.Items[pot.Ready.Item]);
            (_served.Texture, _served.PixelSize, _served.Modulate) = (icon, 0.3f / (icon?.GetWidth() ?? 64), ColorOf(_data.ColorOf(pot.Ready)).Lightened(0.3f));
            (_served.Billboard, _served.AlphaCut, _served.Shaded, _served.Position) = (BaseMaterial3D.BillboardModeEnum.Enabled, SpriteBase3D.AlphaCutMode.Discard, true, new Vector3(0, Bed + 0.06f, 0));
            _served.Visible = true;
        }
        (_hot, _bare, _burnt) = (hot, pot.Bare && pot.Sips == 0, pot.In.Any(f => f.Stage is Stage.Dark or Stage.Burnt));
    }

    public void Heat(bool hot) => _hot = hot;

    public override void _Process(double delta)
    {
        _time += (float)delta;
        for (int i = _flying.Count - 1; i >= 0; i--)
        {
            var (view, from, to, since) = _flying[i];
            float k = Mathf.Min(1f, (_time - since) / FlySeconds);
            view.Position = from.Lerp(to, k) + Vector3.Up * (MathF.Sin(k * MathF.PI) * 0.45f);
            if (k >= 1f)
                _flying.RemoveAt(i);
        }
        bool steams = _hot && !_bare;
        for (int i = 0; i < Puffs; i++)
        {
            var puff = _steam[i];
            puff.Visible = steams;
            if (!steams)
                continue;
            float k = (_start + _time * (_burnt ? 0.55f : 0.4f) + i / (float)Puffs) % 1f, sway = MathF.Sin((_time + i * 2.1f) * 1.3f) * 0.08f * k;
            puff.Position = new Vector3(sway + (i % 2 - 0.5f) * 0.12f, Bed + 0.05f + k * 0.75f, (i / 2 - 0.5f) * 0.12f);
            // Grows from nothing and is gone again, as painted pictures can't fade.
            puff.Scale = Vector3.One * MathF.Sin(k * MathF.PI) * (_burnt ? 1f : 0.65f);
            puff.Modulate = _burnt ? new Color(0.22f, 0.2f, 0.2f) : new Color(1.2f, 1.2f, 1.2f);
        }
        if (_water.Visible && _hot)
            _water.Rotation = new Vector3(MathF.Sin(_time * 5f) * 0.02f, 0, MathF.Cos(_time * 4.1f) * 0.02f);
    }
}
