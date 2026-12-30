using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Moves the camera for films while an automated player plays, as told by a file: each line has the second, what it looks at, the angle around it, how far away
/// and how high the camera is, how high it looks, and how wide. In between it glides, and wherever something else is looked at, or a line begins with "cut", it cuts.
/// What it looks at: "me", "ship" (the one they are on), "other" (the nearest other ship), "foe", "mate", "both" (them and the foe or mate), "isle" (the one they are on),
/// or a place such as "120,40,-300". Angles are those of the world, or with an f in front measured from where they face or the bow of that ship.
/// </summary>
public sealed class CameraCrew
{
    private readonly record struct Mark(double At, bool Cut, string What, bool Along, float Angle, float Far, float Up, float Look, float Wide, float Aside);

    private readonly List<Mark> _marks = [];
    private readonly ClientSession _session;
    private readonly GodotCollision _collision;
    private Vector3? _middle;
    private float _turn;
    private string _seen = "";
    private int _from = -1;

    /// <summary>Seconds since the first picture.</summary>
    public double Clock { get; private set; }

    public CameraCrew(string file, ClientSession session, GodotCollision collision)
    {
        (_session, _collision) = (session, collision);
        foreach (string line in File.ReadLines(file))
        {
            var words = line.Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (words.Count == 0)
                continue;
            bool cut = words[0] == "cut";
            if (cut)
                words.RemoveAt(0);
            float N(int i, float or) => i < words.Count ? float.Parse(words[i], CultureInfo.InvariantCulture) : or;
            bool along = words[2][0] == 'f';
            _marks.Add(new(N(0, 0f), cut, words[1], along, Mathf.DegToRad(float.Parse(words[2].TrimStart('f'), CultureInfo.InvariantCulture)), N(3, 6f), N(4, 2f), N(5, 1.2f), N(6, 50f), N(7, 0f)));
        }
    }

    /// <summary>Where that is now, and which way it faces.</summary>
    private (Vector3 At, float Facing)? Find(string what, CharacterView self, double view, Func<uint, CharacterView?> others)
    {
        double now = _session.FrameNow;
        ref readonly var me = ref _session.Predicted;
        ushort on = me.Frame;
        Vector3 here = self.Position;
        (Vector3, float) Ship(ShipFrame ship) => ship.PlacedAt(now, _session.Frames) is var at ? (at.Middle.ToGodot(), at.Yaw) : default;
        Vector3? Foe() => _session.Creatures.Values.Where(c => c.Kind.ToString() is not ("Rabbit" or "Deer" or "Horse" or "Trader")).Select(c => (Vector3?)_session.Frames.At(c.Frame, now).ToWorld(c.PositionAt(view, _session.Terrain!)).ToGodot()).Where(p => p!.Value.DistanceTo(here) < 40f).OrderBy(p => p!.Value.DistanceTo(here)).FirstOrDefault();
        Vector3? Mate() => _session.Entities.Keys.Select(id => others(id)?.Position).Where(p => p != null).OrderBy(p => p!.Value.DistanceTo(here)).FirstOrDefault();
        float Toward(Vector3 there) => MathF.Atan2(-(there.X - here.X), -(there.Z - here.Z));
        switch (what)
        {
            case "me": return (here, _session.Frames.At(on, now).FacingOut(me.Facing));
            case "ship": return _session.Frames.Ship(on) is { } mine ? Ship(mine) : (here, 0f);
            case "other": return _session.Frames.Ships.Where(s => s.Id != on).OrderBy(s => Ship(s).Item1.DistanceTo(here)).FirstOrDefault() is { } theirs ? Ship(theirs) : null;
            case "foe": return Foe() is { } foe ? (foe, Toward(foe)) : null;
            case "mate": return Mate() is { } mate ? (mate, Toward(mate)) : null;
            case "both": return (Foe() ?? Mate()) is { } them && them.DistanceTo(here) < 14f ? ((here + them) / 2f, Toward(them)) : (here, me.Facing);
            case "isle": return _session.Frames.Get(on) is { } isle ? (isle.PositionAt(now).ToGodot(), 0f) : null;
        }
        var parts = what.Split(',').Select(p => float.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        return (new Vector3(parts[0], parts[1], parts[2]), 0f);
    }

    /// <summary>Puts the camera where it belongs for this picture.</summary>
    public void Place(Camera3D camera, CharacterView self, double view, Func<uint, CharacterView?> others, double delta)
    {
        Clock += delta;
        if ((int)Clock != (int)(Clock - delta))
        {
            var n = self.Position;
            var ship = _session.Frames.Ships.Select(s => $" ship{(s.Pirates ? "!" : "")} {s.PlacedAt(_session.FrameNow, _session.Frames).Middle:0}");
            GD.Print(FormattableString.Invariant($"[crew] {(int)Clock} at {n.X:0},{n.Y:0.0},{n.Z:0} faces {Mathf.RadToDeg(_session.Frames.At(_session.Predicted.Frame, _session.FrameNow).FacingOut(_session.Predicted.Facing)):0} on {_session.Predicted.Frame}{string.Concat(ship)}"));
        }
        int i = _marks.FindLastIndex(m => m.At <= Clock);
        if (i < 0 || Find(_marks[i].What, self, view, others) is not { } found)
            return;
        var a = _marks[i];
        // Whoever is followed may jerk a little, and the camera must not.
        bool anew = i != _from && (a.Cut || a.What != _seen) || _middle is { } was && was.DistanceTo(found.At) > 25f;
        (_from, _seen) = (i, a.What);
        float soon = 1f - Mathf.Exp(-9f * (float)delta), slowly = 1f - Mathf.Exp(-1.6f * (float)delta);
        // Things that move steadily are followed exactly: only up and down is smoothed, since steps and hills are what jerks.
        _middle = anew || _middle is not { } old ? found.At : new Vector3(found.At.X, Mathf.Lerp(old.Y, found.At.Y, soon), found.At.Z);
        _turn = anew ? found.Facing : _turn + Mathf.Wrap(found.Facing - _turn, -Mathf.Pi, Mathf.Pi) * slowly;
        var b = i + 1 < _marks.Count && _marks[i + 1] is { Cut: false } next && next.What == a.What ? next : a;
        float t = b.At > a.At ? (float)((Clock - a.At) / (b.At - a.At)) : 0f;
        float L(Func<Mark, float> of) => Mathf.Lerp(of(a), of(b), t);
        float angle = L(m => m.Angle) + (a.Along ? _turn : 0f);
        Vector3 way = new(MathF.Sin(angle), 0f, MathF.Cos(angle)), right = new(way.Z, 0f, -way.X);
        Vector3 from = _middle.Value + way * L(m => m.Far) + Vector3.Up * L(m => m.Up);
        Vector3 at = _middle.Value + Vector3.Up * L(m => m.Look) + right * L(m => m.Aside);
        // Not into a hill
        if (_session.Terrain is { } land && land.HeightAt(from.X, from.Z) is var soil && float.IsFinite(soil) && from.Y < soil + 0.35f && from.Y > soil - 30f)
            from.Y = soil + 0.35f;
        camera.LookAtFromPosition(from, at);
        camera.Fov = L(m => m.Wide);
    }
}
