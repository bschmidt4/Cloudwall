using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client.Selfie;

/// <summary>
/// Where someone gives photos of themselves, from the camera or from files, and gets a character that looks like them. Everything happens on this computer: photos
/// are neither saved nor sent, and what comes out are the same sliders that everyone can move by hand.
/// </summary>
/// <param name="start">Who they were so far. Their body and whatever photos don't tell stay like that.</param>
public partial class SelfieView(Guise start) : PanelContainer
{
    public SelfieView() : this(Guise.Plain(Figure.Man)) { }

    /// <summary>A folder with pictures to use instead of a camera, for checks and for trying this out without one (--paper-camera).</summary>
    public static string Pictures = "";

    /// <summary>Who came out, or null if they want to stay as they were.</summary>
    public event Action<Guise?>? Done;

    private static readonly (Angle Angle, string Name, string Ask)[] Angles =
    [
        (Angle.Front, "Front", "Look straight into the camera, without a smile."),
        (Angle.Half, "Half", "Turn your head a little to one side."),
        (Angle.OtherHalf, "Other half", "Now a little to the other side."),
        (Angle.Side, "Side", "Now turn all the way to one side, until the camera sees only one of your eyes."),
    ];

    private readonly Dictionary<Angle, TextureRect> _shown = [];
    private readonly Dictionary<Angle, Label> _names = [];
    private readonly Dictionary<Angle, Button> _away = [];
    private readonly TextureRect _live = new() { Name = "Live", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, FlipH = true, CustomMinimumSize = new Vector2(464, 290), Visible = false, ClipContents = true };
    private readonly ProgressBar _steady = new() { MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8), Visible = false };
    private readonly Label _says = new() { Name = "Says", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(464, 56) };
    private Button _camera = null!, _files = null!, _make = null!, _back = null!;
    private OptionButton _which = null!;

    private readonly Album _album = new();
    private IWebcam? _cam;
    private bool _opening, _closed;
    /// <summary>What is being worked on beside the game. The album is only used in there while it runs.</summary>
    private Task? _work;
    private Action? _then;
    /// <summary>Whether their face is being made, which nothing else may get in the way of.</summary>
    private bool _makes;

    public override void _Ready()
    {
        Skin.Glass(this, 18f, window: false);
        var all = new VBoxContainer();
        all.AddThemeConstantOverride("separation", 10);
        AddChild(all);
        var head = new Label { Text = "From your photos" };
        Skin.Head(head, 24);
        all.AddChild(head);
        var safe = new Label { Text = "Your photos stay on this computer. They are neither saved nor sent anywhere: only the sliders they set are kept.", AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(0.6f, 0.95f, 0.7f) };
        safe.AddThemeFontSizeOverride("font_size", 14);
        all.AddChild(safe);

        var four = Line(8);
        foreach (var (angle, name, _) in Angles)
        {
            var one = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            var frame = new PanelContainer { CustomMinimumSize = new Vector2(108, 128) };
            frame.AddThemeStyleboxOverride("panel", Skin.Plate());
            frame.AddChild(_shown[angle] = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore });
            var away = _away[angle] = new Button { Name = "Away" + angle, Text = "×", TooltipText = "Leave this one out", FocusMode = FocusModeEnum.None, Visible = false, SizeFlagsHorizontal = SizeFlags.ShrinkEnd, SizeFlagsVertical = SizeFlags.ShrinkBegin, CustomMinimumSize = new Vector2(28, 28) };
            away.Pressed += () =>
            {
                _album.Remove(angle);
                Refresh();
            };
            frame.AddChild(away);
            one.AddChild(frame);
            one.AddChild(_names[angle] = new Label { Text = name, HorizontalAlignment = HorizontalAlignment.Center });
            four.AddChild(one);
        }
        all.AddChild(four);
        all.AddChild(_live);
        all.AddChild(_steady);
        _says.AddThemeFontSizeOverride("font_size", 17);
        all.AddChild(_says);
        all.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        _which = new OptionButton { FocusMode = FocusModeEnum.None, Visible = false };
        _which.ItemSelected += which => UseCamera((int)which);
        all.AddChild(_which);
        var from = Line(8);
        from.AddChild(_camera = Press("SelfieCamera", "Use the camera", ToggleCamera));
        from.AddChild(_files = Press("SelfieFiles", "Choose photos", ChooseFiles));
        all.AddChild(from);
        var small = new Label { Text = "You can also drop photos onto this window. One from the front is enough. More angles, and most of all one from the side, make nose, chin and forehead right. Even light and a relaxed face work best.", AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1f, 1f, 1f, 0.7f) };
        small.AddThemeFontSizeOverride("font_size", 13);
        all.AddChild(small);
        var end = Line(8);
        end.AddChild(_back = Press("SelfieBack", "Back", Back));
        end.AddChild(_make = Press("SelfieMake", "Make my face", Make));
        _make.AddThemeFontOverride("font", Skin.Title);
        _make.SizeFlagsStretchRatio = 2f;
        all.AddChild(end);
        GetWindow().FilesDropped += Dropped;
        Refresh();
        Say("Use your camera, or choose photos of yourself.");
    }

    private static HBoxContainer Line(int apart)
    {
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", apart);
        return line;
    }

    private static Button Press(string name, string text, Action does)
    {
        var button = new Button { Name = name, Text = text, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 42) };
        button.Pressed += does;
        return button;
    }

    private void Say(string what, bool bad = false)
    {
        _says.Text = what;
        _says.Modulate = bad ? new Color(1f, 0.75f, 0.45f) : Colors.White;
    }

    /// <summary>Shows which photos there are. Only while nothing else uses them.</summary>
    private void Refresh()
    {
        foreach (var (angle, name, _) in Angles)
        {
            bool there = _album[angle] != null;
            _shown[angle].Texture = there ? ImageTexture.CreateFromImage(_album[angle]!.Picture()) : null;
            (_away[angle].Visible, _names[angle].Text) = (there, there ? name + " ✓" : name);
            _names[angle].Modulate = there ? new Color(0.6f, 0.95f, 0.7f) : new Color(1f, 1f, 1f, 0.6f);
        }
        Allow();
    }

    private void Allow()
    {
        bool busy = _work != null && _cam == null;
        _make.Disabled = busy || !_album.Enough;
        _files.Disabled = busy;
        _camera.Disabled = busy || _opening;
        foreach (var away in _away.Values)
            away.Disabled = _work != null;
    }

    /// <summary>Does something slow beside the game, and then something with what came out.</summary>
    private void Beside(Action slow, Action then)
    {
        _work = Task.Run(slow);
        _then = then;
        Allow();
    }

    // --- Files ---------------------------------------------------------------------------------

    private void ChooseFiles()
    {
        StopCamera();
        DisplayServer.FileDialogShow("Photos of yourself", OS.GetSystemDir(OS.SystemDir.Pictures), "", false, DisplayServer.FileDialogMode.OpenFiles, ["*.jpg,*.jpeg,*.png,*.webp,*.bmp;Photos"],
            Callable.From((bool chosen, string[] files, int _) =>
            {
                if (chosen && !_closed)
                    Use(files);
            }));
    }

    private void Dropped(string[] files)
    {
        if (_makes)
            return;
        if (IsVisibleInTree())
            Use(files);
    }

    /// <summary>Looks at some files, and puts them where they belong.</summary>
    public void Use(string[] files)
    {
        StopCamera();
        if (_work != null)
        {
            // Whatever the camera was still looking at is left.
            _then = () => Use(files);
            return;
        }
        Say("Looking at your photos…");
        var wrong = new List<string>();
        int right = 0;
        Beside(() =>
        {
            foreach (string file in files.Take(12))
            {
                string name = Path.GetFileName(file);
                if (Path.GetExtension(file).ToLowerInvariant() is ".heic" or ".heif")
                    wrong.Add($"{name}: this kind of photo can't be read here. Save it as JPEG first.");
                else if (Photo.Load(file) is not { } photo)
                    wrong.Add($"{name}: this is not a photo that can be read.");
                else if (_album.Add(photo, out _) is { } why)
                    wrong.Add($"{name}: {why}");
                else
                    right++;
            }
        }, () =>
        {
            Refresh();
            if (wrong.Count > 0)
                Say(string.Join("\n", wrong.Take(3)), bad: true);
            else if (!_album.Enough)
                Say("That is a good side. Now add one from the front.");
            else
                Say(_album[Angle.Side] == null ? "Good. A photo right from the side would make it better still." : "Good. Now press \"Make my face\".");
        });
    }

    public void Back() => Done?.Invoke(null);

    private void Make()
    {
        StopCamera();
        if (_work != null)
        {
            _then = Make;
            return;
        }
        _makes = true;
        Say("Making your face…");
        Guise? made = null;
        Beside(() => made = _album.Make(start), () => Done?.Invoke(made));
    }

    // --- The camera ----------------------------------------------------------------------------

    private void ToggleCamera()
    {
        if (_cam != null)
        {
            StopCamera();
            Say(_album.Enough ? "Press \"Make my face\", or add more photos." : "Use your camera, or choose photos of yourself.");
        }
        else
            UseCamera(Math.Max(0, _which.Selected));
    }

    private async void UseCamera(int which)
    {
        if (_opening)
            return;
        StopCamera();
        _opening = true;
        Allow();
        Say("Turning on the camera…");
        try
        {
            if (Pictures != "")
                _cam = new PaperCam(Pictures, 2.2f);
            else
            {
                var all = await Task.Run(Webcam.All);
                if (all.Count == 0)
                    throw new IOException("No camera was found on this computer. You can choose photos instead.");
                if (_which.ItemCount != all.Count)
                {
                    _which.Clear();
                    foreach (string name in all)
                        _which.AddItem(name);
                    _which.Selected = Math.Min(which, all.Count - 1);
                }
                _which.Visible = all.Count > 1;
                var cam = await Task.Run(() => Webcam.Open(Math.Min(which, all.Count - 1)));
                if (_closed || !IsInsideTree())
                {
                    cam.Dispose();
                    return;
                }
                _cam = cam;
            }
            _camera.Text = "Stop the camera";
            (_live.Visible, _steady.Visible, _since) = (true, true, 0f);
            Say(Next()?.Ask ?? "You can take any of them again.");
        }
        catch (Exception e) when (!_closed)
        {
            Say(e is IOException ? e.Message : "The camera can't be used. Another program may be using it, or Windows doesn't allow it (Settings, Privacy, Camera). You can choose photos instead.", bad: true);
            Diary.Note("The camera can't be used: " + e.Message);
        }
        finally
        {
            _opening = false;
            if (!_closed)
                Allow();
        }
    }

    private void StopCamera()
    {
        _cam?.Dispose();
        _cam = null;
        (_live.Visible, _steady.Visible, _live.Texture, _near, _held) = (false, false, null, null, 0f);
        _camera.Text = "Use the camera";
    }

    /// <summary>What the camera needs next. It doesn't matter which half comes first.</summary>
    private (Angle Angle, string Ask)? Next()
    {
        foreach (var (angle, _, ask) in Angles)
            if (_album[angle] == null)
                return (angle, angle == Angle.Half && _album[Angle.OtherHalf] != null ? Angles[2].Ask : ask);
        return null;
    }

    /// <summary>What was seen a moment ago, to find it faster and to tell whether they hold still.</summary>
    private Seen? _near;
    private float _held, _since;
    /// <summary>For how long someone has to look the right way before the picture is taken</summary>
    private const float Hold = 0.7f;

    private void Watch(float delta)
    {
        _since += delta;
        if (_work != null || _cam?.Take() is not { } photo)
            return;
        if (_live.Texture is ImageTexture shown && shown.GetWidth() == photo.Wide && shown.GetHeight() == photo.High)
            shown.Update(photo.Picture());
        else
            _live.Texture = ImageTexture.CreateFromImage(photo.Picture());
        if (Next() is not { } next)
        {
            StopCamera();
            Say("That's all. Now press \"Make my face\".");
            return;
        }
        float passed = _since;
        _since = 0f;
        var near = _near;
        bool almost = _held + passed >= Hold;
        Seen? seen = null;
        Side? side = null;
        Beside(() =>
        {
            // Skin and hair are only told apart when the picture is taken.
            seen = _album.Eyes.Look(photo, near, parts: almost);
            if (seen == null && next.Angle == Angle.Side)
                side = _album.Eyes.LookAside(photo);
        }, () =>
        {
            _near = seen;
            if (_cam == null)
            {
                Allow();
                return;
            }
            // What is wrong, if anything
            string? wrong = next.Angle == Angle.Side ? side != null ? null : seen == null ? "Come closer, and turn right to the side." : next.Ask
                : seen == null ? "No face can be seen. " + next.Ask
                : seen.Large < Album.Least * 1.4f ? "Come closer to the camera."
                : next.Angle == Angle.Front && MathF.Abs(seen.Aside) > 0.2f ? next.Ask
                : next.Angle != Angle.Front && (Album.Of(seen) == Angle.Front || _album[Album.Of(seen)] != null) ? next.Ask
                : next.Angle != Angle.Front && MathF.Abs(seen.Aside) < 0.45f ? "A little further."
                : next.Angle == Angle.Front && (seen[14] - seen[13]).Length() > seen.Large * 0.03f ? "Close your mouth, without a smile."
                : near != null && (seen[1] - near[1]).Length() > seen.Large * 0.05f ? "Hold still."
                : null;
            if (wrong != null)
            {
                _held = 0f;
                Say(wrong);
            }
            else
            {
                _held += passed;
                Say("Hold still…");
                if (_held >= Hold && (side != null || almost))
                {
                    if (side != null)
                        _album.Add(side);
                    else
                        _album.Add(seen!);
                    (_held, _near) = (0f, null);
                    Refresh();
                    Say(Next()?.Ask ?? "That's all. Now press \"Make my face\".");
                }
            }
            _steady.Value = _held / Hold;
            Allow();
        });
    }

    public override void _Process(double delta)
    {
        if (_work is { IsCompleted: true } done)
        {
            var then = _then;
            (_work, _then, _makes) = (null, null, false);
            if (done.Exception is { } wrong)
            {
                Diary.Note("Photos can't be read: " + wrong.InnerException);
                StopCamera();
                Refresh();
                Say("Something went wrong with that. Please try other photos.", bad: true);
            }
            else
                then?.Invoke();
            // Whatever comes next begins in the next frame.
            return;
        }
        if (_cam != null)
            Watch((float)delta);
    }

    public override void _ExitTree()
    {
        _closed = true;
        GetWindow().FilesDropped -= Dropped;
        _cam?.Dispose();
        _cam = null;
        // Not while something is still looking at them
        if (_work is { IsCompleted: false } busy)
            busy.ContinueWith(_ => _album.Dispose());
        else
            _album.Dispose();
    }
}
