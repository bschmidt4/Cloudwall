using System;
using System.Collections.Generic;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The window in which a player tells the admins about someone.</summary>
public partial class ReportView : PanelContainer
{
    private static readonly (string Text, ReportKind Kind)[] Kinds = [("Cheating", ReportKind.Cheating), ("Insults or threats", ReportKind.Insults), ("Using a mistake in the game", ReportKind.Bug), ("Something else", ReportKind.Other)];

    private readonly ClientSession _session;
    private readonly OptionButton _who = new() { FocusMode = FocusModeEnum.None }, _what = new() { FocusMode = FocusModeEnum.None };
    private readonly LineEdit _name = new() { PlaceholderText = "Their name", MaxLength = SimConfig.MaxNameLength }, _note = new() { PlaceholderText = "What happened", MaxLength = SeenReport.MaxNote };
    private readonly Label _answer = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(400, 48), Modulate = new Color(1f, 0.85f, 0.4f) };
    private readonly Button _send = new() { Text = "Send", FocusMode = FocusModeEnum.None };
    private readonly List<ReportOn> _choices = [];
    private uint _ahead;

    public ReportView() : this(null!) { }

    public ReportView(ClientSession session)
    {
        _session = session;
        Visible = false;
        SetAnchorsPreset(LayoutPreset.Center);
        (GrowHorizontal, GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
    }

    public override void _Ready()
    {
        AddThemeStyleboxOverride("panel", Skin.Window(20f));
        var all = new VBoxContainer();
        all.AddThemeConstantOverride("separation", 10);
        AddChild(all);
        var head = new Label { Text = "Tell the admins about someone" };
        Skin.Head(head, 19);
        all.AddChild(head);
        foreach (var (text, _) in Kinds)
            _what.AddItem(text);
        foreach (var part in new Control[] { _who, _name, _what, _note, _send, _answer })
            all.AddChild(part);
        _who.ItemSelected += _ => Refresh();
        _name.TextChanged += _ => Refresh();
        _send.Pressed += Send;
        _note.TextSubmitted += _ => Send();
        foreach (var field in new[] { _name, _note })
            field.GuiInput += e =>
            {
                // Or it would only move to the next field.
                if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Tab or Key.Escape })
                    field.ReleaseFocus();
            };
        _session.Noticed += OnNotice;
    }

    public override void _ExitTree() => _session.Noticed -= OnNotice;

    private void OnNotice(string text) => _answer.Text = text;

    /// <param name="ahead">Whom they look at, if anyone.</param>
    public void Open(uint? ahead)
    {
        _choices.Clear();
        _who.Clear();
        void Add(ReportOn on, string text)
        {
            _choices.Add(on);
            _who.AddItem(text);
        }
        if (ahead is { } id && _session.Entities.TryGetValue(id, out var them))
        {
            _ahead = id;
            Add(ReportOn.Someone, them.Name is { Length: > 0 } name ? $"{name}, whom you look at" : "Whoever you look at");
        }
        Add(ReportOn.WhoeverHurtMe, "Whoever hurt you last");
        Add(ReportOn.Name, "Someone whose name you know");
        _who.Select(0);
        _answer.Text = "";
        Visible = true;
        Refresh();
    }

    public void Close()
    {
        Visible = false;
        _name.ReleaseFocus();
        _note.ReleaseFocus();
    }

    private ReportOn On => _choices[Math.Max(0, _who.Selected)];

    private void Refresh()
    {
        _name.Visible = On == ReportOn.Name;
        _send.Disabled = On == ReportOn.Name && _name.Text.Trim() == "";
    }

    /// <summary>Fills in the window like a person. For automated checks.</summary>
    public void Choose(ReportOn on, ReportKind kind, string note, string name = "")
    {
        _who.Select(_choices.IndexOf(on));
        _what.Select(Array.FindIndex(Kinds, k => k.Kind == kind));
        (_note.Text, _name.Text) = (note, name);
        Refresh();
    }

    public void Send()
    {
        if (_send.Disabled)
            return;
        _answer.Text = "";
        _session.Report(On, Kinds[_what.Selected].Kind, _note.Text.Trim(), _ahead, On == ReportOn.Name ? _name.Text.Trim() : "");
        _note.Clear();
        _note.ReleaseFocus();
    }
}
