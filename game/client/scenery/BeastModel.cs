using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>
/// An animal that looks along -Z. Those that walk like dogs have bones and clips. The legs and heads of all others are moved by their shader.
/// </summary>
public partial class BeastModel : Node3D
{
    /// <param name="Neck">Where its neck begins: how high, how far along, and over what length it bends.</param>
    /// <param name="Hip">Below this its legs swing.</param>
    /// <param name="Stride">How far it gets with one step of each leg.</param>
    private readonly record struct Shape(string Model, Vector3 Neck, float Hip, float Apart, float Pairs, float Tail, float Stride, float Swing);

    private static Shape ShapeOf(CreatureKind kind) => kind switch
    {
        CreatureKind.Lizard => new("lizard", new(0.55f, -0.55f, 0.4f), 0.36f, 0.16f, 0.95f, 0.4f, 1.1f, 0.55f),
        CreatureKind.Scorpion => new("scorpion", new(0.3f, -0.3f, 0.3f), 0.3f, 0.22f, 0.22f, 50f, 0.6f, 0.5f),
        CreatureKind.Toad => new("toad", new(0.42f, -0.2f, 0.5f), 0.22f, 0.3f, 0.7f, 50f, 1.2f, 0.6f),
        CreatureKind.Fowl => new("fowl", new(0.4f, -0.08f, 0.16f), 0.26f, 0f, 9f, 50f, 0.3f, 0.7f),
        _ => new("crawler", new(0.3f, -0.35f, 0.3f), 0.32f, 0.25f, 0.25f, 50f, 0.5f, 0.5f),
    };

    private static readonly Dictionary<CreatureKind, Material> Known = [];

    private readonly Puppet? _bones;
    private readonly MeshInstance3D? _whole;
    private readonly Shape _shape;
    private readonly int _neck = -1, _head = -1;
    private readonly float _walks = 1f, _runs = 1f;
    private float _walked, _swing, _pace;

    public BeastModel() : this(CreatureKind.Wolf) { }

    public BeastModel(CreatureKind kind)
    {
        // How fast its paws move over the ground in each clip
        (string? model, _walks, _runs) = kind switch
        {
            CreatureKind.Wolf => ("wolf", 1.1f, 5.2f), CreatureKind.Boar => ("boar", 0.9f, 4.2f), CreatureKind.Bear => ("bear", 1.4f, 5.6f), CreatureKind.Cat => ("cat", 1.3f, 5.8f), CreatureKind.Rabbit => ("rabbit", 0.5f, 3f),
            _ => (null, 1f, 1f),
        };
        if (model != null)
        {
            AddChild(_bones = new Puppet(model, model + "-rig"));
            (_neck, _head) = (_bones.Bone("neck1"), _bones.Bone("head"));
            return;
        }
        _shape = ShapeOf(kind);
        var mesh = Arts.Mesh(_shape.Model);
        if (!Known.TryGetValue(kind, out var skin))
            Known[kind] = skin = Look.Material("beast", ("picture", ((ShaderMaterial)mesh.SurfaceGetMaterial(0)).GetShaderParameter("picture")), ("neck", _shape.Neck), ("hip", _shape.Hip), ("apart", _shape.Apart),
                ("pairs", _shape.Pairs), ("tail", _shape.Tail));
        AddChild(_whole = new MeshInstance3D { Mesh = mesh, MaterialOverride = skin, ExtraCullMargin = 0.4f });
    }

    /// <summary>Whether it has clips for every way of moving, so that nothing else has to make it bob up and down.</summary>
    public bool Bones => _bones != null;

    /// <param name="speed">In meters per second.</param>
    /// <param name="runs">Whether it is in a hurry.</param>
    /// <param name="nod">How far its head is up.</param>
    /// <param name="turn">How far it looks to the left.</param>
    public void Step(float delta, float speed, bool runs, float nod, float turn = 0f)
    {
        _pace = Mathf.Lerp(_pace, speed, 1f - Mathf.Exp(-14f * delta));
        if (_bones != null)
        {
            if (_pace < 0.15f)
                _bones.Play("idle");
            else if (runs)
                _bones.Play("run", Mathf.Clamp(_pace / _runs, 0.6f, 2.2f));
            else
                _bones.Play("walk", Mathf.Clamp(_pace / _walks, 0.5f, 2.4f));
            _bones.Step(delta);
            var by = new Quaternion(Vector3.Up, turn * 0.5f) * new Quaternion(Vector3.Right, nod * 0.5f);
            _bones.Turn(_neck, by);
            _bones.Turn(_head, by);
            return;
        }
        _walked += speed * delta / _shape.Stride * Mathf.Pi;
        _swing = Mathf.MoveToward(_swing, speed > 0.05f ? _shape.Swing : 0f, delta * 4f);
        _whole!.SetInstanceShaderParameter("nod", new Vector2(nod, turn));
        _whole.SetInstanceShaderParameter("gait", new Vector3(_walked % Mathf.Tau, _swing, 0f));
    }

    public void Flash(float flash)
    {
        _bones?.Shade("flash", flash);
        _whole?.SetInstanceShaderParameter("flash", flash);
    }
}
