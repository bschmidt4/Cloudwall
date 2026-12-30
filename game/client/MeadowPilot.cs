using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Walks through the test meadow, takes a fruit out of a chest, eats it, and uses what it teaches.</summary>
/// <param name="film">Whether it shows some of the most striking powers, for a film.</param>
public sealed class MeadowPilot(ClientSession session, Func<string> prompt, bool film) : IPilot
{
    private readonly List<string> _problems = [];
    private IEnumerator<(Vector2, Buttons)>? _script;
    private float _yaw, _pitch;
    private bool _done;

    public string? Picture { get; private set; }
    public float? Pitch => _pitch;
    private NVector3 Me => session.Predicted.Position;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (_done)
            return (Vector2.Zero, _yaw, Buttons.None);
        _script ??= Walk().GetEnumerator();
        _done = !_script.MoveNext();
        return _done ? (Vector2.Zero, _yaw, Buttons.None) : (_script.Current.Item1, _yaw, _script.Current.Item2);
    }

    private void Face(NVector2 at) => _yaw = MathF.Atan2(-(at.X - Me.X), -(at.Y - Me.Z));

    private IEnumerable<(Vector2, Buttons)> Stay(int ticks, Buttons buttons = Buttons.None)
    {
        for (int i = 0; i < ticks; i++)
            yield return (Vector2.Zero, buttons);
    }

    private IEnumerable<(Vector2, Buttons)> Go(NVector2 to, float near)
    {
        for (int i = 0; i < 900 && NVector2.Distance(new(Me.X, Me.Z), to) > near; i++)
        {
            Face(to);
            yield return (new Vector2(0f, 1f), film ? Buttons.Sprint : Buttons.None);
        }
        if (NVector2.Distance(new(Me.X, Me.Z), to) > near + 0.3f)
            _problems.Add($"never came to {to}, but to {Me}");
    }

    private IEnumerable<(Vector2, Buttons)> Walk()
    {
        while (session.Terrain == null)
            yield return (Vector2.Zero, Buttons.None);
        var (rows, arrive) = TestMeadow.Plan(session.Terrain.Land, session.Data);
        _yaw = MathF.PI;
        _pitch = -0.12f;
        foreach (var t in Stay(film ? 90 : 240)) yield return t;
        Picture = "meadow-arrive";
        yield return (Vector2.Zero, Buttons.None);
        Spell[] shown = [Spell.Giant, Spell.Wolf, Spell.Firering, Spell.Thunder, Spell.Tornado, Spell.Meteor];
        foreach (var spot in film ? rows.SelectMany(r => r.Spots).Where(s => s.Item == "strange_fruit" && shown.Contains((Spell)s.Kind)).OrderBy(s => s.At.Y) : rows.Take(3).Select(r => r.Spots[1]))
        {
            foreach (var t in Go(new(arrive.X, spot.At.Y - 1.6f), 0.4f)) yield return t;
            foreach (var t in Go(spot.At - new NVector2(0f, 1.6f), 0.3f)) yield return t;
            Face(spot.At);
            _pitch = -0.45f;
            foreach (var t in Stay(40)) yield return t;
            GD.Print($"[meadow] {spot.Label}: {prompt()}");
            Picture = $"meadow-{(Spell)spot.Kind}";
            yield return (Vector2.Zero, Buttons.None);
            var chest = session.Objects.Values.Where(o => o.Kind == ObjectKind.Cache).MinBy(o => NVector2.Distance(new(o.Placed.Position.X, o.Placed.Position.Z), spot.At))!;
            session.PickUp(chest.Id);
            foreach (var t in Stay(30)) yield return t;
            int slot = session.Pack.Slots.ToList().FindIndex(s => !s.Empty && session.Data.Items[s.Item].Fruit);
            if (slot < 0)
            {
                _problems.Add($"no fruit from {spot.Label}");
                continue;
            }
            session.Absorb(slot);
            foreach (var t in Stay(60)) yield return t;
            if (session.Powers.Gift.Deed != (Spell)spot.Kind)
                _problems.Add($"{spot.Label} taught {session.Powers.Gift.Deed}");
            _pitch = -0.1f;
            if (film)
            {
                // Where there is room to see it.
                foreach (var t in Go(new(arrive.X, spot.At.Y - 1.6f), 0.4f)) yield return t;
                _yaw = MathF.PI;
                _pitch = -0.2f;
                foreach (var t in Stay(50)) yield return t;
            }
            foreach (var t in Stay(4, Buttons.Gift)) yield return t;
            foreach (var t in Stay(8)) yield return t;
            Picture = $"meadow-uses-{(Spell)spot.Kind}";
            foreach (var t in Stay(film ? 120 : 90)) yield return t;
        }
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string problem in _problems)
            GD.Print($"[meadow] PROBLEM: {problem}");
        GD.Print(_problems.Count == 0 ? "[meadow] PASS" : "[meadow] FAIL");
        return _problems.Count == 0 ? 0 : 1;
    }
}
