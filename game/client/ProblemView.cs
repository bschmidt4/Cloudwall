using System;
using Cloudwall.Shared.Net;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>The window in which a player tells about something that is wrong with the game, with a picture of it if they like.</summary>
public partial class ProblemView : PanelContainer
{
    private const int Widest = 1280;

    private readonly ClientSession _session;
    private readonly TextEdit _note = new() { Name = "ProblemNote", PlaceholderText = "What happened, and what did you expect?", CustomMinimumSize = new Vector2(520, 130), WrapMode = TextEdit.LineWrappingMode.Boundary };
    private readonly CheckBox _with = new() { Name = "ProblemPicture", Text = "Send this picture along", FocusMode = FocusModeEnum.None };
    private readonly TextureRect _shows = new() { CustomMinimumSize = new Vector2(520, 270), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
    private readonly Label _answer = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(520, 28), Modulate = new Color(1f, 0.85f, 0.4f) };
    private readonly Button _send = new() { Name = "ProblemSend", Text = "Send", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 42) };
    private Image? _picture;

    public ProblemView() : this(null!) { }

    public ProblemView(ClientSession session)
    {
        _session = session;
        (Name, Visible) = ("ProblemView", false);
        SetAnchorsPreset(LayoutPreset.Center);
        (GrowHorizontal, GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
    }

    public string Answer => _answer.Text;

    public override void _Ready()
    {
        AddThemeStyleboxOverride("panel", Skin.Window(20f));
        var all = new VBoxContainer();
        all.AddThemeConstantOverride("separation", 10);
        AddChild(all);
        var head = new Label { Text = "Something wrong with the game?" };
        Skin.Head(head, 19);
        var what = new Label
        {
            Text = "This goes to whoever runs this server. Sent along: your name here, where you are, what the game did last, its version, your graphics card and your system. No address, and nothing else from your computer.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(520, 0), Modulate = new Color(1f, 1f, 1f, 0.7f),
        };
        foreach (var part in new Control[] { head, _note, _with, _shows, what, _send, _answer })
            all.AddChild(part);
        _with.Toggled += on => _shows.Visible = on;
        _note.TextChanged += Refresh;
        _note.GuiInput += e =>
        {
            if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Tab or Key.Escape })
            {
                _note.ReleaseFocus();
                _note.AcceptEvent();
            }
        };
        _send.Pressed += Send;
        _session.Noticed += OnNotice;
    }

    public override void _ExitTree() => _session.Noticed -= OnNotice;

    private void OnNotice(string text)
    {
        _answer.Text = text;
        // Otherwise it stays, to be sent again.
        if (_sent && text == Problem.Arrived)
            _note.Clear();
        _sent = false;
        Refresh();
    }

    /// <summary>One is on its way.</summary>
    private bool _sent;

    /// <param name="picture">What they saw before this window opened, or null if there is none.</param>
    public void Open(Image? picture)
    {
        _picture = picture;
        if (picture != null)
        {
            if (picture.GetWidth() > Widest)
                picture.Resize(Widest, picture.GetHeight() * Widest / picture.GetWidth(), Image.Interpolation.Bilinear);
            _shows.Texture = ImageTexture.CreateFromImage(picture);
        }
        _with.Visible = _shows.Visible = picture != null;
        _with.SetPressedNoSignal(picture != null);
        _answer.Text = "";
        _sent = false;
        Visible = true;
        Refresh();
        _note.GrabFocus();
    }

    public void Close()
    {
        Visible = false;
        _note.ReleaseFocus();
        // Pictures are large.
        (_picture, _shows.Texture) = (null, null);
    }

    private void Refresh() => _send.Disabled = _sent || _note.Text.Trim() == "";

    private void Send()
    {
        if (_send.Disabled)
            return;
        _answer.Text = "On its way...";
        _session.Send(Diary.Tell(_note.Text.Trim(), crash: false), _with.ButtonPressed && _picture is { } picture ? Pack(picture) : []);
        _sent = true;
        _note.ReleaseFocus();
        Refresh();
    }

    /// <summary>As a JPEG that the server takes.</summary>
    private static byte[] Pack(Image picture)
    {
        if (picture.GetFormat() != Image.Format.Rgb8)
            picture.Convert(Image.Format.Rgb8);
        foreach (float quality in new[] { 0.85f, 0.6f, 0.35f })
            if (picture.SaveJpgToBuffer(quality) is { Length: > 0 and <= Problem.MostPicture } bytes)
                return bytes;
        return [];
    }
}
