using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws the animals nearby, each where it was at the moment that everything else is shown.</summary>
public partial class CreatureField(ClientSession session) : Node3D
{
    private sealed class View
    {
        public required Node3D Node, Body;
        public required CreatureKind Kind;
        public float Walked, Flash, Turn;
        public Vector3 Last;
    }

    private readonly Dictionary<uint, View> _views = [];
    private readonly List<(Node3D Node, float Age)> _falling = [];

    public CreatureField() : this(null!) { }

    public override void _Ready()
    {
        session.CreatureGone += OnGone;
        session.CreatureHurt += OnHurt;
    }

    public override void _ExitTree()
    {
        session.CreatureGone -= OnGone;
        session.CreatureHurt -= OnHurt;
    }

    private void OnHurt(uint id)
    {
        if (_views.TryGetValue(id, out var view))
            view.Flash = 1f;
    }

    private void OnGone(uint id, bool killed)
    {
        if (!_views.Remove(id, out var view))
            return;
        if (killed)
            _falling.Add((view.Node, 0f));
        else
            view.Node.QueueFree();
    }

    /// <param name="tick">The moment to show, a little in the past.</param>
    public void Draw(double tick, float delta)
    {
        if (session.Terrain is not { } ground)
            return;
        foreach (var c in session.Creatures.Values)
        {
            if (!_views.TryGetValue(c.Id, out var view))
            {
                var body = CreatureModel.Create(c.Kind);
                var node = new Node3D();
                node.AddChild(body);
                AddChild(node);
                _views[c.Id] = view = new View { Node = node, Body = body, Kind = c.Kind, Turn = c.Trail.LegAt(tick).Facing };
            }
            var leg = c.Trail.LegAt(tick);
            var at = leg.At(tick);
            var place = new Vector3(at.X, ground.StandingHeightAt(at.X, at.Y), at.Y);
            bool moving = leg.Speed > 0f && !leg.Over(tick) && tick >= leg.Start, runs = leg.Speed > 3f;
            view.Walked = moving ? view.Walked + view.Last.DistanceTo(place) : 0f;
            view.Last = place;
            view.Turn = Mathf.LerpAngle(view.Turn, leg.Facing, Mathf.Min(1f, delta * 12f));
            view.Node.Position = place;
            view.Node.Rotation = new Vector3(0, view.Turn, 0);
            float stride = c.Kind == CreatureKind.Rabbit ? runs ? 1.6f : 0.7f : 0.5f;
            float hop = moving ? Mathf.Abs(Mathf.Sin(view.Walked / stride * Mathf.Pi)) : 0f;
            float high = c.Kind == CreatureKind.Rabbit ? runs ? 0.32f : 0.14f : runs ? 0.12f : 0.03f;
            // Someone standing still eats, or looks up now and then.
            float graze = moving ? 0f : Mathf.Max(0f, Mathf.Sin((float)tick / 22f + c.Id)) * 0.35f;
            view.Body.Position = new Vector3(0, hop * high, 0);
            view.Body.Rotation = new Vector3(moving ? (hop - 0.5f) * (c.Kind == CreatureKind.Rabbit ? 0.35f : 0.12f) : -graze, 0, 0);
            view.Flash = Mathf.MoveToward(view.Flash, 0f, delta * 4f);
            view.Body.Scale = Vector3.One * (1f - 0.25f * view.Flash);
        }
        // Whatever was killed rolls onto its side, then disappears.
        for (int i = _falling.Count - 1; i >= 0; i--)
        {
            var (node, age) = _falling[i];
            age += delta;
            node.Rotation = node.Rotation with { Z = Mathf.Min(1f, age * 5f) * Mathf.Pi / 2f };
            _falling[i] = (node, age);
            if (age < 0.7f)
                continue;
            node.QueueFree();
            _falling.RemoveAt(i);
        }
    }
}
