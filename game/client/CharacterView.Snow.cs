using System;
using System.Collections.Generic;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Bending down for snow, pressing it into a ball, and the snow that sticks to whoever is hit by one.</summary>
public partial class CharacterView
{
    private const float ScoopSeconds = (float)Snowball.Ticks / Shared.SimConfig.TickRate, SticksFor = 14f;
    /// <summary>How far into it they are, from 0 to 1, or less if they don't.</summary>
    private float _scoop = -1f;
    /// <summary>Where the ball lies in the hand.</summary>
    private static readonly Vector3 BallAt = new(0f, -0.065f, -0.05f);
    private bool _hadBall, _snowball;
    private readonly List<(MeshInstance3D Lump, float Size, float Age)> _lumps = [];
    private Node3D? _snowyHead, _snowyChest;

    /// <summary>How deep they are bent just now.</summary>
    private float Stooped => _scoop < 0f ? 0f : Mathf.SmoothStep(0f, 0.32f, _scoop) * (1f - Mathf.SmoothStep(0.45f, 0.9f, _scoop));

    /// <summary>They bend down and form a snowball with both hands.</summary>
    public void Scoop()
    {
        if (_scoop >= 0f || _down)
            return;
        (_scoop, _hadBall) = (0f, _snowball);
        if (IsInsideTree())
            Sounds.At("step-snow", GlobalPosition + Vector3.Up * 0.2f, 4f, 0.85f);
    }

    /// <summary>Lowers the whole body. Comes right after everything else that moves it as one.</summary>
    private void Dip(float delta)
    {
        if (_scoop < 0f)
            return;
        float before = _scoop;
        _scoop += delta / ScoopSeconds;
        if (before < 0.5f && _scoop >= 0.5f && IsInsideTree())
            Sounds.At("step-snow", GlobalPosition + Vector3.Up, 0f, 1.35f);
        if (_scoop >= 1f || _down)
            _scoop = -1f;
        _lean.Position += new Vector3(0f, -0.42f * Stooped * _size * _grown, 0f);
    }

    /// <summary>Knees bend, the back too, and both hands go down into the snow and then press it together. Comes after everything else that moves arms and legs.</summary>
    private void FormSnow()
    {
        if (_tool != null && _snowball)
            // It grows between the hands.
            _tool.Scale = Vector3.One * (_scoop < 0f || _hadBall ? 1f : Mathf.Max(0.01f, Mathf.SmoothStep(0.3f, 0.7f, _scoop)));
        if (_scoop < 0f)
            return;
        float low = Stooped, arms = Mathf.SmoothStep(0f, 0.2f, _scoop) * (1f - Mathf.SmoothStep(0.72f, 1f, _scoop)), press = Mathf.SmoothStep(0.4f, 0.65f, _scoop);
        foreach (var (hip, knee, foot, side) in new[] { (_leftHip, _leftKnee, _leftFoot, -1f), (_rightHip, _rightKnee, _rightFoot, 1f) })
        {
            // The feet stay where they were before the body sank, flat on the ground.
            Grasp(hip, knee, foot, _body.PoseOf(foot).Origin + new Vector3(0f, 0.42f * low, 0f), new Vector3(side * 0.35f, 0f, -1f), 0f);
            _body.Straighten(foot, low);
        }
        _body.Turn(_chest, new Quaternion(Vector3.Right, -0.85f * low));
        _body.Turn(_skull, new Quaternion(Vector3.Right, 0.35f * low));
        // Small round movements of the hands around the ball
        float rubs = Mathf.Sin(_scoop * 34f) * 0.025f * press;
        foreach (var (arm, elbow, hand, side) in new[] { (_leftArm, _leftElbow, _leftHand, -1f), (_rightArm, _rightElbow, _rightHand, 1f) })
        {
            Vector3 down = new(side * 0.13f, 0.5f, -0.5f), together = new(side * (0.085f + 0.01f * press), 1.12f + side * rubs, -0.34f - side * rubs);
            Grasp(arm, elbow, hand, _body.PoseOf(hand).Origin.Lerp(down.Lerp(together, press), arms), (_body.PoseOf(elbow).Origin - _body.PoseOf(arm).Origin).Normalized().Lerp(new Vector3(side * 0.9f, -0.4f, 0.4f), arms), 0f);
        }
        Hand(_grip, _rightElbow, _rightHand, _gripTurn, _rightShare, 0.07f);
        // What becomes the ball is between both hands, and stays in the right one.
        if (_snowball)
            _grip.Position = _grip.Position.Lerp((_body.PoseOf(_leftHand).Origin + _body.PoseOf(_rightHand).Origin) / 2f + new Vector3(0f, 0f, -0.05f) - _grip.Basis * BallAt, arms * press);
    }

    /// <summary>One hit them. Some of it sticks to them for a while.</summary>
    /// <param name="at">Where, in the world.</param>
    public void Snowed(Vector3 at)
    {
        var from = ToLocal(at);
        bool head = from.Y > 1.5f * _size * _grown;
        var on = head ? _snowyHead ??= _body.Attach(_skull) : _snowyChest ??= _body.Attach(_chest);
        float turn = Mathf.Atan2(from.X, from.Z);
        for (int i = 0; i < 5; i++)
        {
            float around = turn + (GD.Randf() - 0.5f) * 1.1f, size = 0.035f + 0.045f * GD.Randf();
            // As they stand at rest, which is how attached things are placed.
            var place = head ? new Vector3(Mathf.Sin(around) * 0.105f, 1.66f + (GD.Randf() - 0.4f) * 0.14f, Mathf.Cos(around) * 0.115f - 0.02f)
                : new Vector3(Mathf.Sin(around) * 0.17f, Mathf.Clamp(from.Y / (_size * _grown), 1.05f, 1.42f) + (GD.Randf() - 0.5f) * 0.2f, Mathf.Cos(around) * 0.125f);
            var lump = new MeshInstance3D { Mesh = Lump, Position = place, Basis = new Basis(Vector3.Up, around), Scale = Vector3.One * 0.01f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            on.AddChild(lump);
            _lumps.Add((lump, size, 0f));
        }
        while (_lumps.Count > 40)
            Drop(0);
    }

    /// <summary>Flat, as something soft that was thrown against them.</summary>
    private static readonly Mesh Lump = new SphereMesh { Radius = 1f, Height = 1.1f, RadialSegments = 7, Rings = 4, Material = Art.Arts.Stuff("ground-snow", new Color(1.15f, 1.18f, 1.25f), 0.5f) };

    private void Drop(int which)
    {
        _lumps[which].Lump.QueueFree();
        _lumps.RemoveAt(which);
    }

    /// <summary>It melts away slowly.</summary>
    private void Thaw(float delta)
    {
        for (int i = _lumps.Count - 1; i >= 0; i--)
        {
            var (lump, size, age) = _lumps[i];
            age += delta;
            if (age > SticksFor)
            {
                Drop(i);
                continue;
            }
            _lumps[i] = (lump, size, age);
            lump.Scale = new Vector3(1f, 1f, 0.45f) * MathF.Max(0.001f, size * Mathf.SmoothStep(0f, 0.08f, age) * (1f - Mathf.SmoothStep(SticksFor * 0.35f, SticksFor, age)));
        }
    }
}
