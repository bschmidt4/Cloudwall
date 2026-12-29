using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The window in which an admin keeps order: who is there, what was reported, what people lost, bans, and what admins did.</summary>
public partial class AdminView : PanelContainer
{
    private const double LookEvery = 2.0;
    private static readonly (string Text, uint Hours)[] Times = [("for an hour", 1), ("for a day", 24), ("for a week", 24 * 7), ("for a month", 24 * 30), ("for good", 0)];

    private readonly ClientSession _session;
    private readonly LineEdit _search = new() { PlaceholderText = "Find a name", ClearButtonEnabled = true }, _reason = new() { PlaceholderText = "Reason, which they will read", MaxLength = AdminSight.MaxReason },
        _news = new() { PlaceholderText = "Tell everyone something", MaxLength = AdminSight.MaxNews, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly ItemList _people = new() { CustomMinimumSize = new Vector2(320, 330), FocusMode = FocusModeEnum.None }, _bans = new() { FocusMode = FocusModeEnum.None };
    private readonly Label _about = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330, 92) }, _head = new(),
        _answer = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330, 24), Modulate = new Color(1f, 0.85f, 0.4f) };
    private readonly RichTextLabel _record = new() { SelectionEnabled = true, FocusMode = FocusModeEnum.None };
    private readonly OptionButton _howLong = new() { FocusMode = FocusModeEnum.None };
    private readonly List<(Button Button, Func<bool> Can)> _buttons = [];
    private Button _ban = null!, _lift = null!;
    private readonly TabContainer _tabs = new() { CustomMinimumSize = new Vector2(690, 390) };
    private readonly ItemList _reports = Long(), _losses = Long();
    private readonly Label _report = About(), _loss = About();
    /// <summary>Which ones are chosen, or 0.</summary>
    private uint _reportId, _lossId;
    private string _chosen = "";
    private double _wait;
    /// <summary>A ban needs a second click.</summary>
    private bool _sure;

    public AdminView() : this(null!) { }

    public AdminView(ClientSession session)
    {
        _session = session;
        Visible = false;
        SetAnchorsPreset(LayoutPreset.Center);
        (GrowHorizontal, GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
    }

    private SeenPlayer? Chosen => _session.Sight?.Here.Where(p => p.Name == _chosen).Select(p => (SeenPlayer?)p).FirstOrDefault();

    public override void _Ready()
    {
        Skin.Glass(this, 24f);
        var all = Box<VBoxContainer>(10);
        AddChild(all);
        Skin.Head(_head, 19);
        all.AddChild(_head);
        var tabs = _tabs;
        tabs.GetTabBar().FocusMode = FocusModeEnum.None;
        all.AddChild(tabs);

        var both = Box<HBoxContainer>(16);
        both.Name = "People";
        tabs.AddChild(both);
        var left = Box<VBoxContainer>(6);
        left.AddChild(_search);
        left.AddChild(_people);
        both.AddChild(left);
        var right = Box<VBoxContainer>(8);
        both.AddChild(right);
        right.AddChild(_about);
        var go = Box<HBoxContainer>(8);
        right.AddChild(go);
        go.AddChild(Button("Go to", () => Ask(AdminWish.GoTo), () => Chosen is not null && !IsMe));
        go.AddChild(Button("Watch unseen", () => Ask(AdminWish.Watch), () => Chosen is not null && !IsMe));
        go.AddChild(Button("Go back", () => Ask(AdminWish.GoBack), () => true));
        right.AddChild(_reason);
        var away = Box<HBoxContainer>(8);
        right.AddChild(away);
        away.AddChild(Button("Kick", () => Ask(AdminWish.Kick), () => Chosen is { Admin: false }));
        away.AddChild(_ban = Button("Ban", Ban, () => _chosen != "" && Chosen is not { Admin: true }));
        foreach (var (text, _) in Times)
            _howLong.AddItem(text);
        _howLong.Select(1);
        away.AddChild(_howLong);
        right.AddChild(Button("Free the name for another computer", () => Ask(AdminWish.FreeName), () => _chosen != "" && Chosen is null));

        var told = Page("Reports", _reports, _report);
        told.AddChild(Button("Show them under People", () => { Choose(Report!.About); tabs.CurrentTab = 0; }, () => Report != null));
        told.AddChild(Button("This is settled", () => Ask(AdminWish.Settle, _reportId), () => Report != null));
        var lost = Page("Losses", _losses, _loss);
        lost.AddChild(Button("Give it back", () => Ask(AdminWish.GiveBack, _lossId), () => Loss is { Given: false } && _session.Sight!.Here.Any(p => p.Name == Loss.Name)));
        _reports.ItemSelected += i => { _reportId = (uint)_reports.GetItemMetadata((int)i).AsInt64(); Refresh(); };
        _losses.ItemSelected += i => { _lossId = (uint)_losses.GetItemMetadata((int)i).AsInt64(); Refresh(); };
        tabs.TabChanged += _ => _wait = 0.0;

        var barred = Box<VBoxContainer>(8);
        barred.Name = "Bans";
        tabs.AddChild(barred);
        _bans.SizeFlagsVertical = SizeFlags.ExpandFill;
        barred.AddChild(_bans);
        barred.AddChild(_lift = Button("Lift this ban", () => _session.Ask(AdminWish.Unban, _bans.GetItemMetadata(_bans.GetSelectedItems()[0]).AsString()), () => _bans.IsAnythingSelected()));
        _bans.ItemSelected += _ => Refresh();
        _record.Name = "Record";
        tabs.AddChild(_record);

        all.AddChild(_answer);
        var tell = Box<HBoxContainer>(8);
        all.AddChild(tell);
        tell.AddChild(_news);
        tell.AddChild(Button("Announce", Announce, () => true));
        _news.TextSubmitted += _ => Announce();
        _search.TextChanged += _ => Refresh();
        _people.ItemSelected += i =>
        {
            _chosen = _people.GetItemMetadata((int)i).AsString();
            (_sure, _answer.Text) = (false, "");
            Refresh();
        };
        foreach (var field in new[] { _search, _reason, _news })
            field.GuiInput += e =>
            {
                // Or it would only move to the next field.
                if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Tab or Key.Escape })
                    field.ReleaseFocus();
            };
        VisibilityChanged += () =>
        {
            if (!Visible)
                foreach (var field in new[] { _search, _reason, _news })
                    field.ReleaseFocus();
            (_wait, _sure, _answer.Text) = (0.0, false, "");
        };
        _session.SightChanged += Refresh;
        _session.Noticed += OnNotice;
        Refresh();
    }

    public override void _ExitTree()
    {
        _session.SightChanged -= Refresh;
        _session.Noticed -= OnNotice;
    }

    public override void _Process(double delta)
    {
        if (!Visible || (_wait -= delta) > 0.0)
            return;
        _wait = LookEvery;
        _session.Ask(AdminWish.Look, text: _tabs.GetCurrentTabControl() is { } page ? page == _reports.GetParent() ? AdminSight.ReportsPage : page == _losses.GetParent() ? AdminSight.LossesPage : "" : "");
    }

    private SeenReport? Report => _session.Sight?.Reports.FirstOrDefault(r => r.Id == _reportId);
    private SeenLoss? Loss => _session.Sight?.Losses.FirstOrDefault(l => l.Id == _lossId);

    private static ItemList Long() => new() { CustomMinimumSize = new Vector2(320, 0), SizeFlagsVertical = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
    private static Label About() => new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330, 0) };

    /// <summary>A tab with a list on the left, and what is chosen there on the right. Returns the box for its buttons.</summary>
    private VBoxContainer Page(string name, ItemList list, Label about)
    {
        var both = Box<HBoxContainer>(16);
        both.Name = name;
        _tabs.AddChild(both);
        both.AddChild(list);
        var right = Box<VBoxContainer>(8);
        both.AddChild(right);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(345, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(about);
        right.AddChild(scroll);
        return right;
    }

    /// <summary>Fills a list anew, without losing what is chosen or how far down it is.</summary>
    private static void Fill<T>(ItemList list, IEnumerable<T> all, Func<T, (uint Id, string Text, Color Color)> of, uint chosen)
    {
        int down = (int)list.GetVScrollBar().Value;
        list.Clear();
        foreach (var one in all)
        {
            var (id, text, color) = of(one);
            int i = list.AddItem(text);
            list.SetItemMetadata(i, id);
            list.SetItemCustomFgColor(i, color);
            if (id == chosen)
                list.Select(i);
        }
        list.GetVScrollBar().Value = down;
    }

    private string Place(System.Numerics.Vector3 at) => $"At {at.X:0}, {at.Z:0}, {System.Numerics.Vector3.Distance(at, _session.Here):0} m from you.";

    private static T Box<T>(int apart) where T : BoxContainer, new()
    {
        var box = new T();
        box.AddThemeConstantOverride("separation", apart);
        return box;
    }

    /// <param name="can">Whether it does anything now.</param>
    private Button Button(string text, Action pressed, Func<bool> can)
    {
        var button = new Button { Text = text, FocusMode = FocusModeEnum.None };
        button.Pressed += pressed;
        _buttons.Add((button, can));
        return button;
    }

    private bool IsMe => string.Equals(_chosen, _session.Name, StringComparison.OrdinalIgnoreCase);

    private void OnNotice(string text) => _answer.Text = text;

    private void Ask(AdminWish wish)
    {
        _answer.Text = "";
        _session.Ask(wish, _chosen, _reason.Text);
        if (wish == AdminWish.Kick)
            _reason.Clear();
    }

    private void Ask(AdminWish wish, uint id)
    {
        _answer.Text = "";
        _session.Ask(wish, hours: id);
    }

    /// <summary>As if the admin had gone to a tab, and chosen the first thing there. For automated checks.</summary>
    public void Open(string tab)
    {
        _tabs.CurrentTab = _tabs.GetChildren().ToList().FindIndex(c => c.Name == tab);
        (_reportId, _lossId) = (_session.Sight?.Reports.FirstOrDefault()?.Id ?? 0, _session.Sight?.Losses.FirstOrDefault()?.Id ?? 0);
        Refresh();
    }

    private void Ban()
    {
        if (_sure)
        {
            _answer.Text = "";
            _session.Ask(AdminWish.Ban, _chosen, _reason.Text, Times[_howLong.Selected].Hours);
            _reason.Clear();
        }
        _sure = !_sure;
        Refresh();
    }

    private void Announce()
    {
        if (_news.Text.Trim() is { Length: > 0 } text)
            _session.Ask(AdminWish.Announce, text: text);
        _news.Clear();
        _news.ReleaseFocus();
    }

    /// <summary>As if the admin had chosen someone. For automated checks.</summary>
    public void Choose(string name)
    {
        // Whoever was about to be banned was someone else.
        (_chosen, _sure) = (name, false);
        Refresh();
    }

    /// <summary>Clicks on a button, if it does anything now. For automated checks.</summary>
    public bool Press(string text)
    {
        var button = _buttons.Select(b => b.Button).FirstOrDefault(b => b.Text == text && !b.Disabled);
        button?.EmitSignal(BaseButton.SignalName.Pressed);
        return button != null;
    }

    private static string Ago(uint seconds) => seconds < 60 ? "just now" : seconds < 3600 ? $"{seconds / 60} min ago" : seconds < 2 * 86400 ? $"{seconds / 3600} h ago" : $"{seconds / 86400} days ago";

    private static string Left(uint hours) => hours == 0 ? "for good" : hours < 48 ? $"{hours} h left" : $"{(hours + 23) / 24} days left";

    private void Refresh()
    {
        if (_session.Sight is not { } sight)
        {
            _head.Text = "Asking the server...";
            return;
        }
        _head.Text = $"{sight.Here.Count} playing" + (sight.Waiting > 0 ? $", {sight.Waiting} waiting" : "");
        _tabs.SetTabTitle(1, sight.Open == 0 ? "Reports" : $"Reports ({sight.Open})");
        Color plain = new(1f, 1f, 1f, 0.9f), faint = new(1f, 1f, 1f, 0.5f), suspect = new(1f, 0.75f, 0.45f);
        Fill(_reports, sight.Reports, r => (r.Id, $"{r.About}: {(r.By == "" ? "suspicious" : r.Kind.ToString().ToLowerInvariant())}, {Ago(r.Ago)}", r.By == "" ? suspect : plain), _reportId);
        _report.Text = Report is { } told
            ? (told.By == "" ? $"The server itself suspects {told.About}, {Ago(told.Ago)}. It may be wrong." : $"{told.By} reported {told.About}, {Ago(told.Ago)}.")
              + (told.Note == "" ? "" : $"\n\n{told.Note}") + $"\n\n{Place(told.At)}" + (told.Happened == "" ? "" : $"\n\nShortly before:\n{told.Happened}")
            : sight.Open == 0 ? "Nobody has reported anyone." : "Choose a report on the left.";
        Fill(_losses, sight.Losses, l => (l.Id, $"{l.Name}, {l.How}, {Ago(l.Ago)}", l.Given ? faint : plain), _lossId);
        _loss.Text = Loss is { } lost
            ? $"{lost.Name}: {lost.How}, {Ago(lost.Ago)}.\n\n{lost.Items}\n\n{Place(lost.At)}" + (lost.Given ? "\n\nThey have it back." : "\n\nWhat still lies there disappears if you give it back. What others took from it does not. What they took back themselves is not in this list any more.")
            : "What people lost when they died or were robbed. Choose it on the left.";
        string find = _search.Text.Trim();
        bool Fits(string name) => name.Contains(find, StringComparison.OrdinalIgnoreCase);
        int down = (int)_people.GetVScrollBar().Value;
        _people.Clear();
        void Add(string name, string text, Color color)
        {
            int i = _people.AddItem(text);
            _people.SetItemMetadata(i, name);
            _people.SetItemCustomFgColor(i, color);
            if (name == _chosen)
                _people.Select(i);
        }
        foreach (var p in sight.Here.Where(p => Fits(p.Name)))
            Add(p.Name, p.Name + (p.Admin ? "   (admin)" : ""), new Color(0.6f, 0.95f, 0.6f));
        foreach (string name in sight.Away.Where(Fits))
            Add(name, name + "   (away)", new Color(1f, 1f, 1f, 0.6f));
        _people.GetVScrollBar().Value = down;
        if (_chosen != "" && Chosen is null && !sight.Away.Contains(_chosen))
            _chosen = "";
        var here = _session.Here;
        _about.Text = Chosen is { } they
            ? $"{they.Name} has played for {(they.Minutes < 60 ? $"{they.Minutes} minutes" : $"{they.Minutes / 60} h {they.Minutes % 60} min")}. {they.Ping} ms.\n" +
              (they.Watching ? "Watches someone unseen." : $"In the {(_session.Terrain?.Land.BiomeAt((int)they.At.X, (int)they.At.Z).ToString().ToLowerInvariant() is { } biome and not "void" ? biome : "sky")}, {System.Numerics.Vector3.Distance(they.At, here):0} m from you, at {they.At.X:0}, {they.At.Z:0}.")
            : _chosen != "" ? $"{_chosen} is away." : "Choose someone on the left.";
        string? banned = _bans.IsAnythingSelected() ? _bans.GetItemMetadata(_bans.GetSelectedItems()[0]).AsString() : null;
        _bans.Clear();
        foreach (var b in sight.Bans)
        {
            int i = _bans.AddItem($"{b.Name}: {Left(b.HoursLeft)}, by {b.By}{(b.Reason == "" ? "" : $". {b.Reason}")}");
            _bans.SetItemMetadata(i, b.Name);
            if (b.Name == banned)
                _bans.Select(i);
        }
        // Set anew only if it changed, or nothing in it could be selected.
        string record = sight.Deeds.Count == 0 ? "Nothing yet." : string.Join("\n", sight.Deeds.Select(d => $"{Ago(d.Ago)}: {d.By} {d.What}"));
        if (_record.Text != record)
            _record.Text = record;
        _ban.Text = _sure ? $"Really ban {_chosen}?" : "Ban";
        foreach (var (button, can) in _buttons)
            button.Disabled = !can();
    }
}
