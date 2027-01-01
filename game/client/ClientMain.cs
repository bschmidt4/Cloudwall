using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.Client.Voice;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>The playable client: sends input, predicts, and draws the world.</summary>
/// <param name="left">Called with a reason when the connection ends.</param>
public partial class ClientMain(LaunchArgs args, string playerName, string host, string password, PlayerKey key, Action<string> left) : Node3D
{
    private const float MouseSensitivity = 0.0025f;
    private const float NearestCamera = 2f, FurthestCamera = 9f;
    /// <summary>Names of people we have met show up to this far away, but never through walls.</summary>
    private const float NameRange = 40f;
    private const float PickUpReach = 3f;

    private ClientSession _session = null!;
    public ClientSession Session => _session;
    private GodotCollision _collision = null!;
    private IPilot? _autopilot;
    private bool _fell;
    /// <summary>Where a robot was lately, to tell how it came to fall.</summary>
    private readonly Queue<string> _trail = [];
    private readonly Camera3D _camera = new() { Fov = 65, Far = 6000 };
    private readonly Hud _hud = new();
    private CharacterView _self = null!;
    /// <summary>What this player looks like in this world.</summary>
    public Guise Guise => _session.Guise;
    private readonly Dictionary<uint, CharacterView> _others = [];
    private IslandField _islands = null!;
    private ShipField _ships = null!;
    private Rocking _rocking = null!;
    private TetherField _tethers = null!;
    private ObjectField? _objects;
    private CreatureField? _creatures;
    private BirdField? _birds;
    private ArrowField _arrows = null!;
    private FireField _fires = null!;
    private WorkView? _work;
    private HaulView _haul = null!;
    private StallField _stalls = null!;
    private FilmRoll? _film;
    private CameraCrew? _crew;
    private IEnumerator<int>? _attire;
    private int _attireWait = 20;
    private FireView _fire = null!;
    private FishView _fish = null!;
    private ChargeField _charges = null!;
    private BlowField _blows = null!;
    private float _cameraDuel;
    /// <summary>Whether they are in a fight, or were a moment ago.</summary>
    private bool Fights => _session.Predicted is { Alert: > 0, SwingTicks: > 0, Burden: Burden.None };
    private RocketField _rockets = null!;
    private FluteField _flutes = null!;
    private SnowField _snow = null!;
    private GunField _guns = null!;
    /// <summary>What a mooring post told about their ships, and until when it is shown.</summary>
    private (IReadOnlyList<ShipSpot> All, double Until) _spots = ([], 0.0);
    private MagicField _magic = null!;
    private RopeField _ropes = null!;
    private FlyerField _flyers = null!;
    private HappeningField _happenings = null!;
    private PirateField _pirates = null!;
    private SoundField _sounds = null!;
    private Surroundings _around = null!;
    private GardenView? _garden;
    private BuildingCollision? _buildings;
    private BuildView? _build;
    private PackView _pack = null!;
    private CraftView _craft = null!;
    private VoiceChat _voice = null!;
    private ClanView _clan = null!;
    private Recipe? _clicked;
    private int? _mended;
    private readonly Atmosphere _atmosphere = new();
    private bool _flew;
    private Underwater _under = null!;
    private readonly Downfall _downfall = new();
    /// <summary>The weather as it is drawn. Someone who walks into another region sees it change little by little.</summary>
    private SkyState _weather;
    private FallKind _falls;
    private StrikeField _strikes = null!;
    private DeedField _deeds = null!;
    private LuckField _luck = null!;
    private LegendField _legends = null!;
    private FigureField _figures = null!;
    private LandScenery? _scenery;
    /// <summary>Whether there is water to drink within reach, and room for it.</summary>
    private bool _canDrink;
    /// <summary>The dropped thing, or the branch or stone lying around, that E would pick up. Never both.</summary>
    private RemoteObject? _target;
    private (PropId Id, Prop Prop)? _find;
    private double _shovelHint;
    private readonly List<uint> _gone = [];

    private MoveState _previous;
    private NVector3 _previousOffset;
    private double _clock;
    private readonly PhysicsShapeQueryParameters3D _cameraQuery = new()
    {
        Shape = new SphereShape3D { Radius = 0.2f }, CollisionMask = GodotCollision.WorldLayer | GodotCollision.ShipLayer,
    };
    private int _digWait;
    private float _zoom = 5f;
    /// <summary>The same at the helm of a ship, from close by to so far away that all of the ship can be seen, and how far to the side and up the view was moved there.</summary>
    private const float NearestAtHelm = 2.5f, FurthestAtHelm = 40f;
    private float _helmZoom = 9f;
    private Vector2 _helmAside, _aside;
    private bool _steers;
    private int _helmTold;
    private uint _greeter;
    private double _greetedAt;
    /// <summary>How far behind the head the camera really is, after walls push it in.</summary>
    private float _cameraDistance;
    private Camera3D? _directed;
    private float _cameraLift;
    /// <summary>1 while they look at what a trader sells.</summary>
    private float _cameraShop;
    /// <summary>To the right while someone can fight, or their own back would hide whoever stands in front of them.</summary>
    private float _cameraSide;
    /// <summary>From 0 to 1, how far it has moved to where one sees into a pot.</summary>
    private float _cameraCook;
    /// <summary>1 when it is turned in to where a blow goes, and 0 with a bow.</summary>
    private float _cameraTurn = 1f;
    /// <summary>The click that takes hold of the mouse shouldn't also attack or dig.</summary>
    private bool _ignoreClick;
    /// <summary>The server forgets an offer after 20 seconds.</summary>
    private const double GreetSeconds = 19;
    private double _joinedAt = double.MaxValue;
    private bool _over, _welcomed;
    private float _yaw, _pitch = -0.25f;

    public ClientMain() : this(new LaunchArgs([]), "", "", "", null!, _ => { }) { }

    private KeysView? _keys;

    private KeysView AddKeys()
    {
        var keys = new KeysView(_session.ShortcutsAllowed, _session.IsAdmin) { Visible = args.Has("keys") };
        _hud.AddChild(keys);
        return keys;
    }

    public override void _Ready()
    {
        Settings.Changed += OnSettings;
        Diary.Hide(password, host);
        Diary.Note("Going to a server");
        AddChild(_camera);
        var guise = args.Get("figure", "") switch { "woman" => Guise.Plain(Figure.Woman), "man" => Guise.Plain(Figure.Man), _ => JoinMenu.Chosen };
        AddChild(_self = new CharacterView(guise, "") { Visible = false });
        AddChild(_hud);
        // For films
        _hud.Visible = !args.Has("bare");
        AddChild(_atmosphere);
        AddChild(new Retro());
        AddChild(_downfall);

        _collision = new GodotCollision(GetWorld3D().Space) { Watching = () => _session.Here };
        CharacterView.Solid = (from, to) => _collision.Ray(from.ToShared(), to.ToShared(), out var at) ? at.ToGodot() : null;
        CharacterView.LedgeOver = (feet, facing) => Locomotion.LedgeOver(feet.ToShared(), facing, 2.05f, _collision);
        var net = LiteNetTransport.Connect(host, args.Get("port", SimConfig.DefaultPort));
        _session = new ClientSession(net, playerName, _collision, lands: Mainland.Find) { Guise = guise, Key = key, Password = password };
        _flyers = new FlyerField(_session, _hud);
        _fire = new FireView(_session, _collision);
        AddChild(_fish = new FishView(_session, _collision));
        AddChild(_voice = new VoiceChat(_session, _collision));
        _voice.Whistled += () => CallBird(whistled: true);
        _session.MuteChanged += (id, muted) => _hud.Say(muted ? $"You don't hear {NameOf(id)} any more. Look at them and press M to change that." : $"You hear {NameOf(id)} again.");
        _session.Fed += (_, meals, needs) => _hud.Say(meals >= needs ? "The horse trusts you now. Anyone can ride it." : $"The horse eats out of your hand ({meals} of {needs}). Wait until it has finished.", 4f);
        _session.Caught += kind => _hud.Say($"You pulled out a {kind.Name.ToLowerInvariant()}!", 3f);
        var quickBar = new QuickBar(_session);
        _hud.AddChild(quickBar);
        _hud.AddChild(_gestures);
        AddChild(_arrows = new ArrowField(_session));
        AddChild(_fires = new FireField(_session.Frames.Fires));
        AddChild(_islands = new IslandField(_session));
        AddChild(_ships = new ShipField(_session));
        _rocking = new Rocking(_session);
        _islands.News += text => _hud.Say(text, 6f);
        _session.TabletRead += island => _hud.Say(PuzzleView.Known(_session.CluesFor(island)!), 8f);
        AddChild(_pack = new PackView(_session, quickBar, _craft = new CraftView(_session), new PeopleView(_session), _clan = new ClanView(_session)));
        AddChild(_trade = new TradeView(_session));
        if (args.Has("meadow"))
            AddChild(new MeadowSigns(_session));
        AddChild(_stalls = new StallField(_session, _trade, id => _creatures?.Of(id), id => id == _session.LocalId ? _self : _others.GetValueOrDefault(id)));
        _haul = new HaulView(_session, _flyers, _stalls);
        _clan.News += text => _hud.Say(text, 6f);
        _session.MakingChanged += problem =>
        {
            if (problem != CraftProblem.None)
                _hud.Say(problem switch
                {
                    CraftProblem.NoBench => "You are too far from a workbench.",
                    CraftProblem.HandsFull => "You need both hands free to make something.",
                    CraftProblem.Materials => "You have run out of materials.",
                    CraftProblem.Interrupted => "You stopped loading.",
                    CraftProblem.NoFire => "You need a burning fire for that.",
                    _ => "There is no room for it here.",
                }, 3f);
        };
        _session.BuildRefused += problem => _hud.Say(BuildView.Why(problem) + ".", 4f);
        _session.ShipsFound += spots =>
        {
            _spots = (spots, _clock + 45.0);
            if (spots.Count == 0)
                _hud.Say("Neither you nor your clan has a ship.", 4f);
        };
        _session.ChestChanged += () =>
        {
            // Opening one opens the pack beside it, and leaving it closes both.
            if ((_session.Chest != null) != _pack.Visible && (_session.Chest != null || _pack.ForChest))
                TogglePack();
        };
        _session.Dealt += (result, coins) =>
        {
            if (result != TradeResult.GaveUp)
                _hud.Say(TradeView.Says(result, coins, _session.Data));
        };
        _session.Revealed += recipes =>
        {
            // The first message after joining lists everything known from before.
            if (_clock - _joinedAt > 2)
                _hud.Say(recipes.Count > 4 ? $"You could make {recipes.Count} new things. Press Tab"
                    : $"You could make: {string.Join(", ", recipes.Select(r => r.Makes.Name.ToLowerInvariant()))}. Press Tab");
        };
        _session.Strengthened += power => _hud.Say($"Your {power.ToString().ToLowerInvariant()} is now {_pack.Gain(_session.Powers[power]):0.#}% better, for good.", 5f);
        _session.CharmWoke += which =>
        {
            if (_session.Pack.All[_session.Pack.SlotFor(WornOn.Charm) + which] is { Empty: false } charm && _session.Data.KindOf(charm) is { Charm: { } rule } kind)
                _hud.Say($"{kind.Name}: {rule.Gives}", 2f);
        };
        _session.Learned += gift => _hud.Say(Controls.Say($"{gift.Name}: {gift.Tells(_session.Data.Gifts!)}{(gift.Automatic ? "" : ". Press G")}").Replace(". ", ".\n"), args.Has("film") ? 3f : 14f);
        _session.ToolBroke += tool => _hud.Say($"Your {tool.Name.ToLowerInvariant()} broke.");
        _session.Struck += struck =>
        {
            if (struck.By != _session.LocalId)
                _others.GetValueOrDefault(struck.By)?.Swing();
        };
        _session.PieceStruck += (by, piece, worn, _) =>
        {
            if (worn >= 1f && _session.FindPiece(piece) is { Piece.Shape: Cloudwall.Shared.Building.PieceShape.Balloon, Ship: { } burst } popped)
            {
                var (one, other) = BuildingField.DyesOf(piece);
                _guns.Pop(burst.PlacedAt(_session.FrameNow, _session.Frames).ToWorld(popped.Building.MiddleOf(popped.Piece)).ToGodot(), one, other);
            }
            Vector3? hitter = by == _session.LocalId ? _self.Position : _others.GetValueOrDefault(by)?.Position;
            _ships.Hit(piece, hitter);
            // Blows from close by are only those of axes.
            if (_session.FindPiece(piece) is { Ship: { } struckShip } struck && struckShip.PlacedAt(_session.FrameNow, _session.Frames).ToWorld(struck.Building.MiddleOf(struck.Piece)).ToGodot() is var hole
                && (hitter == null || hole.DistanceTo(hitter.Value) > 8f))
                _rocking.Hit(struckShip.Id, (hitter is { } from ? hole - from : struckShip.PlacedAt(_session.FrameNow, _session.Frames).Middle.ToGodot() - hole).Normalized());
            if (by != 0 && by != _session.LocalId)
                _others.GetValueOrDefault(by)?.Swing();
        };
        AddChild(_charges = new ChargeField(_session, _collision));
        AddChild(_blows = new BlowField(_session, _charges, id => id == _session.LocalId ? _self : _others.GetValueOrDefault(id), id => _creatures?.Shown(id), (id, way, hard, by) => _creatures?.Jolt(id, way, hard, by)));
        AddChild(_rockets = new RocketField(_session, _collision, () => _clock));
        AddChild(_flutes = new FluteField(_session, id => id == _session.LocalId ? _self : _others.GetValueOrDefault(id)));
        AddChild(_magic = new MagicField(_session, _charges));
        AddChild(_snow = new SnowField(_session, _charges, Everyone));
        AddChild(_ropes = new RopeField(_session, _charges, _collision));
        AddChild(_flyers);
        _session.SpellCast += (by, _, _, _, _) =>
        {
            if (by != _session.LocalId)
                _others.GetValueOrDefault(by)?.Swing();
        };
        AddChild(_guns = new GunField(_session, _charges, _collision));
        AddChild(_tethers = new TetherField(_session, _arrows, _rocking, _charges, id => id == _session.LocalId ? _self : _others.GetValueOrDefault(id), kind => _creatures!.Person(kind)));
        _guns.Ends = _tethers.Ends;
        _arrows.Fired += (at, way, look) =>
        {
            _guns.Blast(at, way, look);
            _ships.Fired(at, way);
            _objects?.Fired(at, way);
        };
        _arrows.Hit += _guns.Struck;
        _arrows.Hit += _ships.Scar;
        _arrows.Splashed += _guns.Splash;
        AddChild(_under = new Underwater(_session, _atmosphere));
        AddChild(_strikes = new StrikeField(_session, _charges, _atmosphere));
        AddChild(_luck = new LuckField(_session, _charges, (text, seconds) => _hud.Say(text, seconds)));
        AddChild(_figures = new FigureField(_session, _charges, _ships, _strikes, text => _hud.Say(text)));
        AddChild(_legends = new LegendField(_session, _charges, _islands, (text, seconds) => _hud.Say(text, seconds)));
        AddChild(_deeds = new DeedField(_session, _charges, _collision, _strikes, id => id == _session.LocalId ? _self : _others.GetValueOrDefault(id)));
        AddChild(_happenings = new HappeningField(_session, _hud, _atmosphere));
        AddChild(_pirates = new PirateField(_session, _hud));
        AddChild(_sounds = new SoundField(_session, _collision, id => id == _session.LocalId ? _self : _others.GetValueOrDefault(id), id => _session.Frames.Get(id)?.Open == true));
        _around = new Surroundings(_session);
        _session.Died += (cause, by) =>
        {
            Diary.Note($"Died: {cause}");
            // Or it would hide what happened.
            if (_pack.Visible && _autopilot == null)
            {
                TogglePack();
                _session.CloseChest();
            }
            if (_builder?.Visible == true)
                ShowBuilder(false);
            _build?.Stop();
            _hud.ShowDeath(cause, by, _session.Woke);
        };
        _session.Announced += text => _hud.Announce(text);
        _session.Noticed += text => _hud.Say(text);
        _session.Slept += sleep => _hud.ShowSleep(sleep, _session.Woke);
        _session.BedChanged += () =>
        {
            // The first message only says how things are.
            if (_bed is { } before && before != _session.Bed.Piece)
                _hud.Say(_session.Bed.Piece == 0 ? "Your bed is gone." : "This is your bed now. You wake up here if you die.");
            _bed = _session.Bed.Piece;
        };
        _session.Greeted += id =>
        {
            _greeter = id;
            _greetedAt = _clock;
            _hud.Say("Someone nearby offers to exchange names. Press E facing them to accept.", 10f);
        };
        _session.Met += (id, name) =>
        {
            _greeter = id == _greeter ? 0 : _greeter;
            _others.GetValueOrDefault(id)?.ShowAs(name);
            _hud.Say($"You have met {name}.");
        };
        _session.HitReceived += (attacker, target, killed, result) =>
        {
            if (result is BlowResult.Hit or BlowResult.Broken)
                (target == _session.LocalId ? _self : _others.GetValueOrDefault(target))?.Flash();
            string says = (result, target == _session.LocalId) switch
            {
                (BlowResult.Blocked, false) => "Blocked", (BlowResult.Parried, true) => "Parried! Strike back", (BlowResult.Parried, false) => "They turned your blow aside",
                (BlowResult.Broken, true) => "Your guard broke", (BlowResult.Broken, false) => "You broke their guard", (BlowResult.Dodged, false) => "They rolled out of the way",
                (BlowResult.Peaceful, false) => "Nobody can be hurt this close to where new players arrive", (BlowResult.Warded, true) => "The ward took it", (BlowResult.Warded, false) => "A ward protects them", (BlowResult.Untouched, false) => "Nothing hurts them right after a parry", _ => "",
            };
            if (says != "" && !killed)
                _hud.ShowBlow(says);
            if (killed && attacker == _session.LocalId)
                _hud.Say($"You killed {(_session.Entities.GetValueOrDefault(target)?.Name is { Length: > 0 } name ? name : "someone")}.");
        };
        _session.CreatureHurt += (id, guarded) =>
        {
            // Only their own blows matter to them.
            if (guarded && _session.Creatures.GetValueOrDefault(id) is { } claws && NVector3.Distance(_session.Frames.At(claws.Frame, _session.FrameTick(_clock)).ToWorld(claws.PositionAt(_session.ViewTick(_clock), _session.Terrain!)), _session.Here) < 6f)
                _hud.ShowBlow(claws.Kind == CreatureKind.Chief ? "The shield stops nearly everything but a strike from above" : "Its claws stop nearly everything");
        };
        _session.Hurt += (cause, amount, from) =>
        {
            _self.Flash();
            _hud.ShowHurt(amount, from);
            if (_autopilot != null)
                GD.Print($"[hurt] {cause} {amount} at {_session.Predicted.Position}" + (cause == DeathCause.Fell ? $", came from {string.Join(", ", _trail.Where((_, i) => i % 4 == 0))}" : ""));
            // None of the others ever jump off anything, so it would be the ground, stairs or a cave that count as a fall.
            _fell |= cause == DeathCause.Fell && _autopilot is not (null or FightPilot or GlidePilot or FallPilot or RopePilot or FlyPilot or LootPilot);
        };
        if (args.Has("autopilot"))
        {
            Engine.MaxFps = args.Get("film-rate", 0) is > 0 and var rate ? Math.Max(rate, 60) : 120;
            // Films get their music later, and as many lines as they have
            if (args.Has("film-rate"))
                {
                (Settings.Music, Settings.Lines, Settings.Filter) = (0f, 0f, args.Get("filter", 0.35f));
                Settings.ApplySound();
            }
            if (args.Has("frame-times"))
            {
                Engine.MaxFps = 0;
                Scenery.Rays.Marks = true;
                Scenery.Pace.Told = [];
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
                RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
                _frameTimes = [];
            }
            _autopilot = args.Get("role", "") is { Length: > 0 } role
                ? role is "roam" or "return" or "travel" ? new WorldPilot(_session, role)
                    : role == "porter" ? new ItemPilot(_session)
                    : role == "ranger" ? new RegionPilot(_session)
                    : role is "cutter" or "witness" or "after" ? new GatherPilot(_session, role)
                    : role is "builder" or "helper" or "guest" ? new BuildPilot(_session, role)
                    : role is "maker" or "visitor" ? new CraftPilot(_session, role)
                    : role is "hauler" or "onlooker" or "later" ? new HaulPilot(_session, role)
                    : role is "drinker" or "climber" or "stargazer" ? new LivingPilot(_session, role, args.Has("again"))
                    : role is "fighter" or "rival" ? new FightPilot(_session, role)
                    : role is "opener" or "peeker" or "finder" ? new MimicPilot(_session, role == "peeker", args.Has("beside"), role == "finder")
                    : role is "slayer" or "bystander" ? new BeastPilot(_session, role)
                    : role is "duelist" or "defender" ? new DuelPilot(_session, role)
                    : role is "sparrer" or "partner" ? new SparPilot(_session, role == "sparrer", args.Has("beside"), args.Get("dress", ""), args.Get("spot", ""))
                    : role is "diver" or "spark" or "wings" ? new ElementsPilot(_session, role, () => _strikes.Next, () => _under.Is)
                    : role.StartsWith("brawler") ? new BrawlPilot(_session, role[^1] - '0')
                    : role is "archer" or "runner" ? new BowPilot(_session, role)
                    : role is "dreamer" or "thief" or "waker" ? new SleepPilot(_session, role)
                    : role is "hunter" or "companion" or "wearer" ? new HuntPilot(_session, role)
                    : role is "mender" or "neglecter" or "returner" ? new WearPilot(_session, role)
                    : role is "miner" or "mate" or "heir" ? new TunnelPilot(_session, role)
                    : role is "explorer" or "prospector" or "successor" ? new CavePilot(_session, role, args.Get("cave", "0,0"))
                    : role == "stormy" ? new StormPilot(_session, () => (_strikes.Seen, _strikes.Landed, _strikes.Next))
                    : role is "rained" or "sheltered" ? new WeatherPilot(_session, role)
                    : role is "planter" or "ranger" or "forester" ? new ForestPilot(_session, role)
                    : role is "gardener" or "friend" or "harvester" ? new GardenPilot(_session, role).Listening()
                    : role is "cook" or "diner" ? new CookPilot(_session, role, OnKey, Prompt)
                    : role is "camper" or "neighbor" or "fireside" ? new FirePilot(_session, role)
                    : role == "actor" ? new ActorPilot(_session, args.Get("script", ""), OnKey)
                    : role is "admiral" or "mate1" or "mate2" ? new ShowPilot(_session, role == "admiral" ? 0 : role[4] - '0', args.Get("dress", ""), Prompt, _guns) { Eye = () => _camera.GlobalPosition }
                    : role == "benchmark" ? new BenchmarkPilot(args.Get("scene", ""), args.Get("results", ""), args.Get("pictures", ""))
                    : role == "parts" ? new BenchmarkParts(args.Get("older", ""))
                    : role == "looker" ? new LookPilot(args.Get("seconds", 20))
                    : role == "herder" ? new HerdPilot(_session, args.Get("seconds", 50), args.Get("kinds", "horse"), args.Get("each", 7f), args.Get("away", 0), args.Get("coat", ""), args.Has("chases"))
                    : role == "rideout" ? new RideOutPilot(_session, () => _self.Position, args.Get("seconds", 25), args.Get("outfit", 1), args.Get("side", 1f))
                    : role == "birder" ? new FlockPilot(_session, () => _birds, args.Get("seconds", 50), args.Has("follow"))
                    : role is "poser" or "painter" ? new PosePilot(_session, role, args.Get("outfit", 1), args.Get("place", 0), args.Get("wear", ""))
                    : role == "flyover" ? new FlyOverPilot(_session, args.Get("seconds", 40), args.Get("speed", 30f))
                    : role == "sailor" ? new GlidePilot(_session)
                    : role is "solver" or "guesser" or "late" ? new PuzzlePilot(_session, role, () => _stone, id => _islands.Of(id)?.Puzzle)
                    : role is "founder" or "recruit" or "defector" ? new ClanPilot(_session, role, _clan)
                    : role is "warden" or "culprit" ? new AdminPilot(_session, role, OnKey, () => _admin, () => _report, Prompt, () => _hud.News)
                    : role is "owner" or "raider" ? new RaidPilot(_session, role, Prompt)
                    : role is "sneaker" or "dummy" ? new SneakPilot(_session, role == "sneaker", args.Get("dress", ""))
                    : role == "burner" ? new FlamePilot(_session)
                    : role is "gunner" or "mark" ? new GunPilot(_session, role, Prompt, _guns)
                    : role is "mage" or "foil" ? new MagicPilot(_session, role, Prompt, _magic)
                    : role is "caller" or "hearer" ? new VoicePilot(_session, role, _voice)
                    : role is "eater" or "fruitwatcher" or "doer" or "sufferer" ? new GiftPilot(_session, role)
                    : role is "gambler" or "punter" ? new LuckPilot(_session, role, _luck, Prompt)
                    : role is "raiser" or "rider" or "holder" ? new LegendPilot(_session, role, _legends, (from, down) => _collision.Ray(from, from - new NVector3(0f, down, 0f), out var hit) ? hit.Y : null)
                    : role is "figurer" or "figured" or "wrecker" ? new FigurePilot(_session, role, _figures, Prompt)
                    : role == "meadow" ? new MeadowPilot(_session, Prompt, args.Has("film"))
                    : role == "dropper" ? new DropPilot(_session, _collision)
                    : role is "looter" or "lootwatcher" ? new LootPilot(_session, role)
                    : role is "blessed" or "reborn" ? new RelicPilot(_session, role)
                    : role is "settler" or "islander" or "castaway" ? new AboardPilot(_session, role)
                    : role is "sinker" or "leaper" ? new FallPilot(_session, role)
                    : role is "grappler" or "belayer" ? new RopePilot(_session, role, _collision, () => _ropes.Shown)
                    : role == "falconer" ? new BirdPilot(_session, _voice, _flyers)
                    : role is "tamer" or "groundling" ? new FlyPilot(_session, role)
                    : role is "rower" or "passenger" or "stabler" ? new RidePilot(_session, role)
                    : role is "merchant" or "debtor" ? new TradePilot(_session, role, _trade, Prompt)
                    : role is "customer" or "nightowl" or "stallgoer" or "stroller" ? new ShopPilot(_session, role, _stalls, _trade, Prompt)
                    : role is "igniter" or "beholder" ? new RocketPilot(_session, role, _rockets)
                    : role is "piper" or "listener" ? new FlutePilot(_session, role, _flutes, () => _others.Values.FirstOrDefault())
                    : role is "thrower" or "target" ? new SnowPilot(_session, role, _snow, _collision, () => _others.Values.FirstOrDefault())
                    : role is "surfer" or "spotter" ? new SurfPilot(_session, role, () => _others.Values.FirstOrDefault())
                    : role is "gesturer" or "audience" ? new GesturePilot(_session, role, () => _others.Values.FirstOrDefault(), _gestures)
                    : role is "avenger" ? new BanditPilot(_session, Prompt, () => _hud.Jobs.Text)
                    : role is "shipwright" or "stowaway" or "salvager" ? new ShipwrightPilot(_session, role)
                    : role == "deckhand" ? new ShipPilot(_session, args.Get("name", ""), args.Get("deckhands", 4), _ships)
                    : role is "captain" or "sailmate" or "docker" ? new CaptainPilot(_session, role, _ships, Prompt, _rocking)
                    : role is "harpooner" or "harpooned" or "far-harpooner" or "far-harpooned" ? new HarpoonPilot(_session, role.EndsWith("harpooner"), role.StartsWith("far-"), Prompt, _guns, _tethers, _rocking)
                    : role is "broadsider" or "carpenter" ? new BroadsidePilot(_session, role, Prompt, _guns, () => _hud.Jobs.Text, () => _ships.Holes)
                    : role is "smuggler" or "lodger" ? new PiratePilot(_session, role, Prompt, () => _hud.Jobs.Text)
                    : role == "rafter" ? new RaftPilot(_session)
                    : role is "feller" or "watcher" ? new LogPilot(_session, role) : new DigPilot(_session, role)
                : new Autopilot(_session, args.Get("seconds", 60));
            if (_autopilot is Node measures and (BenchmarkPilot or BenchmarkParts))
                AddChild(measures);
        }
    }

    /// <summary>With --frame-times: how long each frame took, in milliseconds, once everything has loaded.</summary>
    private List<double>? _frameTimes;
    private readonly List<double> _scriptTimes = [], _cpuTimes = [];
    private TimeSpan _paused;
    private double _longestPause;
    private long _allocated;
    private readonly List<double> _realTimes = [];

    private void ReportFrameTimes()
    {
        if (_frameTimes is not { Count: > 0 } times)
            return;
        // The screen may hold frames back, so the time that drawing alone takes is reported as well.
        foreach (var (what, list) in new[] { ("drawing", times), ("whole frames", _realTimes), ("handing it to the card", _cpuTimes), ("all scripts", _scriptTimes) })
        {
            list.Sort();
            GD.Print(FormattableString.Invariant($"[frames] {what}: {list.Count} at {Settings.Lines:0} lines, {list.Average():0.0} ms on average, 99% within {list[(int)(list.Count * 0.99)]:0.0} ms, longest {list[^1]:0.0} ms, pieces nearby {_session.Builds?.Count ?? 0}"));
        }
        GD.Print(FormattableString.Invariant($"[frames] longer than 25 ms: {_realTimes.Count(t => t > 25)}, than 40 ms: {_realTimes.Count(t => t > 40)}, than 80 ms: {_realTimes.Count(t => t > 80)}, of {_realTimes.Count}"));
        GD.Print(FormattableString.Invariant($"[frames] cleaning up memory: {GC.CollectionCount(0)} times, {GC.CollectionCount(1)} larger, {GC.CollectionCount(2)} complete, {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms in all, longest {_longestPause:0.0} ms, {(GC.GetTotalAllocatedBytes() - _allocated) / 1024.0 / times.Count:0} KB for each picture"));
        foreach (string line in Scenery.Pace.Tell())
            GD.Print("[pace] " + line);
        foreach (var (step, took) in _steps.OrderByDescending(s => s.Value).Where(s => s.Value / times.Count >= 0.05))
            GD.Print(FormattableString.Invariant($"[card] {took / times.Count:0.00} ms {step}"));
    }

    /// <summary>With --gpu-profile as well: how long the graphics card took for each step in all, in milliseconds.</summary>
    private readonly Dictionary<string, double> _steps = [];

    /// <summary>Where the local player's cart is drawn, if they pull one.</summary>
    public ObjectPose? Cart { get; private set; }

    private bool Controlling => Input.MouseMode == Input.MouseModeEnum.Captured;
    /// <summary>Whether keys do anything. Automated checks have no mouse to capture.</summary>
    private bool Commanding => Controlling || _autopilot != null;

    public override void _ExitTree()
    {
        Settings.Changed -= OnSettings;
        _session?.Dispose();
        _buildings?.Free();
        _collision?.Free();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_gestures.Open && e is InputEventMouse)
        {
            // The world holds still meanwhile.
            if (e is InputEventMouseMotion over)
                _gestures.Move(over.ScreenRelative);
            else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right or MouseButton.Middle })
                Gesticulate(_gestures.End());
            return;
        }
        if (e is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            // However large the interface is drawn, a hand that moves as far turns as far.
            var turn = motion.ScreenRelative * MouseSensitivity * Settings.MouseSpeed;
            if (_steers && Input.IsMouseButtonPressed(MouseButton.Right))
            {
                // The view moves instead of turning, further with each step the further away it is.
                float far = 0.6f + _helmZoom * 0.5f;
                _helmAside = (_helmAside + new Vector2(turn.X, -turn.Y) * far).Clamp(new Vector2(-15f, -3f), new Vector2(15f, 15f));
                return;
            }
            _yaw -= turn.X;
            _pitch = Mathf.Clamp(_pitch - (Settings.MouseUpsideDown ? -turn.Y : turn.Y), -1.3f, 1.0f);
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel && Controlling)
        {
            bool closer = wheel.ButtonIndex == MouseButton.WheelUp;
            if (_steers)
                _helmZoom = Mathf.Clamp(_helmZoom * (closer ? 1f / 1.15f : 1.15f), NearestAtHelm, FurthestAtHelm);
            else
                _zoom = Mathf.Clamp(_zoom + (closer ? -0.5f : 0.5f), NearestCamera, FurthestCamera);
        }
        else if (e is InputEventKey { Pressed: true, Echo: false } key && _autopilot == null)
        {
            OnKey(Controls.Meaning(key.PhysicalKeycode));
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right or MouseButton.Middle } && _autopilot == null && (_admin?.Visible == true || _report?.Visible == true || _problem?.Visible == true || _menu?.Visible == true || _builder?.Visible == true))
        {
            // Beside the window
            if (_menu?.Visible == true)
                ShowMenu(false);
            else if (_report?.Visible == true)
                ShowReport(false);
            else if (_problem?.Visible == true)
                ShowProblem(false);
            else if (_builder?.Visible == true)
                ShowBuilder(false);
            else
                ShowAdmin(false);
        }
        else if (e is InputEventMouseButton && Controlling && (Lying || Bodiless))
        {
            // Nothing can be done until they get up.
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && _autopilot == null && Controlling && _build?.Active == true)
        {
            // Nor dig right away
            _build.Stop();
            _ignoreClick = true;
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && _figures.Click())
        {
            _ignoreClick = true;
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && _build?.Build() == true)
        {
            // Whatever is in hand afterwards must not be swung at once.
            _ignoreClick = true;
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && _session.InHand?.Tool == ToolKind.Hammer)
        {
            // The hammer is swung as well.
            _build?.Mend();
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && HasBow && _session.Predicted.DrawTicks == MoveState.NoArrow)
        {
            _hud.Say("You have no arrows.", 2f);
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && (_fish.Click() || _charges.Click() || _rockets.Click() || _flutes.Click() || _guns.Click() || _luck.Click()))
        {
            _ignoreClick = true;
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && FoodInHand is { } food)
        {
            _ignoreClick = true;
            if (_session.Vitals is { } me && !me.Wants(food, _session.InHand!.Cures))
                _hud.Say(_session.InHand is { Holds: > 0 } ? "You are not thirsty." : "You are full.", 2f);
            else
            {
                SoundField.Swallow(_session.InHand!);
                _session.Eat(_session.Hand);
            }
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && FruitInHand)
        {
            _ignoreClick = true;
            // One click too many must not cost anyone the power they have.
            if (_session.Powers.Gift.Made)
                _hud.Say(Controls.Say("You already have a power, and this would replace it. If you want that, press Tab and right-click the fruit"), 5f);
            else
                _session.Absorb(_session.Hand);
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _autopilot == null && Controlling && EssenceInHand is { } power)
        {
            _ignoreClick = true;
            if (_session.Gains(power))
                _session.Absorb(_session.Hand);
            else
                _hud.Say("You have taken in all that can help you.", 2f);
        }
        else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right or MouseButton.Middle } && _autopilot == null && !Controlling && !_pack.Visible && _session.Joined)
        {
            _ignoreClick = true;
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
    }

    /// <summary>What a click would make them better at for good, or null.</summary>
    private Power? EssenceInHand => _session.Predicted.Burden == Burden.None ? _session.InHand?.Grants : null;

    private bool FruitInHand => _session.Predicted.Burden == Burden.None && _session.InHand is { Fruit: true };

    /// <summary>What a click would eat, or null.</summary>
    private Meal? FoodInHand => _session.Vitals != null && _session.Predicted.Burden == Burden.None && _session.InHand != null && _session.Data.FoodOf(_session.Pack.Slots[_session.Hand]) is { Edible: true } food ? food : null;

    /// <summary>Whether the right button guards rather than digs or plants.</summary>
    private bool Guards => _guarding || Guardable;
    /// <summary>The right button was pressed to guard, and does nothing else until it is let go, whatever breaks or happens to them.</summary>
    private bool _guarding;
    /// <summary>With a bow it lowers that again without a shot.</summary>
    private bool HasBow => _session.InHand?.Bow != null;
    /// <summary>Whether they aim with the middle of the screen.</summary>
    private bool Aims => HasBow || _session.InHand is { Spell: not null } or { Grapple: > 0 } or { Engine: not null };
    private bool Guardable => (_session.Predicted.Guard != Guard.None || HasBow) && _garden?.Holding != true;

    private ushort? Worn(WornOn place) => _session.Pack.Worn[(int)place - 1] is { Empty: false } stack ? stack.Item : null;

    private void Leave(string reason)
    {
        _over = true;
        Diary.Note($"Left the server. {reason}");
        left(reason);
    }

    private void TogglePack()
    {
        _pack.Toggle();
        Sounds.Flat(_pack.Visible ? "ui-open" : "ui-close");
        // A button still held from dragging must not attack or dig.
        _ignoreClick = true;
        if (_autopilot == null)
            Input.MouseMode = _pack.Visible ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
    }

    /// <summary>Whether the player was knocked down and can do nothing.</summary>
    private bool Lying => _session.Predicted.Down > 0;

    private AdminView? _admin;
    /// <summary>Calls the player's flying animal, if they aren't on it already.</summary>
    private void CallBird(bool whistled)
    {
        if (!_session.Joined || !Commanding || Lying || Bodiless || _session.Predicted.Burden == Burden.Flyer || _session.Data.Flyers == null)
            return;
        if (!whistled)
            _charges.Play(Whistle.Value, _self.Position + new Vector3(0, 1.6f, 0), 20f, 60f);
        _flyers.Call(whistled);
    }

    /// <summary>Two notes, the first going up and the second down.</summary>
    private static readonly Lazy<AudioStreamWav> Whistle = new(() =>
    {
        double turn = 0;
        return ChargeField.Sound(0.62f, false, t =>
        {
            var (pitch, loud) = t < 0.2f ? (Mathf.Lerp(1350f, 2250f, t / 0.2f), Mathf.Sin(Mathf.Pi * t / 0.2f)) : t < 0.25f ? (2250f, 0f) : (Mathf.Lerp(2350f, 1700f, (t - 0.25f) / 0.37f), Mathf.Sin(Mathf.Pi * Mathf.Sqrt((t - 0.25f) / 0.37f)));
            turn += pitch / 22050.0;
            return 0.35f * loud * (float)Math.Sin(Math.Tau * turn);
        });
    });

    /// <summary>Whether the player has no body now, because they watch someone or fly freely.</summary>
    private bool Bodiless => _session.Watching.Id != 0 || _session.Soaring;

    private void ShowAdmin(bool on)
    {
        if (_admin == null)
            _hud.AddChild(_admin = new AdminView(_session));
        _admin.Visible = on;
        Sounds.Flat(on ? "ui-open" : "ui-close");
        _ignoreClick = true;
        if (_autopilot == null)
            Input.MouseMode = on ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
    }

    private BuildMenu? _builder;

    /// <summary>Where they choose what to build an airship of. Public for the automated check.</summary>
    public void ShowBuilder(bool on)
    {
        if (_builder == null)
        {
            if (_build == null || _session.Data.Ships == null)
                return;
            _hud.AddChild(_builder = new BuildMenu(_session, _build));
            _builder.Closed += () => ShowBuilder(false);
        }
        Sounds.Flat(on ? "ui-open" : "ui-close");
        if (on)
            _builder.Open();
        else
            _builder.Close();
        _ignoreClick = true;
        if (_autopilot == null)
            Input.MouseMode = on ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
    }

    /// <summary>What they build. For the automated check.</summary>
    public BuildView? Builds => _build;
    /// <summary>Turns their head. For the automated check.</summary>
    public void Look(float yaw, float pitch) => (_yaw, _pitch) = (yaw, pitch);

    private GameMenu? _menu;

    private void ShowMenu(bool on)
    {
        if (_menu == null)
        {
            _hud.AddChild(_menu = new GameMenu());
            _menu.GoOn += () => ShowMenu(false);
            _menu.Leave += () => Leave("");
            _menu.TellProblem += () =>
            {
                ShowMenu(false);
                ShowProblem(true);
            };
            _menu.ShowKeys += () =>
            {
                ShowMenu(false);
                _keys?.Visible = true;
            };
        }
        Sounds.Flat(on ? "ui-open" : "ui-close");
        if (on)
            _menu.Open();
        else
            _menu.Close();
        _ignoreClick = true;
        if (_autopilot == null)
            Input.MouseMode = on ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
    }

    /// <summary>The list of keys names those that are chosen now.</summary>
    private void OnSettings()
    {
        if (_keys is not { } old)
            return;
        _keys = AddKeys();
        _keys.Visible = old.Visible;
        // Not in front of the settings
        _hud.MoveChild(_keys, old.GetIndex());
        old.QueueFree();
    }

    private ReportView? _report;

    private void ShowReport(bool on)
    {
        // Whoever they look at has to be known before the mouse is free.
        uint? ahead = on ? SomeoneAhead() : null;
        if (_report == null)
            _hud.AddChild(_report = new ReportView(_session));
        if (on)
            _report.Open(ahead);
        else
            _report.Close();
        _ignoreClick = true;
        if (_autopilot == null)
            Input.MouseMode = on ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
    }

    private ProblemView? _problem;
    private bool _picturing;

    /// <summary>The window to tell about something that is wrong with the game.</summary>
    private async void ShowProblem(bool on)
    {
        if (_picturing)
            return;
        _ignoreClick = true;
        if (on)
        {
            // Not of the menu that this may have been chosen from, which is gone from the picture after the next one.
            _picturing = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _picturing = false;
            if (!IsInsideTree() || _over)
                return;
            if (_problem == null)
                _hud.AddChild(_problem = new ProblemView(_session));
            _problem.Open(DisplayServer.GetName() == "headless" ? null : GetViewport().GetTexture().GetImage());
        }
        else
            _problem?.Close();
        if (_autopilot == null)
            Input.MouseMode = on ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
    }

    /// <summary>In meters per second. Over the whole land in half a minute.</summary>
    private const float SoarSpeed = 45f, SoarFast = 260f;

    /// <summary>Moves along the way that the camera looks.</summary>
    private void Soar(float dt)
    {
        var way = Vector3.Zero;
        if (Controlling && !Typing)
        {
            float Axis(Key plus, Key minus) => (Controls.Held(plus) ? 1f : 0f) - (Controls.Held(minus) ? 1f : 0f);
            way = _camera.Basis * new Vector3(Axis(Key.D, Key.A), 0f, Axis(Key.S, Key.W)) + Vector3.Up * Axis(Key.Space, Key.Ctrl);
        }
        _session.SoarOn((way.LimitLength() * (Controls.Held(Key.Shift) ? SoarFast : SoarSpeed) * dt).ToShared());
    }

    private readonly GestureWheel _gestures = new();

    /// <summary>Whether the player can say something without words now. Traders and the pack need the mouse for themselves.</summary>
    private bool MayGesture => _session.Joined && Controlling && !Lying && !Bodiless && !_steers && _session.Predicted.Windup == 0 && GetWindow().HasFocus();

    private void Gesticulate(Gesture gesture)
    {
        // A click that chose something must not strike as well.
        _ignoreClick = true;
        if (gesture != Gesture.None && !_session.Say(gesture))
            _hud.Say("Stand still for a moment to do that", 2f);
    }

    /// <summary>Letting go of the key does what was chosen. Whoever leaves the window or falls over meanwhile chose nothing.</summary>
    private void KeepWheel()
    {
        if (!_gestures.Open)
            return;
        if (!MayGesture && !_gestures.Stays)
            _gestures.End();
        else if (!Controls.Held(Key.Alt) && !_gestures.Stays)
            Gesticulate(_gestures.End());
    }

    private void OnKey(Key key)
    {
        if (_menu?.Visible == true)
        {
            if (key == Key.Escape && !_menu.Back())
                ShowMenu(false);
        }
        else if (_admin?.Visible == true)
        {
            if (key is Key.Escape or Key.Quoteleft or Key.Tab)
                ShowAdmin(false);
        }
        else if (_report?.Visible == true)
        {
            if (key is Key.Escape or Key.Quoteleft or Key.Tab)
                ShowReport(false);
        }
        else if (_problem?.Visible == true)
        {
            if (key is Key.Escape or Key.Tab)
                ShowProblem(false);
        }
        else if (_builder?.Visible == true)
        {
            if (key is Key.Escape or Key.B or Key.Tab)
                ShowBuilder(false);
        }
        else if (key == Key.Alt)
        {
            if (MayGesture)
                _gestures.Begin();
        }
        else if (key == Key.Minus && _session.Joined && !_pack.Visible)
            ShowProblem(true);
        else if (key == Key.Quoteleft && _session.IsAdmin && !_pack.Visible)
            ShowAdmin(true);
        else if (key == Key.Quoteleft && _session.Joined && !_pack.Visible && Commanding)
            ShowReport(true);
        else if (_session.Watching.Id != 0 && key is not (Key.Escape or Key.Slash))
        {
            if (key == Key.E)
                _session.Ask(AdminWish.StopWatching);
        }
        else if (key == Key.Z && _session.ShortcutsAllowed && _session.Joined && Commanding && !Lying)
            _session.Soar(!_session.Soaring);
        else if (_session.Soaring && key is not (Key.Escape or Key.Slash or Key.N or Key.Bracketright or Key.I or Key.Bracketleft or Key.Key9 or Key.Key0 or (>= Key.F1 and <= Key.F12)))
        {
        }
        else if (_pack.Visible && (key is Key.Escape or Key.Tab or Key.E))
        {
            TogglePack();
            _session.CloseChest();
        }
        else if (key == Key.Escape && _build?.Active == true)
            _build.Stop();
        else if (key == Key.Escape)
        {
            if (_session.Joined)
                ShowMenu(true);
            else if (!_over)
                Leave("");
        }
        else if (key is >= Key.Key1 and <= Key.Key8 && _session.Joined && (Controlling || _pack.Visible))
        {
            _build?.Stop();
            _session.Hold((int)(key - Key.Key1));
        }
        else if (key == Key.Y && _session.Joined && _session.Data.Voice != null)
        {
            _voice.Switch((Loudness)(((int)_voice.Loudness + 1) % 3));
        }
        else if (key == Key.O && _session.Joined && _session.Data.Voice != null)
        {
            _voice.SetOpen(!_voice.Open);
        }
        else if (key == Key.M && _session.Joined && Controlling && SomeoneAhead() is { } them)
        {
            _session.Mute(them, !_session.Entities[them].Muted);
        }
        else if (!_session.Joined || !Commanding || Lying)
        {
            return;
        }
        else if (key == Key.Slash && _keys != null)
            _keys.Visible = !_keys.Visible;
        else if (key == Key.Tab)
        {
            TogglePack();
        }
        else if (key == Key.B && !Bodiless)
            ShowBuilder(true);
        else if (key == Key.E && Answering)
        {
            // Someone waiting for an answer comes before everything else.
            _session.Greet(_greeter);
        }
        else if (key == Key.E && UsesPiece)
        {
            // Before putting anything down, so that a wall can be carried in through the door.
            _build!.Use();
        }
        else if (key == Key.R)
        {
            // A cannon beside it must not go off instead.
            if (_build?.Active == true || !_guns.Use())
                _build?.Turn();
        }
        else if (key == Key.X && _guns.PullOut())
        {
        }
        else if (key == Key.X)
        {
            if (_build?.Active == true)
            {
                _build.TakeDown();
                return;
            }
            // Only ever one of them, and the prompt shows which.
            if (_garden is { Target: { Ripe: false } young, PullsUp: true })
            {
                var seed = young.Crop.Kind.Item;
                if (_session.Pack.RoomFor(new ItemStack(seed.Index, 1)) < 1)
                    SayNoRoom(seed);
                else
                    _session.Harvest(young.At.X, young.At.Z, early: true);
                return;
            }
            if (_garden is { Seedling: { } sprout, PullsUp: true })
            {
                if (_session.Data.Forest?.Of(sprout.Tree.Kind)?.Item is { } gets && _session.Pack.RoomFor(new ItemStack(gets.Index, 1)) < 1)
                    SayNoRoom(gets);
                else
                    _session.Harvest(sprout.At.X, sprout.At.Z, early: true);
                return;
            }
            if (_haul.ActOther())
                return;
            // Before anything built behind it, for which it takes a hammer.
            if (_session.InHand?.Tool != ToolKind.Hammer && ShowsFire && _fire.ActOther())
                return;
            if (_build?.TakeDown() == true)
                return;
            if (_craft.Bench is { } bench && AtBench)
                _session.TakeBench(bench.Id);
            else if (AtFire && !_fire.Fire!.Belongs)
                _session.TakeBench(_fire.Fire!.Id);
        }
        else if (key == Key.E && _session.Predicted.Burden != Burden.None && _haul.Act())
        {
        }
        else if (key == Key.E && _target != null)
        {
            PickUp(_target);
        }
        else if (key == Key.E && _find is { } find && _session.Data.YieldOf(find.Prop.Kind) is { } gives)
        {
            if (_session.Pack.RoomFor(gives) < gives.Count)
                SayNoRoom(_session.Data.Items[gives.Item], gives.Count);
            else
                _session.Gather(find.Id);
        }
        else if (key == Key.E && _stone is { } stone)
        {
            _session.Touch(_session.Predicted.Frame, stone);
        }
        else if (key == Key.E && _garden?.Target is { Ripe: true } grown)
        {
            var harvest = new ItemStack(grown.Crop.Kind.Item.Index, (ushort)grown.Crop.Kind.Gives);
            if (_session.Pack.RoomFor(harvest) < harvest.Count)
                SayNoRoom(grown.Crop.Kind.Item, harvest.Count);
            else
                _session.Harvest(grown.At.X, grown.At.Z);
        }
        else if (key == Key.E && Robs)
        {
            _session.Rob(_body!.Value);
        }
        else if (key == Key.E && _haul.Act())
        {
        }
        else if (key == Key.E && AtBench)
        {
            TogglePack();
        }
        else if (key == Key.E && AtFire && _fire.Act())
        {
        }
        else if (key == Key.E && _canDrink)
        {
            _session.Drink();
            Sounds.Flat("drink", 4f);
        }
        else if (key == Key.E && _snow.Act())
        {
        }
        else if (key == Key.C)
        {
            _crouches = !_crouches;
        }
        else if (key == Key.G && _session.GiftKind != null)
        {
            if (_magic.WhyNot(_session.Predicted, _session.Powers.Gift, _session.PowerRests) is { } reason)
                _hud.Say(reason, 2f);
        }
        else if (key == Key.Bracketleft && _session.ShortcutsAllowed)
            _session.SetGod(!_session.God);
        else if (key is Key.Key9 or Key.Key0 && _session.ShortcutsAllowed)
            _session.Call(pirates: key == Key.Key9);
        else if (key == Key.N && _session.ShortcutsAllowed)
        {
            _session.SkipTime(1 / 8f);
        }
        else if (key == Key.Bracketright && _session.ShortcutsAllowed)
        {
            _session.ChangeSky((SkyKind)(((int)(_session.SkyTurning(Region)?.To ?? SkyKind.Clear) + 1) % Enum.GetValues<SkyKind>().Length));
        }
        else if (key == Key.Semicolon && _session.ShortcutsAllowed && AimPoint() is { } aim)
            _session.PlaceCellar(aim);
        else if (key == Key.E && Facing() is { } id)
        {
            _session.Greet(id);
            if (_session.Entities[id].Name == "" && (id != _greeter || _clock - _greetedAt > GreetSeconds))
                _hud.Say("You offer to exchange names.");
        }
        else if (key == Key.Apostrophe && _session.ShortcutsAllowed)
        {
            foreach (var item in _session.Data.Items)
                _session.GiveItem(item.Index, (item.Stack + 1) / 2);
        }
        else if (key == Key.J && _session.ShortcutsAllowed)
        {
            // One kind after another
            _summons = _summons switch { CreatureKind.Trader => CreatureKind.Bandit, >= CreatureKind.Chief => CreatureKind.Boar, _ => _summons + 1 };
            _session.Summon(_summons);
            _hud.Say(_summons switch { CreatureKind.Bandit => "Ambush", CreatureKind.Archer => "Camp", CreatureKind.Chief => "Event", _ => $"{_summons}" }, 2f);
        }
        else if (key == Key.K && _session.ShortcutsAllowed)
        {
            _session.MakeCart();
        }
        else if (key == Key.U && _session.ShortcutsAllowed)
        {
            _session.MakeCart(ObjectKind.Cannon);
        }
        else if (key == Key.H)
            CallBird(whistled: false);
        else if (key is Key.Period or Key.Comma or Key.P && _session.ShortcutsAllowed)
        {
            _session.MakeCart(key == Key.Period ? ObjectKind.Horse : key == Key.P ? ObjectKind.Flyer : ObjectKind.Boat, _nextBoat);
            // One kind after another
            if (key == Key.Comma)
                _nextBoat = (BoatKind)(((int)_nextBoat + 1) % Hull.Kinds);
        }
        else if (key == Key.L && _session.ShortcutsAllowed)
        {
            Vector3 at = _self.Position + new Vector3(0, 0.3f, -2f).Rotated(Vector3.Up, _yaw);
            if (_session.Terrain?.HeightAt(at.X, at.Z) is { } ground && ground > at.Y)
                at.Y = ground;
            _session.DropLog(at.ToShared());
        }
        else if (_session.ShortcutsAllowed && _session.Terrain?.Land is { } land)
        {
            // Whoever comes to one that is leaving is lost with it.
            if (key == Key.F12 && _session.Frames.All.Where(f => f.LeavesAt > _session.ServerTick(_clock) && _islands.Risen(f.Id, _clock)).OrderBy(f => f.Id).ToList() is { Count: > 0 } islands)
            {
                // The next one each time, beside its wind
                var island = islands.FirstOrDefault(f => f.Id > _visited) ?? islands[0];
                _visited = island.Id;
                var shape = IslandShape.Of(island.ShapeSeed, island.Radius);
                var at = shape.Site(SiteKind.Wind).At + island.PositionAt(_session.FrameTick(_clock));
                _session.Teleport(at.X, at.Z);
                return;
            }
            if (key == Key.I)
            {
                // The nearest place where the land ends
                var out1 = new NVector3(_session.Here.X, 0f, _session.Here.Z) is var from && from.Length() > 1f ? NVector3.Normalize(from) : NVector3.UnitX;
                float rim = land.EdgeRadius(out1.X, out1.Z) - 15f;
                _session.Teleport(out1.X * rim, out1.Z * rim);
                // Looking out
                _yaw = MathF.Atan2(-out1.X, -out1.Z);
                _hud.Say("The edge of the land");
                return;
            }
            var places = land.Starts.Concat(land.Places).ToList();
            int n = key is >= Key.F1 and <= Key.F11 ? (int)(key - Key.F1) : -1;
            // The last of these keys goes through all that is left, one after another.
            if (key == Key.F11 && places.Count > n)
                n += _further++ % (places.Count - n);
            if (n >= 0 && n < places.Count)
                _session.Teleport(places[n].X, places[n].Z);
        }
    }

    /// <summary>Whoever opens a chest lifts its lid.</summary>
    private void Grips(CharacterView view, uint id)
    {
        var lid = _objects?.HandsOf(id);
        (view.Handles, view.Haste) = (lid ?? default((Vector3?, Vector3?)), lid != null ? 3f : 1.5f);
    }

    private void PickUp(RemoteObject item)
    {
        if (item.State == CacheState.Guarded)
            return;
        // A bag's contents aren't known, so just try.
        if (!item.Items.Empty && _session.Pack.RoomFor(item.Items) == 0)
            SayNoRoom(_session.Data.KindOf(item.Items));
        else
        {
            _session.PickUp(item.Id);
            _tried = item.Items.Empty ? (item.Id, _clock + 0.6 + _session.RoundTripMs / 1000.0) : default;
        }
    }

    /// <summary>A chest or bag that the player tried to empty, and by when something should have happened. Whatever is left in it is a new object.</summary>
    private (uint Id, double Until) _tried;
    /// <summary>The stone or tablet of a puzzle that E would touch.</summary>
    private int? _stone;
    private string StonePrompt => _stone is not { } stone || _islands.Of(_session.Predicted.Frame)?.Shape is not { } shape ? ""
        : stone >= ClientSession.FirstTablet ? "E: read the tablet" : shape.Puzzle switch
        {
            PuzzleKind.Wind => "E: turn the pillar",
            PuzzleKind.Beams => "E: turn the mirror",
            PuzzleKind.Balls => stone == shape.StateCount ? "E: put the balls back" : "E: push the ball",
            PuzzleKind.Elements when shape.Gives(stone) is not Element.None and var gives => gives == Element.Fire ? "E: take fire" : "E: take water",
            PuzzleKind.Elements => _session.Carries.What switch { Element.Fire => "E: put the fire in", Element.Water => "E: pour the water in", _ => "The bowl needs fire or water" },
            _ => $"E: touch the rune of the {shape.Stones[stone].Rune}",
        };
    /// <summary>Whether the player looks at a chest with nothing in it.</summary>
    private bool _emptied;

    private void SayNoRoom(ItemKind kind, int count = 1) => _hud.Say(_session.Pack.Grams + kind.Grams * count > _session.Pack.MaxGrams
        ? "That is too heavy to carry as well." : "Your pack is full.", 2f);

    /// <summary>Finds whatever can be picked up closest to where the camera points, within reach.</summary>
    private void FindTarget(NVector3 feet)
    {
        (_target, _find, _stone, _aim, _emptied) = (null, null, null, 0f, false);
        NVector3 look = (-_camera.Basis.Z).ToShared(), eye = _camera.Position.ToShared(), chest = feet + new NVector3(0, 0.9f, 0);
        float bestDot = 0.8f;
        foreach (var item in _session.Objects.Values)
        {
            // The lid of a chest, as the rest may be hidden
            NVector3 lies = item.Latest.Position + (item.Kind == ObjectKind.Cache ? new NVector3(0f, item.State == CacheState.Offers ? Scenery.ChestModel.FruitHigh : IslandShape.ChestSize.Y, 0f) : default);
            if (item.Kind is not (ObjectKind.Drop or ObjectKind.Cache) || (!item.Items.Empty && _session.Data.Items[item.Items.Item] is { Large: true } or { Toy: true }) || NVector3.DistanceSquared(item.Latest.Position, chest) > PickUpReach * PickUpReach)
                continue;
            float dot = NVector3.Dot(NVector3.Normalize(lies - eye), look);
            if (!(dot > bestDot) || !InSight(lies))
                continue;
            // An empty chest stays for good, and must not be in the way of anything beside it.
            if (item is { Kind: ObjectKind.Cache, State: CacheState.Empty or CacheState.Opening })
                _emptied = item.State == CacheState.Empty;
            else
                (_target, bestDot) = (item, dot);
        }
        _aim = bestDot;
        (_body, _bodyAim) = (null, 0.75f);
        NVector3 aboard = feet - _session.Predicted.Position;
        Placed deck = _session.Frames.At(_session.Predicted.Frame, _session.FrameTick(_clock));
        if (_session.Predicted.Burden == Burden.None)
            foreach (var (id, entity) in _session.Entities)
                if (entity.Slumber != Slumber.Awake && entity.Sample(double.MaxValue) is var body && body.Frame == _session.Predicted.Frame
                    && deck.ToWorld(body.Position) is var lies && NVector3.Distance(lies, feet) < SleepRules.RobReach
                    && NVector3.Dot(NVector3.Normalize(lies + new NVector3(0f, 0.3f, 0f) - eye), look) is var dot && dot > _bodyAim && InSight(lies + new NVector3(0f, 0.1f, 0f)))
                    (_body, _bodyAim) = (id, dot);
        // The server doesn't let anyone reach through walls or rock either.
        bool InSight(NVector3 at) => !_collision.WallBetween(feet + new NVector3(0, Drinking.EyeHeight, 0), at + new NVector3(0, 0.3f, 0));
        if (_session.Predicted.Frame is not 0 and var island)
        {
            var gone = _session.PickedOn(island);
            foreach (var find in _islands.Of(island)?.Shape!.Small(_session.Data.Wild) ?? [])
                if (NVector3.DistanceSquared(aboard + find.Position, chest) <= PickUpReach * PickUpReach && !gone.Has(find.Index) && _session.Data.YieldOf(find.Kind) != null
                    && NVector3.Dot(NVector3.Normalize(aboard + find.Position - eye), look) is var dot && dot > bestDot && InSight(aboard + find.Position))
                    (_target, _find, _aim, bestDot) = (null, (PropId.OnIsland(island, find.Index), find), dot, dot);
            if (_islands.Of(island)?.Shape is { } shape && _session.Frames.Get(island)?.Open == false)
                for (int i = 0; i < shape.Stones.Count + shape.Tablets.Count; i++)
                {
                    bool tablet = i >= shape.Stones.Count;
                    // Nobody can touch anything until all balls lie still.
                    if (!tablet && _session.PuzzleOn(island)?.Moves.Any(m => m.Still > _session.FrameTick(_clock)) == true)
                        continue;
                    var at = aboard + (tablet ? shape.Tablets[i - shape.Stones.Count].At : shape.PlaceOf(i, _session.PuzzleOn(island)?.Stones));
                    // The top must be in sight, just as the server has it.
                    float high = (tablet ? IslandShape.TabletSize : shape.SizeOf(i)).Y;
                    if (NVector3.Distance(at + new NVector3(0f, high + 0.15f, 0f), chest) <= PickUpReach && InSight(at + new NVector3(0f, high - 0.15f, 0f))
                        && NVector3.Dot(NVector3.Normalize(at + new NVector3(0f, high * 0.7f, 0f) - eye), look) is var dot && dot > bestDot)
                        (_target, _find, _stone, _aim, bestDot) = (null, null, tablet ? i - shape.Stones.Count + ClientSession.FirstTablet : i, dot, dot);
                }
            return;
        }
        if (_session.Terrain is not { } ground)
            return;
        var (x0, z0) = TerrainMap.TileOf((int)MathF.Floor(feet.X - PickUpReach), (int)MathF.Floor(feet.Z - PickUpReach));
        var (x1, z1) = TerrainMap.TileOf((int)MathF.Floor(feet.X + PickUpReach), (int)MathF.Floor(feet.Z + PickUpReach));
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                foreach (var find in ground.Flora.FindsIn((x, z)).Concat(ground.Flora.PlantsIn((x, z))))
                {
                    NVector3 at = find.Position with { Y = ground.StandingHeightAt(find.Position.X, find.Position.Z) };
                    if (!(NVector3.DistanceSquared(at, chest) <= PickUpReach * PickUpReach) || !ground.Flora.Stands((x, z), find) || _session.Data.YieldOf(find.Kind) == null)
                        continue;
                    float dot = NVector3.Dot(NVector3.Normalize(at - eye), look);
                    if (dot > bestDot && InSight(at))
                        (_target, _find, _aim, bestDot) = (null, (new PropId((short)x, (short)z, find.Index), find), dot, dot);
                }
    }

    /// <summary>Whether the player faces someone who offered to exchange names.</summary>
    private bool Answering => _greeter != 0 && _clock - _greetedAt < GreetSeconds && Facing() == _greeter;

    /// <summary>Whether E would open the workbench: it is in reach, and the player looks at it more than at anyone they could greet.</summary>
    /// <summary>The region the player is in, or that their island is like. The void past the edge.</summary>
    private Biome Region => _session.Terrain == null ? Biome.Void : _session.Predicted.Frame != 0 && !FrameTable.IsShip(_session.Predicted.Frame) ? _islands.Of(_session.Predicted.Frame)?.Shape!.Biome ?? Biome.Void
        : _session.Terrain.Land.BiomeAt((int)MathF.Floor(_session.Here.X), (int)MathF.Floor(_session.Here.Z));

    /// <summary>Whether the air is what poisons them. The server decides the same way.</summary>
    private bool BreathesPoison(double tick) => _session.Predicted.Frame != 0 && _islands.Of(_session.Predicted.Frame)?.Shape?.Foul(_session.Predicted.Position) == true
        && _session.Vitals?.Effect != Effect.Breathing && !_session.Pack.Worn.Any(s => !s.Empty && _session.Data.KindOf(s).Filters) || _session is { Predicted.Frame: 0 or >= ShipFrame.FirstId, Here: var at, Terrain: { } map } && map.Flora.Air.Holds(at, _session.SkyOver(Biome.Swamp, tick).Swell)
        && at.Y > map.StandingHeightAt(at.X, at.Z) - 1f && _session.Vitals?.Effect != Effect.Breathing && !_session.Pack.Worn.Any(s => !s.Empty && _session.Data.KindOf(s).Filters);

    /// <summary>The announced weather they were last told about.</summary>
    private (Biome, uint)? _warned;

    /// <summary>1 for someone well below the ground.</summary>
    private float _buried;

    private void ShowWeather(double tick, float delta)
    {
        var region = Region;
        // Some islands have a weather of their own that never ends.
        var strange = _islands.Of(_session.Predicted.Frame)?.Shape?.Wonders ?? default;
        var there = strange.Sky is { } own ? SkyState.Of(own) : _session.SkyOver(region, tick);
        // One must stop before the other begins, or rain would turn into snow in the air. There is neither over the void.
        bool snows = strange.Sky != null ? strange.Snows : _session.Data.Weather?.Regions.GetValueOrDefault(region)?.Snow ?? false;
        // There is only thunder where lightning can strike.
        if (snows || _session.Predicted.Frame != 0 && strange.Sky == null)
            there = there with { Bolts = 0f };
        // Whatever there is most of
        float most = MathF.Max(there.Falling, MathF.Max(there.Sand, there.Ash));
        var falls = most <= 0f ? _falls : there.Sand >= most ? FallKind.Sand : there.Ash >= most ? FallKind.Ash : snows ? FallKind.Snow : FallKind.Rain;
        if (falls != _falls && _falls switch { FallKind.Sand => _weather.Sand, FallKind.Ash => _weather.Ash, _ => _weather.Falling } > 0.02f)
            there = _falls switch { FallKind.Sand => there with { Sand = 0f }, FallKind.Ash => there with { Ash = 0f }, _ => there with { Falling = 0f } };
        else
            _falls = falls;
        _weather = SkyState.Lerp(_weather, there, 1f - MathF.Exp(-delta * 0.7f));
        // None of it gets into a cave or cellar, though someone near the entrance still sees some.
        bool below = _session is { Predicted: { Frame: 0, Position: var me }, Terrain: { } land } && land.StandingHeightAt(me.X, me.Z) > me.Y + 1f;
        _buried = Mathf.MoveToward(_buried, below ? 1f : 0f, delta * 0.8f);
        _atmosphere.Enter(region, delta);
        _atmosphere.SetTime(_session.DayTimeAt(tick) ?? DayTime.Always, _buried <= 0f ? _weather : SkyState.Lerp(_weather, _weather with { Falling = 0f, Frost = 0f, Sand = 0f, Mist = 0f, Ash = 0f, Fire = 0f }, _buried));
        _downfall.Show(_camera, _weather, _falls, Crown, _atmosphere.Brightness, delta);
        _strikes.Draw(tick, _drawnAt, _weather, delta, 1f - _buried);
        Hear(tick, region, delta);
        _happenings.Draw(tick, _camera.Position);
        _scenery?.Haze(_session.SkyOver(Biome.Swamp, tick).Swell);
        if (strange.Sky == null && _session.SkyTurning(region) is { } sky && sky.IsComing(tick) && !_hud.Speaking && _warned != (region, sky.Since))
        {
            _warned = (region, sky.Since);
            _hud.Say(sky.To switch
            {
                SkyKind.Blizzard => "A blizzard is coming. Find walls and a roof, and a fire",
                SkyKind.Sandstorm => "A sandstorm is coming. Put on a mask, or find a wall or rock against the wind",
                SkyKind.Fog => region == Biome.Swamp ? "Fog is rising. The poison air spreads with it" : "Fog is rising",
                SkyKind.Ash => "Ash is about to fall. Put on a mask, or find a roof",
                _ => "The ground shakes. The volcano is about to erupt. Find a roof or a cave",
            }, 10f);
        }
    }

    private bool _roofed;
    private double _roofLook;

    /// <summary>Lets the world around be heard, and says what kind of music would fit.</summary>
    private void Hear(double tick, Biome region, float delta)
    {
        var state = _session.Predicted;
        if ((_roofLook -= delta) <= 0.0)
        {
            _roofLook = 0.3;
            NVector3 head = _self.Position.ToShared() + new NVector3(0f, 1.9f, 0f);
            _roofed = _collision.Ray(head, head + new NVector3(0f, SkyState.RoofReach, 0f), out _);
        }
        float daylight = DayTime.Daylight(_session.DayTimeAt(tick) ?? DayTime.Always);
        // What they walk doesn't count, but what they ride or fall does.
        float speed = _session.Frames.At(state.Frame, _drawnAt).Speed.Length() + (state.Grounded && !state.Burden.Rides() ? 0f : state.Velocity.Length());
        _around.Draw(new Whereabouts(region, _weather, _falls, _buried, daylight, _roofed, speed, state.Frame != 0 || region == Biome.Void, _self.Position), delta);
        _sounds.Draw(tick, delta);
        MusicBox.Now?.Tell(dark: daylight < 0.4f, _sounds.Fight);
    }

    /// <summary>The island that the test shortcut went to last.</summary>
    private ushort _visited;

    /// <summary>The top of the leafy tree above a place, or null.</summary>
    private float? Crown(NVector3 at)
    {
        if (_islands.Of(_session.Predicted.Frame) is not { } island)
            return _session.Terrain?.Flora.CrownOver(at);
        NVector3 middle = island.Position.ToShared();
        return island.Shape!.CrownOver(at - middle) + middle.Y;
    }

    private bool AtBench
    {
        get
        {
            return _craft.Bench is { } bench && Towards(bench.Latest.Position.ToGodot()) is > 0.3f and var straight && BeforePeople(bench)
                // Benches often stand beside fires.
                && !(_fire.Fire is { Pot: not null } fire && Towards(fire.Latest.Position.ToGodot()) > straight);
        }
    }

    private bool AtFire => _fire.Fire is { } fire && BeforePeople(fire);

    /// <summary>Whether the prompt is about the fire. X does nothing to a pot otherwise, as that can't be undone.</summary>
    private bool ShowsFire => AtFire && !AtBench && !_haul.CanAct && _target == null && _find == null && _stone == null && _garden is not { Target.Ripe: true } && !Robs;

    /// <summary>Whether the player looks at something more than at anyone they could greet.</summary>
    private bool BeforePeople(RemoteObject item) => Facing() is not { } id || _session.Entities.GetValueOrDefault(id)?.Name != ""
        || Towards(item.Latest.Position.ToGodot()) > Towards(_others[id].Position);

    /// <summary>How directly the camera points at something, whatever its height: 1 at most.</summary>
    private float Towards(Vector3 at) => ((at - _self.Position) with { Y = 0 }).Normalized().Dot((-_camera.Basis.Z with { Y = 0 }).Normalized());

    private static string Lines(params string?[] lines) => string.Join("\n", lines.Where(line => !string.IsNullOrEmpty(line)));

    /// <summary>
    /// Whether E would open the door or chest in the middle of the screen. Something lying near it only comes first when the
    /// player looks right at that.
    /// </summary>
    private bool UsesPiece => _build?.CanUse == true && (_session.Predicted.Burden != Burden.None || (_target == null && _find == null) || _aim < 0.985f)
        && !(_body != null && CanRob && _build.LooksAt is { } piece && BodyBefore(piece));
    /// <summary>The bed the player had when we last heard, or null before that.</summary>
    private uint? _bed;
    /// <summary>Someone asleep whom the player looks at.</summary>
    private uint? _body;
    /// <summary>How directly the player looks at them: 1 at most.</summary>
    private float _bodyAim;
    /// <summary>What the test shortcut called last.</summary>
    private TradeView _trade = null!;
    private CreatureKind _summons = CreatureKind.Fowl;
    private BoatKind _nextBoat;
    private int _further;
    private bool CanRob => _body is { } id && _session.Entities.TryGetValue(id, out var entity) && entity.Slumber == Slumber.Asleep && !AtPeace;
    /// <summary>Whether they stand where new players arrive and nobody can hurt anyone.</summary>
    private bool AtPeace => _session.Data.Combat is { } rules && _session.Terrain is { } ground && _session.Predicted is { Frame: 0, Position: var me }
        && ground.Land.Starts.Any(s => new NVector3(s.X - me.X, 0f, s.Z - me.Z).Length() < rules.Peace);
    /// <summary>Whether the player means the sleeper and not something else. Someone lying on a bed comes before the bed.</summary>
    private bool BodyBefore(Vector3 other) => _bodyAim > (other - _camera.Position).Normalized().Dot(-_camera.Basis.Z) - 0.01f;
    /// <summary>Whether E would rob the sleeper.</summary>
    private bool Robs => CanRob && !(_haul.Item is { } large && !BodyBefore(large.Latest.Position.ToGodot())) && !(AtBench && !BodyBefore(_craft.Bench!.Latest.Position.ToGodot()))
        && !(AtFire && !BodyBefore(_fire.Fire!.Latest.Position.ToGodot())) && !(Facing() is { } awake && _others[awake].Position is var there && !BodyBefore(there + new Vector3(0, 1.2f, 0)));
    private string BodyPrompt => _body is not { } id || !_session.Entities.TryGetValue(id, out var entity) ? ""
        : (entity.Name == "" ? "Someone" : entity.Name) + " is asleep here. " + (entity.Slumber == Slumber.Asleep ? AtPeace ? "Nobody can rob from here, so close to where new players arrive" : "E: take what they carry" : "There is nothing to take");
    /// <summary>How directly the player looks at what they could pick up: 1 at most.</summary>
    private float _aim;

    private string Prompt()
    {
        if (_session.Watching.Id != 0)
            return $"You watch {_session.Watching.Name} unseen. E: stop";
        if (_session.Soaring)
            return "Z: land   Shift: faster   Space and Ctrl: up and down";
        if (Lying)
            return "";
        if (Answering && !_pack.Visible)
            return "E: exchange names";
        if (_session.Predicted.Burden != Burden.None && !_pack.Visible)
            return Lines(_build?.Prompt, UsesPiece ? _build!.UsePrompt : _haul.Prompt, _figures.Prompt, _guns.Prompt, _magic.Prompt, _craft.Bench != null ? "Tab: use the workbench" : "", _craft.Doing(_clock));
        if (_build?.Active == true && !_pack.Visible)
            return Lines(UsesPiece ? _build.UsePrompt : "", _build.Prompt);
        // There is little time to answer a bite.
        if (_session.Line.State != LineState.None && !_pack.Visible)
            return _fish.Prompt;
        if (UsesPiece && !_pack.Visible)
            return Lines(_build!.UsePrompt, BuildLine);
        if (_find is { } find)
            return Lines(_session.Data.YieldOf(find.Prop.Kind) is { } gives ? $"E: pick {(find.Prop.IsPlant ? "" : "up ")}{_session.Data.Items[gives.Item].Name.ToLowerInvariant()}{(gives.Count > 1 ? $" ({gives.Count})" : "")}" : "", BuildLine);
        if (_stone != null)
            return StonePrompt;
        if (_target == null && !_pack.Visible && _garden is { Target.Ripe: true } garden)
            return Lines(garden.Prompt, BuildLine);
        if (_target == null)
            return _pack.Visible ? ""
                : Robs ? Lines(BodyPrompt, BuildLine) : Lines(CanRob ? "" : BodyPrompt, _charges.Prompt, _rockets.Prompt, _flutes.Prompt, _guns.Prompt, _magic.Prompt, !_haul.CanAct && !AtBench && !AtFire && !_canDrink ? _snow.Prompt : "", _luck.Prompt, _ropes.Prompt, _garden?.Prompt, _fish.Prompt, _haul.Prompt, !_haul.CanAct && AtBench ? "E: use the workbench" : ShowsFire ? _fire.Prompt : "",
                    !_haul.CanAct && !AtBench && _canDrink && !(AtFire && _fire.CanAct) ? _session.Vitals is not { Water: < Vitals.Enough } ? "E: fill your flask" : _session.Pack.Thirsty ? "E: drink and fill your flask" : "E: drink" : "",
                    AtFire && !_fire.Fire!.Belongs && !AtBench && _build?.Prompt == "" && _session.InHand?.Tool == ToolKind.Hammer ? "X: take the fire apart" : "",
                    FoodInHand is { } food && _session.Vitals!.Value.Wants(food, _session.InHand!.Cures) ? $"Click: {(_session.InHand!.Holds > 0 ? "drink from" : "eat")} {_session.Data.NameOf(_session.Pack.Slots[_session.Hand]).ToLowerInvariant()} ({FireView.Describe(food)})" : "", FruitInHand ? _session.Powers.Gift.Made ? "" : "Click: eat the strange fruit. Nobody knows what it does" : "", EssenceInHand is { } power && _session.Gains(power) ? $"Click: take in the {_session.InHand!.Name.ToLowerInvariant()}" : "", _build?.Prompt,
                    AtBench && _build?.Prompt == "" && _session.InHand?.Tool == ToolKind.Hammer ? "X: take the workbench with you" : "", FoodInHand == null && EssenceInHand == null && !FruitInHand && _session.InHand?.Blast == null && _luck.Prompt == "" && _fish.Prompt == "" ? _work?.Prompt : "", _craft.Doing(_clock));
        if (_target.State == CacheState.Offers)
            return Lines("E: take the strange fruit", BuildLine);
        if (_target.Kind == ObjectKind.Cache)
            return Lines(_target.State == CacheState.Guarded ? "Locked. Beat those who guard it first" : "E: open the chest", BuildLine);
        var items = _target.Items;
        return Lines(items.Empty ? "E: take what is in the bag" : $"E: pick up {(items.Count > 1 ? items.Count + " " : "")}{_session.Data.NameOf(items)}", BuildLine);
    }

    /// <summary>What a click or X would do to a building or rock, which matters even with something to pick up in front of it.</summary>
    /// <summary>Themselves and all others who can be seen.</summary>
    private IEnumerable<(uint Id, CharacterView View)> Everyone()
    {
        yield return (_session.LocalId, _self);
        foreach (var (id, other) in _others)
            yield return (id, other);
    }

    private string? BuildLine => _pack.Visible ? "" : Lines(_charges.Prompt, _rockets.Prompt, _flutes.Prompt, _guns.Prompt, _magic.Prompt, _ropes.Prompt, WorkLine);
    private string? WorkLine => _work is { AtRock: true } work ? work.Prompt : _work is { AtPiece: true } breaks ? Lines(breaks.Prompt, _build?.Prompt) : _build?.Prompt;

    /// <summary>The hand of whoever is awake and nearest to some place, or null if nobody is close.</summary>
    private Vector3? HandNear(Vector3 at)
    {
        Vector3? best = null;
        float nearest = FireShape.Reach + 1.5f;
        foreach (var view in _others.Where(o => _session.Entities.GetValueOrDefault(o.Key)?.Slumber == Slumber.Awake).Select(o => o.Value).Prepend(_self))
            if (view.Position.DistanceTo(at) is var far && far < nearest)
                (best, nearest) = (view.Position + new Vector3(0, 1.25f, 0) + (at - view.Position with { Y = at.Y }).Normalized() * 0.4f, far);
        return best;
    }

    /// <summary>The person closest to where the camera points, within talking distance.</summary>
    private uint? Facing()
    {
        Vector3 look = -_camera.Basis.Z with { Y = 0 };
        uint? best = null;
        float bestDot = 0.5f;
        foreach (var (id, view) in _others)
        {
            if (_session.Entities.GetValueOrDefault(id)?.Slumber != Slumber.Awake)
                continue;
            Vector3 to = view.Position - _self.Position;
            if (to.Length() < 5f && (to with { Y = 0 }).Normalized().Dot(look.Normalized()) is var dot && dot > bestDot)
                (best, bestDot) = (id, dot);
        }
        return best;
    }

    private string NameOf(uint id) => _session.Entities.GetValueOrDefault(id)?.Name is { Length: > 0 } name ? name : "them";

    /// <summary>Whoever the camera points at, however far away, or null.</summary>
    private uint? SomeoneAhead()
    {
        uint? best = null;
        float bestDot = 0.97f;
        foreach (var (id, view) in _others)
        {
            Vector3 at = view.Position + new Vector3(0, 1.4f, 0), to = at - _camera.Position;
            // Only someone the player sees or hears, or this would find people behind walls.
            if (_session.Entities.GetValueOrDefault(id)?.Slumber == Slumber.Awake && to.Normalized().Dot(-_camera.Basis.Z) is var dot && dot > bestDot
                && (_voice.HowLoud(id) != null || to.Length() < MuteWithin && !_collision.Ray(_camera.Position.ToShared(), at.ToShared(), out _)))
                (best, bestDot) = (id, dot);
        }
        return best;
    }

    /// <summary>How far away someone silent can be told from others.</summary>
    private const float MuteWithin = 60f;

    /// <summary>How far back the camera can sit without going into the ground or a wall.</summary>
    private float RoomBehind(Vector3 head, Vector3 back)
    {
        float zoom = _steers ? _helmZoom : Mathf.Max(_zoom, _cameraLift * 6f);
        zoom = Mathf.Lerp(zoom, Mathf.Min(zoom, 2.2f), Mathf.SmoothStep(0f, 1f, _cameraCook));
        _collision.Ground?.Prepare((head + back * zoom).ToShared());
        zoom = Mathf.Lerp(zoom, Mathf.Min(zoom, 1.7f), Mathf.SmoothStep(0f, 1f, _cameraShop));
        return _cameraDistance = zoom * FreeWay(head, back * zoom);
    }

    /// <summary>How much of a way the camera can go, from 0 to 1.</summary>
    private float FreeWay(Vector3 from, Vector3 way)
    {
        // What is solid stays where it was in the last step, while a ship is drawn further on. So look from where they were on it then.
        if (FrameTable.IsShip(_deck.Frame))
        {
            Vector3 Then(Vector3 at) => _session.Frames.Carry(_deck.Frame, at.ToShared(), _drawnAt, _collision.PlacedAt).ToGodot();
            (from, way) = (Then(from), Then(from + way) - Then(from));
        }
        _cameraQuery.Transform = new Transform3D(Basis.Identity, from);
        _cameraQuery.Motion = way;
        return GetWorld3D().DirectSpaceState.CastMotion(_cameraQuery)[0];
    }

    private NVector3? AimPoint()
    {
        // Step along the view until it goes under the ground.
        if (_session.Terrain is not { } ground || _session.Predicted.Frame != 0 || ground.Inside(_session.Predicted.Position) != null)
            return null;
        NVector3 from = _camera.Position.ToShared(), dir = (-_camera.Basis.Z).ToShared();
        for (float d = _cameraDistance; d < _cameraDistance + 9f; d += 0.1f)
            if (from + dir * d is var p && ground.HeightAt(p.X, p.Z) is var h && p.Y <= h)
                return p with { Y = h };
        return null;
    }

    public override void _PhysicsProcess(double delta)
    {
        _rocking?.Rest();
        _clock += delta;
        _session.Poll(_clock);
        if (_session.DisconnectReason is { } reason && !_over)
        {
            _over = true;
            if (_autopilot != null)
            {
                GD.Print($"[client] disconnected: {reason}");
                GetTree().Quit(2);
            }
            else
            {
                Leave(reason);
            }
        }
        if (!_session.Joined || _over)
            return;
        if (_session.Terrain != null && _collision.Ground == null)
        {
            _collision.Ground = new GroundCollision(_session.Terrain, GetWorld3D().Space);
            var ground = new GroundView(_session.Terrain);
            AddChild(ground);
            var cuts = new Cuts((prop, item) => prop is { } id ? _session.ScarsOf(id) : _session.ScarsOf(item));
            Scenery.Pace.Rush(8);
            AddChild(_scenery = new LandScenery(_session.Terrain, _session.Builds, _session.Crops, cuts));
            _session.Scarred += (prop, _) =>
            {
                if (prop is { } id)
                    _scenery.Cut(id);
            };
            AddChild(_objects = new ObjectField(_session, cuts) { HandNear = HandNear });
            AddChild(_creatures = new CreatureField(_session));
            AddChild(_birds = new BirdField(_session));
            AddChild(_work = new WorkView(_session, cuts, ground.CellarOf));
            AddChild(_garden = new GardenView(_session, _collision));
            _buildings = new BuildingCollision(_session.Builds!, GetWorld3D().Space);
            AddChild(new BuildingField(_session.Builds!));
            AddChild(_build = new BuildView(_session, _buildings));
            _build.Told += what => _hud.Say(what, 4f);
        }
        _joinedAt = Math.Min(_joinedAt, _clock);
        _previous = _session.Predicted;
        _previousOffset = _session.VisualOffset;
        if (_autopilot != null)
        {
            if (_trail.Count == 80)
                _trail.Dequeue();
            _trail.Enqueue($"{_previous.Frame}:{_previous.Position.X:0.0}/{_previous.Position.Y:0.0}/{_previous.Position.Z:0.0} {_previous.Velocity.Y:0}{(_previous.Grounded ? "" : "~")}");
        }
        if (_autopilot != null && _session.Terrain != null && args.Get("attire", "") is { Length: > 0 } attire && --_attireWait <= 0)
        {
            _attire ??= Dresser.Dress(_session, attire).GetEnumerator();
            _session.InCostume = false;
            if (_attire.MoveNext())
                _attireWait = _attire.Current;
            else
                _attireWait = int.MaxValue;
            _session.InCostume = true;
        }
        var (move, yaw, buttons) = _autopilot?.Decide(_clock) ?? ReadControls();
        _ships.TurnWheel(_session.Predicted.Burden == Burden.Helm && Mathf.Abs(move.X) > 0.01f ? Mathf.Sign(move.X) : 0);
        _yaw = yaw;
        if (_autopilot == null && Input.MouseMode == Input.MouseModeEnum.Visible && !_welcomed)
            Input.MouseMode = Input.MouseModeEnum.Captured;
        if (!_welcomed)
        {
            Diary.Note("In the world");
            if (Diary.SendCrash)
            {
                _session.Send(Diary.Tell("", crash: true), []);
                Diary.ForgetCrash();
            }
        }
        _welcomed = true;
        if (_session.Tick(move.X, move.Y, yaw, buttons, _clock, _autopilot?.Pitch ?? _pitch) && !HasBow)
        {
            _self.Swing();
            if (_session.Predicted.SwingTicks > 0)
                _blows.Foresee(_self, _session.Predicted.Strike, (_session.InHand?.Weapon?.Reach ?? FistReach) + _session.Predicted.Strike.Kind().Reach);
            if (_session.Predicted.Grapple > 0 && _session.Predicted.Rope == 0f)
                _hud.Say("The rope is too short to reach anything there.", 2f);
        }
        if (_session.Soaring && _autopilot == null)
            Soar((float)delta);
        if (_autopilot == null && Controlling && !Lying && !Bodiless && !_steers && !_ignoreClick && AimPoint() is { } aim)
        {
            if ((Input.IsMouseButtonPressed(MouseButton.Right) && !Guards) || Controls.Held(Key.F))
            {
                if (_session.Predicted.Burden != Burden.None)
                {
                    if (_clock > _shovelHint)
                        _hud.Say("Your hands are full.", 2f);
                    _shovelHint = _clock + 3;
                }
                else if (_garden?.Holding == true && !Controls.Held(Key.F))
                {
                    // Held down while walking, this plants a row.
                    if (_digWait-- <= 0 && _garden.Plant(_clock))
                        _digWait = 7;
                }
                else if (_session.Data.HasShovels && _session.InHand?.Tool != ToolKind.Shovel)
                {
                    if (_clock > _shovelHint)
                        _hud.Say("You need a shovel in hand to dig.", 2f);
                    _shovelHint = _clock + 3;
                }
                else if (_digWait-- <= 0)
                {
                    _session.Dig(aim, raise: Controls.Held(Key.F));
                    _digWait = 6;
                }
            }
            else
            {
                _digWait = 0;
            }
        }
    }

    /// <summary>What the player was on when it was last drawn, and how that was turned.</summary>
    private (ushort Frame, float Yaw) _deck;

    /// <summary>The moment that islands and ships were last drawn at.</summary>
    private double _drawnAt;

    /// <summary>Whether what is typed goes into a text field.</summary>
    private bool Typing => GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit;

    private bool _goesDown, _jumps;
    /// <summary>Whether they stay low until they press it again.</summary>
    private bool _crouches, _hurries;
    /// <summary>How far the view has come down with them, from 0 to 1.</summary>
    private float _cameraLow;
    /// <summary>How far bare hands get, as the server has it.</summary>
    private const float FistReach = 2.2f;

    private (Vector2 Move, float Yaw, Buttons Buttons) ReadControls()
    {
        if (!Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right))
            _ignoreClick = false;
        // Letting go shoots. Whoever opens the pack or leaves the window with a bow drawn only lowers it.
        bool lowers = HasBow && _session.Predicted.Windup > 0 && (!Controlling || _ignoreClick || !GetWindow().HasFocus());
        if (!Controlling && !_pack.Visible)
            return (Vector2.Zero, _yaw, lowers ? Buttons.Guard : Buttons.None);
        if (Typing)
            return (Vector2.Zero, _yaw, lowers ? Buttons.Guard : Buttons.None);
        static float Axis(Key plus, Key minus) =>
            (Controls.Held(plus) ? 1f : 0f) - (Controls.Held(minus) ? 1f : 0f);
        var buttons = Buttons.None;
        bool jumps = Controls.Held(Key.Space);
        if (jumps) buttons |= Buttons.Jump;
        if (jumps && !_jumps && _session.Predicted is { Glider: not 0, Gliding: false, Grounded: false, Climbing: false, Swimming: false, Burden: Burden.None, AirTicks: > Locomotion.JumpGraceTicks } tired && tired.Has(MoveFlags.Exhausted))
            _hud.Say("You are too out of breath to hold on to a glider", 2f);
        _jumps = jumps;
        // The same key rolls on the ground, and lets go or goes down everywhere else. Held from there, it doesn't roll as well.
        bool down = Controls.Held(Key.Ctrl);
        if (!down)
            _goesDown = false;
        else if (!_session.Predicted.Grounded)
            _goesDown = true;
        if (down) buttons |= _goesDown ? Buttons.Drop : Buttons.Drop | Buttons.Dodge;
        if (Controls.Held(Key.G)) buttons |= Buttons.Gift;
        // Whoever begins to run, jumps or rolls is done with sneaking, and so is whoever does something that nobody can do down there.
        var me = _session.Predicted;
        bool hurries = Controls.Held(Key.Shift);
        if (jumps || hurries && !_hurries || me.Climbing || me.Swimming || me.Gliding || me.Surfing || me.Dodge > 0 || me.Burden != Burden.None || me.Has(MoveFlags.Down))
            _crouches = false;
        _hurries = hurries;
        if (_crouches) buttons |= Buttons.Crouch;
        else if (hurries) buttons |= Buttons.Sprint;
        _guarding = Input.IsMouseButtonPressed(MouseButton.Right) && (_guarding || !_ignoreClick && Controlling && Guardable);
        if (lowers || _guarding && Controlling) buttons |= Buttons.Guard;
        if (Input.IsMouseButtonPressed(MouseButton.Left) && !_ignoreClick && Controlling && !_gestures.Open) buttons |= Buttons.Attack;
        if (Controlling && !_gestures.Open)
        {
            if (Controls.Held(Key.Q) || Input.IsMouseButtonPressed(MouseButton.Xbutton1)) buttons |= Buttons.Thrust;
            if (Controls.Held(Key.V) || Input.IsMouseButtonPressed(MouseButton.Xbutton2)) buttons |= Buttons.Overhead;
        }
        return (new Vector2(Axis(Key.D, Key.A), Axis(Key.W, Key.S)), _yaw, buttons);
    }

    /// <summary>What the player was last told about waiting.</summary>
    private (int, int) _inLine;

    /// <summary>What someone does with their body who says that.</summary>
    private static (Stance Does, bool Sits) Said(Gesture gesture) => gesture == Gesture.Sit ? (Stance.Free, true) : (gesture.Stance(), false);

    /// <summary>The last thing before all of it is drawn.</summary>
    private void Rock(double now, double real, double view, ushort mine, float passed)
    {
        _rocking.Move(now, real, _weather.Wind, _build?.Plans == true ? mine : (ushort)0, passed);
        _ships.Rock(_rocking);
        _tethers.Draw(now, passed);
        _creatures?.Rock(_rocking);
        _objects?.Rock(_rocking);
        foreach (var (id, other) in _others)
            if (_session.Entities.GetValueOrDefault(id)?.Sample(view).Frame is { } on)
                _rocking.Tilt(other, on);
        if (!FrameTable.IsShip(mine))
            return;
        _rocking.Tilt(_self, mine);
        _rocking.Carry(_camera, mine);
    }

    public override void _Process(double delta)
    {
        _rocking.Rest();
        if (!_session.Joined)
        {
            if (_session.Queue != _inLine && (_inLine = _session.Queue) is (> 0 and var number, var all))
                GD.Print($"[client] number {number} of {all} in line");
            _hud.Status.Text = _session.Queue is (> 0 and var place, var of) ? $"The world is full. You are number {place} of {of} in line. (Esc to leave)" : "Connecting... (Esc to cancel)";
            return;
        }
        if (_clock - _joinedAt > 8 && _frameTimes != null)
        {
            var screen = GetViewport().GetViewportRid();
            double drawing = RenderingServer.ViewportGetMeasuredRenderTimeCpu(screen) + RenderingServer.GetFrameSetupTimeCpu();
            _frameTimes.Add(Math.Max(drawing, RenderingServer.ViewportGetMeasuredRenderTimeGpu(screen)));
            _realTimes.Add(delta * 1000);
            var paused = GC.GetTotalPauseDuration();
            if (_realTimes.Count == 1)
                _allocated = GC.GetTotalAllocatedBytes();
            else
                _longestPause = Math.Max(_longestPause, (paused - _paused).TotalMilliseconds);
            if (delta > 0.025)
                GD.Print(FormattableString.Invariant($"[hitch] {delta * 1000:0} ms at {_clock - _joinedAt:0.0} s: cleaning up {(paused - _paused).TotalMilliseconds:0} ms, drawing {drawing:0} ms, building shaders {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw) + RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSurface)} so far, {Scenery.Pace.Latest()}"));
            _paused = paused;
            _scriptTimes.Add(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000);
            _cpuTimes.Add(drawing);
            // From each mark to the next one
            if (RenderingServer.GetRenderingDevice() is { } card)
                for (uint i = 0, all = card.GetCapturedTimestampsCount(); i + 1 < all; i++)
                    System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_steps, card.GetCapturedTimestampName(i), out _) += (card.GetCapturedTimestampGpuTime(i + 1) - (double)card.GetCapturedTimestampGpuTime(i)) / 1e6;
        }
        // The simulation runs at 30 steps per second. Drawing blends between the last two steps.
        float blend = (float)Engine.GetPhysicsInterpolationFraction();
        double renderClock = _clock + (blend - 1.0) * SimConfig.TickDelta;
        double now = _drawnAt = _session.DrawTick(renderClock);
        // For everything that has nothing to do with where islands are
        double real = _session.ServerTick(renderClock);

        KeepWheel();
        var state = _session.Predicted;
        // Whoever crosses to an island is measured from there from now on.
        double then = now - blend;
        NVector3 before = _previous.Frame == state.Frame ? _previous.Position : _session.Frames.At(state.Frame, then).ToLocal(_session.Frames.At(_previous.Frame, then).ToWorld(_previous.Position));
        Placed deck = _session.Frames.At(state.Frame, now);
        // What a correction still has to make up for is measured along the axes of the world.
        NVector3 local = NVector3.DistanceSquared(before, state.Position) < (_session.Soaring ? 400f : 25f)
            ? NVector3.Lerp(before + deck.In(_previousOffset), state.Position + deck.In(_session.VisualOffset), blend)
            : state.Position;
        _self.Visible = !Bodiless;
        double view = _session.ViewTick(renderClock);
        float facing = deck.FacingOut(state.Facing);
        // Whoever only sits in a boat is drawn in it, wherever it is drawn.
        if (state.Burden == Burden.Seat && _session.Rides is { Driver: var rower } && _session.Entities.TryGetValue(rower, out var rows))
        {
            var boat = rows.Sample(view);
            (local, facing) = (boat.Position + _session.Rides.Value.SeatAt(boat.Facing), boat.Facing);
        }
        _self.Position = deck.ToWorld(local).ToGodot();
        // Right with whom they watch, wherever that one is drawn
        if (_session.Watching.Id != 0 && _session.Entities.TryGetValue(_session.Watching.Id, out var watched) && watched.Sample(view) is var seen)
            _self.Position = _session.Frames.At(seen.Frame, now).ToWorld(seen.Position).ToGodot();
        // The view turns along with a ship, or whoever steers would soon look over its side.
        if (_deck.Frame == state.Frame)
            _yaw += Mathf.Wrap(deck.Yaw - _deck.Yaw, -Mathf.Pi, Mathf.Pi);
        _deck = (state.Frame, deck.Yaw);
        // Whoever was here before still is who they were then, whatever they chose since.
        if (_session.Joined && _self.Like?.Guise.Equals(_session.Guise) == false)
        {
            var (stood, shown) = (_self.Position, _self.Visible);
            _self.QueueFree();
            _hud.Say("You were in this world before, so you still look like you did then.", 8f);
            AddChild(_self = new CharacterView(_session.Guise, "") { Position = stood, Visible = shown });
        }
        _self.Ride(state.Burden == Burden.Flyer ? new Ridden(new FlyerKind(state.Flyer).Form) : state.Burden.Rides() ? _session.Rides : null);
        _self.Bucks = state.Buck > 0;
        _ships.Draw(now, renderClock, [.. _others.Values.Append(_self).Where(o => o.Visible).Select(o => o.Position.ToShared())], Cloudwall.Shared.Building.ShipRules.WindOver(_weather.Wind), _camera.GlobalPosition);
        _islands.Draw(now, _self.Position);
        _hud.Island.Text = _islands.Text;
        _self.Hold(state.Burden is Burden.None or Burden.Flyer && state.Buck == 0 && !_stalls.Offers(_session.LocalId, _session.InHand?.Index) ? _session.InHand?.Index : null, _session.Data, _session.InHand?.Find ?? default);
        _self.Carry(state.Burden == Burden.Shoulder ? _session.OnShoulder : default, _session.Data);
        _self.Wear(Worn(WornOn.Head), Dress.Of(_session.Pack), Worn(WornOn.Arm), _session.Data, _session.Pack.Worn[(int)WornOn.Arm - 1].Find, _session.Pack.Worn[(int)WornOn.Head - 1].Find);
        // The one in the pack looks the same.
        if (_pack.Person is { } mirrored)
        {
            mirrored.Hold(_session.InHand?.Index, _session.Data, _session.InHand?.Find ?? default);
            mirrored.Wear(Worn(WornOn.Head), Dress.Of(_session.Pack), Worn(WornOn.Arm), _session.Data, _session.Pack.Worn[(int)WornOn.Arm - 1].Find, _session.Pack.Worn[(int)WornOn.Head - 1].Find);
        }
        // The one in hand, or else the best one, and no other until they are down again
        if (state.Gliding)
            _flew = true;
        else if (state.Grounded || state.Climbing || state.Swimming)
            _flew = false;
        if (!_flew)
            _self.Wing = GliderModel.Of(_session.InHand is { Glide: > 0f } wing ? wing.Id : _session.Pack.Slots.Where(s => !s.Empty && _session.Data.Items[s.Item].Glide > 0f).Select(s => _session.Data.Items[s.Item]).MaxBy(k => k.Glide)?.Id);
        _self.Under(Deed.Seen(state));
        (_self.Does, _self.Sits) = Said(_session.Gesture);
        _flutes.Aim((_autopilot is FlutePilot piper ? piper.Blows : Input.IsMouseButtonPressed(MouseButton.Left) && Controlling && !_gestures.Open && GetWindow().HasFocus()), _autopilot?.Pitch ?? _pitch);
        _self.Plays = _session.Note;
        _self.Tread(local.ToGodot(), state.Facing, state.Frame, (float)delta);
        _self.Pose(_objects?.FacingOf(_session.LocalId, _self.Position, facing) ?? facing, state.Flags, swings: false);
        _self.Strikes(state.Strike, state.Phase, state.SwingTicks);

        ObjectPose? cart = null;
        if (state.Burden.Pulls())
        {
            NVector3 axle = _previous.Cart == state.Cart ? NVector3.Lerp(_previous.Axle + _previousOffset, state.Axle + _session.VisualOffset, blend) : state.Axle;
            cart = CartShape.Pose(axle, local);
        }
        Cart = cart;
        _objects?.Draw(view, now, cart, (float)delta);
        _objects?.Bend(_camera.GlobalPosition);
        Grips(_self, _session.LocalId);
        _creatures?.Draw(view, now, (float)delta);
        if (_birds != null && _creatures != null)
        {
            // Whoever sneaks up can get closer.
            static float Speed(MoveState s) => s.Velocity.Length() * ((s.Flags & MoveFlags.Sprinting) != 0 ? 1.3f : 1f);
            var others = _others.Values.Where(o => o.Visible).Select(o => (o.Position, 2.5f));
            _birds.Draw(now, _self.Position, state.Frame, Region, _weather, DayTime.Daylight(_session.DayTimeAt(now) ?? DayTime.Always), _buried > 0.5f, Crown,
                _creatures.Stirring.Concat(others).Append((_self.Position, Speed(state))), _creatures.Dead, (float)delta);
        }
        _arrows.Draw(view, now, (float)delta);
        // By the server's clock, like the lightning that lights them. The other one falls behind after a hiccup.
        _fires.Draw(real, _camera.GlobalPosition, _weather.Wind);
        FireField.Now = () => (real, _weather.Wind);
        _flyers.Draw(now, _camera.Position, (float)delta);
        foreach (var (id, entity) in _session.Entities)
        {
            var pose = entity.Sample(view);
            if (!_others.TryGetValue(id, out var other))
                AddChild(_others[id] = other = new CharacterView(entity.Guise, entity.Name, wait: true));
            // Drawn where they stood on the island then, but on the island where it is now.
            Placed under = _session.Frames.At(pose.Frame, now);
            // News of the ship they are on may still be on its way.
            other.Visible = _session.Frames.Has(pose.Frame);
            other.Place(under.ToWorld(pose.Position).ToGodot(), pose.Frame, (float)delta);
            other.Ride(entity.Rides);
            // Whoever sits in a boat is drawn in it, wherever it is drawn.
            if (entity.Rides is { Driver: not 0 } sits)
            {
                if (sits.Driver == _session.LocalId && state.Burden == Burden.Boat)
                    (other.Position, pose) = (_self.Position + sits.SeatAt(state.Facing).ToGodot(), pose with { Facing = state.Facing });
                else if (_session.Entities.TryGetValue(sits.Driver, out var rowing) && rowing.Sample(view) is { Frame: 0 } there)
                    (other.Position, pose) = ((there.Position + sits.SeatAt(there.Facing)).ToGodot(), pose with { Facing = there.Facing });
            }
            other.Hold(entity.Shoulder == null && !_stalls.Offers(id, entity.Held) ? entity.Held : null, _session.Data, entity.Find);
            other.Carry(entity.Shoulder is { } load ? new ItemStack(load, 1, Find: entity.ShoulderFind) : default, _session.Data);
            other.Wear(entity.Head, entity.Dress, entity.Arm, _session.Data, entity.Shield, entity.Hat);
            other.Wing = GliderModel.Of(entity.Wings is { } wings ? _session.Data.Items[wings].Id : null);
            other.Under(entity.Under);
            other.Shine(state.Under(Spell.Keen) && other.Position.DistanceTo(_self.Position) <= (_session.GiftKind?.Reach ?? 0f));
            (other.Does, other.Sits) = Said(entity.Gesture);
            other.Plays = entity.Note;
            other.Tread(pose.Position.ToGodot(), pose.Facing, pose.Frame, (float)delta);
            Grips(other, id);
            other.Pose(_objects?.FacingOf(id, other.Position, under.FacingOut(pose.Facing)) ?? under.FacingOut(pose.Facing), MoveState.FromSeen(pose.Flags), swings: true);
            var (strike, phase, swing) = Strikes.Unpack(pose.Strike);
            other.Strikes(strike, phase, swing);
            other.ShowName(!Deed.Hides(entity.Under) && other.Position.DistanceSquaredTo(_camera.Position) < NameRange * NameRange);
            other.ShowMate(entity.Name != "" && _session.Clan?.Members.Any(m => m.Name == entity.Name) == true);
            other.ShowVoice(_voice.HowLoud(id), entity.Muted);
        }
        _gone.Clear();
        _gone.AddRange(_others.Keys.Where(id => !_session.Entities.ContainsKey(id)));
        foreach (uint id in _gone)
        {
            _others.Remove(id, out var view3D);
            view3D!.QueueFree();
        }

        if (_autopilot == null)
            _voice.Held = Controls.Held(Key.T) && GetWindow().HasFocus() && !Typing;
        _voice.Update(_clock + (blend - 1.0) * SimConfig.TickDelta, delta, _self.Position, id => _others.GetValueOrDefault(id)?.Position);
        _hud.Voice.Text = Controls.Say(_voice.Text);
        _hud.Voice.Modulate = _voice.Talking ? new Color(0.6f, 1f, 0.6f) : new Color(1f, 1f, 1f, 0.75f);

        _pitch = _autopilot?.Pitch ?? _pitch;
        _camera.Rotation = new Vector3(_pitch, _yaw, 0);
        // From higher up and further back while pulling a cart, or it would fill the view.
        _cameraLift = Mathf.MoveToward(_cameraLift, state.Burden switch { Burden.Cart => 1.4f, Burden.Horse => 1f, Burden.Team => 1.8f, Burden.Flyer => 1.1f, Burden.Helm => 1.3f, _ => Fights ? 0.45f : 0f }, (float)delta * 2.5f);
        _cameraDuel = Mathf.MoveToward(_cameraDuel, Fights ? 1f : 0f, (float)delta * 1.5f);
        _cameraLow = Mathf.Lerp(_cameraLow, state.Crouching ? 1f : 0f, 1f - Mathf.Exp(-7f * (float)delta));
        Vector3 head = _self.Position + new Vector3(0, ArrowFlight.EyeHeight - ArrowFlight.Crouched * _cameraLow, 0);
        if (_steers != (state.Burden == Burden.Helm))
        {
            _steers = !_steers;
            _helmAside = Vector2.Zero;
            // Its own walls, masts and sails must not push the view of whoever steers around.
            _cameraQuery.CollisionMask = GodotCollision.WorldLayer | (_steers ? 0u : GodotCollision.ShipLayer);
            if (_steers && _helmTold++ < 3)
                _hud.Say("Wheel: closer or further away. Hold the right mouse button: move the view to the side", 6f);
        }
        _aside = _aside.Lerp(_helmAside, 1f - Mathf.Exp(-12f * (float)delta));
        if (_cameraLift > 0f)
        {
            // Not through a low ceiling
            head += Vector3.Up * _cameraLift * FreeWay(head, Vector3.Up * _cameraLift);
        }
        // Whoever cooks wants to see into the pot, past their own back.
        _cameraCook = Mathf.MoveToward(_cameraCook, AtFire && _fire.Fire!.Pot != null && new Vector2(state.Velocity.X, state.Velocity.Z).Length() < 1f ? 1f : 0f, (float)delta * 2f);
        head += Vector3.Up * 0.25f * _cameraCook * FreeWay(head, Vector3.Up * 0.25f);
        // And so does whoever looks at goods, from close by.
        _cameraShop = Mathf.MoveToward(_cameraShop, _stalls.Near && !Aims ? 1f : 0f, (float)delta * 1.4f);
        if (_aside.LengthSquared() > 1e-4f)
        {
            Vector3 aside = _camera.Basis.X * _aside.X + Vector3.Up * _aside.Y;
            head += aside * FreeWay(head, aside);
        }
        Vector3 middle = head;
        // With a bow it looks along the way of the arrow.
        _cameraSide = Mathf.MoveToward(_cameraSide, Aims ? ArrowFlight.Side : _guns.Aims || state.SwingTicks > 0 && !state.Fists || state.Guard != Guard.None ? 0.8f : _cameraCook > 0f ? 0.95f : _stalls.Near ? 0.95f : 0f, (float)delta * 2.5f);
        float drawn = ArrowFlight.Strength(state.Windup, state.DrawTicks);
        // On a shield the view gets wider the faster they are.
        float rush = _session.Predicted.Surfing ? 14f * Mathf.Clamp((new Vector2(_session.Predicted.Velocity.X, _session.Predicted.Velocity.Z).Length() - 6f) / (Locomotion.SurfMost - 6f), 0f, 1f) : 0f;
        _camera.Fov = Mathf.MoveToward(_camera.Fov, drawn > 0f ? 50f : 65f + rush, (float)delta * (drawn > 0f || _camera.Fov < 65f ? 45f : 12f));
        if (_cameraSide > 0f)
        {
            // Further to the side in a fight, or their own back would hide the other.
            float side = _cameraSide + 0.35f * _cameraDuel * Mathf.Min(1f, _cameraSide);
            head += _camera.Basis.X * side * FreeWay(head, _camera.Basis.X * side);
        }
        _camera.Position = head + _camera.Basis.Z * RoomBehind(head, _camera.Basis.Z);
        // Turned in a little, so that the middle of the screen is where a blow goes at the usual distance.
        const float reach = 2f;
        _cameraTurn = Mathf.MoveToward(_cameraTurn, Aims || _guns.Aims ? 0f : 1f, (float)delta * 4f);
        _camera.Rotation = new Vector3(_pitch, _yaw + _cameraTurn * Mathf.Atan2((head - middle).Dot(_camera.Basis.X), _cameraDistance + reach), 0);
        if (_pack.Visible)
            (_target, _find, _stone) = (null, null, null);
        else
            FindTarget(_session.Here);
        _work?.Aim(state, _yaw, _autopilot?.Pitch ?? _pitch);
        _charges.Aim(_camera, _cameraDistance, state);
        _ropes.Aim(state, _yaw, _autopilot?.Pitch ?? _pitch);
        _ropes.Draw(now, id => id == _session.LocalId ? _self : _others.GetValueOrDefault(id), delta);
        _magic.Aim(state);
        _magic.Draw(now, view, delta);
        _snow.Aim(_clock, _autopilot?.Pitch ?? _pitch, _collision, _islands.Of(state.Frame)?.Shape);
        _snow.Draw(now, view);
        _deeds.Draw(now, delta);
        _luck.Draw(now, delta);
        _figures.Draw(now, delta);
        _legends.Draw(now, _camera.GlobalPosition, delta);
        (_camera.HOffset, _camera.VOffset) = _legends.Shakes <= 0f ? (0f, 0f)
            : (_legends.Shakes * 0.07f * MathF.Sin((float)_clock * 47f), _legends.Shakes * 0.07f * MathF.Sin((float)_clock * 61f + 1f));
        if (_autopilot?.Camera is { } sees)
        {
            _camera.LookAtFromPosition(sees.From, sees.At);
            _hud.Visible = !args.Has("film");
        }
        if (args.Get("crew", "") is { Length: > 0 } shots && _autopilot != null)
        {
            (_crew ??= new CameraCrew(shots, _session, _collision)).Place(_camera, _self, view, id => _others.GetValueOrDefault(id), delta);
            _hud.Visible = false;
        }
        _camera.Rotation += _blows.Shake((float)delta);
        _under.Draw(_camera, now);
        _downfall.Visible = !_under.Is;
        _hud.Darken(state.Under(Hex.Blind), (float)delta);
        _guns.Aim(_camera, _cameraDistance, state, _yaw, now);
        _ships.Aim(_guns.OnShip);
        _objects?.Aim(_guns.Aimed);
        _flyers.Aim(state, now);
        _stalls.Draw(now, (float)delta);
        _stalls.Yaw = _yaw;
        _stalls.Aim(state, _camera.Position, -_camera.Basis.Z);
        _haul.Aim(state, _yaw, view);
        _hud.ShowSteed(state, (float)_clock);
        _hud.Gift.Text = Controls.Say(MagicField.Line(state, _session.PowerRests));
        _hud.Gift.Visible = _hud.Gift.Text != "";
        _hud.Gift.Modulate = state.GiftFor > 0 ? new Color(0.6f, 1f, 0.9f) : state.GiftReady ? Colors.White : new Color(1f, 1f, 1f, 0.6f);
        _hud.ShowShip(_session.Frames.Ship(state.Frame) != null ? _session.StateOf(state.Frame) : null, state.Burden == Burden.Helm);
        _fire.Aim(state, _yaw, real);
        // Nobody plants the food that they are about to cook.
        _garden?.Aim(_pack.Visible || AtFire && _fire.Fire!.Pot != null ? null : AimPoint(), _clock);
        _hud.PromptLow = _build?.Active == true || AtFire && _fire.Fire!.Pot != null;
        _garden?.Draw(_clock);
        if (_autopilot is GardenPilot gardener)
            gardener.Drawn = _garden?.Drawn ?? 0;
        _fish.Aim(_camera, _cameraDistance);
        _fish.Draw(view, id => (id == _session.LocalId ? _self : _others.GetValueOrDefault(id))?.RodTip);
        _craft.Update(_clock, delta);
        _craft.AtFire = _fire.Burns(real);
        _build?.Aim(_camera, _cameraDistance, state, _yaw, now);
        _canDrink = _session.Vitals is { } needs && (needs.Water < Vitals.Enough || _session.Pack.Thirsty) && _session.Terrain != null && Drinking.WaterNear(_session.Terrain, state, _collision, _islands.Of(state.Frame)?.Shape) != null;
        ShowWeather(real, (float)delta);
        _hud.ShowVitals(_session.Vitals, _session.Weather, (float)_clock, BreathesPoison(real), _session.Trouble);
        _hud.Jobs.Text = _pack.Visible ? "" : Lines(_pirates.Reminder(_session.ServerTick(_clock), at => _trade.Where(at, _yaw)), _happenings.Reminder(at => _trade.Where(at, _yaw)), _trade.Reminder(_yaw), _clock < _spots.Until ? ShipField.Tell(_spots.All, at => _trade.Where(at, _yaw)) : "");
        _hud.Prompt.Text = _gestures.Open ? "" : Prompt() is { Length: > 0 } prompt ? Controls.Say(prompt) : _emptied && !_pack.Visible ? "This chest is empty" : "";
        if (_tried.Id != 0 && _clock > _tried.Until)
        {
            if (_session.Objects.ContainsKey(_tried.Id))
                _hud.Say("You can't carry any of what is in it.", 2f);
            _tried = default;
        }
        _hud.Advice.Text = _autopilot is null or CraftPilot ? Controls.Say(FirstSteps.Next(_session, real, _collision)) : "";
        _hud.Show(state, _self.Position.Y, (float)delta, _yaw);
        _keys ??= AddKeys();
        _hud.Status.Text = _keys.Visible ? "" : _session.ShortcutsAllowed ? $"{Controls.Say("/ shows the keys")}   {Engine.GetFramesPerSecond()} fps   {_session.RoundTripMs} ms   {_session.Entities.Values.Count(e => e.Slumber == Slumber.Awake)} nearby{(_session.God ? "   God mode" : "")}" : Controls.Say("/ shows the keys");

        Rock(now, real, view, state.Frame, (float)delta);
        if (_autopilot is ShowPilot show && args.Has("film") && !args.Has("crew"))
        {
            if (_directed == null)
                AddChild(_directed = new Camera3D { Far = 6000 });
            if (show.Direct(now, (float)delta, FreeWay, id => id == _session.LocalId ? _self.Position : _others.TryGetValue(id, out var o) ? o.Position : null) is { } filmed)
            {
                _hud.Visible = false;
                _directed.Fov = filmed.Fov;
                _directed.LookAtFromPosition(filmed.From, filmed.At);
                _directed.Rotation += _blows.Shake(0f);
                if (!_directed.Current)
                    _directed.Current = true;
            }
        }
        if (_autopilot != null && args.Get("film", "") is { Length: > 0 } reel && DisplayServer.GetName() != "headless")
            (_film ??= new FilmRoll(reel, args.Get("film-rate", FilmRoll.PerSecond), args.Get("film-width", 1280), args.Get("film-from", 0f), args.Get("film-to", 9999f))).Take(GetViewport(), delta);
        if (_autopilot?.Picture is { } photo && args.Get("pictures", "") is { Length: > 0 } album && DisplayServer.GetName() != "headless")
            GetViewport().GetTexture().GetImage().SavePng($"{album}/{photo}.png");
        if (_autopilot?.WantsPack is { } open && open != _pack.Visible)
            _pack.Toggle();
        // Through the whole window, just as a player would.
        void Press(Vector2 at)
        {
            foreach (bool down in new[] { true, false })
                GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
        }
        if (_autopilot is CraftPilot { Click: { } wanted } && wanted != _clicked)
        {
            Press(_craft.PlaceOf(wanted) ?? Vector2.Zero);
            Press(_craft.MakeButton);
        }
        if (_autopilot is CraftPilot { Mends: { } worn } && worn != _mended)
            _craft.Mend(worn);
        if (_autopilot is HuntPilot { RightClick: { } } or RelicPilot { RightClick: { } })
        {
            int thing = (_autopilot as HuntPilot)?.RightClick ?? ((RelicPilot)_autopilot).RightClick!.Value;
            if (DisplayServer.GetName() == "headless")
                _pack.Use(thing, really: true);
            else
                foreach (bool down in new[] { true, false })
                    GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = down, Position = _pack.CenterOf(thing), GlobalPosition = _pack.CenterOf(thing) });
        }
        if (_autopilot is LootPilot { Drags: { } drag })
        {
            if (DisplayServer.GetName() == "headless")
                _pack.Drag(drag.From, drag.To, 1, drag.Right);
            else
                foreach (bool down in new[] { true, false })
                    GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = drag.Right ? MouseButton.Right : MouseButton.Left, Pressed = down, Position = _pack.CenterOf(down ? drag.From : drag.To), GlobalPosition = _pack.CenterOf(down ? drag.From : drag.To) });
        }
        if (_autopilot is BuildPilot { Click: true } or ShipwrightPilot { Click: true })
            _build?.Build();
        _clicked = (_autopilot as CraftPilot)?.Click;
        _mended = (_autopilot as CraftPilot)?.Mends;
        if (_autopilot != null && (_autopilot.Observe(real, local, state.Frame) || _film is { Done: true }))
        {
            if (args.Get("snapshot", "") is { Length: > 0 } picture)
                GetViewport().GetTexture().GetImage().SavePng(picture);
            ReportFrameTimes();
            int result = _autopilot.Report();
            if (_fell)
                GD.Print("PROBLEM: was hurt by a fall without falling");
            GetTree().Quit(_fell ? 1 : result);
        }
    }
}
