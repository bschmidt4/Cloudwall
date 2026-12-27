using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Checks what admins can do through the window and the keys that people use. "warden" watches "culprit" unseen, goes there and back, tells everyone
/// something, flies about, settles what the culprit reported, gives back what they lost, and in the end bans them. The culprit walks in circles, and
/// once everyone was told something reports the warden and falls off the land.
/// </summary>
public sealed class AdminPilot : IPilot
{
    private readonly ClientSession _session;
    private readonly Action<Key> _type;
    private readonly Func<AdminView?> _view;
    private readonly Func<ReportView?> _reports;
    /// <summary>Which way the culprit runs, or null for in circles.</summary>
    private float? _runs;
    private readonly Func<string> _prompt, _news;
    private readonly string _role;
    private readonly List<string> _problems = [];
    private readonly IEnumerator<int> _work;
    private int _wait, _step;
    private bool _done;

    public AdminPilot(ClientSession session, string role, Action<Key> type, Func<AdminView?> view, Func<ReportView?> reports, Func<string> prompt, Func<string> news)
    {
        (_session, _role, _type, _view, _reports, _prompt, _news) = (session, role, type, view, reports, prompt, news);
        _work = (role == "warden" ? Keep() : Stroll()).GetEnumerator();
    }

    public string? Picture { get; private set; }
    public float? Pitch { get; private set; }

    public (Vector2 Move, float Yaw, Buttons Buttons) Decide(double clock)
    {
        Picture = null;
        if (!_done && ++_step > 30 * 100)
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
        return _role == "culprit" ? (new Vector2(0f, _reports()?.Visible == true ? 0f : 1f), _runs ?? _step * 0.02f, Buttons.None) : default;
    }

    private IEnumerable<int> Until(Func<bool> done, string what, int limit = 450)
    {
        while (!done() && limit-- > 0)
            yield return 1;
        if (limit <= 0)
            _problems.Add($"waited in vain until {what}");
    }

    private void Press(string button)
    {
        if (_view()?.Press(button) != true)
            _problems.Add($"the button \"{button}\" does nothing");
    }

    private void Expect(bool so, string what)
    {
        if (!so)
            _problems.Add(what);
    }

    private NVector3? Culprit => _session.Sight?.Here.Where(p => p.Name == "culprit").Select(p => (NVector3?)p.At).FirstOrDefault();

    private IEnumerable<int> Keep()
    {
        Expect(_session.IsAdmin, "is no admin");
        yield return 60;
        var home = _session.Here;
        _type(Key.Quoteleft);
        foreach (int w in Until(() => _view()?.Visible == true && Culprit != null, "the window shows the culprit", 900))
            yield return w;
        _view()!.Choose("culprit");
        yield return 5;
        Picture = "admin-people";
        yield return 5;

        Press("Watch unseen");
        foreach (int w in Until(() => _session.Watching.Name == "culprit", "it watches the culprit"))
            yield return w;
        _type(Key.Escape);
        yield return 60;
        Expect(_view()?.Visible == false, "the window is still open");
        Expect(_prompt().Contains("culprit"), $"the prompt is \"{_prompt()}\"");
        Expect(_session.Entities.TryGetValue(_session.Watching.Id, out var them) && them.Name == "culprit", "whom it watches has no name");
        Picture = "admin-watching";
        yield return 5;
        _type(Key.E);
        foreach (int w in Until(() => _session.Watching.Id == 0, "it stopped watching"))
            yield return w;
        yield return 30;
        Expect(NVector3.Distance(_session.Here, home) < 1f, $"is {NVector3.Distance(_session.Here, home):0.0} m from where it was before it watched");

        // Far enough away to tell whether it went there
        _session.Teleport(home.X + 60f, home.Z);
        foreach (int w in Until(() => NVector3.Distance(_session.Here, home) > 40f, "it went away"))
            yield return w;
        yield return 30;
        var left = _session.Here;
        _type(Key.Quoteleft);
        yield return 5;
        _view()!.Choose("culprit");
        yield return 5;
        Press("Go to");
        foreach (int w in Until(() => _session.Entities.Values.Any(e => NVector3.Distance(e.Sample(double.MaxValue).Position, _session.Here) < 6f), "it is with the culprit"))
            yield return w;
        Press("Go back");
        foreach (int w in Until(() => NVector3.Distance(_session.Here, left) < 2f, "it is back"))
            yield return w;
        _session.Ask(AdminWish.Announce, text: "The world starts anew tomorrow");
        foreach (int w in Until(() => _news() == "The world starts anew tomorrow", "everyone was told"))
            yield return w;
        _type(Key.Escape);
        Picture = "admin-news";
        yield return 5;

        _type(Key.Z);
        foreach (int w in Until(() => _session.Soaring, "it flies"))
            yield return w;
        Pitch = -0.5f;
        for (int i = 0; i < 60; i++)
        {
            _session.SoarOn(new NVector3(4f, 1.5f, 0f));
            yield return 1;
        }
        yield return 20;
        Expect(NVector3.Distance(_session.Here, left) > 200f, "did not fly far");
        Picture = "admin-flying";
        yield return 5;
        _type(Key.Z);
        foreach (int w in Until(() => !_session.Soaring && _session.Predicted.Grounded, "it landed"))
            yield return w;
        Expect(NVector3.Distance(_session.Here, left) > 150f, "landed where it took off");

        Pitch = 0f;
        _type(Key.I);
        var land = _session.Terrain!.Land;
        float Inside() => land.EdgeRadius(NVector3.Normalize(_session.Here with { Y = 0 }).X, NVector3.Normalize(_session.Here with { Y = 0 }).Z) - (_session.Here with { Y = 0 }).Length();
        foreach (int w in Until(() => Inside() < 25f && _session.Predicted.Grounded, "it stands at the edge"))
            yield return w;
        yield return 60;
        Expect(Inside() is > 5f and < 25f, $"is {Inside():0} m from the edge");
        Picture = "admin-edge";
        yield return 5;

        _type(Key.Quoteleft);
        yield return 5;
        _view()!.Open("Reports");
        foreach (int w in Until(() => _session.Sight!.Reports.Any(r => r is { By: "culprit", About: "warden", Kind: ReportKind.Insults, Note: "Follows me around" }), "it sees what the culprit reported"))
            yield return w;
        _view()!.Open("Reports");
        yield return 5;
        Picture = "admin-reports";
        yield return 5;
        Press("This is settled");
        foreach (int w in Until(() => _session.Sight!.Open == 0, "the report is settled"))
            yield return w;
        _view()!.Open("Losses");
        foreach (int w in Until(() => _session.Sight!.Losses.Any(l => l.Name == "culprit"), "it sees what the culprit lost", 1200))
            yield return w;
        _view()!.Open("Losses");
        yield return 5;
        Picture = "admin-losses";
        yield return 5;
        Press("Give it back");
        foreach (int w in Until(() => _session.Sight!.Losses.Any(l => l.Given), "the culprit has it back"))
            yield return w;
        yield return 30;
        _view()!.Open("People");
        _view()!.Choose("culprit");
        yield return 5;
        Press("Ban");
        yield return 5;
        Expect(_session.Sight!.Bans.Count == 0, "one click was enough to ban");
        Press("Really ban culprit?");
        foreach (int w in Until(() => _session.Sight!.Bans.Any(b => b.Name == "culprit") && Culprit == null, "the culprit is banned"))
            yield return w;
        Expect(_session.Sight!.Deeds.Count >= 4, $"only {_session.Sight.Deeds.Count} deeds are written down");
        Picture = "admin-banned";
        yield return 5;
    }

    private IEnumerable<int> Stroll()
    {
        Expect(!_session.IsAdmin, "is an admin");
        foreach (int w in Until(() => _news() != "", "it heard the news", 1500))
            yield return w;
        _type(Key.Quoteleft);
        yield return 5;
        Expect(_view() == null && _reports()?.Visible == true, "the window for reports is not open");
        _reports()?.Choose(ReportOn.Name, ReportKind.Insults, "Follows me around", "warden");
        yield return 5;
        Picture = "report";
        yield return 5;
        _reports()?.Send();
        yield return 30;
        _type(Key.Escape);
        Expect(_reports()?.Visible == false, "the window is still open");

        ushort stone = _session.Data.Find("stone")!.Index;
        _session.GiveItem(stone, 7);
        foreach (int w in Until(() => _session.Pack.CountOf(stone) == 7, "it has stones"))
            yield return w;
        bool dead = false;
        _session.Died += (_, _) => dead = true;
        _type(Key.I);
        yield return 60;
        var outward = NVector3.Normalize(_session.Here with { Y = 0 });
        _runs = Mathf.Atan2(-outward.X, -outward.Z);
        foreach (int w in Until(() => dead, "it fell off the land", 1500))
            yield return w;
        _runs = null;
        Expect(_session.Pack.CountOf(stone) == 0, "still has its stones");
        foreach (int w in Until(() => _session.Pack.CountOf(stone) == 7, "its stones are back", 1500))
            yield return w;
        GD.Print("[admin] has its stones back");
        // Until it is sent away
        while (true)
            yield return 30;
    }

    public bool Observe(double tick, NVector3 local, ushort frame) => _done;

    public int Report()
    {
        foreach (string p in _problems)
            GD.Print($"[admin] {_role} PROBLEM: {p}");
        GD.Print($"[admin] RESULT role={_role} problems={_problems.Count} in {_step / 30} s");
        return _problems.Count == 0 ? 0 : 1;
    }
}
