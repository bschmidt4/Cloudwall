using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>The ropes that people hang from, and what the grapple in hand could hold on to.</summary>
public partial class RopeField(ClientSession session, ChargeField effects, GodotCollision solid) : Node3D
{
    private sealed class Rope
    {
        public required MeshInstance3D Line, Hook;
        /// <summary>How much of its way the hook has flown, for the eye only.</summary>
        public float Flown;
        public (ushort Frame, NVector3 At) Tied;
    }

    private static readonly Material Hemp = Look.Material("cloth", ("color", new Color(0.72f, 0.62f, 0.42f)));
    private static readonly Material Iron = Look.Material("cloth", ("color", new Color(0.4f, 0.42f, 0.46f)));
    private static readonly Lazy<AudioStreamWav> Clang = new(() => ChargeField.Sound(0.5f, false, t =>
        0.3f * (MathF.Sin(MathF.Tau * 1240f * t) + 0.6f * MathF.Sin(MathF.Tau * 1987f * t) + 0.4f * MathF.Sin(MathF.Tau * 2710f * t)) * MathF.Min(1f, t * 400f) * MathF.Exp(-t * 13f)));

    private readonly Dictionary<uint, Rope> _ropes = [];

    public RopeField() : this(null!, null!, null!) { }

    /// <summary>What the buttons do now, or nothing.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>Whether a hook would hold on to what the player looks at.</summary>
    public bool Holds { get; private set; }
    public int Shown => _ropes.Count;

    public void Aim(in MoveState me, float yaw, float pitch)
    {
        (Holds, Prompt) = (false, "");
        if (me.Grapple == 0 || session.Settling || me.Down > 0 || me.Burden != Burden.None)
            return;
        if (me.Rope > 0f)
        {
            Prompt = me.Grounded ? "Hold the left button: be pulled in. Space: let go of the rope" : "Hold the left button: be pulled in. Ctrl: climb down. Space: jump off";
            Holds = true;
            return;
        }
        if (!Locomotion.CanThrow(me))
        {
            Prompt = "You are out of breath";
            return;
        }
        Holds = Locomotion.HookFrom(session.Here, yaw, pitch, me.Grapple, solid) != null;
        Prompt = Holds ? "Click: throw the hook" : "Look at rock or wood to throw the hook at";
    }

    /// <param name="tick">The moment that islands are drawn at.</param>
    public void Draw(double tick, Func<uint, CharacterView?> person, double delta)
    {
        var me = session.Predicted;
        Show(session.LocalId, me.Rope > 0f ? (me.HookFrame, me.Hook) : null, tick, person, (float)delta);
        foreach (var (id, other) in session.Entities)
            Show(id, other.Rope, tick, person, (float)delta);
        foreach (uint gone in _ropes.Keys.Where(id => id != session.LocalId && !session.Entities.ContainsKey(id)).ToList())
            Remove(gone);
    }

    private void Show(uint id, (ushort Frame, NVector3 At)? tied, double tick, Func<uint, CharacterView?> person, float delta)
    {
        if (tied is not { } to || person(id) is not { } view)
        {
            Remove(id);
            return;
        }
        Vector3 end = (session.Frames.PositionAt(to.Frame, tick) + to.At).ToGodot(), hand = view.Position + new Vector3(0f, 1.15f, 0f) - view.Basis.Z * 0.3f + view.Basis.X * 0.2f;
        if (!_ropes.TryGetValue(id, out var rope))
        {
            _ropes[id] = rope = new Rope
            {
                Line = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.022f, Height = 1f, RadialSegments = 6, Rings = 1 }, MaterialOverride = Hemp },
                Hook = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.09f, Height = 0.18f, RadialSegments = 8, Rings = 4 }, MaterialOverride = Iron },
            };
            AddChild(rope.Line);
            AddChild(rope.Hook);
        }
        // A small correction is not another throw.
        if (rope.Tied.Frame != to.Frame || NVector3.Distance(rope.Tied.At, to.At) > 0.5f)
            rope.Flown = 0f;
        rope.Tied = to;
        float far = hand.DistanceTo(end), before = rope.Flown;
        rope.Flown = Mathf.Min(1f, rope.Flown + delta * 70f / Mathf.Max(far, 1f));
        if (before < 1f && rope.Flown >= 1f)
            effects.Play(Clang.Value, end, 10f, 70f);
        end = hand.Lerp(end, rope.Flown);
        Vector3 way = end - hand;
        rope.Hook.Position = end;
        rope.Line.Visible = way.Length() > 0.05f;
        if (!rope.Line.Visible)
            return;
        Vector3 up = way.Normalized(), side = up.Cross(Mathf.Abs(up.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
        rope.Line.Transform = new Transform3D(new Basis(side, way, side.Cross(up)), hand + way / 2f);
    }

    private void Remove(uint id)
    {
        if (!_ropes.Remove(id, out var rope))
            return;
        rope.Line.QueueFree();
        rope.Hook.QueueFree();
    }
}
