using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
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
        public Node3D? Front;
        /// <summary>How far each part has turned, and how much it is upside down.</summary>
        public float Pitch, Nod, Over;
        /// <summary>How far it has crouched, in meters.</summary>
        public float Low;
        public required CreatureKind Kind;
        public float Walked, Flash, Turn;
        public Vector3 Last;
        /// <summary>Whether someone with a weapon has swung it already.</summary>
        public bool Struck;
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

    private void OnHurt(uint id, bool guarded)
    {
        // Whatever its claws stop doesn't make it flinch.
        if (!guarded && _views.TryGetValue(id, out var view))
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

    /// <summary>Those who walk the roads look like players, but dress alike.</summary>
    private CharacterView Person(CreatureKind kind)
    {
        // The clothes of hostile people are dark red, like their banners.
        var person = new CharacterView(kind switch
        {
            CreatureKind.Guard => new Color(0.36f, 0.4f, 0.48f), CreatureKind.Bandit or CreatureKind.Chief => CampModel.Red, CreatureKind.Archer => CampModel.Red.Lerp(new Color(0.2f, 0.17f, 0.12f), 0.45f), _ => new Color(0.82f, 0.6f, 0.2f),
        }, "");
        ushort? Of(string id) => session.Data.Find(id)?.Index;
        var (held, head, body, arm) = kind switch
        {
            CreatureKind.Guard => ("iron_sword", "iron_cap", "hide_vest", "wooden_shield"), CreatureKind.Bandit => ("stone_sword", "", "hide_vest", ""), CreatureKind.Archer => ("bow", "", "", ""),
            CreatureKind.Chief => ("iron_sword", "iron_cap", "iron_vest", "iron_shield"), _ => ("", "straw_hat", "fur_cloak", ""),
        };
        person.Hold(Of(held), session.Data);
        person.Wear(Of(head), Of(body), Of(arm), session.Data);
        return person;
    }

    private static HorseModel Mule()
    {
        var mule = new HorseModel(2, saddle: false);
        mule.Load();
        return mule;
    }

    /// <summary>What it is about to do has to be clear at a glance, since that is all a player has to go by.</summary>
    private static void Pose(View view, in Leg leg, double tick, bool moving, bool runs, float delta)
    {
        float since = Mathf.Max(0f, (float)(tick - leg.Start) * SimConfig.TickDelta), shake = 0f, roll = 0f, back = 0f;
        // The body leans back and the head goes up with positive numbers.
        var (pitch, nod) = (view.Kind, leg.Stance) switch
        {
            (CreatureKind.Bear, Stance.Warns) => (0.5f, 0.3f),
            (CreatureKind.Bear, Stance.Readies) => (0.95f, 0.1f),
            (CreatureKind.Bear, Stance.Strikes) => (-0.15f, -0.5f),
            (CreatureKind.Boar, Stance.Readies) => (-0.12f, -0.7f),
            (CreatureKind.Boar, Stance.Strikes) => (-0.05f, moving ? -0.6f : 0.5f),
            (CreatureKind.Wolf, Stance.Warns) => (-0.05f, -0.35f),
            (CreatureKind.Wolf, Stance.Readies) => (0.22f, -0.35f),
            (CreatureKind.Wolf, Stance.Strikes) => (moving ? 0.15f : -0.1f, 0.4f),
            (CreatureKind.Scorpion, Stance.Guards) => (0f, 0.75f),
            (CreatureKind.Scorpion, Stance.Warns) => (0.1f, 0.95f),
            // The tail comes over its head.
            (CreatureKind.Scorpion, Stance.Readies) => (0.35f, 0.3f),
            (CreatureKind.Scorpion, Stance.Strikes) => (-0.6f, -0.2f),
            (CreatureKind.Cat, Stance.Lurks) => (0f, -0.15f),
            (CreatureKind.Cat, Stance.Warns) => (-0.05f, 0.25f),
            (CreatureKind.Cat, Stance.Readies) => (-0.1f, -0.1f),
            (CreatureKind.Cat, Stance.Strikes) => (moving ? 0.35f : -0.1f, 0.2f),
            // It opens wide before its tongue comes out.
            (CreatureKind.Toad, Stance.Warns) => (0.25f, 0.2f),
            (CreatureKind.Toad, Stance.Readies) => (0.5f, 0.35f),
            (CreatureKind.Toad, Stance.Strikes) => (-0.25f, -0.15f),
            (CreatureKind.Lizard, Stance.Warns) => (0.25f, 0.35f),
            (CreatureKind.Lizard, Stance.Readies) => (0.55f, 0.4f),
            (CreatureKind.Lizard, Stance.Strikes) => (-0.12f, -0.45f),
            (CreatureKind.Crawler, Stance.Readies) => (0.7f, 0.3f),
            (CreatureKind.Crawler, Stance.Strikes) => (-0.15f, -0.4f),
            (_, Stance.Warns) => (0f, 0.3f),
            (_, Stance.Stunned) => (0f, -0.8f),
            (_, Stance.Rests) => (0f, -0.4f),
            _ => (0f, 0f),
        };
        // After a moment nothing is left of a blow but being tired from it.
        if (leg is { Stance: Stance.Strikes, Speed: 0f } && since > 0.35f)
            (pitch, nod) = (0f, -0.4f);
        if (leg.Stance == Stance.Warns)
            shake = Mathf.Sin(since * 40f) * 0.03f;
        if (leg.Stance == Stance.Readies)
        {
            shake = Mathf.Sin(since * 55f) * 0.02f;
            back = Mathf.Min(0.25f, since * 0.6f);
        }
        if (leg.Stance == Stance.Stunned)
            roll = Mathf.Sin(since * 9f) * 0.16f;
        if (leg.Stance is Stance.Rests or Stance.Stunned || leg is { Stance: Stance.Strikes, Speed: 0f })
            pitch += Mathf.Sin(since * 7f) * 0.03f;
        float quick = Mathf.Min(1f, delta * (leg.Stance == Stance.Strikes ? 25f : 10f));
        view.Pitch = Mathf.Lerp(view.Pitch, pitch, quick);
        view.Nod = Mathf.Lerp(view.Nod, nod, quick);
        view.Over = Mathf.MoveToward(view.Over, leg.Stance == Stance.Hangs ? 1f : 0f, delta * 3f);
        float step = moving ? Mathf.Sin(view.Walked / (view.Kind == CreatureKind.Bear ? 1.3f : 0.8f) * Mathf.Pi) : 0f;
        bool gallops = runs && view.Kind is CreatureKind.Boar or CreatureKind.Wolf or CreatureKind.Bear or CreatureKind.Cat or CreatureKind.Toad;
        view.Low = Mathf.MoveToward(view.Low, view.Kind == CreatureKind.Cat ? leg.Stance switch { Stance.Lurks => 0.36f, Stance.Readies => 0.26f, _ => 0f } : 0f, delta * 1.5f);
        view.Flash = Mathf.MoveToward(view.Flash, 0f, delta * 4f);
        // One that leans back stands on its hind legs, so the turning point is behind the middle.
        float hind = view.Pitch > 0f ? 0.5f : 0f;
        view.Body.Rotation = new Vector3(view.Pitch + (gallops ? step * 0.12f : 0f), 0, roll + (gallops ? 0f : step * 0.05f) + view.Over * Mathf.Pi);
        view.Body.Position = new Vector3(shake, (gallops ? Mathf.Abs(step) * 0.12f : 0f) + hind * Mathf.Sin(Mathf.Max(0f, view.Pitch)) + view.Over * 0.45f - view.Low, back);
        view.Body.Scale = Vector3.One * (1f - 0.18f * view.Flash);
        view.Front!.Rotation = new Vector3(view.Nod, 0, 0);
    }

    /// <param name="tick">The moment to show, a little in the past.</param>
    /// <param name="now">The moment that islands are drawn at.</param>
    public void Draw(double tick, double now, float delta)
    {
        if (session.Terrain is not { } ground)
            return;
        foreach (var c in session.Creatures.Values)
        {
            if (!_views.TryGetValue(c.Id, out var view))
            {
                var (body, front) = c.Kind switch
                {
                    CreatureKind.Horse => (new HorseModel((int)(c.Id % MountShape.Coats), saddle: false), null),
                    CreatureKind.Mule => (Mule(), null),
                    CreatureKind.Trader or CreatureKind.Guard or CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief => (Person(c.Kind), null),
                    _ => CreatureModel.Create(c.Kind),
                };
                // Strong ones can be told by their size.
                var node = new Node3D { Scale = Vector3.One * ArrowFlight.Grown(c.Strength) * (c.Kind switch { CreatureKind.Mule => 0.84f, CreatureKind.Chief => 1.18f, _ => 1f }) };
                node.AddChild(body);
                AddChild(node);
                _views[c.Id] = view = new View { Node = node, Body = body, Front = front, Over = c.Trail.LegAt(tick).Stance == Stance.Hangs ? 1f : 0f, Kind = c.Kind, Turn = c.Trail.LegAt(tick).Facing };
            }
            var leg = c.Trail.LegAt(tick);
            var place = c.PositionAt(tick, ground).ToGodot();
            bool moving = leg.Speed > 0f && !leg.Over(tick) && tick >= leg.Start, runs = leg.Speed > 3f;
            view.Walked = moving ? view.Walked + view.Last.DistanceTo(place) : 0f;
            view.Last = place;
            view.Turn = Mathf.LerpAngle(view.Turn, leg.Facing, Mathf.Min(1f, delta * 12f));
            var on = session.Frames.At(c.Frame, now);
            view.Node.Position = on.ToWorld(place.ToShared()).ToGodot();
            view.Node.Rotation = new Vector3(0, on.FacingOut(view.Turn), 0);
            if (view.Body is HorseModel horse)
            {
                horse.Step(delta, graze: leg.Speed == 0f);
                view.Flash = Mathf.MoveToward(view.Flash, 0f, delta * 4f);
                view.Body.Scale = Vector3.One * (1f - 0.12f * view.Flash);
                continue;
            }
            if (view.Body is CharacterView person)
            {
                bool strikes = leg.Stance == Stance.Strikes;
                person.Pose(0f, leg.Stance switch { Stance.Readies => MoveFlags.Winding, Stance.Stunned => MoveFlags.Staggered, _ when moving && runs => MoveFlags.Sprinting, _ => MoveFlags.None }, swings: false);
                // An archer lets go of the string instead.
                if (strikes && !view.Struck && view.Kind != CreatureKind.Archer)
                    person.Swing();
                view.Struck = strikes;
                if (view.Flash > 0f)
                    person.Flash();
                view.Flash = 0f;
                continue;
            }
            if (view.Front != null)
            {
                Pose(view, leg, tick, moving, runs, delta);
                continue;
            }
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
