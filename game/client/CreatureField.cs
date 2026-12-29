using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Shared.World.Towns;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Draws the animals nearby, each where it was at the moment that everything else is shown.</summary>
public partial class CreatureField(ClientSession session) : Node3D
{
    private sealed class View
    {
        public required Node3D Node, Body;
        /// <summary>How far each part has turned, and how much it is upside down.</summary>
        public float Pitch, Nod, Over;
        /// <summary>How far it has crouched, in meters.</summary>
        public float Low;
        /// <summary>How far it lies on its side, for one that plays dead.</summary>
        public float Dead;
        public required CreatureKind Kind;
        /// <summary>The island or ship that it is on.</summary>
        public ushort Frame;
        public float Walked, Flash, Turn, Turns;
        /// <summary>How far a blow has pushed it out of its place.</summary>
        public Vector3 Jolt;
        /// <summary>Where they are shown, which follows where they are.</summary>
        public Vector3? Eased;
        public Vector3 Last;
        /// <summary>Whether someone with a weapon has swung it already.</summary>
        public bool Struck;
        /// <summary>Whether they have a bow.</summary>
        public bool Shoots;
        /// <summary>Whether someone has their clothes on.</summary>
        public bool Dressed;
        /// <summary>What a trader had on the table with the last picture.</summary>
        public Cloudwall.Shared.Items.ShopView? Laid;
        public Stance Was;
        /// <summary>It was hurt, and cries out with the next picture unless it died of it.</summary>
        public bool Cries;
        public float Way;
        public int Beat;
        /// <summary>When it may be heard for no reason again.</summary>
        public double Idle;
    }

    private readonly Dictionary<uint, View> _views = [];
    /// <summary>How long people take to get hold of their weapon again after a blow.</summary>
    private const int FollowTicks = 22;

    /// <summary>How one of them is shown, and where, if it is.</summary>
    public (Node3D Node, CharacterView? Person)? Shown(uint id) => _views.TryGetValue(id, out var view) ? (view.Node, view.Body as CharacterView) : null;

    /// <summary>A blow pushes the drawing of an animal, which swings back.</summary>
    public void Jolt(uint id, Vector3 way, float hard, Shared.Sim.Strike? by)
    {
        if (!_views.TryGetValue(id, out var view))
            return;
        if (view.Body is CharacterView person)
            person.Jolt(way, hard, by);
        else
            view.Jolt = way.Normalized() * 0.28f * hard;
    }

    private readonly List<(Node3D Node, float Age, ushort Frame)> _falling = [];
    private double _drawn;
    private float? _ready;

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

    public void Rock(Rocking rocking)
    {
        foreach (var (id, view) in _views)
            if (session.Creatures.GetValueOrDefault(id) is { } c && FrameTable.IsShip(c.Frame))
                rocking.Tilt(view.Node, c.Frame);
    }

    private void OnHurt(uint id, bool guarded)
    {
        // Whatever its claws stop doesn't make it flinch.
        if (!_views.TryGetValue(id, out var view))
            return;
        Vector3 at = view.Node.Position + Vector3.Up * 0.8f;
        Sounds.At(guarded ? "block" : "hit", at);
        if (guarded)
            return;
        view.Flash = 1f;
        view.Cries = true;
    }

    private void OnGone(uint id, bool killed)
    {
        if (!_views.Remove(id, out var view))
            return;
        if (killed)
            Speak(view, "dies");
        if (killed)
            _falling.Add((view.Node, 0f, view.Frame));
        else
            view.Node.QueueFree();
    }

    /// <summary>What the recordings of each are called, and how much higher or lower it is than those.</summary>
    private static (string Name, float Pitch) VoiceOf(CreatureKind kind) => kind switch
    {
        CreatureKind.Boar => ("boar", 1f), CreatureKind.Wolf => ("wolf", 1f), CreatureKind.Bear => ("bear", 1f), CreatureKind.Cat => ("cat", 1f), CreatureKind.Scorpion => ("bug", 0.75f),
        CreatureKind.Crawler => ("bug", 1.15f), CreatureKind.Toad => ("toad", 1f), CreatureKind.Lizard => ("lizard", 1f), CreatureKind.Bandit or CreatureKind.Archer => ("rough", 1f),
        CreatureKind.Mimic => ("bear", 0.72f), CreatureKind.Snapper => ("lizard", 1.35f), CreatureKind.Guard => ("rough", 0.92f), CreatureKind.Chief => ("chief", 1f), _ => ("", 1f),
    };

    private static void Speak(View view, string what, float louder = 0f)
    {
        var (name, pitch) = VoiceOf(view.Kind);
        Vector3 at = view.Node.Position + Vector3.Up * (view.Body is CharacterView ? 1.5f : 0.8f) * view.Node.Scale.X;
        // The larger it is, the deeper it sounds.
        pitch /= Mathf.Pow(view.Node.Scale.X, 0.6f);
        if (what is "hurt" or "dies" && name is "" or "chief")
        {
            if (view.Body is CharacterView person && view.Kind != CreatureKind.Chief)
                person.Speak(what, louder, pitch);
            else
                Sounds.At(view.Kind == CreatureKind.Chief ? "rough-" + what : view.Kind is CreatureKind.Horse or CreatureKind.Mule ? "horse-calls" : "small-hurt", at, louder, view.Kind == CreatureKind.Chief ? 0.8f : pitch);
        }
        else if (what == "dies" && name != "rough")
            Sounds.At(name + "-hurt", at, louder + 2f, pitch * 0.82f);
        else if (name != "")
            Sounds.At($"{name}-{what}", at, louder, pitch);
    }

    /// <summary>Whatever threatens or strikes is heard doing it, so that nobody is hit from behind without a warning.</summary>
    private static void Sound(View view, in Leg leg, double tick, float speed, float delta)
    {
        var (was, now) = (view.Was, leg.Stance);
        view.Was = now;
        if (view.Cries)
            Speak(view, "hurt");
        view.Cries = false;
        if (view.Idle == 0.0 && now == Stance.Strikes && view.Body is MimicModel)
            Sounds.At("chest-opens", view.Node.Position + Vector3.Up * 0.6f, 4f, 1.25f);
        if (now != was && tick - leg.Start < 20)
        {
            if (now == Stance.Warns || now == Stance.Readies && was != Stance.Warns && view.Body is not CharacterView)
                Speak(view, "warns");
            else if (now == Stance.Readies && view.Body is CharacterView && GD.Randf() < 0.5f)
                Speak(view, "warns", -3f);
            else if (now == Stance.Strikes && (view.Body is not CharacterView || GD.Randf() < 0.75f) && !view.Shoots)
                Speak(view, "strikes");
            else if (now == Stance.Drops)
                Speak(view, "strikes");
        }
        if (view.Kind is CreatureKind.Horse or CreatureKind.Mule)
            view.Beat = Footfalls.Hoof(view.Node.Position + Vector3.Up * 0.15f, speed, ref view.Way, view.Beat, delta);
        else if (view.Body is BeastModel or MimicModel && view.Kind is not (CreatureKind.Rabbit or CreatureKind.Fowl) && speed > 1f && (view.Way += speed * delta) > 1.4f)
        {
            view.Way = 0f;
            Sounds.At("step-" + (Sounds.Underfoot?.Invoke(view.Node.Position + Vector3.Up * 0.15f) ?? "grass"), view.Node.Position, view.Kind == CreatureKind.Bear ? 1f : -5f, view.Kind == CreatureKind.Bear ? 0.7f : 0.9f);
        }
        if (tick < view.Idle || now == Stance.Lurks)
            return;
        bool first = view.Idle == 0.0;
        view.Idle = tick + (8f + 25f * GD.Randf()) * SimConfig.TickRate;
        if (!first && now == Stance.Free && view.Kind switch { CreatureKind.Fowl => "fowl-calls", CreatureKind.Horse => "horse-snorts", CreatureKind.Mule => GD.Randf() < 0.3f ? "mule-calls" : "horse-snorts", _ => "" } is { Length: > 0 } call)
            Sounds.At(call, view.Node.Position + Vector3.Up);
    }

    /// <summary>What someone among them looks like, or null if they are not in sight or no person.</summary>
    public CharacterView? Of(uint id) => _views.GetValueOrDefault(id)?.Body as CharacterView;

    /// <summary>Whether what someone without an animal carries on their back lies on the ground beside them.</summary>
    private bool HasPutDown(Vector3 at) => session.Objects.Values.Any(o => o.Kind == ObjectKind.Camp && (CampThing)o.Form.Variant is CampThing.Pack or CampThing.Shelter && o.Latest.Position.ToGodot().DistanceSquaredTo(at) < 20f);

    /// <summary>Someone of whom nobody knows what they look like, such as whoever hangs on a rope.</summary>
    public CharacterView Person(CreatureKind kind)
    {
        var person = new CharacterView(kind == CreatureKind.Villager ? "man" : kind.ToString().ToLowerInvariant(), "");
        person.Hold(Holds(kind, false), session.Data);
        person.Wear(null, default, Guards(kind), session.Data);
        return person;
    }

    /// <summary>Nobody else looks like them, but all who belong together wear the same colors.</summary>
    public static CharacterView Someone(ILooks people, CreatureKind kind, uint id, GameData data)
    {
        var person = new CharacterView(people.GuiseOf(kind, id), "", wait: true) { Large = people.SizeOf(kind, id) };
        Clothe(person, people, kind, id, data);
        return person;
    }

    /// <summary>Puts on what they wear. Nothing happens until their looks are worked out, so it has to be asked for again.</summary>
    public static void Clothe(CharacterView person, ILooks people, CreatureKind kind, uint id, GameData data)
    {
        var (outfit, arms) = (people.OutfitOf(kind, id), people.ArmsOf(kind, id));
        person.Hold(arms.Held != "" ? data.Find(arms.Held)?.Index : null, data, arms.Weapon);
        Garb Found(string item, Find find) => find.Made ? new(data.Find(item)?.Index, find) : default;
        person.Wear(outfit.Hat.Made ? data.Find("found_hat")?.Index : null, new Dress(Found("found_top", outfit.Top), Found("found_legs", outfit.Legs), Found("found_boots", outfit.Feet), Found("found_gloves", outfit.Hands), Found("found_back", outfit.Back)),
            arms.Shield != "" ? data.Find(arms.Shield)?.Index : null, data, arms.Guard, outfit.Hat);
    }

    /// <param name="honest">Whether they are warriors rather than robbers.</param>
    private ushort? Holds(CreatureKind kind, bool honest) => (kind switch
    {
        CreatureKind.Guard or CreatureKind.Chief => session.Data.Find("iron_sword"), CreatureKind.Bandit => session.Data.Find(honest ? "iron_sword" : "stone_sword"), CreatureKind.Archer => session.Data.Find("bow"), _ => null,
    })?.Index;

    private ushort? Guards(CreatureKind kind) => (kind switch { CreatureKind.Guard => session.Data.Find("wooden_shield"), CreatureKind.Chief => session.Data.Find("iron_shield"), _ => null })?.Index;

    /// <summary>What it is about to do has to be clear at a glance, since that is all a player has to go by.</summary>
    private static void Pose(View view, BeastModel beast, in Leg leg, double tick, bool moving, bool runs, float delta)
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
            (_, Stance.Sleeps) => (0f, -0.9f),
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
        // Whatever has clips for running needs no other bouncing.
        float step = moving && !beast.Bones ? Mathf.Sin(view.Walked / (view.Kind == CreatureKind.Bear ? 1.3f : 0.8f) * Mathf.Pi) : 0f;
        bool gallops = runs && view.Kind is CreatureKind.Boar or CreatureKind.Wolf or CreatureKind.Bear or CreatureKind.Cat or CreatureKind.Toad;
        view.Low = Mathf.MoveToward(view.Low, leg.Stance == Stance.Sleeps ? 0.3f : view.Kind == CreatureKind.Cat ? leg.Stance switch { Stance.Lurks => 0.36f, Stance.Readies => 0.26f, _ => 0f } : leg.Stance == Stance.Lurks ? 0.24f : 0f, delta * 1.5f);
        view.Flash = Mathf.MoveToward(view.Flash, 0f, delta * 4f);
        // One that leans back stands on its hind legs, so the turning point is behind the middle.
        float hind = view.Pitch > 0f ? 0.5f : 0f;
        view.Body.Rotation = new Vector3(view.Pitch + (gallops ? step * 0.12f : 0f), 0, roll + (gallops ? 0f : step * 0.05f) + view.Over * Mathf.Pi);
        view.Body.Position = new Vector3(shake, (gallops ? Mathf.Abs(step) * 0.12f : 0f) + hind * Mathf.Sin(Mathf.Max(0f, view.Pitch)) + view.Over * 0.45f - view.Low, back);
        beast.Flash(view.Flash);
        beast.Step(delta, moving ? leg.Speed : 0f, runs, view.Nod);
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
                Node3D body = c.Kind switch
                {
                    CreatureKind.Horse => new HorseModel((int)(c.Id % MountShape.Coats), saddle: false),
                    CreatureKind.Mule => new HorseModel(0, saddle: false, mule: true),
                    CreatureKind.Trader or CreatureKind.Villager or CreatureKind.Guard or CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief => c.Looks is { } people ? Someone(people, c.Kind, c.Who, session.Data) : Person(c.Kind),
                    CreatureKind.Mimic or CreatureKind.Snapper => new MimicModel(c.Chest, c.Kind == CreatureKind.Snapper),
                    _ => new BeastModel(c.Kind),
                };
                // Strong ones can be told by their size.
                var node = new Node3D { Scale = Vector3.One * c.Grown * (c.Home == null && c.Kind == CreatureKind.Chief ? 1.12f : 1f) };
                node.AddChild(body);
                if (body is not CharacterView)
                    CharacterView.Notice(node, 0.9f);
                AddChild(node);
                _views[c.Id] = view = new View { Node = node, Body = body, Over = c.Trail.LegAt(tick).Stance == Stance.Hangs ? 1f : 0f, Kind = c.Kind, Shoots = c.Kind == CreatureKind.Archer || c.Looks?.ArmsOf(c.Kind, c.Who).Weapon.Family == FindSort.Bow, Turn = c.Trail.LegAt(tick).Facing };
            }
            var leg = c.Trail.LegAt(tick);
            var place = c.PositionAt(tick, ground).ToGodot();
            bool moving = leg.Speed > 0f && !leg.Over(tick) && tick >= leg.Start, runs = leg.Speed > 3f;
            float walked = moving ? view.Walked : 0f;
            view.Walked = moving ? view.Walked + view.Last.DistanceTo(place) : 0f;
            view.Last = place;
            // Nobody whips around who has all the time in the world.
            bool calm = c.Kind is CreatureKind.Trader or CreatureKind.Mule && leg.Speed < 2f;
            view.Turns = calm ? Mathf.MoveToward(view.Turns, Mathf.Clamp(Mathf.AngleDifference(view.Turn, leg.Facing) * 5f, -3.2f, 3.2f), delta * 14f) : 0f;
            view.Turn = calm ? view.Turn + view.Turns * delta : Mathf.LerpAngle(view.Turn, leg.Facing, Mathf.Min(1f, delta * 12f));
            // They set off and stop gently as well.
            if (calm && view.Eased is { } eased && eased.DistanceTo(place) < 1f)
                place = eased.Lerp(place, 1f - Mathf.Exp(-7f * delta));
            view.Eased = place;
            view.Frame = c.Frame;
            var on = session.Frames.At(c.Frame, now);
            view.Jolt *= Mathf.Exp(-9f * delta);
            view.Node.Position = on.ToWorld(place.ToShared()).ToGodot() + view.Jolt;
            view.Node.Rotation = new Vector3(0, on.FacingOut(view.Turn), view.Dead);
            // Whatever plays dead lies on its side. Those with teeth only sleep.
            view.Dead = Mathf.MoveToward(view.Dead, leg.Stance == Stance.Sleeps && c.Kind is CreatureKind.Rabbit or CreatureKind.Fowl or CreatureKind.Horse ? 1.45f : 0f, delta * 5f);
            Sound(view, leg, tick, moving ? leg.Speed : 0f, delta);
            if (view.Body is not CharacterView)
            {
                bool small = c.Kind is CreatureKind.Rabbit or CreatureKind.Fowl;
                Scenery.Wake.Tread(view.Node.GetInstanceId(), view.Node.Position, delta, (small ? 0.5f : 1.4f) * view.Node.Scale.X);
                Scenery.Ripples.Touch(view.Node.GetInstanceId(), view.Node.Position, (small ? 0.3f : 1.2f) * view.Node.Scale.X, (small ? 0.18f : 0.5f) * view.Node.Scale.X, delta, alive: true);
            }
            if (view.Body is HorseModel horse)
            {
                horse.Step(delta, graze: leg.Speed == 0f);
                // The first of them carries the stand, unless it is needed right now.
                if (c.Kind == CreatureKind.Mule && c.Looks is Caravan theirs && !session.Creatures.Values.Any(o => o.Kind == CreatureKind.Mule && o.Who < c.Who && o.Looks is Caravan same && same.Seed == theirs.Seed))
                    horse.Strap(session.Shops.Values.Any(s => s.Stand != StandIs.Packed && session.Creatures.GetValueOrDefault(s.Trader)?.Looks is Caravan at && at.Seed == theirs.Seed) ? null : (theirs.Main, theirs.Second), theirs.Seed);
                view.Flash = Mathf.MoveToward(view.Flash, 0f, delta * 4f);
                horse.Flash(view.Flash);
                continue;
            }
            if (view.Body is CharacterView person)
            {
                if (!view.Dressed && person.Known && c.Looks is { } home)
                {
                    view.Dressed = true;
                    Clothe(person, home, c.Kind, c.Who, session.Data);
                }
                bool strikes = leg.Stance == Stance.Strikes;
                person.Tread(place, leg.Facing, c.Frame, delta);
                person.Sits = leg.Stance is Stance.Sits or Stance.Reaches;
                person.Reaches = leg.Stance is Stance.Reaches or Stance.Shows;
                person.Shows = leg.Stance == Stance.Shows;
                if (c.Kind == CreatureKind.Trader)
                {
                    var shop = session.Shops.GetValueOrDefault(c.Id);
                    person.Deft = shop != null;
                    person.Flows = true;
                    person.Bear(shop?.Carries ?? default, session.Data, view.Laid != null && shop != null && (shop.Lots.Any(l => l.Item == person.Borne) || view.Laid.Lots.Any(l => l.Item == shop.Carries) || view.Laid.Bought == shop.Carries && !shop.Carries.Empty));
                    view.Laid = shop;
                    if (c.Looks is Caravan mine)
                        person.Hoist(shop?.Stand == StandIs.Carried ? (mine.Main, mine.Second) : null, mine.Seed);
                    bool under = false;
                    person.Handles = shop != null ? Handled.By(person, out under) : default;
                    person.Ducks = under;
                    if (c.Looks is Caravan { Mules: 0 } alone)
                        person.Shoulder(leg.Stance is Stance.Sleeps or Stance.Sits or Stance.Reaches || HasPutDown(view.Node.Position) ? null : (alone.Main, alone.Second));
                }
                person.Does = leg.Stance is Stance.Dances or Stance.Works or Stance.Kneels or Stance.Stone ? leg.Stance : Stance.Free;
                person.Pose(0f, MoveFlags.Grounded | leg.Stance switch { Stance.Readies => MoveFlags.Winding, Stance.Stunned => MoveFlags.Staggered, Stance.Guards => MoveFlags.Guarding, Stance.Sleeps => MoveFlags.Down, _ when moving && runs => MoveFlags.Sprinting, _ => MoveFlags.None }, swings: false);
                // An archer lets go of the string instead.
                if (view.Shoots)
                    view.Struck = strikes;
                else
                {
                    if (strikes && !view.Struck)
                        person.Swing();
                    view.Struck = strikes;
                    // The weapon comes down a moment before the blow, so that it is there when that lands.
                    bool soon = leg.Stance == Stance.Readies && c.Trail.LegAt(tick + Shared.Sim.Strikes.FallTicks).Stance == Stance.Strikes;
                    var phase = strikes ? tick - leg.Start < FollowTicks ? StrikePhase.Follows : StrikePhase.None : soon ? StrikePhase.Falls : leg.Stance == Stance.Readies ? StrikePhase.Raises : StrikePhase.None;
                    person.Strikes(leg.Strike, phase, FollowTicks, 0.42f);
                }
                if (view.Flash > 0f)
                    person.Flash();
                view.Flash = 0f;
                continue;
            }
            if (view.Body is MimicModel mimic)
            {
                float gaped = mimic.Gapes;
                mimic.Act(leg.Stance, leg.Strike, (float)Math.Max(0.0, tick - leg.Start) * SimConfig.TickDelta, moving ? leg.Speed : 0f, moving ? view.Walked - walked : 0f, delta, _ready ??= session.Data.Animals?.Kinds.FirstOrDefault(k => k.Kind == CreatureKind.Mimic)?.Attack?.Ready ?? 1f);
                // Its lid slams shut.
                if (gaped > 0.4f && mimic.Gapes <= 0.4f && leg.Stance == Stance.Strikes)
                    Sounds.At("chest-closes", view.Node.Position + Vector3.Up * 0.6f, 5f, 0.85f);
                view.Flash = Mathf.MoveToward(view.Flash, 0f, delta * 4f);
                mimic.Flash(view.Flash);
                continue;
            }
            var beast = (BeastModel)view.Body;
            if (c.Kind is not (CreatureKind.Rabbit or CreatureKind.Fowl))
            {
                Pose(view, beast, leg, tick, moving, runs, delta);
                continue;
            }
            float hop = moving ? Mathf.Abs(Mathf.Sin(view.Walked / (runs ? 1.6f : 0.7f) * Mathf.Pi)) : 0f;
            // Someone standing still eats, or looks up now and then.
            float eats = Mathf.Max(0f, Mathf.Sin((float)tick / 22f + c.Id));
            float graze = moving ? 0f : c.Kind == CreatureKind.Fowl ? eats * (0.75f + 0.25f * Mathf.Sin((float)tick * 0.7f)) * 1.5f : eats * 0.7f;
            view.Nod = Mathf.Lerp(view.Nod, -graze, Mathf.Min(1f, delta * 10f));
            view.Body.Position = new Vector3(0, c.Kind == CreatureKind.Rabbit ? hop * (runs ? 0.2f : 0.05f) : 0f, 0);
            view.Flash = Mathf.MoveToward(view.Flash, 0f, delta * 4f);
            beast.Flash(view.Flash);
            beast.Step(delta, moving ? leg.Speed : 0f, runs, view.Nod, moving ? 0f : Mathf.Sin((float)tick / 31f + c.Id * 1.7f) * 0.5f);
        }
        // Whatever was killed rolls onto its side, then disappears.
        for (int i = _falling.Count - 1; i >= 0; i--)
        {
            var (node, age, frame) = _falling[i];
            age += delta;
            // It goes along with the island that it lies on.
            if (_drawn > 0.0)
                node.Position = session.Frames.Carry(frame, node.Position.ToShared(), _drawn, now).ToGodot();
            if (node.GetChildOrNull<MimicModel>(0) is { } broken)
                broken.Perish(delta);
            else
                node.Rotation = node.Rotation with { Z = Mathf.Min(1f, age * 5f) * Mathf.Pi / 2f };
            _falling[i] = (node, age, frame);
            // What is left of a chest lies there for longer, and sinks into the ground.
            if (node.GetChildOrNull<MimicModel>(0) != null && age < 3.4f)
            {
                node.Position += Vector3.Down * Mathf.Max(0f, age - 2.4f) * delta * 2f;
                continue;
            }
            if (age < 0.7f)
                continue;
            node.QueueFree();
            _falling.RemoveAt(i);
        }
        _drawn = now;
    }
}
