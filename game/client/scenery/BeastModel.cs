using System;
using Cloudwall.Game.Client.Art;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client.Scenery;

/// <summary>An animal that looks along -Z. Its bones and clips are made in art/moves.</summary>
public partial class BeastModel : Node3D
{
    /// <summary>What it does when.</summary>
    /// <param name="Whims">What it does now and then while it stands around, and how often compared with the rest of it.</param>
    /// <param name="Calm">How many seconds there are about between those.</param>
    /// <param name="Attack">The clip of its blow, and at which second it has drawn back as far as it will.</param>
    /// <param name="Blow">The clip that follows, if that is another one.</param>
    /// <param name="Leaps">What it does when it throws itself at someone.</param>
    /// <param name="Warns">How it tells someone to come no closer.</param>
    private sealed record Habits(string Model, Paces Paces, (string, float)[] Whims, float Calm = 11f, string Attack = "bite", float Drawn = 0.45f, string? Blow = null, string Leaps = "run", string Warns = "low");

    private static readonly (string, float)[] Prowls = [("idle2", 1f), ("low", 1f), ("eat", 0.6f)], None = [];

    private static Habits HabitsOf(CreatureKind kind) => kind switch
    {
        CreatureKind.Wolf => new("wolf", new(1.09f, 2.66f, 2.99f), Prowls, Leaps: "leap"),
        CreatureKind.Cat => new("cat", new(1.25f, 3.52f, 4.31f), Prowls, Leaps: "leap", Warns: "lurk"),
        CreatureKind.Bear => new("bear", new(1.46f, 4.2f, 5.33f), Prowls, 9f, "rears", 0.72f, "slams", Warns: "rears"),
        CreatureKind.Boar => new("boar", new(0.61f, 1.7f, 2.5f), [("eat", 3f), ("idle2", 1f), ("low", 1f)], 6f, "butt", 0.36f),
        CreatureKind.Rabbit => new("rabbit", new(1.16f, 0f, 3.09f), [("eat", 3f), ("idle2", 1f), ("low", 1f)], 5f),
        CreatureKind.Fowl => new("fowl", new(0.59f, 0f, 1.61f), [("eat", 1f)], 3f),
        CreatureKind.Lizard => new("lizard", new(1.17f, 3.27f, 4.14f), [("idle2", 1f), ("eat", 0.4f)], 14f, "rears", 0.72f, "slams", Warns: "rears"),
        CreatureKind.Toad => new("toad", new(1f, 0f, 0f), None, Attack: "bite", Drawn: 0.27f, Warns: "idle"),
        CreatureKind.Scorpion => new("scorpion", new(1.22f, 0f, 0f), None, Attack: "bite", Drawn: 0.34f, Leaps: "walk", Warns: "guards"),
        _ => new("crawler", new(0.95f, 0f, 0f), None, Attack: "bite", Drawn: 0.29f, Leaps: "walk", Warns: "idle"),
    };

    private readonly Habits _habits;
    private readonly CreatureKind _kind;
    private readonly Puppet _bones = null!;
    private readonly Gaits _gaits = null!;
    private readonly int _neck, _head;
    private Stance _was;
    private float _since, _flinches, _leans, _hopped, _low, _over;
    private bool _dead;

    public BeastModel() : this(CreatureKind.Wolf) { }

    /// <param name="coat">Each number has a color of its own. See <see cref="BeastCoat"/>.</param>
    public BeastModel(CreatureKind kind, uint coat = BeastCoat.Usual)
    {
        (_kind, _habits) = (kind, HabitsOf(kind));
        AddChild(_bones = new Puppet(_habits.Model, _habits.Model + "-set"));
        Wear(BeastCoat.Of(kind, coat));
        _gaits = new Gaits(_bones, _habits.Model, _habits.Paces, _habits.Whims, _habits.Calm);
        (_neck, _head) = (_bones.Bone("neck1") is >= 0 and var neck ? neck : _bones.Bone("neck"), _bones.Bone("head"));
    }

    public void Wear(BeastCoat coat) => coat.Put(_bones);

    /// <summary>Those that are only drawn as an animal, and do nothing but run around.</summary>
    /// <param name="speed">In meters per second.</param>
    /// <param name="nod">How far its head is up.</param>
    /// <param name="turn">How far it looks to the left.</param>
    public void Step(float delta, float speed, float nod = 0f, float turn = 0f) => Act(Stance.Free, 0f, 1f, speed, 0f, delta, nod, turn);

    /// <summary>It was hit. While it stands around it flinches, and otherwise goes on with what it does.</summary>
    public void Flinch()
    {
        if (_dead || !_bones.Has("hit-left") || _was is Stance.Readies or Stance.Strikes || _gaits.Pace > 1f)
            return;
        _gaits.Once(GD.Randf() < 0.5f ? "hit-left" : "hit-right", 1.15f, blend: 0.06f, again: true);
        _flinches = 0.5f;
    }

    /// <param name="since">For how many seconds it has done that.</param>
    /// <param name="ready">How long it takes to strike.</param>
    /// <param name="speed">In meters a second, or 0 while it stands.</param>
    /// <param name="spin">How fast it turns to the left, in radians a second.</param>
    public void Act(Stance stance, float since, float ready, float speed, float spin, float delta, float nod = 0f, float turn = 0f)
    {
        bool fresh = stance != _was || since < _since - 0.05f;
        (_was, _since) = (stance, since);
        _flinches -= delta;
        bool moving = speed > 0f;
        float low = 0f, roll = 0f, shake = 0f;
        if (_dead)
            _gaits.Once("dies");
        else if (_flinches > 0f && stance is not (Stance.Readies or Stance.Strikes) && !moving)
        {
            // Goes on until it is over.
        }
        else
            switch (stance)
            {
                case Stance.Warns when !moving:
                    if (_habits.Warns == _habits.Attack)
                        _gaits.Once(_habits.Attack, 0.75f, 0f, _habits.Drawn * 0.82f, 0.25f);
                    else
                        _gaits.Loop(_habits.Warns, 1.4f);
                    shake = Mathf.Sin(since * 40f) * 0.008f;
                    break;
                case Stance.Readies:
                    // One that has got up to warn someone stays up. All others draw back for just as long as it takes.
                    bool up = _gaits.Clip == _habits.Attack && _habits.Warns == _habits.Attack;
                    _gaits.Once(_habits.Attack, _habits.Drawn / Mathf.Max(0.2f, ready), 0f, _habits.Drawn, 0.12f, fresh && !up);
                    shake = Mathf.Sin(since * 55f) * 0.012f * Mathf.Min(1f, since / Mathf.Max(0.2f, ready));
                    break;
                case Stance.Strikes when moving && _habits.Leaps == "leap":
                    _gaits.Once("leap", 1.15f, 0.12f, blend: 0.1f, again: fresh);
                    break;
                case Stance.Strikes when !moving:
                    if (_habits.Blow is { } blow)
                        _gaits.Once(blow, 1f, 0.03f, blend: 0.05f, again: fresh);
                    else if (_gaits.Clip != _habits.Attack || fresh && _bones.Seconds > _habits.Drawn + 0.1f)
                        _gaits.Once(_habits.Attack, 1f, _habits.Drawn, blend: 0.08f, again: true);
                    else
                        _gaits.Once(_habits.Attack);
                    break;
                case Stance.Guards:
                    _gaits.Loop("guards");
                    break;
                case Stance.Lurks when moving && _bones.Has("stalk"):
                    _gaits.Keep("stalk", speed, _habits.Paces.Walk);
                    break;
                case Stance.Lurks when !moving:
                    if (_bones.Has("lurk"))
                        _gaits.Loop("lurk", 0.7f);
                    else
                        (_, low) = (Quiet(), 0.24f);
                    break;
                case Stance.Sleeps:
                    // Whatever plays dead lies on its side. Those with teeth only sleep.
                    if (_kind is CreatureKind.Rabbit or CreatureKind.Fowl)
                        _gaits.Once("dies", 1.4f);
                    else if (_bones.Has("lurk"))
                        _gaits.Loop("lurk", 0.4f, 0.8f);
                    else
                        (_, low, nod) = (Quiet(), 0.24f, nod - 0.4f);
                    break;
                case Stance.Rests or Stance.Stunned when !moving:
                    if (_gaits.Clip == _habits.Attack || _gaits.Clip == _habits.Blow)
                    {
                        // The end of its blow is part of it.
                        if (!_gaits.Over)
                            break;
                    }
                    _gaits.Loop(_bones.Has("low") ? "low" : "idle", 1.7f);
                    if (stance == Stance.Stunned)
                        (roll, nod) = (Mathf.Sin(since * 9f) * 0.09f, nod - 0.35f);
                    break;
                case Stance.Hangs or Stance.Drops:
                    Quiet();
                    break;
                default:
                    if (_kind == CreatureKind.Toad && speed > 0.1f)
                        _gaits.Loop("hop", Mathf.Clamp(speed * _bones.LengthOf("hop") / 1.5f, 0.75f, 1.7f), 0.12f);
                    else
                        _gaits.Go(speed, spin, delta, stance == Stance.Free);
                    if (_kind == CreatureKind.Boar && stance == Stance.Strikes)
                        nod = -0.7f;
                    break;
            }
        _gaits.Step(delta);
        // It looks around and nods on top of that.
        if (nod != 0f || turn != 0f)
        {
            var by = new Quaternion(Vector3.Up, turn * 0.5f) * new Quaternion(Vector3.Right, nod * 0.5f);
            _bones.Turn(_neck, by);
            _bones.Turn(_head, by);
        }
        _over = Mathf.MoveToward(_over, stance == Stance.Hangs ? 1f : 0f, delta * 3f);
        _low = Mathf.MoveToward(_low, low, delta * 1.5f);
        // Whoever runs around a corner leans into it.
        _leans = Mathf.Lerp(_leans, Mathf.Clamp(spin * speed * 0.012f, -0.16f, 0.16f), 1f - Mathf.Exp(-6f * delta));
        _hopped = Mathf.MoveToward(_hopped, _gaits.Clip == "hop" ? speed : 0f, delta * 8f);
        _bones.Rotation = new Vector3(0, 0, roll + _leans + _over * Mathf.Pi);
        _bones.Position = new Vector3(shake, _over * 0.45f - _low, -Hop());
        _bones.Settle();
        bool Quiet()
        {
            _gaits.Loop("idle");
            return true;
        }
    }

    /// <summary>A toad gets ahead only while it is in the air, although whoever moves it does so all the time.</summary>
    private float Hop()
    {
        if (_gaits.Clip != "hop")
            return 0f;
        float at = _bones.Position01, far = Mathf.Min(1.5f, _hopped * _bones.LengthOf("hop"));
        return (Mathf.SmoothStep(0.3f, 0.82f, at) - at) * Mathf.Min(1f, _hopped) * far;
    }

    /// <summary>It falls over and lies there.</summary>
    public void Perish(float delta)
    {
        if (!_dead)
            _gaits.Once("dies", again: true, blend: 0.1f);
        _dead = true;
        Flash(0f);
        Act(Stance.Free, 0f, 1f, 0f, 0f, delta);
    }

    public void Flash(float flash) => _bones.Shade("flash", flash);
}
