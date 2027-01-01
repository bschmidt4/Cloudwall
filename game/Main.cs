using Cloudwall.Game.Client;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.Server;
using Cloudwall.Shared.World;
using Godot;
using System.Linq;

namespace Cloudwall.Game;

/// <summary>Starts as a server (--server or a dedicated server build) or as a client.</summary>
public partial class Main : Node
{
    private LaunchArgs _args = null!;
    private Node? _current;
    private MusicBox? _music;
    private bool _hasMusic;

    public override void _Ready()
    {
        _args = new LaunchArgs(OS.GetCmdlineUserArgs());
        if (!_args.Has("server") && !OS.HasFeature("dedicated_server"))
        {
            Client.Skin.Use();
            // Checks and pictures come out the same however someone likes to play.
            bool alone = new[] { "autopilot", "photos", "bake", "icons", "show", "move-film", "boards", "house", "menu-photo", "settings-check", "creator-check", "faces", "selfie-show", "selfie-check", "design-check", "problem-check", "making-check", "ui-show", "benchmark" }.Any(_args.Has);
            Settings.Load(_args.Get("settings", alone ? "" : Settings.Usual));
            Settings.Rays = _args.Get("rays", Settings.Rays ? 1f : 0f) > 0f;
            Settings.Grass = _args.Get("grass", Settings.Grass);
            Settings.Lines = _args.Get("lines", Settings.Lines);
            Sounds.MakeBuses();
            // Nobody wants to hear a check that runs behind their back.
            if (alone && !_args.Has("heard"))
                AudioServer.AddBusEffect(0, new AudioEffectAmplify { VolumeDb = -80f });
            Settings.Apply(GetWindow());
            AddChild(new Speakers { Record = _args.Has("sounds") ? _args.Get("sounds", "-") : null });
            AddChild(_music = new MusicBox());
            _hasMusic = !alone || _args.Has("music");
            if (_args.Get("diary", alone ? "" : ProjectSettings.GlobalizePath("user://")) is { Length: > 0 } diary)
                Diary.Begin(diary);
        }
        Client.Selfie.SelfieView.Pictures = _args.Get("paper-camera", "");
        if (_args.Get("beasts", "") is { Length: > 0 } filmed)
        {
            AddChild(new Client.Art.BeastShow(filmed, _args.Get("ids", "wolf")));
            return;
        }
        if (_args.Has("benchmark"))
        {
            AddChild(new Benchmark(_args.Get("benchmark", "")));
            return;
        }
        if (_args.Has("flocks"))
        {
            AddChild(new Client.Art.FlockShow(_args.Get("flocks", "")));
            return;
        }
        if (_args.Has("problem-check"))
            AddChild(new ProblemCheck(_args, Show, Join));
        else if (_args.Has("settings-check"))
            AddChild(new SettingsCheck(_args, Show, Join));
        else if (_args.Has("creator-check"))
            AddChild(new CreatorCheck(_args, Show, Join));
        else if (_args.Has("ui-show"))
            AddChild(new UiShow(_args, Show, Join));
        else if (_args.Has("making-check"))
            AddChild(new MakingCheck(_args, Join));
        else if (_args.Has("design-check"))
            AddChild(new DesignCheck(_args, Join));
        else if (_args.Get("photos", "") is { Length: > 0 } folder)
        {
            PhotoTour.Like = _args.Get("like", "");
            PhotoTour.People = _args.Get("people", "");
            AddChild(new PhotoTour(folder, _args.Get("map", "") == "testland" ? World.Mainland.TestLand : World.Mainland.Map, _args.Get("time", DayTime.Always),
                System.Enum.TryParse<SkyKind>(_args.Get("weather", ""), true, out var sky) ? sky : SkyKind.Clear, _args.Get("stops", ""), _args.Get("lines", Client.Scenery.Retro.Classic), (uint)_args.Get("seed", 1)));
        }
        else if (_args.Get("bake", "") is { Length: > 0 } art)
            AddChild(new Client.Art.ArtBaker(art, _args.Get("only", "")));
        else if (_args.Has("fingers"))
        {
            Client.Art.Fingers.All();
            GetTree().Quit();
        }
        else if (_args.Has("rocks"))
            AddChild(new Client.Scenery.RockCheck(_args.Get("only", "")));
        else if (_args.Has("limits"))
            AddChild(new Client.Art.LimitsCheck(_args.Get("only", ""), _args.Get("log", ""), _args.Get("look", ""), _args.Get("pictures", "")));
        else if (_args.Has("measure"))
            AddChild(new Client.Art.Measure());
        else if (_args.Has("icons"))
            AddChild(new Client.Art.IconShot(_args.Get("only", "")));
        else if (_args.Get("boards", "") is { Length: > 0 } boards)
            AddChild(new Client.Art.Boards(boards));
        else if (_args.Get("house", "") is { Length: > 0 } house)
            AddChild(new Client.Art.HouseShow(house, _args.Get("of", "wood")));
        else if (_args.Get("move-film", "") is { Length: > 0 } who)
            AddChild(new Client.Art.MoveFilm(who));
        else if (_args.Get("show", "") is { Length: > 0 } shown)
            AddChild(new Client.Art.ArtShow(shown, _args.Get("ids", ""), _args.Get("across", 4), _args.Get("turn", 30f)) { Tilt = _args.Get("tilt", 0f), Close = _args.Has("close"), Hand = _args.Get("hand", 0f), Whole = _args.Get("whole", 0) });
        else if (_args.Has("selfie-show"))
            AddChild(new Client.Selfie.SelfieShow(_args));
        else if (_args.Get("faces", "") is { Length: > 0 } faces)
            AddChild(new Client.Art.FaceShow(faces, _args.Get("ids", "man,woman"), _args.Get("across", 4), _args.Get("turn", 25f), _args.Has("whole")));
        else if (_args.Get("shots", "") is { Length: > 0 } shots)
            AddChild(new Client.Art.ShotShow(shots, _args.Get("from", "") == "behind", _args.Get("far", 60f)));
        else if (_args.Get("ships", "") is { Length: > 0 } ships)
            AddChild(new Client.Art.ShipShow(ships, _args.Get("only", "")));
        else if (_args.Has("server") || OS.HasFeature("dedicated_server"))
            AddChild(new ServerMain(_args) { Name = "Server" });
        else if (_args.Get("name", "") is { Length: > 0 } name)
            Join(name, _args.Get("host", "127.0.0.1"), _args.Get("password", ""));
        else
            ShowMenu("");
        // For looking at the menu without being there: a picture of it after three seconds
        if (_args.Get("menu-photo", "") is { Length: > 0 } picture)
            GetTree().CreateTimer(3).Timeout += () =>
            {
                GetViewport().GetTexture().GetImage().SavePng(picture);
                GetTree().Quit();
            };
    }

    public override void _ExitTree() => Diary.End();

    private void Show(Node next)
    {
        _current?.QueueFree();
        AddChild(_current = next);
    }

    private void ShowMenu(string message)
    {
        Show(new JoinMenu(message, Join));
        if (_hasMusic)
            _music!.InMenu = true;
    }

    private void Join(string name, string host, string password)
    {
        try
        {
            // The same for every server. It stays on this computer. Checks use others with --key.
            Show(new ClientMain(_args, name, host, password, Cloudwall.Shared.Net.PlayerKey.Load(_args.Get("key", ProjectSettings.GlobalizePath("user://player.key"))), ShowMenu));
            if (_hasMusic)
                _music!.InMenu = false;
        }
        catch (System.Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or System.UnauthorizedAccessException)
        {
            GD.PrintErr(e.Message);
            ShowMenu(e.Message);
        }
    }
}
