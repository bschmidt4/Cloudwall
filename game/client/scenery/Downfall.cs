using System;
using Cloudwall.Game.World;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

public enum FallKind { Rain, Snow, Sand, Ash }

/// <summary>Rain, snow, sand and ash around the camera. It stops at roofs and trees, just as the server has it.</summary>
public partial class Downfall : MultiMeshInstance3D
{
    private const int Drops = 7000, Side = 32, LooksPerFrame = 64;
    private const float Above = 25f, Below = 20f;
    private static readonly Vector3 Box = new(28f, 18f, 28f);

    private readonly float[] _tops = new float[Side * Side];
    private readonly byte[] _bytes = new byte[Side * Side * sizeof(float)];
    private readonly PhysicsRayQueryParameters3D _down = new() { CollisionMask = GodotCollision.WorldLayer | GodotCollision.ShipLayer };
    private readonly ShaderMaterial _material = Look.Material("downfall", ("box", Box));
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private Vector3 _moved;
    private int _next;
    private bool _known;

    public override void _Ready()
    {
        var random = new Random(7);
        var mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = new QuadMesh { Size = Vector2.One, Material = _material }, InstanceCount = Drops };
        for (int i = 0; i < Drops; i++)
        {
            mesh.SetInstanceTransform(i, Transform3D.Identity);
            // The last number decides how heavy it must rain for this drop to fall.
            mesh.SetInstanceCustomData(i, new Color(random.NextSingle(), random.NextSingle(), random.NextSingle(), (i + 0.5f) / Drops));
        }
        Multimesh = mesh;
        CastShadow = ShadowCastingSetting.Off;
        // The shader puts everything around the camera, and so does this. It is then drawn last, in front of any water.
        TopLevel = true;
        CustomAabb = new Aabb(-Box, Box * 2f);
        _image = Image.CreateEmpty(Side, Side, false, Image.Format.Rf);
        _material.SetShaderParameter("tops", _texture = ImageTexture.CreateFromImage(_image));
        Visible = false;
    }

    /// <param name="crown">The top of the leafy tree above a place, or null. Leaves keep off ordinary rain.</param>
    /// <param name="light">How much light there is.</param>
    public void Show(Camera3D camera, in SkyState sky, FallKind kind, Func<System.Numerics.Vector3, float?>? crown, Vector3 light, float delta)
    {
        float amount = kind == FallKind.Sand ? sky.Sand : kind == FallKind.Ash ? sky.Ash : sky.Falling;
        Visible = amount > 0.01f;
        Ripples.Rain = Visible && kind == FallKind.Rain ? amount : 0f;
        if (!Visible)
        {
            _known = false;
            return;
        }
        Vector3 speed = kind switch
        {
            FallKind.Snow => new Vector3(1f + 4f * sky.Wind + 9f * sky.Frost, -1.6f - sky.Wind, 0.6f + 1.5f * sky.Wind + 4f * sky.Frost),
            FallKind.Sand => new Vector3(SkyState.WindWay.X, -0.05f, SkyState.WindWay.Y) * 20f,
            FallKind.Ash => new Vector3(0.7f, -1.1f, 0.3f),
            _ => new Vector3(5f * sky.Wind, -13f, 2.2f * sky.Wind),
        };
        _moved = (_moved + speed * delta).PosMod(Box);
        Vector3 at = GlobalPosition = camera.GlobalPosition;
        // Everything at once when it starts, then a few in each frame.
        for (int i = _known ? LooksPerFrame : Side * Side; i > 0; i--)
            LookUp(_next = (_next + 1) % (Side * Side), at, kind == FallKind.Rain && sky.Falling <= SkyState.Heavy ? crown : null);
        _known = true;
        Buffer.BlockCopy(_tops, 0, _bytes, 0, _bytes.Length);
        _image.SetData(Side, Side, false, Image.Format.Rf, _bytes);
        _texture.Update(_image);
        _material.SetShaderParameter("around", at);
        _material.SetShaderParameter("moved", _moved);
        _material.SetShaderParameter("speed", speed);
        _material.SetShaderParameter("amount", amount);
        _material.SetShaderParameter("snow", kind is FallKind.Snow or FallKind.Ash ? 1f : 0f);
        _material.SetShaderParameter("tint", kind switch { FallKind.Snow => new Vector3(0.95f, 0.97f, 1f), FallKind.Sand => new Vector3(0.78f, 0.58f, 0.36f), FallKind.Ash => new Vector3(0.36f, 0.34f, 0.34f), _ => new Vector3(0.72f, 0.80f, 0.88f) });
        _material.SetShaderParameter("dense", kind == FallKind.Sand ? 0.6f : 0.38f);
        _material.SetShaderParameter("flake", 0.035f + 0.02f * sky.Frost);
        _material.SetShaderParameter("light", light);
    }

    /// <summary>Finds out how high the highest thing is over one square meter. Which one the number means depends on where the camera is.</summary>
    private void LookUp(int index, Vector3 at, Func<System.Numerics.Vector3, float?>? crown)
    {
        static int Nearest(int part, float middle)
        {
            int from = Mathf.FloorToInt(middle) - Side / 2;
            return from + Mathf.PosMod(part - from, Side);
        }
        float x = Nearest(index % Side, at.X) + 0.5f, z = Nearest(index / Side, at.Z) + 0.5f;
        (_down.From, _down.To) = (new Vector3(x, at.Y + Above, z), new Vector3(x, at.Y - Below, z));
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(_down);
        float top = hit.Count > 0 ? hit["position"].AsVector3().Y : at.Y - Below;
        if (crown?.Invoke(new System.Numerics.Vector3(x, top, z)) is { } leaves)
            top = MathF.Max(top, leaves);
        _tops[index] = top;
    }
}
