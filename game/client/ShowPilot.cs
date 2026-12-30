using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>For a film of a battle of ships: "admiral" shoots a harpoon at pirates and directs the camera, "mate1" and "mate2" fight beside them.</summary>
public sealed class ShowPilot : IPilot
{
    private const int Second = 30;
    private readonly ClientSession _session;
    private readonly Func<string> _prompt;
    private readonly GunField _guns;
    private readonly int _place;
    private readonly string _outfit;
    private readonly IEnumerator<int> _work;
    private readonly List<string> _notes = [];
    private int _wait, _step, _quiet, _strikes, _met, _strafe;
    private double _clock;
    private bool _done, _ready, _pressed, _died;
    private NVector3? _goal;
    private float _yaw;
    private ushort _home;

    public ShowPilot(ClientSession session, int place, string outfit, Func<string> prompt, GunField guns)
    {
        (_session, _place, _outfit, _prompt, _guns) = (session, place, outfit, prompt, guns);
        session.HitReceived += (_, _, killed, result) => _notes.Add($"{result}{(killed ? "!" : "")}@{_step / Second}");
        session.Died += (cause, _) => _died = true;
        _work = Work().GetEnumerator();
    }

    /// <summary>Where the eyes of the game's own camera are, as another one may be shown.</summary>
    public Func<Vector3> Eye { get; set; } = () => default;
    public float? Pitch { get; private set; } = -0.05f;

    private ShipFrame? Ours => _session.Frames.Ship(_home);
    private ShipFrame? Theirs => _session.Frames.Ships.FirstOrDefault(s => s.Pirates && s.Hull != null);
    private Placed At(ShipFrame ship) => ship.PlacedAt(_session.FrameTick(_clock), _session.Frames);
    private bool Rope => _session.Ropes.Any(r => r.To != 0);

    private IEnumerable<int> Until(Func<bool> done, int limit)
    {
        while (!done() && limit-- > 0)
            yield return 1;
    }

    private IEnumerable<int> Work()
    {
        foreach (int w in Until(() => _session.Terrain != null, 10 * Second))
            yield return w;
        yield return 20;
        foreach (int w in Dresser.Dress(_session, _outfit))
            yield return w;
        if (_place == 0)
        {
            _session.GiveItem(_session.Data.Find("sky_iron")!.Index, 10);
            yield return 4;
            _session.GiveItem(_session.Data.Find("harpoon")!.Index, 5);
            yield return 4;
        }
        var start = _session.Terrain!.Land.Starts[0];
        var away = NVector3.Normalize(new NVector3(start.X, 0f, start.Z));
        var home = away * (_session.Terrain.Land.EdgeRadius(away.X, away.Z) + 420f);
        NVector3[] posts = [new(1.9f, 0f, 1.6f), new(-0.6f, 0f, 2.4f), new(0.6f, 0f, 3.8f)];
        for (int i = 0; i < 12 && _session.Predicted.Frame == 0; i++)
        {
            var spot = _session.Frames.Ships.FirstOrDefault(s => !s.Pirates) is { } mine ? At(mine).ToWorld(posts[_place]) : home + new NVector3(1f + _place, 0f, 1f);
            _session.Teleport(spot.X, spot.Z);
            yield return 30;
        }
        _home = _session.Predicted.Frame;
        _notes.Add($"aboard {_home}@{_step / Second}");
        _ready = true;
        if (_place != 0 || Ours == null)
            yield break;
        // One of both ballistas, whichever looks at them
        for (int tries = 0; tries < 400 && !Rope && !Boarded; tries++)
        {
            if (Theirs is not { } foe)
            {
                yield return 10;
                continue;
            }
            var local = At(Ours).ToLocal(At(foe).Middle);
            float side = MathF.Sign(local.X);
            _goal = new NVector3(side * 2.05f, 0f, 1.35f);
            var to = _goal.Value - _session.Predicted.Position;
            if (new NVector2(to.X, to.Z).Length() > 0.4f)
            {
                yield return 3;
                continue;
            }
            Look(At(foe).ToWorld(new NVector3(0.5f, 1.2f, 0f)) + At(foe).Speed * 0.5f);
            yield return 2;
            if (tries % 30 == 0)
                GD.Print($"[show] {local.Length():0} m, prompt {_prompt().ReplaceLineEndings(" ")}");
            if (_prompt().Contains("R: load the ballista"))
            {
                _guns.Use();
                yield return 20;
                continue;
            }
            if (_prompt().Contains("R: fire the ballista") && !_prompt().Contains("can't") && local.Length() < 60f)
            {
                // Long enough to see it
                for (int k = 0; k < 36; k++)
                {
                    Look(At(foe).ToWorld(new NVector3(0.5f, 1.2f, 0f)) + At(foe).Speed * (local.Length() / 55f));
                    yield return 1;
                }
                _notes.Add($"fires@{_step / Second}");
                Fired = _clock;
                _guns.Use();
                yield return 3 * Second;
                continue;
            }
            yield return 2;
        }
        _goal = null;
    }

    public double Fired { get; private set; } = -100;

    private void Look(NVector3 target)
    {
        var to = target - Eye().ToShared();
        (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()));
    }

    private IEnumerable<RemoteCreature> Boarders => _session.Creatures.Values.Where(c => c.Frame == _home && _home != 0);
    private bool Boarded => Boarders.Any();

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        _clock = clock;
        _step++;
        if (!_done && --_wait <= 0 && _work.MoveNext())
            _wait = _work.Current;
        if (!_ready || Ours is not { } ship)
            return (default, _yaw, Buttons.None);
        _met += Boarded ? 1 : 0;
        _quiet = _met > 2 * Second && !Boarded ? _quiet + 1 : 0;
        _done |= _quiet > 5 * Second || _met > 36 * Second || _died || _step > 150 * Second;
        if (Boarded)
            return Fight(ship);
        if (_goal is { } goal)
        {
            var way = (goal - _session.Predicted.Position) with { Y = 0f };
            if (way.Length() > 0.25f)
                return (new Vector2(0f, 0.7f), At(ship).FacingOut(MathF.Atan2(-way.X, -way.Z)), Buttons.None);
            return (default, _yaw, Buttons.None);
        }
        if (Theirs is { } them)
        {
            var to = At(them).Middle - _session.Here;
            (_yaw, Pitch) = (MathF.Atan2(-to.X, -to.Z), -0.05f);
        }
        return (default, _yaw, Buttons.None);
    }

    private (Vector2, float, Buttons) Fight(ShipFrame ship)
    {
        double tick = _session.ViewTick(_clock);
        var me = _session.Predicted.Position;
        float Away(RemoteCreature c) => NVector2.Distance(c.Trail.At(tick), new(me.X, me.Z));
        // Those on the stairs or above come down by themselves.
        float Up(RemoteCreature c) => MathF.Abs(c.PositionAt(tick, _session.Terrain!).Y - me.Y);
        var foe = Boarders.MinBy(c => Away(c) + (Up(c) > 0.8f ? 20f : 0f))!;
        var leg = foe.Trail.LegAt(tick);
        var at = leg.At(tick);
        float distance = Away(foe), local = MathF.Atan2(me.X - at.X, me.Z - at.Y), yaw = At(ship).FacingOut(local);
        float reach = (_session.InHand?.Weapon?.Reach ?? 2.3f) - 0.35f;
        bool danger = Boarders.Any(c => Away(c) < 3.4f && c.Trail.LegAt(tick).Stance is Stance.Readies);
        var buttons = Buttons.None;
        if (danger && !_session.Predicted.Committed)
            buttons = Buttons.Guard;
        else if (distance < reach && !_session.Predicted.Committed && !_pressed && leg.Stance != Stance.Drops)
        {
            bool spear = _session.InHand?.Weapon?.TwoHanded == true;
            buttons = (_strikes++ % 6) switch { 2 => Buttons.Thrust, 5 => Buttons.Overhead, 0 when spear => Buttons.Thrust, 3 when spear => Buttons.Thrust, _ => Buttons.Attack };
        }
        _pressed = buttons is Buttons.Attack or Buttons.Thrust or Buttons.Overhead;
        if (_session.Predicted.Climbing || _session.Predicted.Frame != _home)
            return (default, yaw, Buttons.Drop);
        if (Up(foe) > 0.8f && distance > 1.6f)
        {
            // Into the open, and waits for them there
            var open = new NVector3(-1.6f + 1.6f * _place, 0f, 0.2f + 0.7f * (_place % 2)) - me;
            bool there = new NVector2(open.X, open.Z).Length() < 0.5f;
            return (there ? default : new Vector2(0f, 0.8f), there ? yaw : At(ship).FacingOut(MathF.Atan2(-open.X, -open.Z)), there ? Buttons.Guard : Buttons.None);
        }
        float ahead = _session.Predicted.Committed ? 0f : distance > reach - 0.2f ? 1f : distance < 1.1f ? -0.7f : 0f;
        _strafe++;
        float aside = distance < reach + 1.5f && _strafe / 40 % 3 == 1 ? 0.4f * (_place == 1 ? -1f : 1f) : 0f;
        (float sin, float cos) = MathF.SinCos(local);
        var next = me + new NVector3(cos * aside - sin * ahead, 0f, -sin * aside - cos * ahead) * 0.9f;
        bool falls = ship.Hull?.Buildings.Values.FirstOrDefault() is not { } hull || !(MathF.Abs(Decks.TopAt(hull, next.X, next.Z) - me.Y) < 0.4f);
        Pitch = -0.1f;
        return (falls ? default : new Vector2(aside, ahead), yaw, buttons);
    }

    // --- The camera -----------------------------------------------------------------------------

    private string _shot = "";
    private double _since;
    private float _side = 1f, _turn;
    private uint _star;
    private double _moved;
    private Vector3 _from, _at;

    /// <summary>Where the camera of the film is, and how wide it looks. Call it once for each picture.</summary>
    /// <param name="free">How much of a way is free, from 0 to 1.</param>
    /// <param name="stands">Where someone stands, by their number, or null.</param>
    public (Vector3 From, Vector3 At, float Fov)? Direct(double now, float delta, Func<Vector3, Vector3, float> free, Func<uint, Vector3?> stands)
    {
        if (!_ready || Ours is not { } ours || Theirs is not { } theirs && !Boarded && _met == 0)
            return null;
        Placed mine = ours.PlacedAt(now, _session.Frames);
        Vector3 us = mine.Middle.ToGodot() + Vector3.Up * 1.4f, them = Theirs is { } t ? t.PlacedAt(now, _session.Frames).Middle.ToGodot() + Vector3.Up * 2f : us + Vector3.Forward * 30f;
        Vector3 ahead = ((them - us) with { Y = 0f }).Normalized(), across = ahead.Cross(Vector3.Up);
        float gap = us.DistanceTo(them);
        double age = _clock - _since;
        string shot = _shot;
        bool flies = _session.Ropes.Any(r => r.Arrow != 0);
        if (Boarded || _met > 0)
            shot = !Boarded ? _quiet > 3 * Second ? "end" : _shot : _met < 3 * Second ? "land" : age > 6.5 && _shot.StartsWith("melee") || !_shot.StartsWith("melee") ? $"melee{_step}" : _shot;
        else if (Rope)
            shot = !_shot.StartsWith("rope") ? "rope" : age > 5 && gap > 26f && _shot == "rope" ? "rope2" : gap < 24f ? "rope3" : _shot;
        else if (flies || _clock - Fired < 2.2)
            shot = "bolt";
        else if (_guns.Fires && gap < 60f)
            shot = "aim";
        else if (_shot is not ("wide" or "deck" or "hull") || age > 6)
            shot = _shot switch { "wide" => "deck", "deck" => "hull", _ => "wide" };
        bool cut = shot != _shot;
        if (cut)
        {
            (_shot, _since, _side) = (shot, _clock, shot is "rope" or "rope2" or "rope3" ? _side : -_side);
            GD.Print($"[show] {shot} at {_step / (float)Second:0.0} s, {gap:0} m");
            if (shot.StartsWith("melee"))
            {
                // Whoever has someone closest to them, and not the same one again
                double view = _session.ViewTick(_clock);
                _star = new[] { _session.LocalId }.Concat(_session.Entities.Keys).Where(id => stands(id) != null).OrderBy(id => (id == _star ? 6f : 0f) + Boarders.Min(b => (Place(b, mine, view) - stands(id)!.Value).Length())).First();
            }
        }
        Vector3 from, at;
        float fov = 55f, soft = 5f;
        Vector3 me = stands(_session.LocalId) ?? us;
        switch (_shot.StartsWith("melee") ? "melee" : _shot)
        {
            case "wide":
                (from, at) = ((us + them) / 2f + across * _side * (gap * 0.42f + 9f) + Vector3.Up * 4f, (us + them) / 2f + Vector3.Up * 3f);
                break;
            case "deck":
                (from, at) = (us - ahead * 8.5f + across * _side * 3.5f + Vector3.Up * 4.2f, us + ahead * 9f + Vector3.Up * 1f);
                break;
            case "hull":
                (from, at, fov) = (them + ahead * 7f + across * _side * 13f + Vector3.Up * 6f, them * 0.7f + us * 0.3f + Vector3.Up * 2f, 60f);
                break;
            case "aim":
                (from, at, fov) = (me + across * _side * 2.4f + ahead * 1.5f + Vector3.Up * 1.7f, me + Vector3.Up * 1.25f + ahead * 0.4f, 50f);
                break;
            case "bolt":
                (from, at) = (me - ahead * 3.2f + across * _side * 1.3f + Vector3.Up * 2.3f, them);
                break;
            case "rope":
                (from, at) = ((us + them) / 2f + across * _side * (gap * 0.5f + 9f) + Vector3.Up * 3f, (us + them) / 2f + Vector3.Up * 2.5f);
                break;
            case "rope2":
                (from, at) = (us - ahead * 7f - across * _side * 3f + Vector3.Up * 3.6f, us + ahead * 9f + Vector3.Up * 0.8f);
                break;
            case "rope3" or "land":
                (from, at) = (us - ahead * 6f + across * _side * 4.5f + Vector3.Up * 3.4f, us + ahead * 2.5f + Vector3.Up * 0.4f);
                break;
            case "end":
                (from, at, soft) = (me + ahead * 3.6f + across * _side * 1.6f + Vector3.Up * 1.5f, me + Vector3.Up * 1.2f, 2f);
                break;
            default:
            {
                var hero = stands(_star) ?? me;
                double view = _session.ViewTick(_clock);
                var foe = Boarders.Select(b => Place(b, mine, view)).OrderBy(p => (p - hero).Length()).FirstOrDefault(hero + ahead);
                if ((foe - hero).Length() > 4f || Mathf.Abs(foe.Y - hero.Y) > 1.6f)
                    foe = hero + ((foe - hero) with { Y = 0f }).LimitLength(1.6f);
                Vector3 to = (foe - hero).LimitLength(3f), middle = hero + to * 0.5f + Vector3.Up * 1.15f;
                float line = Mathf.Atan2(to.X, to.Z), far = 3.7f;
                Vector3 Off(float turn) => new Vector3(Mathf.Sin(turn), 0.24f, Mathf.Cos(turn)) * far;
                var all = Boarders.Select(b => Place(b, mine, view)).Concat(_session.Entities.Keys.Append(_session.LocalId).Select(stands).OfType<Vector3>()).Where(p => (p - hero).Length() > 0.3f && (p - foe).Length() > 0.3f).ToList();
                // How many others stand between both and the camera
                float Hidden(float turn) => all.Count(p => ((p - middle) with { Y = 0f }) is var off && off.Dot(Off(turn).Normalized()) is > 0.6f and < 4.4f && Mathf.Abs(off.Cross(Off(turn).Normalized()).Y) < 0.9f);
                if (cut || free(middle, Off(_turn)) < 0.9f || age > 2.5 && Hidden(_turn) > 0 && _clock - _moved > 2.5)
                {
                    _moved = _clock;
                    // Across the line between both, unless something is in the way
                    _turn = Enumerable.Range(0, 16).Select(i => i * Mathf.Tau / 16f)
                        .OrderByDescending(a => (free(middle, Off(a)) >= 0.99f ? 2f : free(middle, Off(a))) + 0.8f * Mathf.Abs(Mathf.Sin(a - line)) - 0.7f * Hidden(a) - (cut ? 0f : 0.5f * Mathf.Abs(Mathf.AngleDifference(a, _turn)))).First();
                }
                (from, at, fov) = (middle + Off(_turn), middle, 58f);
                break;
            }
        }
        // Everything moves along with our ship, and is only softened as seen from there.
        Vector3 rel = mine.Middle.ToGodot();
        float part = cut ? 1f : 1f - Mathf.Exp(-soft * delta);
        (_from, _at) = (_from.Lerp(from - rel, part), _at.Lerp(at - rel, part));
        return (_from + rel, _at + rel, fov);
    }

    private Vector3 Place(RemoteCreature c, in Placed on, double view) => on.ToWorld(c.PositionAt(view, _session.Terrain!)).ToGodot();

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        GD.Print($"[show] RESULT place={_place} met={_met / Second} died={_died} {_step / Second} s: {string.Join(" ", _notes)}");
        return 0;
    }
}
