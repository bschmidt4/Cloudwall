using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks the four staffs. "foil" builds a stone wall and stands beside it. "mage" throws fire at them and then a gust, which must throw them back. Then
/// foil raises a ward, which must stop the next bolt. At last mage leaps across the meadow, and at the wall, which must stop them.
/// </summary>
public sealed class MagicPilot : IPilot
{
    private const float Away = 7f;

    private readonly ClientSession _session;
    private readonly string _role;
    private readonly Func<string> _prompt;
    private readonly MagicField _magic;
    private readonly List<string> _problems = [], _notes = [];
    private readonly List<(uint By, Spell Spell)> _seen = [];
    private readonly List<BlowResult> _results = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step;
    private float _yaw, _lost;
    private bool _done;
    private Buttons _buttons;

    public MagicPilot(ClientSession session, string role, Func<string> prompt, MagicField magic)
    {
        (_session, _role, _prompt, _magic) = (session, role, prompt, magic);
        session.SpellCast += (by, spell, _, _, _) => _seen.Add((by, spell));
        session.HitReceived += (_, _, _, result) => _results.Add(result);
        session.Hurt += (_, amount, _) => _lost += amount;
        _work = (role == "foil" ? Stand() : Cast()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; } = -0.1f;

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (!_done && ++_step > 30 * 90)
        {
            _problems.Add("took too long");
            _done = true;
        }
        if (!_done && --_wait <= 0)
        {
            if (_work.MoveNext())
                _wait = _work.Current;
            else
                _done = true;
        }
        return (default, _yaw, _buttons);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 450)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}. The prompt was \"{_prompt()}\"");
    }

    private Piece? Wall => _session.Builds!.Buildings.Values.SelectMany(b => b.Pieces).FirstOrDefault(p => p.Shape == PieceShape.Wall);
    private RemoteEntity? Other => _session.Entities.Values.FirstOrDefault();
    private void GoTo(NVector3 at) => _session.Teleport(at.X, at.Z);
    private void Give(string item) => _session.GiveItem(_session.Data.Find(item)!.Index, 1);

    private IEnumerable<int> Build(string item, Func<Site> site)
    {
        Give(item);
        foreach (int w in Until(() => _session.Shoulder != null, $"it has a {item}"))
            yield return w;
        _session.Place(site());
        foreach (int w in Until(() => _session.Shoulder == null, $"the {item} stands"))
            yield return w;
        yield return 5;
    }

    private IEnumerable<int> Click()
    {
        _buttons = Buttons.Attack;
        yield return 3;
        _buttons = Buttons.None;
        yield return 1;
    }

    private IEnumerable<int> Stand()
    {
        yield return 60;
        var spot = BuildPilot.FindSpot(_session);
        GoTo(spot + new NVector3(-4f, 0f, 0f));
        yield return 30;
        foreach (int w in Build("stone_foundation", () => _session.Builds!.Snap(_session.Data.PieceOf(_session.Data.Find("stone_foundation"))!, spot, 0f, 0, _session.Terrain!)!.Value))
            yield return w;
        uint house = _session.Builds!.Buildings.Keys.First();
        foreach (int w in Build("stone_wall", () => new Site(house, new Place(0, 0, 1))))
            yield return w;
        Give("staff_ward");
        _yaw = MathF.PI;
        foreach (int w in Until(() => _results.Contains(BlowResult.Hit), "a bolt hits", 1500))
            yield return w;
        if (_lost != 45)
            _problems.Add($"the bolt took {_lost} health");
        var stood = _session.Predicted.Position;
        foreach (int w in Until(() => _seen.Any(s => s.Spell == Spell.Gust), "there is a gust", 900))
            yield return w;
        yield return 45;
        float thrown = NVector3.Distance(stood, _session.Predicted.Position);
        _notes.Add($"thrown {thrown:0.0} m");
        if (thrown < 2.5f)
            _problems.Add($"the gust threw it only {thrown:0.0} m");
        GoTo(spot + new NVector3(-4f, 0f, 0f));
        yield return 30;
        foreach (int w in Until(() => _prompt().Contains("raise a dome"), "the ward can be raised"))
            yield return w;
        foreach (int w in Click())
            yield return w;
        foreach (int w in Until(() => _magic.Domes == 1, "the ward stands"))
            yield return w;
        // Twice, because a slow frame can skip a step.
        Picture = "magic-ward";
        yield return 1;
        Picture = "magic-ward";
        yield return 5;
        foreach (int w in Until(() => _results.Contains(BlowResult.Warded), "the ward takes a bolt"))
            yield return w;
        if (_lost != 45)
            _problems.Add($"the ward let something through: {_lost}");
        foreach (int w in Until(() => _seen.Count(s => s.Spell == Spell.Blink) >= 2, "it sees two leaps", 1200))
            yield return w;
        yield return 60;
        foreach (int w in Until(() => _magic.Domes == 0, "the ward has faded", 500))
            yield return w;
    }

    private IEnumerable<int> Aimed()
    {
        for (int i = 0; i < 12; i++)
        {
            if (Other is { } foil)
                (_yaw, Pitch) = Towards(foil.Sample(double.MaxValue).Position + new NVector3(0f, 1.1f, 0f));
            yield return 1;
        }
    }

    private IEnumerable<int> Cast()
    {
        yield return 60;
        var spot = BuildPilot.FindSpot(_session);
        foreach (string staff in new[] { "staff_fire", "staff_wind", "staff_leap" })
        {
            Give(staff);
            yield return 5;
        }
        var stand = spot + new NVector3(-4f, 0f, Away);
        GoTo(stand);
        foreach (int w in Until(() => Wall != null && Other != null, "the wall stands", 1200))
            yield return w;
        yield return 60;
        _session.Hold(0);
        foreach (int w in Until(() => _prompt().Contains("Click: throw a bolt"), "it can throw fire"))
            yield return w;
        foreach (int w in Aimed())
            yield return w;
        foreach (int w in Click())
            yield return w;
        Picture = "magic-bolt";
        foreach (int w in Until(() => _results.Contains(BlowResult.Hit), "the bolt hits"))
            yield return w;
        _session.Hold(1);
        GoTo(spot + new NVector3(-4f, 0f, 4f));
        foreach (int w in Until(() => _prompt().Contains("Click: throw back"), "it can raise a gust"))
            yield return w;
        yield return 45;
        foreach (int w in Aimed())
            yield return w;
        foreach (int w in Click())
            yield return w;
        Picture = "magic-gust";
        yield return 20;
        _session.Hold(0);
        GoTo(stand);
        foreach (int w in Until(() => _magic.Domes == 1, "the other raises a ward", 900))
            yield return w;
        yield return 30;
        foreach (int w in Aimed())
            yield return w;
        foreach (int w in Click())
            yield return w;
        foreach (int w in Until(() => _results.Contains(BlowResult.Warded), "the ward takes the bolt"))
            yield return w;

        _session.Hold(2);
        // In front of the wall, looking along it
        GoTo(spot + new NVector3(-4f, 0f, 5f));
        (_yaw, Pitch) = (-MathF.PI / 2f, 0f);
        yield return 120;
        foreach (int w in Until(() => _prompt().Contains("Click: jump up to 8"), "it can leap"))
            yield return w;
        var before = _session.Predicted.Position;
        int corrections = _session.Corrections;
        foreach (int w in Click())
            yield return w;
        Picture = "magic-leap";
        yield return 45;
        var moved = _session.Predicted.Position - before;
        float far = new Vector2(moved.X, moved.Z).Length();
        _notes.Add($"leapt {far:0.0} m with {_session.Corrections - corrections} corrections");
        if (far is < 7f or > 8.5f)
            _problems.Add($"the leap went {far:0.0} m");
        if (_session.Corrections - corrections > 1)
            _problems.Add($"{_session.Corrections - corrections} corrections after a leap");
        GoTo(spot + new NVector3(0f, 0f, 5f));
        _yaw = 0f;
        yield return 90;
        foreach (int w in Click())
            yield return w;
        yield return 45;
        float z = _session.Predicted.Position.Z - spot.Z;
        _notes.Add($"stopped {z - 1.5f:0.0} m before the wall");
        if (z is < 1.5f or > 3.5f)
            _problems.Add($"the wall is at 1.5, and it stopped at {z:0.0}");
        Picture = "magic-wall";
        yield return 5;
    }

    /// <summary>What to look at to hit something that stands still.</summary>
    private (float Yaw, float Pitch) Towards(NVector3 at)
    {
        float yaw = 0f, pitch = 0f;
        for (int i = 0; i < 4; i++)
        {
            var to = at - ArrowFlight.Shoulder(_session.Predicted.Position, yaw);
            (yaw, pitch) = (MathF.Atan2(-to.X, -to.Z), MathF.Atan2(to.Y + 0.12f, new Vector2(to.X, to.Z).Length()));
        }
        return (yaw, pitch);
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[magic] {_role} PROBLEM: {p}");
        GD.Print($"[magic] RESULT role={_role} {string.Join(", ", _notes)} problems={_problems.Count} in {_step / 30} s");
        return _problems.Count == 0 ? 0 : 1;
    }
}
