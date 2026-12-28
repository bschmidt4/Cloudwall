using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The player's clan, below their picture or the pack: found one, answer an invitation, see who is in it, and say who else may be.</summary>
public partial class ClanView(ClientSession session) : PanelContainer
{
    private readonly Label _title = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(400, 0) };
    private readonly LineEdit _name = new() { PlaceholderText = "Name of the clan", MaxLength = SimConfig.MaxNameLength, CustomMinimumSize = new Vector2(150, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly OptionButton _whom = new() { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(120, 0), ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly GridContainer _members = new() { Columns = 3 };
    private readonly ScrollContainer _list = new() { CustomMinimumSize = new Vector2(0, 74), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    private readonly HBoxContainer _asked = new(), _founding = new(), _inviting = new();
    private readonly Label _hint = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(400, 0), Modulate = new Color(1, 1, 1, 0.75f) };
    private Button _leave = null!;
    /// <summary>Whom they asked last.</summary>
    private string _guest = "";
    private (string Clan, string By)? _invitation;
    /// <summary>The clan whose invitation was last accepted.</summary>
    private string _joining = "";
    /// <summary>Whether the server has said yet which clan they are in.</summary>
    private bool _heard;
    /// <summary>What was asked for, until it is confirmed with a second click.</summary>
    private bool _sure;

    public ClanView() : this(null!) { }

    /// <param name="aside">Whether it is below the player and as wide as there is room, or below the pack and as wide as it likes.</param>
    public void Fit(bool aside)
    {
        _title.CustomMinimumSize = _hint.CustomMinimumSize = new Vector2(aside ? 240 : 400, 0);
        _members.AddThemeConstantOverride("h_separation", aside ? 10 : 24);
        // The pack is high enough without it.
        _list.CustomMinimumSize = new Vector2(0, aside ? 74 : 48);
    }

    /// <summary>Raised with something the player should hear about right away.</summary>
    public event Action<string>? News;

    private bool Leads => session.Clan?.Leads == true;

    public override void _Ready()
    {
        Skin.Glass(this);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        AddChild(box);
        box.AddChild(_title);
        _asked.AddChild(Button("Join", () => Answer(ClanWish.Accept)));
        _asked.AddChild(Button("Decline", () => Answer(ClanWish.Decline)));
        box.AddChild(_asked);
        _founding.AddChild(_name);
        _founding.AddChild(Button("Found a clan", Found));
        _name.TextSubmitted += _ => Found();
        // Or they would only move the focus, instead of closing the pack.
        _name.GuiInput += e =>
        {
            if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Tab or Key.Escape })
                _name.ReleaseFocus();
        };
        box.AddChild(_founding);
        _members.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _list.AddChild(_members);
        box.AddChild(_list);
        _inviting.AddChild(_whom);
        _inviting.AddChild(Button("Invite", () =>
        {
            if (_whom.Selected >= 0)
                session.AskClan(ClanWish.Invite, _guest = _whom.GetItemText(_whom.Selected));
        }));
        box.AddChild(_inviting);
        box.AddChild(_hint);
        box.AddChild(_leave = Button("", () =>
        {
            if (_sure)
                session.AskClan(ClanWish.Leave);
            _sure = !_sure;
            Refresh();
        }));
        VisibilityChanged += () => { _sure = false; _name.ReleaseFocus(); };
        Refresh();
    }

    /// <summary>It moves between two places, and has to hear of everything in both.</summary>
    public override void _EnterTree()
    {
        session.ClanChanged += OnClan;
        session.PeopleChanged += Refresh;
        session.Invited += OnInvited;
        session.ClanRefused += OnRefused;
        if (IsNodeReady())
            Refresh();
    }

    public override void _ExitTree()
    {
        session.ClanChanged -= OnClan;
        session.PeopleChanged -= Refresh;
        session.Invited -= OnInvited;
        session.ClanRefused -= OnRefused;
    }

    private static Button Button(string text, Action pressed)
    {
        var button = new Button { Text = text, FocusMode = FocusModeEnum.None };
        button.Pressed += pressed;
        return button;
    }

    /// <summary>As if the player had clicked on the field for the name. For automated checks.</summary>
    public LineEdit Click()
    {
        _name.GrabFocus();
        return _name;
    }

    /// <summary>As if the player had typed a name and clicked. For automated checks.</summary>
    public void Found(string name)
    {
        _name.Text = name;
        Found();
    }

    private void Found()
    {
        if (_name.Text.Trim() is { Length: > 0 } name)
            session.AskClan(ClanWish.Found, name);
        _name.ReleaseFocus();
    }

    private void Answer(ClanWish wish)
    {
        // Whoever is refused may try again as long as the invitation holds.
        _joining = _invitation?.Clan ?? "";
        session.AskClan(wish, wish == ClanWish.Accept ? _joining : "");
        if (wish == ClanWish.Decline)
            _invitation = null;
        Refresh();
    }

    /// <summary>Clicks on a button that can be seen. For automated checks.</summary>
    public bool Press(string text)
    {
        var button = FindChildren("*", nameof(Godot.Button), true, false).OfType<Button>().FirstOrDefault(b => b.Text == text && IsShown(b));
        button?.EmitSignal(BaseButton.SignalName.Pressed);
        return button != null;
    }

    private bool IsShown(Control c)
    {
        for (Node? n = c; n != this && n != null; n = n.GetParent())
            if (n is Control { Visible: false })
                return false;
        return true;
    }

    private ClanInfo? _before;

    private void OnClan()
    {
        var now = session.Clan;
        if (!_heard)
        {
            // That is how things were when they last played.
        }
        else if (_before != null && now == null)
            News?.Invoke($"You are no longer in {_before.Name}.");
        else if (_before == null && now != null)
            News?.Invoke($"You are in {now.Name} now. You share houses, doors and chests.");
        else if (_before != null && now != null)
        {
            foreach (var (name, _) in now.Members.Where(m => _before.Members.All(b => b.Name != m.Name)))
                News?.Invoke($"{name} joined your clan.");
            foreach (var (name, _) in _before.Members.Where(b => now.Members.All(m => b.Name != m.Name)))
                News?.Invoke($"{name} is no longer in your clan.");
        }
        (_before, _heard) = (now, true);
        if (now != null)
            _invitation = null;
        Refresh();
    }

    private void OnInvited(string clan, string by)
    {
        _invitation = (clan, by);
        News?.Invoke($"{by} asks you to join {clan}. Press Tab to answer.");
        Refresh();
    }

    private void OnRefused(ClanProblem problem)
    {
        // Another may have asked them meanwhile, and that still holds.
        if (problem == ClanProblem.TooLate && _invitation?.Clan == _joining)
        {
            _invitation = null;
            Refresh();
        }
        News?.Invoke(Reason(problem));
    }

    private string Reason(ClanProblem problem) => problem switch
    {
        ClanProblem.BadName => PlayerName.Rule,
        ClanProblem.NameTaken => "Another clan has that name.",
        ClanProblem.TooSoon => $"You left a clan a short while ago. Wait {Math.Max(1, (session.ClanWait + 59) / 60)} minutes until you can be in another.",
        ClanProblem.Full => $"A clan can have {session.Data.Clans?.Most ?? 0} members at most.",
        ClanProblem.TooFar => "They have to stand beside you.",
        ClanProblem.None => $"You asked {_guest} to join. They have a minute to answer.",
        ClanProblem.HasClan => "They are in a clan already.",
        _ => "That invitation doesn't hold any more.",
    };

    private void Refresh()
    {
        Visible = session.Data.Clans != null;
        var clan = session.Clan;
        _title.Text = clan != null ? $"{clan.Name}: you share houses, doors and chests" + (Leads ? ", and you lead" : "")
            : _invitation is var (its, by) ? $"{by} asks you to join {its}. Members share houses, doors and chests."
            : "Members of a clan share houses, doors and chests.";
        _asked.Visible = clan == null && _invitation != null;
        _founding.Visible = clan == null && _invitation == null;
        foreach (var old in _members.GetChildren())
        {
            _members.RemoveChild(old);
            old.QueueFree();
        }
        foreach (var (name, online) in clan?.Members ?? [])
        {
            _members.AddChild(new Label { Text = name, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, CustomMinimumSize = new Vector2(60, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill, Modulate = online ? new Color(0.6f, 0.95f, 0.6f) : new Color(1, 1, 1, 0.55f) });
            _members.AddChild(new Label { Text = (name == clan!.Members[0].Name ? "leads, " : "") + (online ? "here" : "away") });
            _members.AddChild(Leads && name != clan.Members[0].Name ? Button("Send away", () => session.AskClan(ClanWish.Expel, name)) : new Control());
        }
        string chosen = _whom.Selected >= 0 ? _whom.GetItemText(_whom.Selected) : "";
        _whom.Clear();
        foreach (var (name, _) in session.People.Where(p => clan?.Members.Any(m => m.Name == p.Name) == false))
        {
            _whom.AddItem(name);
            if (name == chosen)
                _whom.Select(_whom.ItemCount - 1);
        }
        bool room = Leads && clan!.Members.Count < session.Data.Clans?.Most;
        _inviting.Visible = room && _whom.ItemCount > 0;
        _hint.Visible = room;
        _hint.Text = _whom.ItemCount > 0 ? "They have to stand beside you." : Controls.Say("To invite someone, stand beside them, close the pack and press E to exchange names.");
        _list.Visible = _leave.Visible = clan != null;
        _leave.Text = _sure ? "Really leave? What the others built will be closed to you" : "Leave the clan";
    }
}
