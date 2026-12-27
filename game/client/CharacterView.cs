using System.Collections.Generic;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>A stand-in traveler built from simple shapes, until there is a real character model.</summary>
public partial class CharacterView : Node3D
{
    private readonly ShaderMaterial _tunic = null!;
    private readonly Label3D _name = new()
    {
        Position = new Vector3(0, 2.2f, 0), FontSize = 48, PixelSize = 0.006f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
    };
    /// <summary>Three dots above whoever is talking, larger for louder voices.</summary>
    private readonly Label3D _voice = new()
    {
        Text = "• • •", Position = new Vector3(0, 2.45f, 0), FontSize = 40, PixelSize = 0.006f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Visible = false,
    };
    /// <summary>Everything but the name, so the body can lean without moving it.</summary>
    private readonly Node3D _body = new();
    private float _flash, _lean, _drop;
    private Ridden? _rides;
    private Node3D? _mount;
    /// <summary>How much higher someone sits than they would stand.</summary>
    private float _seat;
    private readonly List<MeshInstance3D> _legs = [];

    /// <summary>Puts them on a horse or in a boat, or takes that away again.</summary>
    public void Ride(Ridden? what)
    {
        if (what is { Form.Kind: ObjectKind.Boat } boat && _mount is BoatModel shown)
            shown.Show(boat.Cargo);
        if (what?.Form == _rides?.Form && what?.Driver == _rides?.Driver)
            return;
        _rides = what;
        _mount?.QueueFree();
        _mount = what is not { Driver: 0 } it ? null : it.Form.Kind switch { ObjectKind.Horse => new HorseModel(it.Form.Variant, saddle: true), ObjectKind.Flyer => new FlyerModel(it.Form.Flyer, saddle: true), _ => new BoatModel() };
        if (_mount != null)
            AddChild(_mount);
        (_mount as BoatModel)?.Show(what!.Value.Cargo);
        bool horse = what?.Form.Kind is ObjectKind.Horse or ObjectKind.Flyer;
        _seat = what == null ? 0f : what.Value.Form.Kind switch { ObjectKind.Horse => 0.95f, ObjectKind.Flyer => FlyerModel.Back * what.Value.Form.Flyer.Size - Locomotion.FlyerBelow - 0.62f, _ => -0.3f };
        if (_mount is FlyerModel)
            _mount.Position = new Vector3(0, -Locomotion.FlyerBelow, 0);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            // Astride, or stretched out in front of them
            _legs[i].Position = what == null ? new Vector3(side * 0.13f, 0.37f, 0) : horse ? new Vector3(side * 0.4f, 0.42f, -0.06f) : new Vector3(side * 0.13f, 0.66f, -0.36f);
            _legs[i].RotationDegrees = what == null ? Vector3.Zero : horse ? new Vector3(-12, 0, side * 24) : new Vector3(80, 0, 0);
        }
        _name.Position = new Vector3(0, 2.2f + _seat, 0);
        _voice.Position = new Vector3(0, 2.45f + _seat, 0);
    }
    /// <summary>The right arm turns around this shoulder, and whatever is in hand turns with it.</summary>
    private readonly Node3D _shoulder = new() { Position = new Vector3(0.26f, 1.36f, 0) };
    /// <summary>The left arm, with a shield on it.</summary>
    private readonly Node3D _left = new() { Position = new Vector3(-0.26f, 1.36f, 0) };
    private MeshInstance3D? _shield;
    private bool _weapon, _bow, _staff, _winding, _guarding;
    /// <summary>1 while a weapon is held up to strike, and while guarding.</summary>
    private float _raised, _guard;
    private Node3D? _tool;
    private ushort? _held;
    /// <summary>1 at the start of a swing, 0 when there is none.</summary>
    private float _swing;
    private const float SwingSeconds = 0.42f, SecondsBetweenSwings = Locomotion.AttackTicks * SimConfig.TickDelta;
    /// <summary>Time until a held button swings again.</summary>
    private float _untilNext;

    public CharacterView() : this(Colors.White, "") { }

    public CharacterView(Color color, string label)
    {
        AddChild(_body);
        AddChild(_name);
        AddChild(_voice);
        ShowAs(label);
        _tunic = Look.Material("cloth", ("color", color));
        var skin = Look.Material("cloth", ("color", new Color(0.86f, 0.66f, 0.5f)));
        var dark = Look.Material("cloth", ("color", new Color(0.28f, 0.2f, 0.16f)));
        void Part(Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) =>
            _body.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });

        foreach (float side in new[] { -0.13f, 0.13f })
        {
            var leg = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.1f, Height = 0.75f }, MaterialOverride = dark, Position = new Vector3(side, 0.37f, 0) };
            _legs.Add(leg);
            _body.AddChild(leg);
        }
        _body.AddChild(_left);
        _left.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.075f, Height = 0.66f }, MaterialOverride = _tunic, Position = new Vector3(-0.04f, -0.28f, 0), RotationDegrees = new Vector3(0, 0, -11.7f),
        });
        _body.AddChild(_shoulder);
        _shoulder.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.075f, Height = 0.66f }, MaterialOverride = _tunic, Position = new Vector3(0.04f, -0.28f, 0), RotationDegrees = new Vector3(0, 0, 11.7f),
        });
        Part(new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.31f, Height = 0.8f }, _tunic, new Vector3(0, 1.0f, 0));
        Part(new CylinderMesh { TopRadius = 0.265f, BottomRadius = 0.275f, Height = 0.08f }, dark, new Vector3(0, 0.94f, 0));
        Part(new SphereMesh { Radius = 0.2f, Height = 0.42f }, skin, new Vector3(0, 1.58f, 0));
        // Hood, open toward the face (-Z)
        Part(new SphereMesh { Radius = 0.245f, Height = 0.5f }, _tunic, new Vector3(0, 1.62f, 0.07f));
        Part(new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.34f, Height = 0.95f }, dark, new Vector3(0, 0.98f, 0.13f), new Vector3(-8, 0, 0));
    }

    private bool _posed, _stands;
    /// <summary>Whether what they hold on to tries to throw them off.</summary>
    public bool Bucks;
    private Node3D? _glider;

    /// <summary>Two sloping wings of hide on a frame of branches.</summary>
    private static Node3D GliderModel()
    {
        var glider = new Node3D { Position = new Vector3(0, 2.35f, 0) };
        var sail = Look.Material("cloth", ("color", new Color(0.8f, 0.66f, 0.38f)));
        var wood = Look.Material("cloth", ("color", new Color(0.42f, 0.29f, 0.19f)));
        void Part(Mesh mesh, Material material, Vector3 at, Vector3 degrees) =>
            glider.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });
        foreach (float side in new[] { -1f, 1f })
        {
            Part(new BoxMesh { Size = new Vector3(1.7f, 0.03f, 1.1f) }, sail, new Vector3(side * 0.8f, 0.12f, 0.1f), new Vector3(-4, side * -14, side * -14));
            Part(new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.02f, Height = 0.95f, RadialSegments = 5 }, wood, new Vector3(side * 0.3f, -0.15f, 0), new Vector3(0, 0, side * -25));
        }
        Part(new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 1.5f, RadialSegments = 5 }, wood, new Vector3(0, 0.3f, 0.05f), new Vector3(90, 0, 0));
        return glider;
    }

    private ushort _on;
    private Vector3 _late;
    private bool _placed;

    /// <summary>
    /// Puts someone else where they are. Islands are shown where they are now, but people where they stood a moment ago, so whoever steps
    /// from one to the other would jump by how far the island came in the meantime. Instead that fades away.
    /// </summary>
    /// <param name="on">The island they are on.</param>
    public void Place(Vector3 at, ushort on, float delta)
    {
        if (_placed && on != _on)
            _late = Position - at is var gap && gap.Length() < 5f ? gap : default;
        (_on, _placed) = (on, true);
        _late *= Mathf.Exp(-6f * delta);
        Position = at + _late;
    }

    public void ShowAs(string name) => _name.Text = name;

    /// <summary>The names of people of the same clan are green.</summary>
    public void ShowMate(bool mate) => _name.Modulate = mate ? new Color(0.55f, 1f, 0.55f) : Colors.White;

    public void ShowName(bool show) => _name.Visible = show;

    /// <param name="loudness">Null while they are silent.</param>
    public void ShowVoice(Loudness? loudness, bool muted)
    {
        _voice.Visible = loudness != null || muted;
        if (!_voice.Visible)
            return;
        _voice.Text = muted ? "muted" : "• • •";
        _voice.Modulate = muted ? new Color(1f, 0.6f, 0.5f) : Colors.White;
        _voice.Scale = Vector3.One * (muted ? 0.6f : loudness switch { Loudness.Whisper => 0.6f, Loudness.Shout => 1.6f, _ => 1f });
    }

    /// <summary>Placeholder poses: lean forward to swim, lie against the wall to climb.</summary>
    /// <param name="swings">Whether to swing for as long as the attack button is down. Otherwise call <see cref="Swing"/> for each attack.</param>
    public void Pose(float facing, MoveFlags flags, bool swings)
    {
        bool glides = (flags & MoveFlags.Gliding) != 0;
        if (glides && _glider == null)
            AddChild(_glider = GliderModel());
        else if (!glides && _glider != null)
        {
            _glider.QueueFree();
            _glider = null;
        }
        Rotation = new Vector3(0, facing, 0);
        _stands = (flags & MoveFlags.Grounded) != 0;
        bool down = (flags & MoveFlags.Down) != 0;
        float target = down ? -1.5f : (flags & MoveFlags.Swimming) != 0 ? -1.1f : (flags & MoveFlags.Climbing) != 0 ? -0.12f : glides ? -0.5f
            : (flags & MoveFlags.Staggered) != 0 ? 0.35f : (flags & MoveFlags.Dodging) != 0 ? -0.45f : (flags & MoveFlags.Sprinting) != 0 ? _rides != null ? -0.3f : -0.22f : 0f;
        // Whoever comes into view asleep was lying there already.
        float blend = _posed ? 0.15f : 1f;
        _posed = true;
        _lean = Mathf.Lerp(_lean, target, blend);
        _body.Rotation = new Vector3(_lean, 0, 0);
        _drop = Mathf.Lerp(_drop, down ? 0.85f : 0f, blend);
        _body.Position = new Vector3(0, (_rides != null ? 0f : -_lean * 0.75f) - _drop + _seat, _rides != null ? -_lean * 0.6f : 0f);
        bool winding = (flags & MoveFlags.Winding) != 0;
        _guarding = (flags & MoveFlags.Guarding) != 0;
        // A weapon that comes down was swung, unless something kept them from it.
        if (swings && _weapon && _winding && !winding && (flags & (MoveFlags.Guarding | MoveFlags.Staggered | MoveFlags.Down | MoveFlags.Dodging | MoveFlags.Swimming | MoveFlags.Climbing)) == 0)
            Swing();
        _winding = winding;
        if (swings && !_staff && _untilNext <= 0f && (flags & (MoveFlags.AttackHeld | MoveFlags.Swimming | MoveFlags.Climbing)) == MoveFlags.AttackHeld)
            Swing();
    }

    /// <summary>Starts a swing, unless one is under way. The next follows as long after this one as real attacks do.</summary>
    public void Swing()
    {
        _untilNext = SecondsBetweenSwings;
        // A weapon is up already.
        _swing = _weapon ? 0.6f : _swing > 0f ? _swing : 1f;
    }

    /// <summary>Puts something in the hand: a tool on a handle, or a lump of anything else.</summary>
    public void Hold(ushort? item, GameData data)
    {
        if (item == _held)
            return;
        _held = item;
        _weapon = _bow = _staff = false;
        _tool?.QueueFree();
        _tool = _tip = null;
        if (item is not { } index || index >= data.Items.Count)
            return;
        var kind = data.Items[index];
        _tool = new Node3D { Position = new Vector3(0.09f, -0.6f, 0) };
        _shoulder.AddChild(_tool);
        var color = Look.Material("cloth", ("color", new Color(kind.Color << 8 | 0xFF)));
        void Part(Mesh mesh, Material material, Vector3 at, Vector3 degrees = default) =>
            _tool.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, RotationDegrees = degrees });
        if (kind.Loads != null || kind.Bow is { Gun: true })
        {
            // Held along the arm once that points ahead, like a bow
            _bow = kind.Bow != null;
            var stock = Look.Material("cloth", ("color", new Color(0.42f, 0.29f, 0.19f)));
            Part(new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.028f, Height = 1.15f, RadialSegments = 8 }, Look.Material("cloth", ("color", new Color(0.3f, 0.31f, 0.34f))), new Vector3(0f, -0.62f, 0.05f));
            Part(new BoxMesh { Size = new Vector3(0.05f, 0.9f, 0.07f) }, stock, new Vector3(0f, -0.3f, 0f));
            Part(new BoxMesh { Size = new Vector3(0.05f, 0.32f, 0.14f) }, stock, new Vector3(0f, 0.25f, -0.04f), new Vector3(12f, 0f, 0f));
            Part(new BoxMesh { Size = new Vector3(0.06f, 0.06f, 0.06f) }, color, new Vector3(0.03f, -0.05f, 0.05f));
            return;
        }
        if (kind.Bow != null)
        {
            _bow = true;
            // Two limbs that bend back towards the archer, and a string between their ends. Upright once the arm points ahead.
            foreach (float side in new[] { -1f, 1f })
                Part(new CylinderMesh { TopRadius = 0.012f, BottomRadius = 0.025f, Height = 0.75f, RadialSegments = 6 }, color, new Vector3(0, -0.1f, side * 0.35f), new Vector3(side * 75f, 0, 0));
            Part(new CylinderMesh { TopRadius = 0.005f, BottomRadius = 0.005f, Height = 1.42f, RadialSegments = 4 }, Look.Material("cloth", ("color", new Color(0.9f, 0.88f, 0.8f))), new Vector3(0, 0.02f, 0), new Vector3(90, 0, 0));
            return;
        }
        if (kind.Spell != null)
        {
            // Used once for each press, so holding the button swings nothing.
            _staff = true;
            Part(new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.028f, Height = 1.5f, RadialSegments = 8 }, Look.Material("cloth", ("color", new Color(0.36f, 0.25f, 0.17f))), new Vector3(0f, 0f, -0.35f), new Vector3(-90f, 0f, 0f));
            Part(new SphereMesh { Radius = 0.1f, Height = 0.2f, RadialSegments = 8, Rings = 4 }, new StandardMaterial3D { AlbedoColor = new Color(kind.Color << 8 | 0xFF), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded }, new Vector3(0f, 0f, -1.15f));
            return;
        }
        if (kind.Grapple > 0)
        {
            // Thrown once for each press as well.
            _staff = true;
            Part(new TorusMesh { InnerRadius = 0.07f, OuterRadius = 0.12f, Rings = 14, RingSegments = 6 }, Look.Material("cloth", ("color", new Color(0.72f, 0.62f, 0.42f))), new Vector3(0f, -0.05f, 0.02f), new Vector3(0f, 0f, 90f));
            Part(new CylinderMesh { TopRadius = 0.015f, BottomRadius = 0.015f, Height = 0.28f, RadialSegments = 6 }, color, new Vector3(0f, 0f, -0.24f), new Vector3(-90f, 0f, 0f));
            for (int i = 0; i < 3; i++)
                Part(new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.014f, Height = 0.16f, RadialSegments = 5 }, color,
                    new Vector3(Mathf.Cos(i * Mathf.Tau / 3f) * 0.055f, Mathf.Sin(i * Mathf.Tau / 3f) * 0.055f, -0.33f), new Vector3(50f, 0f, i * 120f - 90f));
            return;
        }
        if (kind.Weapon is { } weapon)
        {
            _weapon = true;
            var wood = Look.Material("cloth", ("color", new Color(0.42f, 0.29f, 0.19f)));
            if (weapon.TwoHanded)
            {
                Part(new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.025f, Height = 2.2f, RadialSegments = 8 }, wood, new Vector3(0, 0, -0.6f), new Vector3(-90, 0, 0));
                Part(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.06f, Height = 0.32f, RadialSegments = 4 }, color, new Vector3(0, 0, -1.8f), new Vector3(-90, 0, 0));
            }
            else if (weapon.Crush > 1f)
            {
                Part(new CylinderMesh { TopRadius = 0.09f, BottomRadius = 0.03f, Height = 0.95f, RadialSegments = 8 }, color, new Vector3(0, 0, -0.4f), new Vector3(-90, 0, 0));
            }
            else
            {
                Part(new BoxMesh { Size = new Vector3(0.03f, 0.09f, 0.95f) }, color, new Vector3(0, 0, -0.62f));
                Part(new BoxMesh { Size = new Vector3(0.05f, 0.26f, 0.05f) }, wood, new Vector3(0, 0, -0.14f));
                Part(new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 0.24f, RadialSegments = 8 }, wood, Vector3.Zero, new Vector3(-90, 0, 0));
            }
            return;
        }
        if (kind.Tool == ToolKind.None)
        {
            Part(new BoxMesh { Size = new Vector3(0.18f, 0.18f, 0.3f) }, color, new Vector3(0, -0.05f, -0.1f));
            return;
        }
        if (kind.Tool == ToolKind.Rod)
        {
            // Points up and ahead, whatever the arm does with other tools.
            Part(new CylinderMesh { TopRadius = 0.008f, BottomRadius = 0.022f, Height = 2.4f, RadialSegments = 6 }, color, new Vector3(0, 0.45f, -0.95f), new Vector3(-65, 0, 0));
            _tip = new Node3D { Position = new Vector3(0, 0.96f, -2.03f) };
            _tool.AddChild(_tip);
            return;
        }
        Part(new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.025f, Height = 0.8f, RadialSegments = 8 },
            Look.Material("cloth", ("color", new Color(0.42f, 0.29f, 0.19f))), new Vector3(0, 0, -0.25f), new Vector3(-90, 0, 0));
        var (size, at) = kind.Tool switch
        {
            ToolKind.Axe => (new Vector3(0.05f, 0.24f, 0.17f), new Vector3(0, -0.1f, -0.58f)),
            ToolKind.Pick => (new Vector3(0.05f, 0.56f, 0.07f), new Vector3(0, 0, -0.6f)),
            ToolKind.Shovel => (new Vector3(0.2f, 0.03f, 0.26f), new Vector3(0, 0, -0.74f)),
            _ => (new Vector3(0.12f, 0.24f, 0.12f), new Vector3(0, 0, -0.58f)),
        };
        Part(new BoxMesh { Size = size }, color, at);
    }

    private Node3D? _tip;
    /// <summary>The end of the fishing rod in hand, or null.</summary>
    public Vector3? RodTip => _tip?.GlobalPosition;

    private ushort? _carried;
    private Node3D? _load;

    /// <summary>Puts something large on the right shoulder.</summary>
    public void Carry(ushort? item, GameData data)
    {
        if (item == _carried)
            return;
        _carried = item;
        _load?.QueueFree();
        _load = null;
        if (item is not { } index || index >= data.Items.Count)
            return;
        _load = CartModel.Large(data.Items[index], data);
        _load.Position = new Vector3(0.38f, 1.62f, 0);
        _body.AddChild(_load);
    }

    private (ushort? Head, ushort? Body, ushort? Arm) _worn;
    private readonly List<Node3D> _clothes = [];

    /// <summary>Shows what is worn: a hat with a wide brim, and a cloak with a thick collar.</summary>
    public void Wear(ushort? head, ushort? body, ushort? arm, GameData data)
    {
        if (_worn == (head, body, arm))
            return;
        _worn = (head, body, arm);
        _shield?.QueueFree();
        _shield = null;
        if (arm is { } shield && shield < data.Items.Count)
            _left.AddChild(_shield = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.36f, BottomRadius = 0.36f, Height = 0.05f }, MaterialOverride = Look.Material("cloth", ("color", new Color(data.Items[shield].Color << 8 | 0xFF))),
                Position = new Vector3(-0.17f, -0.45f, 0), RotationDegrees = new Vector3(0, 0, 90),
            });
        foreach (var old in _clothes)
            old.QueueFree();
        _clothes.Clear();
        void Part(ushort item, Mesh mesh, Vector3 at, Vector3 degrees = default)
        {
            var part = new MeshInstance3D { Mesh = mesh, MaterialOverride = Look.Material("cloth", ("color", new Color(data.Items[item].Color << 8 | 0xFF))), Position = at, RotationDegrees = degrees };
            _body.AddChild(part);
            _clothes.Add(part);
        }
        if (head is { } cap && cap < data.Items.Count && data.Items[cap].Armor > 0f)
            Part(cap, new SphereMesh { Radius = 0.27f, Height = 0.34f, IsHemisphere = true }, new Vector3(0, 1.62f, 0.05f));
        else if (head is { } hat && hat < data.Items.Count)
        {
            Part(hat, new CylinderMesh { TopRadius = 0.44f, BottomRadius = 0.5f, Height = 0.04f }, new Vector3(0, 1.74f, 0.02f), new Vector3(-6, 0, 0));
            Part(hat, new CylinderMesh { TopRadius = 0.13f, BottomRadius = 0.25f, Height = 0.22f }, new Vector3(0, 1.85f, 0.03f), new Vector3(-6, 0, 0));
        }
        if (body is { } vest && vest < data.Items.Count && data.Items[vest].Armor > 0f)
            Part(vest, new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.32f, Height = 0.6f }, new Vector3(0, 1.12f, 0));
        else if (body is { } cloak && cloak < data.Items.Count)
        {
            Part(cloak, new CylinderMesh { TopRadius = 0.27f, BottomRadius = 0.48f, Height = 1.1f }, new Vector3(0, 0.88f, 0.13f), new Vector3(-6, 0, 0));
            Part(cloak, new TorusMesh { InnerRadius = 0.16f, OuterRadius = 0.36f }, new Vector3(0, 1.4f, 0.03f), new Vector3(-8, 0, 0));
        }
    }

    public void Flash() => _flash = 1f;

    public override void _Process(double delta)
    {
        (_mount as HorseModel)?.Step((float)delta, graze: false);
        (_mount as FlyerModel)?.Step((float)delta, _stands, Bucks);
        (_mount as BoatModel)?.Step((float)delta, rowed: true);
        // Up over the shoulder, then down hard.
        // A bow is held out in front instead.
        float rest = _held == null || _bow ? 0f : 0.45f, high = _bow ? 1.55f : 2.5f, done = 1f - _swing;
        _raised = Mathf.MoveToward(_raised, _winding ? 1f : 0f, (float)delta * 8f);
        _guard = Mathf.MoveToward(_guard, _guarding ? 1f : 0f, (float)delta * 10f);
        // Behind the shield if there is one, or else with the weapon across the chest.
        _left.Rotation = new Vector3(_bow ? _raised * 1.35f : _shield != null ? _guard * 1.35f : _guard * 0.9f, _bow ? -_raised * 0.6f : _shield != null ? -_guard * 1.1f : 0f, 0);
        float across = _shield == null ? _guard : 0f;
        _shoulder.Rotation = new Vector3(_swing <= 0f ? Mathf.Lerp(Mathf.Lerp(rest, high, _raised), 1.1f, across) : done < 0.4f ? Mathf.Lerp(rest, 2.5f, done / 0.4f) : Mathf.Lerp(2.5f, 0.5f, Mathf.Min(1f, (done - 0.4f) / 0.3f)), across * 1.1f, 0);
        // Both hands on the bar
        if (_glider != null)
            _left.Rotation = _shoulder.Rotation = new Vector3(2.7f, 0, 0);
        _swing = Mathf.MoveToward(_swing, 0f, (float)delta / SwingSeconds);
        _untilNext -= (float)delta;
        if (_flash <= 0f)
            return;
        _flash = Mathf.MoveToward(_flash, 0f, (float)delta * 3f);
        _tunic.SetShaderParameter("flash", _flash);
    }
}
