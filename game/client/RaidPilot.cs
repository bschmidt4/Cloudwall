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
/// Checks breaking in, on a server where little is enough. "owner" builds a wooden and a stone wall. "raider" cuts down the first with an axe and
/// blows up the second, and then finds that what is left is tougher once the owner has left.
/// </summary>
public sealed class RaidPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly string _role;
    private readonly Func<string> _prompt;
    private readonly Func<(bool Shown, float Done)> _cracks;
    private readonly List<string> _problems = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly List<(uint By, uint Piece, float Worn, bool Tough)> _struck = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step, _set, _blasts;
    private float _yaw;
    private bool _done, _swings;

    public RaidPilot(ClientSession session, string role, Func<string> prompt, Func<(bool Shown, float Done)> cracks)
    {
        (_session, _role, _prompt, _cracks) = (session, role, prompt, cracks);
        session.BuildRefused += _refused.Add;
        session.PieceStruck += (by, piece, worn, tough) => _struck.Add((by, piece, worn, tough));
        session.ChargeSet += (_, _, _) => _set++;
        session.Blast += (_, _) => _blasts++;
        _work = (role == "owner" ? Own() : Raid()).GetEnumerator();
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
        return (default, _yaw, _swings ? Buttons.Attack : Buttons.None);
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 450)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}. The prompt was \"{_prompt()}\"");
    }

    private Piece? Find(PieceShape shape, PieceMaterial material) =>
        _session.Builds!.Buildings.Values.SelectMany(b => b.Pieces).FirstOrDefault(p => p.Shape == shape && p.Kind.Material == material);
    private Piece? Wooden => Find(PieceShape.Wall, PieceMaterial.Wood);
    private Piece? Stone => Find(PieceShape.Wall, PieceMaterial.Stone);
    private void GoTo(NVector3 at) => _session.Teleport(at.X, at.Z);

    private IEnumerable<int> Build(string item, Func<Site> site)
    {
        _session.GiveItem(_session.Data.Find(item)!.Index, 1);
        foreach (int w in Until(() => _session.Shoulder != null, $"it has a {item}"))
            yield return w;
        _session.Place(site());
        foreach (int w in Until(() => _session.Shoulder == null, $"the {item} stands, refused for {string.Join(", ", _refused)}"))
            yield return w;
        yield return 5;
    }

    private IEnumerable<int> Own()
    {
        yield return 60;
        var spot = BuildPilot.FindSpot(_session);
        GoTo(spot + new NVector3(-4f, 0f, 0f));
        yield return 30;
        _yaw = -MathF.PI / 2f;
        foreach (int w in Build("stone_foundation", () => _session.Builds!.Snap(_session.Data.PieceOf(_session.Data.Find("stone_foundation"))!, spot, 0f, 0, _session.Terrain!)!.Value))
            yield return w;
        uint house = _session.Builds!.Buildings.Keys.First();
        foreach (int w in Build("stone_wall", () => new Site(house, new Place(0, 0, 0))))
            yield return w;
        foreach (int w in Build("wood_wall", () => new Site(house, new Place(0, 0, 1))))
            yield return w;
        foreach (int w in Until(() => _struck.Count > 0, "someone hits the wall", 1200))
            yield return w;
        uint wooden = _struck[0].Piece;
        _session.Mend(wooden);
        foreach (int w in Until(() => _refused.Contains(BuildProblem.JustHit) || _refused.Contains(BuildProblem.NeedsHammer), "repairs are refused"))
            yield return w;
        foreach (int w in Until(() => Wooden == null, "the wooden wall falls", 900))
            yield return w;
        // Out of the way of the blast
        GoTo(spot + new NVector3(-14f, 0f, 0f));
        foreach (int w in Until(() => Stone == null, "the stone wall falls", 1200))
            yield return w;
        if (_blasts == 0)
            _problems.Add("heard no blast");
        if (_struck.Any(s => s.Tough))
            _problems.Add("the base was tougher with its owner there");
    }

    private IEnumerable<int> Raid()
    {
        yield return 60;
        var spot = BuildPilot.FindSpot(_session);
        foreach (string item in new[] { "stone_axe", "stone_pick", "powder_charge" })
        {
            _session.GiveItem(_session.Data.Find(item)!.Index, 1);
            yield return 5;
        }
        GoTo(spot + new NVector3(0f, 0f, 3f));
        foreach (int w in Until(() => Wooden != null && Stone != null, "both walls stand", 1200))
            yield return w;
        uint wooden = Wooden!.Id;
        _session.Hold(1);
        foreach (int w in Until(() => _prompt().Contains("Only an axe or fire powder"), "a pick is no use against wood"))
            yield return w;
        _session.Hold(0);
        foreach (int w in Until(() => _prompt().Contains("Left click: break the wooden wall"), "an axe is"))
            yield return w;
        _swings = true;
        foreach (int w in Until(() => _struck.Count >= 3, "its blows land"))
            yield return w;
        if (_cracks() is not (true, > 0f))
            _problems.Add($"nothing shows how far it is: {_cracks()} beside \"{_prompt()}\"");
        Picture = "raid-axe";
        foreach (int w in Until(() => Wooden == null, "the wooden wall falls", 900))
            yield return w;
        _swings = false;
        if (_struck.Any(s => s.Piece != wooden || s.By != _session.LocalId))
            _problems.Add("something else was hit as well");

        _yaw = MathF.PI;
        GoTo(spot + new NVector3(0f, 0f, -3.4f));
        yield return 45;
        _session.Hold(2);
        Pitch = -0.5f;
        foreach (int w in Until(() => _prompt().Contains("light it"), "the charge can be set"))
            yield return w;
        Picture = "raid-place";
        yield return 5;
        _session.SetCharge(2, _session.Predicted.Position + new NVector3(0f, 0.8f, 1.2f));
        foreach (int w in Until(() => _set > 0, $"the charge burns, refused for {string.Join(", ", _refused)}"))
            yield return w;
        GoTo(spot + new NVector3(0f, 0f, -11f));
        Pitch = -0.1f;
        yield return 90;
        Picture = "raid-fuse";
        foreach (int w in Until(() => _blasts > 0, "it goes off"))
            yield return w;
        yield return 3;
        Picture = "raid-blast";
        yield return 5;
        foreach (int w in Until(() => Stone == null, "the stone wall is gone"))
            yield return w;
        if (_session.Vitals is not { Health: 100 })
            _problems.Add($"it was hurt eight meters away and has {_session.Vitals?.Health} health");

        // The owner leaves now, and what is left gets tougher after a few seconds.
        foreach (int w in Until(() => _session.Entities.Values.All(e => e.Slumber != Slumber.Awake), "the owner has left", 900))
            yield return w;
        yield return 30 * 8;
        _session.Hold(1);
        GoTo(spot + new NVector3(0f, 0f, -2.6f));
        Pitch = -0.9f;
        yield return 30;
        _struck.Clear();
        _swings = true;
        foreach (int w in Until(() => _struck.Count >= 2, "a pick hits the foundation"))
            yield return w;
        _swings = false;
        if (!_struck.All(s => s.Tough))
            _problems.Add("it is no tougher with the owner away");
        if (!_prompt().Contains("Its owners are away"))
            _problems.Add($"the prompt doesn't say that it is tougher: \"{_prompt()}\"");
        Picture = "raid-away";
        yield return 5;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[raid] {_role} PROBLEM: {p}");
        GD.Print($"[raid] RESULT role={_role} blows={_struck.Count} problems={_problems.Count} in {_step / 30} s");
        return _problems.Count == 0 ? 0 : 1;
    }
}
