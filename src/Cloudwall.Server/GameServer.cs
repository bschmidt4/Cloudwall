using System.Diagnostics;
using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

public sealed class ServerOptions
{
    /// <summary>How many start points there are. New players are given one at random and keep it.</summary>
    public int StartPoints { get; init; } = 1;
    /// <summary>How many can play at once. Others wait in line. 0 for any number.</summary>
    public int MostPlayers { get; init; }
    /// <summary>How many may wait when the world is full. Those who were only gone for a moment may always.</summary>
    public int MostWaiting { get; init; } = 80;
    /// <summary>Where a player appears, in world space, given their id and start point.</summary>
    public Func<uint, int, Vector3> SpawnPoint { get; init; } = (_, _) => Vector3.Zero;
    public ushort SpawnFrame { get; init; }
    /// <summary>Anyone who falls below this height is lost to the void and respawns.</summary>
    public float VoidHeight { get; init; } = -150f;
    public TerrainMap? Terrain { get; init; }
    /// <summary>The old roads of that land, which traders wander along. Null for a land without any.</summary>
    public RoadMap? Roads { get; init; }
    /// <summary>For testing: who comes along the roads. Anyone if left out. See <see cref="Caravan"/>.</summary>
    public Func<Biome, uint>? Caravans { get; init; }
    public IWorldStore? Store { get; init; }
    /// <summary>Items and rules.</summary>
    public GameData Data { get; init; } = GameData.Empty;
    /// <summary>Leave null for worlds without loose objects.</summary>
    public IObjectPhysics? ObjectPhysics { get; init; }
    /// <summary>What everyone has to know to come in, or null.</summary>
    public string? Password { get; init; }
    /// <summary>Whether names belong to the computer that used them first, so that nobody can play as someone else.</summary>
    public bool NamesNeedKeys { get; init; }
    /// <summary>The names of those who keep order.</summary>
    public IReadOnlyList<string> Admins { get; init; } = [];
    /// <summary>Lets players jump anywhere. For testing only.</summary>
    public bool AllowShortcuts { get; init; }
    /// <summary>Lets players build and dig right at the start points. For testing only.</summary>
    public bool BuildAnywhere { get; init; }
    /// <summary>Whether there is a meadow with a chest for every sort of loot. See <see cref="Shared.World.TestMeadow"/>.</summary>
    public bool TestMeadow { get; init; }
    /// <summary>Whether a new world gets natural caves.</summary>
    public bool Caves { get; init; }
    /// <summary>Leaves out all animals that attack people. For testing only.</summary>
    public bool Tame { get; init; }
    /// <summary>For checks: whether sky pirates come after a few seconds, and near. Null for as the rules say.</summary>
    public bool? Pirates { get; init; }
    /// <summary>Whether cloud islands drift past.</summary>
    public bool Islands { get; init; } = true;
    /// <summary>For checks: what decides which foods go well together in a new world. Null for something nobody knows.</summary>
    public ulong? KitchenSecret { get; init; }
    /// <summary>For checks that need the same islands every time.</summary>
    public int? IslandSeed { get; init; }
    /// <summary>For checks: the puzzles that new islands get, by turns.</summary>
    public IReadOnlyList<PuzzleKind>? Puzzles { get; init; }
    /// <summary>For checks: what new islands are about, by turns.</summary>
    public IReadOnlyList<Shared.World.Towns.IslandTheme>? Themes { get; init; }
    /// <summary>For checks: one in this many chests bites, also in a tame world. Null for the usual.</summary>
    public int? Mimics { get; init; }
    /// <summary>What time of day it is when the server starts, from 0 to 1. Null to follow the real clock.</summary>
    public float? TimeOfDay { get; init; }
    /// <summary>The weather everywhere, for good. Null to let it change.</summary>
    public SkyKind? Sky { get; init; }
    /// <summary>Called before anything is put into the world, because it may stand on a floor.</summary>
    public Action<BuildingMap>? BuildingsLoaded { get; init; }
    /// <summary>The time in seconds since 1970. Null for the real clock.</summary>
    public Func<long>? Clock { get; init; }
}

/// <summary>The authoritative world. Call <see cref="Tick"/> 30 times per second.</summary>
public sealed partial class GameServer
{
    private const int InterestEveryTicks = 6;
    /// <summary>There can be thousands of objects and few of them move, so look less often.</summary>
    private const int ObjectInterestEveryTicks = 15;
    /// <summary>Missing ticks a player may owe before the server moves on without them.</summary>
    private const float MaxDebt = 10f;
    private const int IdleTimeoutTicks = 60 * SimConfig.TickRate;
    /// <summary>New players are only remembered after playing this long, so passing visitors don't fill the save.</summary>
    private const int RememberAfterTicks = 10 * SimConfig.TickRate;
    /// <summary>Until cellars cost something to build.</summary>
    private const uint CellarCooldownTicks = 10 * SimConfig.TickRate;
    /// <summary>A slow computer connects first and only then loads the world, so be patient.</summary>
    private const int HelloTimeoutTicks = 15 * SimConfig.TickRate;
    private const int MaxStrikes = 10, StrikesToTell = 3;
    private const int SaveEveryTicks = 2 * SimConfig.TickRate;
    /// <summary>Changed ground is sent this many tiles out from the player.</summary>
    private const int GroundRange = 3;
    private const float StandingSlack = TerrainMap.StandingSlack;
    private const float GreetReach = 5f;
    private const uint GreetTicks = 20 * SimConfig.TickRate;
    /// <summary>More than this many logs and dropped things, and nothing more can be dropped.</summary>
    private const int MaxLooseObjects = 5000;
    private const float AttackReach = 2.2f;
    private const float AttackHalfAngleCos = 0.5f;
    /// <summary>Within about 20 degrees, a blow is meant for someone and not for the tree beside them.</summary>
    private const float AimedCos = 0.94f;

    private readonly ITransport _net;
    private readonly ICollisionWorld _collision;
    private readonly ServerOptions _options;
    private readonly ServerTerrain? _terrain;
    private readonly PlayerBook _book;
    private readonly Action<Delivery> _sendToViewer;
    private int _viewerPeer;

    private readonly Dictionary<int, uint> _waiting = [];
    private readonly Dictionary<int, int> _strikes = [];
    private readonly Dictionary<int, ServerPlayer> _byPeer = [];
    private readonly Dictionary<uint, ServerPlayer> _players = [];
    private readonly InterestGrid _grid = new();

    private readonly PacketWriter _writer = new(4096);
    private readonly List<uint> _nearby = [];
    private readonly HashSet<uint> _nearbySet = [];
    private readonly List<uint> _left = [];
    private readonly List<ServerPlayer> _entered = [];
    private readonly List<ServerPlayer> _standing = [];
    private readonly List<(float Priority, uint Id)> _order = [];
    private uint _nextId = 1;

    public uint CurrentTick { get; internal set; } = 1;
    public FrameTable Frames { get; } = new();
    public ServerMetrics Metrics { get; } = new();
    public int PlayerCount => _byPeer.Count;
    public WorldObjects? Objects { get; }

    /// <summary>Raised when an attack lands: attacker, target.</summary>
    public event Action<uint, uint>? HitLanded;

    public GameServer(ITransport net, ICollisionWorld collision, ServerOptions options)
    {
        _net = net;
        _collision = collision;
        _options = options;
        Clock = options.Clock ?? Clock;
        StartDay();
        StartWeather();
        var saved = options.Store?.Load();
        // Better to refuse to open the world than to stop when that player joins.
        foreach (var player in saved?.Players ?? [])
            foreach (var stack in player.Pack)
                stack.ToStack(options.Data);
        _book = new PlayerBook(saved);
        WatchAgain(saved?.Watched);
        LoadAdmins(saved);
        if (options.Terrain != null)
        {
            options.Terrain.Flora.Wild = options.Data.Wild;
            _terrain = new ServerTerrain(options.Terrain, saved);
            if (options.Data.Tunnels is { } tunnels)
                _terrain.Refill(Clock(), tunnels);
        }
        if (_terrain != null)
        {
            Builds = LoadBuildings(saved);
            var builds = Builds;
            builds.Protect(_terrain.Map);
            ProtectShips(_terrain.Map);
            options.BuildingsLoaded?.Invoke(builds);
        }
        else if (saved != null && PiecesOfShips(saved) is var ofShips && saved.Pieces.Exists(p => !ofShips.Contains(p.Building)))
            throw new InvalidDataException("This saved world has buildings, which this kind of map can't hold.");
        StartIslands(saved);
        LoadShips(saved);
        if (options.ObjectPhysics != null)
        {
            Objects = new WorldObjects(options.ObjectPhysics, options.VoidHeight, options.Data, saved, () => Clock(), Frames, CurrentTick) { Ground = _collision };
            Frames.Hearths = (at, _) => RisesFrom(at);
            Objects.LeftFrom += (at, reach) => Unsettle(at, reach + 0.5f);
            Objects.Became += OnBecame;
            Objects.Became += FollowThrown;
            Objects.Became += (old, next) => GiveCuts(next, TakeCuts(old));
        }
        else if (saved is { Objects.Count: > 0 })
            throw new InvalidDataException("This saved world has things lying around, which this kind of map can't hold.");
        LoadReports(saved);
        StartKitchen(saved?.Kitchen ?? 0);
        LoadCrops(saved);
        LoadForest(saved);
        StartCreatures();
        DropFallenOnLoad();
        ClearPlantsOnLoad();
        PlaceCaves(saved);
        SetUpMeadow();
        Settle();
        StartFlyers();
        LoadSleepers();
        _sendToViewer = delivery => Send(_viewerPeer, delivery);
        net.PeerConnected += peer => _waiting[peer] = CurrentTick;
        net.PeerDisconnected += OnDisconnected;
        net.PacketReceived += OnPacket;
    }

    /// <summary>How many of their inputs wait to be played. Each delays all they do by a tick.</summary>
    internal int WaitingOf(uint id) => _players.TryGetValue(id, out var p) ? p.Inputs.Count : 0;

    public MoveState? StateOf(uint id) => _players.TryGetValue(id, out var p) ? p.State : null;

    public void Tick()
    {
        long start = Stopwatch.GetTimestamp();
        // Before the next tick begins, as everything still stands where it was in the last one.
        _net.Poll();
        CurrentTick++;
        TendMeadow();
        SendVoices();
        KickSilentPeers();
        MoveUp();
        UpdateIslands();
        UpdatePuzzles();
        foreach (var p in _players.Values)
            if ((p.Id + CurrentTick) % ShowIslandsEvery == 0)
            {
                ShowIslands(p);
                ShowShips(p);
            }
        _collision.PlaceFrames(Frames, CurrentTick);
        RaiseGround();
        Objects?.Update(CurrentTick);
        _rolling = [.. Objects?.RollingWood() ?? []];
        CatchThrown();

        foreach (var p in _players.Values)
            Simulate(p);
        SeatPassengers();
        UpdateShips();
        UpdateFlyers();
        UpdateSleepers();
        CrushPeople();
        RollBalls();
        ListenToPlates();
        BurnCharges();
        BurstRockets();
        ThrowBack();
        FadeWards();
        UpdateActs();
        UpdateLuck();
        UpdateChests();
        UpdateMimics();
        Echo();
        foreach (var p in _players.Values)
        {
            KeepSomewhere(p);
            p.Record(CurrentTick);
        }
        SpreadFires();
        FlyArrows();
        UpdateCreatures();
        UpdateBands();
        UpdateShops();
        UpdatePirates();
        UpdateForts();

        foreach (var p in _players.Values)
        {
            _viewerPeer = p.Peer;
            if (p.PackToSend)
                SendPack(p);
            if (p.KnownToSend)
                SendKnown(p);
            if (p.PeopleToSend)
                SendPeople(p);
            if (p.ClanToSend)
                SendClan(p);
            if (p.BedToSend)
                SendBed(p);
            UpdateChest(p);
            UpdateTrade(p);
            Soothe(p);
            Objects?.SendChanges(p.Objects, p.World, _writer, _sendToViewer);
            // Spread this work out so it doesn't all land on the same tick.
            if ((CurrentTick + p.Id) % InterestEveryTicks == 0)
            {
                UpdateInterest(p);
                if (_terrain != null)
                {
                    UpdateGround(p);
                    UpdateProps(p);
                }
            }
            if ((CurrentTick + p.Id) % ObjectInterestEveryTicks == 0)
            {
                Objects?.UpdateInterest(p.Objects, p.World, _writer, _sendToViewer);
                UpdateBuildings(p);
                ShowFires(p);
            }
            if ((CurrentTick + p.Id) % SimConfig.SnapshotEveryTicks == 0)
            {
                ShowHeld(p);
                SendSnapshot(p);
                Objects?.SendMovers(p.Objects, p.World, _writer, _sendToViewer);
            }
        }
        UpdateWatchers();
        Objects?.ChangesSent();
        LandStrikes();
        if (CurrentTick % RegrowEveryTicks == 0)
        {
            Regrow();
            RefillVeins();
            Wither();
            GrowTrees();
        }
        if (CurrentTick % SimConfig.TickRate == 0)
        {
            ChangeWeather();
            WearDown();
            WatchPace();
            LeaveCellars();
            RoastFood();
            foreach (var p in _byPeer.Values)
                UpdateScars(p);
        }
        if (CurrentTick % SpreadEveryTicks == 0)
            SpreadTrees();
        if (CurrentTick % SaveEveryTicks == 0)
            Save();
        if (CurrentTick % WorkedTicks == 0)
            ForgetOldWork();
        Metrics.AddTick(Stopwatch.GetElapsedTime(start).TotalMilliseconds, _players.Count, SimConfig.TickDelta);
    }

    /// <summary>Adds or changes a moving island and tells everyone.</summary>
    public void SetFrame(MovingFrame frame)
    {
        Frames.Set(frame);
        WriteFrames();
        foreach (int peer in _byPeer.Keys)
            Send(peer, Delivery.Reliable);
    }

    private void WriteFrames()
    {
        _writer.Begin(MessageType.Frames).UInt16((ushort)Frames.All.Count);
        foreach (var f in Frames.All)
            f.Write(_writer);
    }

    private void Send(int peer, Delivery delivery)
    {
        if (peer == NoPeer)
            return;
        _net.Send(peer, _writer.Span, delivery);
        Metrics.AddBytes(_writer.Length);
    }

    // --- Connections ---------------------------------------------------------------------------

    private void KickSilentPeers()
    {
        foreach (var p in _players.Values)
            if (p.TicksWithoutInput == IdleTimeoutTicks)
                _net.Disconnect(p.Peer, "Your game stopped responding.");
        if (_waiting.Count == 0)
            return;
        foreach (var (peer, since) in _waiting)
            if (CurrentTick - since > HelloTimeoutTicks)
                _net.Disconnect(peer, "No greeting received.");
    }

    private void OnDisconnected(int peer, string reason)
    {
        _waiting.Remove(peer);
        _strikes.Remove(peer);
        _greetings.Remove(peer);
        LeaveQueue(peer);
        if (!_byPeer.Remove(peer, out var player))
            return;
        Metrics.Disconnects++;
        FinishProblem(player, left: true);
        StopWatching(player);
        TakeOut(player);
        _leftAt[player.Key] = CurrentTick;
        if (player.SentAway)
            _backSoon.Remove(player.Key);
        else
            _backSoon[player.Key] = CurrentTick;
        FallAsleep(player);
        TellClan(_book.ClanOf(player.Key));
        // A fire or an arrow of theirs may still be about, and what becomes of that is nothing to whoever gets this connection next.
        player.Peer = NoPeer;
    }

    private void OnPacket(int peer, ReadOnlySpan<byte> data)
    {
        var r = new PacketReader(data);
        var type = (MessageType)r.Byte();
        bool known = _byPeer.TryGetValue(peer, out var player);
        // Whoever watches has no hands.
        if (known && player!.Watches != null && type is not MessageType.Admin)
            return;
        // Whoever lies on the ground or stands in ice can only watch and tidy up.
        if (known && (player!.State.Down > 0 || player.State.Under(Hex.Frozen)) && type is not (MessageType.Input or MessageType.Hold or MessageType.MoveItem or MessageType.Dye or MessageType.Greet or MessageType.Allow
            or MessageType.Voice or MessageType.Mute or MessageType.StopMaking or MessageType.CloseChest or MessageType.Inspect or MessageType.Teleport or MessageType.DropLog or MessageType.GiveItem
            or MessageType.ChangeSky or MessageType.SkipTime or MessageType.Admin or MessageType.Tell))
            return;
        // Whoever rides has no hand free for anything on the ground.
        if (known && (player!.State.Burden.Mounted() || player.State.Burden == Burden.Helm) && type is MessageType.Gather or MessageType.PickUp or MessageType.Rob or MessageType.MoveInChest or MessageType.Touch or MessageType.Harvest
            or MessageType.Plant or MessageType.LoadCart or MessageType.UnloadCart or MessageType.Lift or MessageType.UseCannon or MessageType.UseShipCannon or MessageType.TakeBench)
            return;
        bool ok = type switch
        {
            MessageType.Hello when !known => OnHello(peer, ref r),
            MessageType.Prove when !known => OnProve(peer, ref r),
            MessageType.Input when known => OnInput(player!, ref r),
            MessageType.Dig when known => OnDig(player!, ref r),
            MessageType.Place when known => OnPlace(player!, ref r),
            MessageType.StandUp when known => OnStandUp(player!, ref r),
            MessageType.TakeDown when known => OnTakeDown(player!, ref r),
            MessageType.Mend when known => OnMend(player!, ref r),
            MessageType.Inspect when known => OnInspect(player!, ref r),
            MessageType.TakeBench when known => OnTakeBench(player!, ref r),
            MessageType.UsePiece when known => OnUsePiece(player!, ref r),
            MessageType.MoveInChest when known => OnMoveInChest(player!, ref r),
            MessageType.CloseChest when known => OnCloseChest(player!, ref r),
            MessageType.Allow when known => OnAllow(player!, ref r),
            MessageType.Clan when known => OnClan(player!, ref r),
            MessageType.PlaceCellar when known && _options.AllowShortcuts => OnPlaceCellar(player!, ref r),
            MessageType.Rob when known => OnRob(player!, ref r),
            MessageType.Touch when known => OnTouch(player!, ref r),
            MessageType.Greet when known => OnGreet(player!, ref r),
            MessageType.Teleport when known && _options.AllowShortcuts => OnTeleport(player!, ref r),
            MessageType.Soar when known && _options.AllowShortcuts => OnSoar(player!, ref r),
            MessageType.DropLog when known && _options.AllowShortcuts => OnDropLog(player!, ref r),
            MessageType.MoveItem when known => OnMoveItem(player!, ref r),
            MessageType.Dye when known => OnDye(player!, ref r),
            MessageType.DropItem when known => OnDropItem(player!, ref r),
            MessageType.PickUp when known => OnPickUp(player!, ref r),
            MessageType.GiveItem when known && _options.AllowShortcuts => OnGiveItem(player!, ref r),
            MessageType.LearnGift when known && _options.AllowShortcuts => OnLearnGift(player!, ref r),
            MessageType.Hold when known => OnHold(player!, ref r),
            MessageType.Gather when known => OnGather(player!, ref r),
            MessageType.Lift when known => OnLift(player!, ref r),
            MessageType.PutDown when known => OnPutDown(player!, ref r),
            MessageType.TieShip when known => OnTie(player!, ref r),
            MessageType.Pull when known => OnPull(player!, ref r),
            MessageType.LoadCart when known => OnLoadCart(player!, ref r),
            MessageType.UnloadCart when known => OnUnloadCart(player!, ref r),
            MessageType.Craft when known => OnCraft(player!, ref r),
            MessageType.Repair when known => OnRepair(player!, ref r),
            MessageType.StopMaking when known => OnStopMaking(player!, ref r),
            MessageType.Summon when known && _options.AllowShortcuts => OnSummon(player!, ref r),
            MessageType.Mount when known => OnMount(player!, ref r),
            MessageType.Board when known => OnBoard(player!, ref r),
            MessageType.Grab when known => OnGrab(player!, ref r),
            MessageType.Feed when known => OnFeed(player!, ref r),
            MessageType.Talk when known => OnTalk(player!, ref r),
            MessageType.AtShop when known => OnShop(player!, ref r),
            MessageType.MakeCart when known && _options.AllowShortcuts => OnMakeCart(player!, ref r),
            MessageType.Drink when known => OnDrink(player!, ref r),
            MessageType.Eat when known => OnEat(player!, ref r),
            MessageType.WakeFigure when known => OnWakeFigure(player!, ref r),
            MessageType.TryLuck when known => OnTryLuck(player!, ref r),
            MessageType.Absorb when known => OnAbsorb(player!, ref r),
            MessageType.Voice when known => OnVoice(player!, ref r),
            MessageType.Mute when known => OnMute(player!, ref r),
            MessageType.Cook when known => OnCook(player!, ref r),
            MessageType.AddFuel when known => OnAddFuel(player!, ref r),
            MessageType.Cast when known => OnCast(player!, ref r),
            MessageType.Reel when known => OnReel(player!, ref r),
            MessageType.Gesture when known => OnGesture(player!, ref r),
            MessageType.PlayNote when known => OnPlayNote(player!, ref r),
            MessageType.Plant when known => OnPlant(player!, ref r),
            MessageType.SetCharge when known => OnSetCharge(player!, ref r),
            MessageType.LightRocket when known => OnLightRocket(player!, ref r),
            MessageType.FormSnow when known => OnFormSnow(player!, ref r),
            MessageType.LoadGun when known => OnLoadGun(player!, ref r),
            MessageType.UseCannon when known => OnUseCannon(player!, ref r),
            MessageType.UseShipCannon when known => OnUseShipCannon(player!, ref r),
            MessageType.Harvest when known => OnHarvest(player!, ref r),
            MessageType.ChangeSky when known && _options.AllowShortcuts => OnChangeSky(player!, ref r),
            MessageType.SkipTime when known && _options.AllowShortcuts => OnSkipTime(player!, ref r),
            MessageType.Admin when known => OnAdmin(player!, ref r),
            MessageType.Tell when known => OnTell(player!, ref r),
            // Inputs can overtake the greeting being processed. Harmless.
            MessageType.Input => true,
            _ => false,
        };
        if (ok)
            return;
        int strikes = _strikes[peer] = _strikes.GetValueOrDefault(peer) + 1;
        if (known && strikes == StrikesToTell)
            Suspect(player!, "messages", "Sent things that the game itself never sends. Theirs may have been changed.");
        if (strikes >= MaxStrikes)
            _net.Disconnect(peer, "Too many invalid messages.");
    }

    /// <param name="look">What they want to look like. That only counts the first time, because nobody can become someone else here.</param>
    /// <param name="identity">The key that the name belongs to from now on, or "".</param>
    private void Admit(int peer, string name, Guise? guise, string identity)
    {
        _waiting.Remove(peer);
        // Joining again replaces the old connection.
        string key = PlayerRecord.KeyOf(name);
        if (_byPeer.Values.FirstOrDefault(other => other.Key == key) is { } old)
        {
            int oldPeer = old.Peer;
            OnDisconnected(oldPeer, "");
            _net.Disconnect(oldPeer, "You joined from somewhere else.");
        }

        // Whoever is back before their body has landed flies on.
        bool flies = false;
        if (SleeperOf(key) is { } body)
        {
            flies = _unsettled.GetValueOrDefault(body.Id).Left?.Gliding == true;
            ForgetSleeper(body);
        }
        var record = _book.Find(key);
        var p = new ServerPlayer(peer, _nextId++, record?.Name ?? name, key)
        {
            Start = record != null && record.Start < _options.StartPoints ? record.Start : Random.Shared.Next(_options.StartPoints),
            JoinedTick = CurrentTick, BedReady = record?.BedReady ?? 0, Powers = record?.Powers ?? default, ClanReady = record?.ClanReady ?? 0, Guise = record?.Guise ?? guise ?? Guise.Plain(record?.Figure ?? Figure.Man), Identity = identity,
            // Whoever wakes up robbed can still say so.
            HurtBy = record?.Sleep.By is { Length: > 0 } by ? (by, CurrentTick) : null,
        };
        if (record == null || record.Sleep.Fate == SleepFate.Killed || !TryReturn(p, record.State, record.Ground))
            Spawn(p);
        else if (flies)
        {
            p.State.Set(MoveFlags.Gliding, true);
            p.State.Set(MoveFlags.Exhausted, record.State.Has(MoveFlags.Exhausted));
        }
        LoadPack(p, record);
        LoadJobs(p, record);
        if (p.State.Gliding)
        {
            p.State.Glider = GliderOf(p);
            p.Flew = true;
        }
        p.Vitals = VitalsFor(p, record);
        // Leaving for a moment must not be a way to heal in the middle of a fight.
        p.Vitals.HurtFor = p.Vitals.Health < p.Vitals.Most ? _options.Data.Combat?.HealDelay ?? 0f : 0f;
        _byPeer[peer] = p;
        _players[p.Id] = p;
        _grid.Set(p.Id, p.World);
        TellClan(_book.ClanOf(key));

        _writer.Begin(MessageType.GameData).String(_options.Data.ItemsText);
        _writer.String(_options.Data.RulesText);
        _writer.String(_options.Data.RecipesText);
        _writer.String(_options.Data.PiecesText);
        Send(peer, Delivery.Reliable);
        _writer.Begin(MessageType.Welcome).UInt32(p.Id);
        _writer.UInt32(CurrentTick);
        p.State.Write(_writer);
        ulong land = _terrain?.Map.Land.Id ?? 0;
        _writer.UInt32((uint)land);
        _writer.UInt32((uint)(land >> 32));
        _writer.Bool(_options.AllowShortcuts);
        _writer.Bool(IsAdmin(p));
        p.Guise.Write(_writer);
        Send(peer, Delivery.Reliable);
        SendPowers(p);
        SendPack(p);
        if (WriteDayTime())
            Send(peer, Delivery.Reliable);
        if (WriteSkies())
            Send(peer, Delivery.Reliable);
        SendVitals(p);
        SendSlept(p, record?.Sleep ?? default);
        WriteFrames();
        Send(peer, Delivery.Reliable);
        WriteWild();
        Send(peer, Delivery.Reliable);
        ShowIslands(p);
        ShowShips(p);
        if (_terrain != null)
        {
            UpdateGround(p);
            UpdateProps(p);
            // Before the first move, or whoever logged out in a tower would fall.
            UpdateBuildings(p);
        }
    }

    private void Spawn(ServerPlayer p)
    {
        p.Woke = Waking.Start;
        if (BesideBed(p) is { } bed)
        {
            p.State = new MoveState { Position = p.World = bed };
            Rest(p);
            return;
        }
        p.State = new MoveState { Frame = _options.SpawnFrame };
        p.World = _options.SpawnPoint(p.Id, p.Start);
        p.State.Position = Frames.At(p.State.Frame, CurrentTick).ToLocal(p.World);
        Rest(p);
    }

    private static bool IsSomewhere(in MoveState state) => float.IsFinite(state.Position.LengthSquared()) && float.IsFinite(state.Velocity.LengthSquared());

    /// <summary>Nobody may be at a place that is no number: it could not be saved, and whoever they touch would be nowhere too. They go back to where they last were.</summary>
    private void KeepSomewhere(ServerPlayer p)
    {
        if (IsSomewhere(p.State) && float.IsFinite(p.World.LengthSquared()))
        {
            p.Last = (p.State.Frame, p.State.Position);
            return;
        }
        Console.Error.WriteLine($"{p.Name} was nowhere, at {p.State.Position} in {p.State.Frame} with {p.State.Velocity} and {p.State.Flags}, and is back at {p.Last}");
        p.Soars = null;
        if (p.Last is not var (frame, at) || !Frames.Has(frame))
        {
            LetGo(p);
            Spawn(p);
        }
        else
        {
            // What they carry is put down there too, and not nowhere.
            (p.State.Frame, p.State.Position, p.State.Velocity) = (frame, at, default);
            p.World = PlaceOf(p);
            LetGo(p);
            p.State = new MoveState { Frame = frame, Position = at, Stamina = p.State.MostStamina };
            p.World = PlaceOf(p);
        }
    }

    /// <summary>Puts a player back where they logged out, if that place still exists.</summary>
    private bool TryReturn(ServerPlayer p, MoveState state, float groundThen)
    {
        if (!Frames.Has(state.Frame) || !IsSomewhere(state))
            return false;
        if (state.Frame == 0 && _terrain != null)
        {
            // Someone may have raised the ground or built a cellar there. Leave anyone alone who was already
            // below ground, such as in a cellar or climbing under the cliff edge.
            float ground = _terrain.Map.StandingHeightAt(state.Position.X, state.Position.Z);
            if (state.Position.Y > groundThen - StandingSlack && ground > state.Position.Y)
                state.Position.Y = ground;
        }
        // Someone allowed there may have built around them.
        if (state.Frame == 0 && Builds != null)
            for (int i = 0; i < 20 && Builds.PiecesNear(state.Position, 3f).Any(n => BuildingMap.Touches(n.Building.BoxesOf(n.Piece), state.Position)); i++)
                state.Position.Y += 0.25f;
        if (state.Frame == 0 && Objects?.Blocks(state.Position) == true)
            state.Position = Aside(state.Position);
        state.LetGo();
        Strengthen(p, ref state);
        state.Calm();
        p.State = state;
        p.World = PlaceOf(p);
        return true;
    }

    /// <summary>The nearest free place on the same floor or on the ground, beside a tent or something else that was put where someone was.</summary>
    private Vector3 Aside(Vector3 from)
    {
        if (_terrain == null)
            return from;
        bool InPiece(Vector3 at) => Builds?.PiecesNear(at, 3f).Any(n => BuildingMap.Touches(n.Building.BoxesOf(n.Piece), at)) == true;
        Vector3 chest = new(0f, 1f, 0f);
        for (float far = 0.75f; far < 7f; far += 0.75f)
            for (int i = 0; i < 12; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 12f);
                var at = new Vector3(from.X + sin * far, from.Y, from.Z + cos * far);
                if (!InPiece(at - new Vector3(0f, 0.3f, 0f)))
                    at.Y = _terrain.Map.StandingHeightAt(at.X, at.Z);
                if (MathF.Abs(at.Y - from.Y) < 2.5f && !Objects!.Blocks(at) && !InPiece(at) && !_collision.WallBetween(from + chest, at + chest))
                    return at;
            }
        return from;
    }

    /// <param name="by">Who killed them, if anyone did.</param>
    private void Die(ServerPlayer p, DeathCause cause, ServerPlayer? by = null)
    {
        if (by != null && by != p)
            Happened(by, p, "killed");
        if (p.Asleep)
        {
            DieAsleep(p, cause, by);
            return;
        }
        StopMaking(p);
        EndLine(p);
        EndGesture(p, tell: true);
        LetGo(p);
        _echoes.RemoveAll(e => e.By == p.Id);
        EndActs(p);
        if (!p.God)
            LosePack(p, cause, HowOf(cause, p, by));
        Spawn(p);
        ShowShips(p);
        if (_terrain != null)
        {
            // They may wake up far away, and would fall through a floor they don't know of yet.
            UpdateGround(p);
            UpdateProps(p);
            UpdateBuildings(p);
        }
        p.Vitals = Vitals.Fresh(MostHealth(p));
        SendVitals(p);
        _writer.Begin(MessageType.Died).Byte((byte)cause);
        _writer.String(NameFor(p, by?.Key));
        _writer.Byte((byte)p.Woke);
        Send(p.Peer, Delivery.Reliable);
    }

    private bool OnTeleport(ServerPlayer p, ref PacketReader r)
    {
        float x = r.Single(), z = r.Single();
        if (!r.Complete)
            return false;
        if (!PutAt(p, x, z) || p.Soars == null)
            return true;
        p.Soars = null;
        (p.Debt, p.SteppedAt) = (0f, 0);
        _writer.Begin(MessageType.Soaring).Bool(false);
        Send(p.Peer, Delivery.Reliable);
        return true;
    }

    private bool OnSoar(ServerPlayer p, ref PacketReader r)
    {
        // 0 to land, 1 to take off, 2 to fly on
        byte wish = r.Byte();
        var at = r.Vector3();
        if (!r.Complete || wish > 2 || !(MathF.Abs(at.X) < 20000f && MathF.Abs(at.Z) < 20000f && at.Y > _options.VoidHeight && at.Y < 5000f))
            return false;
        p.TicksWithoutInput = 0;
        bool on = wish != 0;
        if (on == (p.Soars != null))
        {
            if (on)
                p.Soars = at;
            return true;
        }
        // They fly on until they hear that they have landed.
        if (wish == 2)
            return true;
        if (on)
        {
            if (p.State.Down > 0)
                return true;
            StopMaking(p);
            EndLine(p);
            FallSilent(p);
            BringDown(p);
            LetGo(p);
            LetGoOfRope(p, p.Roped, p.Roped);
            p.Soars = PlaceOf(p);
        }
        else if (PutAt(p, at.X, at.Z))
        {
            p.Soars = null;
            (p.Debt, p.SteppedAt) = (0f, 0);
        }
        else
        {
            _writer.Begin(MessageType.Notice).String("There is nothing below you to land on.");
            Send(p.Peer, Delivery.Reliable);
        }
        _writer.Begin(MessageType.Soaring).Bool(p.Soars != null);
        Send(p.Peer, Delivery.Reliable);
        return true;
    }

    /// <summary>Puts someone on whatever is there. Returns false if there is nothing.</summary>
    private bool PutAt(ServerPlayer p, float x, float z)
    {
        if (DeckAt(x, z) is var (ship, deck))
        {
            LetGo(p);
            p.State = new MoveState();
            PutOn(p, ship, deck, 0f);
            Rest(p);
            ShowShips(p);
            return true;
        }
        foreach (var island in Islands?.All.Values ?? [])
            if (CurrentTick < island.LostAt && island.Frame.PositionAt(CurrentTick) is var middle && island.Shape.GroundAt(x - middle.X, z - middle.Z) is var soil && !float.IsNaN(soil))
            {
                LetGo(p);
                PutAboard(p.Id, island.Frame.Id, new Vector3(x - middle.X, soil + 0.1f, z - middle.Z));
                return true;
            }
        if (_terrain?.Map.HeightAt(x, z) is not { } ground || float.IsNaN(ground))
            return false;
        LetGo(p);
        float water = _terrain.Map.Land.WaterAt(x, z, out _);
        p.World = new Vector3(x, (water > ground ? water : ground) + 0.5f, z);
        // On top of whatever is built there
        if (Builds?.PiecesNear(p.World, 40f).Any() == true && _collision.Sweep(p.World + new Vector3(0f, 60f, 0f), new Vector3(0f, -60f, 0f), out var top))
            p.World.Y += 60f + top.Travel.Y;
        p.State = new MoveState { Position = p.World, Facing = FacingOf(p) };
        Rest(p);
        ShowShips(p);
        return true;
    }

    private bool OnDropLog(ServerPlayer p, ref PacketReader r)
    {
        var at = r.Vector3();
        if (!r.Complete)
            return false;
        if (Objects == null || Objects.Count >= MaxLooseObjects || Vector3.Distance(at, p.World) > 12f)
            return true;
        // Stood on end and tipped away from the player, like a trunk that was just cut.
        Vector3 away = at - p.World;
        away.Y = 0f;
        away = away.LengthSquared() > 0.01f ? Vector3.Normalize(away) : Vector3.UnitX;
        uint id = Objects.Add(new ObjectPose(at + new Vector3(0f, LogShape.Length / 2f + 0.1f, 0f), Quaternion.Identity), resting: false);
        Objects.Push(id, away * 0.8f, Vector3.Cross(Vector3.UnitY, away) * 1.2f);
        return true;
    }

    /// <summary>Two players learn each other's names once both have offered.</summary>
    private bool OnGreet(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.UInt32();
        if (!r.Complete)
            return false;
        if (CurrentTick < p.NextGreetTick || id == p.Id || !_players.TryGetValue(id, out var other)
            || Vector3.Distance(p.World, other.World) > GreetReach || _book.HaveMet(p.Key, other.Key))
            return true;
        p.NextGreetTick = CurrentTick + SimConfig.TickRate / 2;
        if (other.GreetedId == p.Id && CurrentTick - other.GreetedTick < GreetTicks)
        {
            _book.Meet(p.Key, other.Key);
            p.LeftAMark = other.LeftAMark = p.PeopleToSend = other.PeopleToSend = true;
            other.GreetedId = 0;
            SendName(p, other);
            SendName(other, p);
            return true;
        }
        p.GreetedId = id;
        p.GreetedTick = CurrentTick;
        _writer.Begin(MessageType.Greeting).UInt32(p.Id);
        Send(other.Peer, Delivery.Reliable);
        return true;
    }

    private void SendName(ServerPlayer to, ServerPlayer about)
    {
        _writer.Begin(MessageType.Met).UInt32(about.Id);
        _writer.String(about.Name);
        Send(to.Peer, Delivery.Reliable);
    }

    // --- Ground ---------------------------------------------------------------------------------

    /// <summary>Tells everyone goodbye.</summary>
    public void DisconnectAll(string reason)
    {
        foreach (int peer in _byPeer.Keys.Concat(_queue.Select(q => q.Peer)).ToList())
            _net.Disconnect(peer, reason);
    }

    /// <summary>Saves anything outstanding and waits for it to reach the disk.</summary>
    public void SaveNow()
    {
        LayBalls();
        FinishWear();
        _terrain?.SaveIdle();
        Objects?.SavePots();
        Save();
        _options.Store?.Flush();
    }

    private void Save()
    {
        if (_options.Store == null)
            return;
        var changes = new WorldChanges();
        foreach (var p in _players.Values)
            Remember(p);
        _book.Collect(changes);
        _terrain?.Collect(changes);
        Objects?.Collect(changes);
        SaveShoulders(changes);
        SaveMounts(changes);
        SaveSteeds(changes);
        SaveBuildings(changes);
        SaveCrops(changes);
        SaveForest(changes);
        SaveAdmins(changes);
        SaveReports(changes);
        changes.Kitchen = KitchenToSave();
        // Islands move all the time, but in a world where nothing else happened nobody would miss a minute of that.
        if (ShipsMoved() || !changes.Empty || Islands?.Changed == true)
        {
            // Always both together, or a ship that is tied to an island would no longer be beside it.
            SaveShips(changes);
            Islands?.Collect(changes, CurrentTick);
        }
        if (!changes.Empty)
        {
            changes.Watched = Watched();
            _options.Store.Save(changes);
        }
    }

    private void Remember(ServerPlayer p)
    {
        if (p.StepsPlayed < RememberAfterTicks && !p.LeftAMark && _book.Find(p.Key) == null)
            return;
        KeepSomewhere(p);
        var state = Landing(p);
        if (!IsSomewhere(state))
            state = p.State;
        float ground = state.Frame == 0 && _terrain != null
            ? _terrain.Map.StandingHeightAt(state.Position.X, state.Position.Z) : float.NaN;
        _book.Update(p.Key, new PlayerRecord(p.Name, p.Start, state, ground, p.SavedPack, p.SavedKnown, p.Vitals, p.Sleep, p.BedReady, p.Powers, p.ClanReady, p.SavedJobs, p.Guise.Figure, p.Identity, p.Guise));
    }

    /// <summary>Changes the ground, lifting anyone standing on it so that they aren't buried.</summary>
    private GroundRect ChangeGround(Func<GroundRect> change)
    {
        _standing.Clear();
        foreach (var p in _players.Values)
            if (p.State.Frame == 0 && p.State.Position.Y > _terrain!.Map.StandingHeightAt(p.State.Position.X, p.State.Position.Z) - StandingSlack)
                _standing.Add(p);
        var rect = change();
        if (rect.Empty)
            return rect;
        foreach (var p in _standing)
        {
            float ground = _terrain!.Map.StandingHeightAt(p.State.Position.X, p.State.Position.Z);
            if (ground > p.State.Position.Y)
                p.State.Position.Y = p.World.Y = ground;
        }
        Unsettle(new Vector3((rect.MinX + rect.MaxX) / 2f, 0f, (rect.MinZ + rect.MaxZ) / 2f), new Vector2(rect.MaxX - rect.MinX, rect.MaxZ - rect.MinZ).Length() / 2f + 1f);
        Objects?.WakeOn(rect);
        return rect;
    }

    /// <summary>Only the height that the ground really has counts, or a false one could get around reach and claims.</summary>
    private Vector3 OnGround(Vector3 at) => at with { Y = _terrain!.Map.StandingHeightAt(at.X, at.Z) };

    private bool MayDig(ServerPlayer p, Vector3 at)
    {
        // Being out of reach or too quick is usually lag, so ignore it quietly instead of punishing it. The surface can't be dug from below.
        if (_terrain == null || p.State.Frame != 0 || _terrain.Map.Inside(p.World) != null || p.State.Burden != Burden.None || CurrentTick < p.NextDigTick || !(MathF.Abs(at.X) + MathF.Abs(at.Z) < 1e6f)
            || !(Vector3.Distance(OnGround(at), p.World) <= TerrainMap.DigReach))
            return false;
        p.NextDigTick = CurrentTick + ServerTerrain.DigCooldownTicks;
        var problem = MayChange(p, OnGround(at), out _, ground: true);
        if (problem == BuildProblem.None)
            return true;
        if (CurrentTick >= p.NextRefusal)
            Refuse(p, problem);
        // Holding the button must not repeat this many times a second.
        p.NextRefusal = CurrentTick + 2 * SimConfig.TickRate;
        return false;
    }

    private bool OnDig(ServerPlayer p, ref PacketReader r)
    {
        var at = r.Vector3();
        bool raise = r.Bool();
        if (!r.Complete)
            return false;
        if (_options.Data.HasShovels && p.Pack.KindIn(p.Hand)?.Tool != ToolKind.Shovel)
            return true;
        if (MayDig(p, at) && ChangeGround(() => _terrain!.Map.Dig(at, raise)) is { Empty: false } rect)
        {
            p.LeftAMark = true;
            SendGround(rect);
            if (_options.Data.HasShovels)
                WearTool(p);
        }
        return true;
    }

    private bool OnPlaceCellar(ServerPlayer p, ref PacketReader r)
    {
        var at = r.Vector3();
        if (!r.Complete)
            return false;
        if (CurrentTick < p.NextCellarTick || !(MathF.Abs(at.X) + MathF.Abs(at.Z) < 1e6f)
            || !MayDig(p, at))
            return true;
        if (PlaceCellar(p, at, owner: null))
            p.NextCellarTick = CurrentTick + CellarCooldownTicks;
        return true;
    }

    /// <param name="owner">The key of whoever it belongs to, or null for nobody, as with the test shortcut.</param>
    private bool PlaceCellar(ServerPlayer p, Vector3 at, string? owner)
    {
        var area = new Cellar(0, (int)MathF.Round(at.X), (int)MathF.Round(at.Z), 0f);
        // Whatever stands there would drop into the stairs.
        if (Objects?.StandsOn(new GroundRect(area.MinX, area.MinZ, area.MaxX, area.MaxZ)) == true)
            return false;
        Cellar cellar = default;
        var nothing = new GroundRect(0, 0, -1, -1);
        var rect = ChangeGround(() => _terrain!.TryPlaceCellar(at, owner, out cellar, out var changed) ? changed : nothing);
        if (rect.Empty)
            return false;
        p.LeftAMark = true;
        SendGround(rect);
        WriteCellars([cellar]);
        SendToNear(rect);
        ClearPlants(rect);
        return true;
    }

    private void WriteCellars(IReadOnlyList<Cellar> cellars)
    {
        _writer.Begin(MessageType.Cellars).VarUInt((uint)cellars.Count);
        foreach (var c in cellars)
            c.Write(_writer);
    }

    /// <summary>Sends a change to everyone who already has any of the ground it touches.</summary>
    private void SendGround(in GroundRect rect)
    {
        _writer.Begin(MessageType.Ground);
        _terrain!.Map.WritePatch(_writer, rect);
        SendToNear(rect, far: true);
    }

    /// <summary>Sends what was just written to everyone who knows any of the ground it is about.</summary>
    /// <param name="far">Also those who only know it from afar.</param>
    private void SendToNear(in GroundRect rect, bool far = false)
    {
        var (x0, z0) = TerrainMap.TileOf(rect.MinX, rect.MinZ);
        var (x1, z1) = TerrainMap.TileOf(rect.MaxX, rect.MaxZ);
        foreach (var p in _byPeer.Values)
        {
            bool near = false;
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                    near |= p.KnownTiles.Contains((x, z)) || far && p.FarTiles.Contains((x, z)) && _terrain!.Map.CellarsIn((x, z)).Count == 0;
            if (near)
                Send(p.Peer, Delivery.Reliable);
        }
    }

    /// <summary>Brings a player up to date on ground that is now close enough to matter.</summary>
    private void UpdateGround(ServerPlayer p)
    {
        var (cx, cz) = TerrainMap.TileOf((int)MathF.Floor(p.World.X), (int)MathF.Floor(p.World.Z));
        if (p.KnownTiles.Where(t => Math.Abs(t.X - cx) > GroundRange + 1 || Math.Abs(t.Z - cz) > GroundRange + 1).ToList() is { Count: > 0 } far)
        {
            p.KnownTiles.ExceptWith(far);
            ForgetCropsIn(p, far);
        }
        for (int x = cx - GroundRange; x <= cx + GroundRange; x++)
            for (int z = cz - GroundRange; z <= cz + GroundRange; z++)
            {
                if (!p.KnownTiles.Add((x, z)))
                    continue;
                SendCropsIn(p, (x, z));
                if (!_terrain!.Map.HasChanges((x, z)))
                    continue;
                // Only cellars nearby. Telling everyone about all of them would give away every hidden room.
                if (_terrain.Map.CellarsIn((x, z)) is { Count: > 0 } cellars)
                {
                    WriteCellars(cellars);
                    Send(p.Peer, Delivery.Reliable);
                    foreach (var cellar in cellars)
                        if (_terrain.Map.RockOf(cellar.Id) is { Count: > 0 } rock)
                        {
                            WriteRock(cellar.Id, [.. rock.Keys]);
                            Send(p.Peer, Delivery.Reliable);
                        }
                }
                _writer.Begin(MessageType.Ground);
                _terrain.Map.WritePatch(_writer, TerrainMap.RectOf((x, z)));
                Send(p.Peer, Delivery.Reliable);
            }
        ShowRaised(p);
    }

    private static bool OnInput(ServerPlayer p, ref PacketReader r)
    {
        uint newest = r.UInt32();
        float viewAge = r.Single();
        uint viewTick = r.UInt32();
        int count = r.Byte();
        if (count is 0 or > 8 || newest < count)
            return false;
        Span<PlayerInput> inputs = stackalloc PlayerInput[count];
        for (int i = 0; i < count; i++)
            inputs[i] = PlayerInput.Read(ref r, newest - (uint)(count - 1 - i));
        if (!r.Complete || viewAge is < 0f or >= 1f)
            return false;
        (p.ViewTick, p.ViewSequence) = (viewTick + (double)viewAge, newest);
        foreach (var input in inputs)
            p.Enqueue(input);
        return true;
    }

    // --- Simulation ----------------------------------------------------------------------------

    private void Simulate(ServerPlayer p)
    {
        if (p.Soars is { } at)
        {
            p.Inputs.Clear();
            p.TicksWithoutInput++;
            p.State = new MoveState { Position = p.World = at, Stamina = p.State.MostStamina };
            _grid.Set(p.Id, at);
            return;
        }
        (p.State.Slow, p.State.Load) = ((byte)Math.Min(90, (int)p.Pack.Slow), (byte)Math.Min(90, LoadOf(p)));
        Arm(p);
        p.State.Glider = GliderOf(p);
        Strengthen(p, ref p.State);
        p.State.Set(MoveFlags.Tireless, p.Vitals.Effect == Effect.Tireless);
        p.GrantBudget();
        // Normally exactly one input is waiting. After a hiccup several arrive together, so catch up quickly.
        int steps = p.Inputs.Count > 3 || p.Overdue > 0 ? 2 : 1;
        float ran = 0f;
        while (steps-- > 0 && p.InputBudget >= 1f && p.Inputs.TryDequeue(out var input))
        {
            p.InputBudget -= 1f;
            p.Acting = input.Sequence;
            WatchAim(p, input);
            StepPlayer(p, input);
            (p.LastSequence, p.LastButtons, p.LastMove, p.LooksAt) = (input.Sequence, input.Buttons, (input.MoveX, input.MoveY), input.YawRadians);
            ran++;
        }
        p.Shorten(ran > 1f);
        p.StepsPlayed += (int)ran;
        p.TicksWithoutInput = ran > 0f ? 0 : p.TicksWithoutInput + 1;
        // Every player's time must pass at the same rate, or holding back inputs would let someone hang in
        // mid-air. A hiccup may be caught up on; beyond that the character stands still or falls.
        p.Debt = MathF.Max(0f, p.Debt + 1f - ran - 0.01f);
        if (p.Debt > MaxDebt)
        {
            p.Debt -= 1f;
            // This tick is used up, so late inputs can't run on top of it.
            p.InputBudget = MathF.Max(0f, p.InputBudget - 1f);
            // Nobody let go of any button, so nothing may strike, no glider folds, and they keep looking where they looked.
            (p.State.Windup, p.State.Falls, p.State.Next) = (0, 0, 0);
            (bool click, bool gift) = (p.State.ClickHeld, p.State.GiftHeld);
            byte keys = p.State.KeysHeld;
            StepPlayer(p, new PlayerInput(p.LastSequence, 0, 0, (ushort)(int)MathF.Round(FacingOf(p) / PlayerInput.YawToRadians), p.LastButtons & Buttons.Jump));
            (p.State.ClickHeld, p.State.GiftHeld, p.State.KeysHeld) = (click, gift, keys);
        }
        p.World = PlaceOf(p);
        EndBurden(p);
        if (p.World.Y < _options.VoidHeight)
            Die(p, DeathCause.Void);
        else if (p.State.Swimming && p.State.Stamina == 0)
            Die(p, DeathCause.Drowned);
        else
            Live(p);
        KeepMaking(p);
        UpdateLine(p);
        UpdateGesture(p);
        UpdateNote(p);
        Thaw(p);
        ShowRope(p);
        _grid.Set(p.Id, p.World);
    }

    /// <summary>Tells everyone near whether someone hangs from a rope, if that changed.</summary>
    private void ShowRope(ServerPlayer p)
    {
        (ushort, Vector3)? rope = p.State is { Rope: > 0f, Speared: 0 } ? (p.State.HookFrame, p.State.Hook) : null;
        if (rope == p.ShownRope)
            return;
        p.ShownRope = rope;
        WriteRope(p);
        foreach (var other in _byPeer.Values)
            if (other.Visible.ContainsKey(p.Id))
                Send(other.Peer, Delivery.Reliable);
    }

    private void WriteRope(ServerPlayer p)
    {
        _writer.Begin(MessageType.Rope).VarUInt(p.Id);
        _writer.Bool(p.ShownRope != null);
        if (p.ShownRope is not var (frame, at))
            return;
        _writer.UInt16(frame);
        _writer.Vector3(at);
    }

    /// <summary>How far the glider someone uses takes them for each meter down, in tenths, or 0 without one.</summary>
    private byte GliderOf(ServerPlayer p) =>
        (byte)MathF.Min(byte.MaxValue, MathF.Round((p.Pack.KindIn(p.Glider)?.Glide ?? 0f) * (10f + Percent(p, Power.Gliding) / 10f)));

    /// <summary>Where someone is in the world, by what they did last.</summary>
    private Vector3 PlaceOf(ServerPlayer p) => Frames.At(p.State.Frame, CurrentTick).ToWorld(p.State.Position);

    /// <summary>Which way someone faces in the world. On a ship, <see cref="MoveState.Facing"/> is measured from its bow.</summary>
    private float FacingOf(ServerPlayer p) => Frames.At(p.State.Frame, CurrentTick).FacingOut(p.State.Facing);

    /// <summary>Puts someone somewhere, along with how they face there.</summary>
    /// <param name="facing">Along the axes of the world.</param>
    private void PutOn(ServerPlayer p, ushort frame, Vector3 world, float facing)
    {
        Placed on = Frames.At(frame, CurrentTick);
        (p.State.Frame, p.State.Position, p.State.Facing, p.World) = (frame, on.ToLocal(world), on.FacingIn(facing), world);
    }

    /// <summary>The logs and trunks that move in this tick.</summary>
    private IReadOnlyList<RollingLog> _rolling = [];

    /// <summary>For how many steps a shield can be slid along on before that wears it as much as a blow.</summary>
    private const uint SlidesPerUse = 60;

    private void StepPlayer(ServerPlayer p, in PlayerInput input)
    {
        var before = p.State;
        bool attacks = Locomotion.Step(ref p.State, input, _collision, Frames, CurrentTick, p.SteppedAt == 0 ? null : p.SteppedAt);
        Locomotion.KeepOffWood(ref p.State, _collision, _rolling);
        p.SteppedAt = CurrentTick;
        if (p.God)
            p.State.Refresh();
        // Each flight wears it out a little, however often it was folded on the way. It never breaks in the air.
        if (p.State.Gliding)
            p.Flew = true;
        else if (p.Flew && (p.State.Grounded || p.State.Climbing || p.State.Swimming))
        {
            p.Flew = false;
            if (p.Glider >= 0)
                WearOut(p, p.Glider);
            p.Glider = GliderFor(p);
        }
        // Grass and stones wear a shield down that someone slides along on.
        if (p.State is { Surfing: true, Grounded: true } && ++p.Slid % SlidesPerUse == 0)
            WearOut(p, p.Pack.SlotFor(WornOn.Arm));
        // Nor does a grapple while someone hangs from it.
        if (p.Roped >= 0 && (p.State.Rope == 0f || attacks))
        {
            if (p.Pack.KindIn(p.Roped)?.Grapple > 0)
                WearOut(p, p.Roped);
            p.Roped = -1;
        }
        if (Landed(p, before))
            return;
        if (before.Under(Spell.Slam) && p.State.Grounded)
            SlamDown(p);
        if (before.Dodge == 0 && p.State.Dodge > 0)
            p.DodgeTick = CurrentTick;
        if (before.Guarded == 0 && p.State.Guarded > 0)
            p.GuardTick = CurrentTick;
        p.Tired = before.Has(MoveFlags.Exhausted);
        p.Pitch = input.PitchRadians;
        if (p.State.Gifted)
        {
            p.World = PlaceOf(p);
            Give(p, input, Frames.At(before.Frame, CurrentTick).ToWorld(before.Position));
        }
        if (!attacks)
            return;
        Reveal(p);
        StopMaking(p);
        EndLine(p);
        if (p.State.Rope > 0f)
            p.Roped = p.Hand;
        else if (p.State.Grapple > 0)
            WearTool(p);
        else if (p.State.Spell != Spell.None)
            Cast(p, input, Frames.At(before.Frame, CurrentTick).ToWorld(before.Position));
        else if (p.State.DrawTicks > 0)
            Shoot(p, input, before.Windup);
        else
            ResolveAttack(p);
    }

    private void ResolveAttack(ServerPlayer attacker)
    {
        double view = SeenBy(attacker);
        Placed on = Frames.At(attacker.State.Frame, CurrentTick);
        (float sin, float cos) = MathF.SinCos(FacingOf(attacker));
        var forward = new Vector3(-sin, 0f, -cos);

        var weapon = WeaponOf(attacker);
        var kind = attacker.State.Strike.Kind();
        float reach = (weapon?.Reach ?? AttackReach) + (StrikeOf(attacker) == null ? 0f : kind.Reach), wide = weapon == null ? AttackHalfAngleCos : kind.Cos;
        bool sweeps = weapon != null && attacker.State.Strike.IsSlash();
        var animal = CreatureInFront(attacker, view, forward, reach, wide);
        ServerPlayer? victim = null;
        float nearest = reach;
        bool straight = false, under = false;
        Vector3 line = default;
        List<ServerPlayer>? beside = null;
        foreach (uint id in attacker.Visible.Keys)
        {
            if (!TryPerson(id, out var target) || !target.TryRewind(view, out ushort frame, out var position))
                continue;
            // They died there, and are somewhere else by now.
            Vector3 there = Frames.At(frame, CurrentTick).ToWorld(position);
            if (Vector3.DistanceSquared(there, target.World) > ElsewhereDistance * ElsewhereDistance)
                continue;
            // Within one frame, compare local positions: the island's own motion then can't affect the result.
            Vector3 to = frame == attacker.State.Frame
                ? on.Out(position - attacker.State.Position)
                : there - on.ToWorld(attacker.State.Position);
            if (MathF.Abs(to.Y) > Locomotion.CapsuleHeight && !(target.Steed != null && to.Y > 0f && to.Y < Locomotion.CapsuleHeight + FromBelow))
                continue;
            float above = to.Y;
            to.Y = 0f;
            float distance = to.Length(), ahead = distance > 0.3f ? Vector3.Dot(to / distance, forward) : weapon == null ? AttackHalfAngleCos : 1f;
            // Whoever they aim at comes first, then whoever can hit back, and then whoever is nearest.
            bool aimed = ahead >= AimedCos, better = victim == null || (aimed != straight ? aimed : victim.Asleep != target.Asleep ? victim.Asleep : distance < nearest);
            if (distance > reach || !(weapon == null ? ahead >= wide : InTheWay(distance, ahead, wide, Locomotion.CapsuleRadius)) || !Sees(attacker, target.World + new Vector3(0f, 1f, 0f)))
                continue;
            if (sweeps && above <= FromBelow && Fights(attacker, target))
                (beside ??= []).Add(target);
            if (!better)
                continue;
            (victim, nearest, straight, line, under) = (target, distance, aimed, to, above > FromBelow);
        }
        // Whichever they aim at, or else whichever is nearer.
        if (animal is var (creature, away, meant) && (victim == null || (meant != straight ? meant : away <= nearest)))
        {
            HitCreature(attacker, creature);
            if (sweeps)
                Sweep(attacker, view, forward, reach, wide, beside, null, creature);
            return;
        }
        // Nobody cuts trees from the back of an animal, or as one.
        bool rides = attacker.State.Burden == Burden.Flyer || Deed.Beast(attacker.State.Now) != null;
        if (victim == null && MimicInFront(attacker, forward, reach) is > 0 and var chest && WakeMimic(attacker, chest, struck: true))
        {
            Tire(attacker);
            return;
        }
        if (victim == null && WaitingInFront(attacker, forward, reach) is > 0 and var waiting)
        {
            StrikeWaiting(waiting, DamageOf(attacker, _options.Data.Combat ?? Harmless), attacker);
            Tire(attacker);
        }
        // Whoever fells a tree must not hit the friend who stands beside or behind it, unless they aim at them.
        // On an island or a ship there is nothing to work on but what someone built.
        if (!rides && (attacker.State.Frame == 0 ? Swing(attacker, forward, straight ? line : null) : SwingAtPiece(attacker, straight ? line.Length() : float.MaxValue)) || victim == null)
            return;
        if (under && victim.Steed is { Wild: null } && _options.Data.Combat is { } rules)
        {
            if (!InPeace(attacker, rules))
                StrikeSteed(victim, DamageOf(attacker, rules), attacker);
            WearTool(attacker);
            Tire(attacker);
            return;
        }
        HitLanded?.Invoke(attacker.Id, victim.Id);
        Strike(attacker, victim);
        if (sweeps)
            Sweep(attacker, view, forward, reach, wide, beside, victim, null);
    }

    // --- Telling clients about the world -------------------------------------------------------

    private void UpdateInterest(ServerPlayer viewer)
    {
        _nearby.Clear();
        _nearbySet.Clear();
        _left.Clear();
        _entered.Clear();
        _grid.Query(viewer.World, SimConfig.InterestLeave, _nearby);
        foreach (uint id in _nearby)
        {
            if (id == viewer.Id)
                continue;
            if (!TryPerson(id, out var other))
                continue;
            bool seen = viewer.Visible.ContainsKey(id);
            float limit = seen ? SimConfig.InterestLeave : SimConfig.InterestEnter;
            if (Vector3.DistanceSquared(other.World, viewer.World) > limit * limit)
                continue;
            _nearbySet.Add(id);
            if (!seen)
                _entered.Add(other);
        }
        foreach (uint id in viewer.Visible.Keys)
            if (!_nearbySet.Contains(id))
                _left.Add(id);

        if (_left.Count > 0)
        {
            _writer.Begin(MessageType.EntitiesLeave).VarUInt((uint)_left.Count);
            foreach (uint id in _left)
            {
                viewer.Visible.Remove(id);
                _writer.VarUInt(id);
            }
            Send(viewer.Peer, Delivery.Reliable);
        }
        if (_entered.Count > 0)
            SendEntered(viewer);
    }

    /// <summary>Shows everyone in the list to someone.</summary>
    private void SendEntered(ServerPlayer viewer)
    {
        _writer.Begin(MessageType.EntitiesEnter).UInt32(CurrentTick);
        _writer.VarUInt((uint)_entered.Count);
        foreach (var other in _entered)
        {
            // New arrivals start overdue, so their first position goes out quickly.
            viewer.Visible[other.Id] = 100f;
            _writer.VarUInt(other.Id);
            _writer.String(viewer.Watches != null || _book.HaveMet(viewer.Key, other.Key) ? other.Name : "");
            _writer.UInt16(other.State.Frame);
            _writer.Vector3(other.State.Position);
            _writer.Single(other.State.Facing);
            _writer.Byte(other.State.Seen);
            _writer.Byte(other.State.SeenStrike);
            _writer.Byte((byte)SlumberOf(other));
            other.Guise.Write(_writer);
            _writer.VarUInt(other.ShownHeld.Hand);
            WriteFind(other.ShownHeld.Find);
            _writer.VarUInt(other.ShownHeld.Shoulder);
            WriteFind(other.ShownHeld.Load);
            _writer.VarUInt(other.ShownHeld.Head);
            other.ShownHeld.Dress.Write(_writer);
            _writer.VarUInt(other.ShownHeld.Arm);
            WriteFind(other.ShownHeld.Shield);
            WriteFind(other.ShownHeld.Hat);
            Ridden.Write(_writer, other.ShownHeld.Rides);
            _writer.Byte((byte)other.ShownHeld.Under);
            _writer.VarUInt(other.ShownHeld.Wings);
        }
        Send(viewer.Peer, Delivery.Reliable);
        foreach (var other in _entered)
        {
            if (other.Line.State != LineState.None)
            {
                WriteLine(other);
                Send(viewer.Peer, Delivery.Reliable);
            }
            if (other.Gesture != Gesture.None)
            {
                WriteGesture(other);
                Send(viewer.Peer, Delivery.Reliable);
            }
            if (other.Note != 0)
            {
                WriteNote(other);
                Send(viewer.Peer, Delivery.Reliable);
            }
            if (other.ShownRope != null)
            {
                WriteRope(other);
                Send(viewer.Peer, Delivery.Reliable);
            }
            if (Muted(viewer, other))
                SendMuted(viewer, other);
        }
    }

    private void SendSnapshot(ServerPlayer viewer)
    {
        _writer.Begin(MessageType.Snapshot).UInt32(CurrentTick);
        _writer.UInt32(viewer.LastSequence);
        viewer.State.Write(_writer);

        // Everything visible becomes more overdue each time, nearer things faster. The most overdue go
        // first until the packet is full, so a crowd costs detail instead of bandwidth.
        _order.Clear();
        foreach (uint id in viewer.Visible.Keys)
        {
            if (!_players.TryGetValue(id, out var other))
                continue;
            float distance = Vector3.Distance(other.World, viewer.World);
            ref float overdue = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(viewer.Visible, id);
            overdue += distance < 40f ? 1f : distance < 90f ? 0.5f : 0.25f;
            if (overdue >= 1f)
                _order.Add((overdue, id));
        }
        _order.Sort(static (a, b) => b.Priority.CompareTo(a.Priority));

        int countAt = _writer.Length;
        _writer.UInt16(0);
        ushort count = 0;
        foreach (var (_, id) in _order)
        {
            if (_writer.Length + SnapshotCodec.MaxEntityBytes > SimConfig.MaxDatagram)
                break;
            var s = _players[id].State;
            Vector3 origin = s.Frame == viewer.State.Frame
                ? viewer.State.Position
                : Frames.At(s.Frame, CurrentTick).ToLocal(viewer.World);
            SnapshotCodec.Write(_writer, id, new EntityPose(s.Frame, s.Position, s.Facing, s.Seen, s.SeenStrike), viewer.State.Frame, origin);
            viewer.Visible[id] = 0f;
            count++;
        }
        _writer.PatchUInt16(countAt, count);
        Send(viewer.Peer, Delivery.Unreliable);
    }
}
