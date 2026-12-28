using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Wild animals that fly: draws them, and tells the player how winning one over goes.</summary>
public partial class FlyerField(ClientSession session, Hud hud) : Node3D
{
    private const float SeenFrom = 900f, HintWithin = 45f;

    private readonly Dictionary<uint, FlyerModel> _views = [];
    private readonly List<uint> _gone = [];
    /// <summary>Tame ones on their way without a rider.</summary>
    private readonly Dictionary<uint, FlyerModel> _trips = [];
    /// <summary>For at most this many ticks one stays where its flight ended, until it is known to sit there.</summary>
    private const double Lingers = 60;

    /// <summary>What to say about one nearby.</summary>
    public string Prompt { get; private set; } = "";
    /// <summary>One within reach, or null.</summary>
    public uint? InReach { get; private set; }

    /// <summary>Which one lets the player get on without a fight, and until when.</summary>
    private (uint Seed, ulong Until) _trusts;

    public FlyerField() : this(null!, null!) { }

    public override void _Ready() => session.FlyerTold += OnTold;
    public override void _ExitTree() => session.FlyerTold -= OnTold;

    private void OnTold(FlyerNews news, FlyerKind kind, int much)
    {
        string name = kind.Name;
        if (news == FlyerNews.RaceWon)
            _trusts = (kind.Seed, Time.GetTicksMsec() + (ulong)much * 1000);
        else if (news == FlyerNews.Tamed)
            _trusts = default;
        switch (news)
        {
            case FlyerNews.Race:
                hud.ShowBlow($"You race {name}: {much} of {session.Data.Flyers?.RaceSeconds} s");
                break;
            case FlyerNews.Unheard:
                // Whoever whistles to themselves needn't be told each time.
                if (!_whistled)
                    hud.Say("No flying animal of yours is near enough to hear you");
                break;
            case FlyerNews.Struck when much > 0:
                hud.ShowBlow($"{name} has {much}% of its health left");
                break;
            case FlyerNews.Struck:
                hud.Say($"You killed {name}.");
                break;
            default:
                hud.Say(news switch
                {
                    FlyerNews.RaceLost => $"{name} got away from you",
                    FlyerNews.RaceWon => $"You kept up with {name}! It trusts you for {much} seconds. Get hold of it",
                    FlyerNews.Thrown => $"{name} threw you off",
                    FlyerNews.Tamed => $"{name} is yours now. {Describe(kind)}. Space: climb, Ctrl: go down, Shift: hurry. H: call it, or whistle into your microphone. It gets out of breath, and it can die",
                    FlyerNews.Killed => $"{name} is dead.",
                    FlyerNews.Waits => $"{name} flies off to where it can wait for you",
                    FlyerNews.Comes => $"{name} heard you and comes flying",
                    FlyerNews.NoRoom => $"{name} heard you, but it can't land where you are",
                    FlyerNews.Gone => $"{name} found nowhere to go. It is lost.",
                    _ => $"{name} doesn't let strangers get on",
                }, news is FlyerNews.Tamed or FlyerNews.RaceWon or FlyerNews.Killed or FlyerNews.Gone ? 8f : 4f);
                break;
        }
    }

    private bool _whistled;

    /// <summary>Calls the one that belongs to the player.</summary>
    /// <param name="whistled">Whether they whistled into the microphone rather than pressing a key.</param>
    public void Call(bool whistled)
    {
        _whistled = whistled;
        session.CallBird();
    }

    public static string Describe(FlyerKind kind) =>
        FormattableString.Invariant($"{kind.Speed * 3.6f:0} km/h, climbs {kind.Climb:0.0} m/s, flies for {kind.Breath / 60f / SimConfig.TickRate:0.0} minutes, {kind.Health} health");

    /// <param name="now">The moment that islands are drawn at.</param>
    public void Draw(double now, Vector3 eye, float delta)
    {
        _gone.Clear();
        _gone.AddRange(_views.Keys.Where(id => !session.Flyers.ContainsKey(id)));
        foreach (uint id in _gone)
        {
            _views.Remove(id, out var view);
            view!.QueueFree();
        }
        foreach (var (id, one) in session.Flyers)
        {
            Vector3 at = one.PositionAt(session.Frames, now).ToGodot();
            bool near = at.DistanceSquaredTo(eye) < SeenFrom * SeenFrom && (one.Frame == 0 || session.Frames.Get(one.Frame) != null);
            if (!_views.TryGetValue(id, out var view))
            {
                if (!near)
                    continue;
                AddChild(_views[id] = view = new FlyerModel(one.Kind, saddle: false));
            }
            view.Visible = near;
            if (!near)
                continue;
            view.Position = at;
            view.Rotation = new Vector3(0, one.FacingAt(now), 0);
            view.Step(delta, stands: false);
        }
        DrawTrips(now, delta);
    }

    private void DrawTrips(double now, float delta)
    {
        _gone.Clear();
        foreach (var (id, trip) in session.Flights)
        {
            bool there = now >= trip.Ends;
            if (there && (now > trip.Ends + Lingers || !session.Frames.Has(trip.To) || session.Objects.Values.Any(o => o.Kind == ObjectKind.Flyer && o.Form.Flyer == trip.Kind)))
            {
                _gone.Add(id);
                continue;
            }
            float facing = trip.FacingAt(session.Frames, now);
            if (!_trips.TryGetValue(id, out var view))
            {
                AddChild(_trips[id] = view = new FlyerModel(trip.Kind, saddle: true));
                view.Rotation = new Vector3(0, facing, 0);
                view.Fold();
            }
            view.Position = trip.PositionAt(session.Frames, now).ToGodot();
            view.Rotation = new Vector3(0, Mathf.LerpAngle(view.Rotation.Y, facing, Mathf.Min(1f, delta * 6f)), 0);
            view.Step(delta, stands: there || now < trip.Since + 2);
        }
        foreach (uint id in _gone)
        {
            session.Landed(id);
            if (_trips.Remove(id, out var view))
                view.QueueFree();
        }
    }

    /// <summary>Works out whether E would get hold of one.</summary>
    public void Aim(in MoveState me, double now)
    {
        (Prompt, InReach) = ("", null);
        if (session.Data.Flyers == null || me.Down > 0 || me.Swimming || me.Climbing || me.Burden is not (Burden.None or Burden.Flyer))
            return;
        NVector3 here = session.Here;
        WildFlyer? best = null;
        float nearest = HintWithin;
        foreach (var one in session.Flyers.Values)
            if (NVector3.Distance(one.PositionAt(session.Frames, now), here) is var far && far < nearest)
                (best, nearest) = (one, far);
        if (best == null)
            return;
        if (me.Burden == Burden.None && !me.Grounded && nearest < FlyerRules.Grab)
            (Prompt, InReach) = ($"E: get hold of {best.Kind.Name}", best.Id);
        else if (me.Burden == Burden.None && _trusts.Seed == best.Kind.Seed && _trusts.Until > Time.GetTicksMsec())
            Prompt = $"{best.Kind.Name} trusts you for {(_trusts.Until - Time.GetTicksMsec()) / 1000 + 1} s. Get close to it in the air and press E";
        else if (me.Burden == Burden.None)
            Prompt = $"{best.Kind.Name}, a wild one. {Describe(best.Kind)}\nFly beside it for {session.Data.Flyers.RaceSeconds} s to win its trust, or land on it and hold on";
    }
}
