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
/// Checks clans through the same buttons that people use. "founder" builds a house with a door, founds a clan and asks "recruit" to join, who can
/// only then open that door. "defector" is the recruit again after the server was killed, still can, leaves, and then can't.
/// </summary>
public sealed class ClanPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly ClanView _view;
    private readonly string _role;
    private readonly List<string> _problems = [];
    private readonly List<BuildProblem> _refused = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step;
    private bool _done;

    public ClanPilot(ClientSession session, string role, ClanView view)
    {
        (_session, _role, _view) = (session, role, view);
        session.BuildRefused += _refused.Add;
        _work = (role == "founder" ? Found() : role == "recruit" ? Join() : Return()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public bool? WantsPack { get; private set; }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (!_done && ++_step > 30 * 80)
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
        return default;
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 450)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}");
    }

    private void Type(Key key)
    {
        foreach (bool pressed in new[] { true, false })
            _view.GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = key < Key.Special ? char.ToLowerInvariant((char)key) : 0, Pressed = pressed });
    }

    private void Press(string button)
    {
        if (!_view.Press(button))
            _problems.Add($"there is no button \"{button}\"");
    }

    private Piece? Door => _session.Builds!.Buildings.Values.SelectMany(b => b.Pieces).FirstOrDefault(p => p.Shape == PieceShape.Door);
    private uint Other => _session.Entities.Keys.FirstOrDefault();
    private void GoTo(NVector3 at) => _session.Teleport(at.X, at.Z);

    private IEnumerable<int> Build(string item, Func<Site> site)
    {
        _session.GiveItem(_session.Data.Find(item)!.Index, 1);
        foreach (int w in Until(() => _session.Shoulder != null, $"it has a {item}"))
            yield return w;
        _session.Place(site());
        foreach (int w in Until(() => _session.Shoulder == null, $"the {item} stands"))
            yield return w;
        yield return 5;
    }

    private IEnumerable<int> Meet()
    {
        foreach (int w in Until(() => _session.Entities.Count > 0, "someone else is there", 900))
            yield return w;
        for (int i = 0; i < 8 && _session.People.Count == 0; i++)
        {
            _session.Greet(Other);
            yield return 30;
        }
        foreach (int w in Until(() => _session.People.Count > 0, "they have met"))
            yield return w;
    }

    private IEnumerable<int> Found()
    {
        yield return 60;
        var spot = BuildPilot.FindSpot(_session);
        GoTo(spot + new NVector3(-4f, 0f, 0f));
        yield return 30;
        foreach (int w in Build("wood_foundation", () => _session.Builds!.Snap(_session.Data.PieceOf(_session.Data.Find("wood_foundation"))!, spot, 0f, 0, _session.Terrain!)!.Value))
            yield return w;
        uint house = _session.Builds!.Buildings.Keys.First();
        foreach (string item in new[] { "wood_doorway", "wood_door" })
            foreach (int w in Build(item, () => new Site(house, new Place(0, 0, 1))))
                yield return w;
        foreach (int w in Meet())
            yield return w;
        WantsPack = true;
        yield return 5;
        var field = _view.Click();
        foreach (var key in new[] { Key.E, Key.W, Key.T })
        {
            Type(key);
            yield return 2;
        }
        if (field.Text != "ewt" || !field.IsVisibleInTree())
            _problems.Add($"typing \"ewt\" gave \"{field.Text}\"");
        Type(Key.Tab);
        yield return 2;
        if (field.HasFocus())
            _problems.Add("Tab doesn't end typing");
        WantsPack = false;
        yield return 5;
        _view.Found("Sky Foxes");
        foreach (int w in Until(() => _session.Clan?.Name == "Sky Foxes", "the clan is founded"))
            yield return w;
        // The recruit tries the door first.
        yield return 90;
        WantsPack = true;
        yield return 5;
        Press("Invite");
        yield return 5;
        Picture = "clan-invite";
        foreach (int w in Until(() => _session.Clan?.Members.Count == 2, "the recruit joined"))
            yield return w;
        yield return 10;
        Picture = "clan-members";
        yield return 5;
        WantsPack = false;
        foreach (int w in Until(() => Door?.Open == true, "the recruit opened the door"))
            yield return w;
        Picture = "clan-mate";
        yield return 30;
    }

    private IEnumerable<int> Join()
    {
        yield return 60;
        GoTo(BuildPilot.FindSpot(_session) + new NVector3(-4f, 0f, 2f));
        foreach (int w in Until(() => Door != null, "there is a door", 900))
            yield return w;
        foreach (int w in Meet())
            yield return w;
        _session.UsePiece(Door!.Id);
        foreach (int w in Until(() => _refused.Contains(BuildProblem.Private), "the door stays shut for strangers"))
            yield return w;
        var asked = false;
        _session.Invited += (_, _) => asked = true;
        WantsPack = true;
        foreach (int w in Until(() => asked, "they are asked to join"))
            yield return w;
        yield return 5;
        Picture = "clan-asked";
        yield return 5;
        Press("Join");
        foreach (int w in Until(() => _session.Clan?.Members.Count == 2, "they are in"))
            yield return w;
        WantsPack = false;
        yield return 40;
        _session.UsePiece(Door!.Id);
        foreach (int w in Until(() => Door?.Open == true, "the door opens for members"))
            yield return w;
        yield return 30;
    }

    private IEnumerable<int> Return()
    {
        yield return 60;
        GoTo(BuildPilot.FindSpot(_session) + new NVector3(-4f, 0f, 2f));
        foreach (int w in Until(() => Door != null, "there is a door", 900))
            yield return w;
        if (_session.Clan is not { Name: "Sky Foxes", Members: [{ Name: "founder", Online: false }, { Name: "recruit", Online: true }] })
            _problems.Add($"the clan is {_session.Clan?.Name} with {string.Join(", ", _session.Clan?.Members ?? [])}");
        bool open = Door!.Open;
        _session.UsePiece(Door.Id);
        foreach (int w in Until(() => Door?.Open == !open, "the door still works"))
            yield return w;
        WantsPack = true;
        yield return 5;
        Press("Leave the clan");
        yield return 5;
        if (_session.Clan == null)
            _problems.Add("one click was enough to leave");
        Press("Really leave? What the others built will be closed to you");
        foreach (int w in Until(() => _session.Clan == null, "they left"))
            yield return w;
        _session.UsePiece(Door!.Id);
        foreach (int w in Until(() => _refused.Contains(BuildProblem.Private), "the door stays shut again"))
            yield return w;
        Picture = "clan-left";
        yield return 5;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[clan] {_role} PROBLEM: {p}");
        GD.Print($"[clan] RESULT role={_role} problems={_problems.Count} in {_step / 30} s");
        return _problems.Count == 0 ? 0 : 1;
    }
}
