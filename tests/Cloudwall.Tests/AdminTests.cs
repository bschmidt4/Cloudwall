using System.Numerics;
using Xunit;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Storage;

namespace Cloudwall.Tests;

/// <summary>What admins can do, and nobody else.</summary>
public sealed class AdminTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall").FullName;
    private readonly PlayerKey _mine = PlayerKey.Create(), _anns = PlayerKey.Create(), _bobs = PlayerKey.Create();
    private readonly List<ClientSession> _clients = [];
    private FakeNetwork _net = null!;
    private GameServer _server = null!;
    private SqliteWorldStore? _store;
    private long _clock = 1_800_000_000;
    private int _tick;

    public void Dispose()
    {
        _store?.Dispose();
        foreach (var key in new[] { _mine, _anns, _bobs })
            key.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    private void Start()
    {
        _store?.Dispose();
        _clients.Clear();
        _store = new SqliteWorldStore(Path.Combine(_folder, "world.db"));
        _net = new FakeNetwork();
        _server = new GameServer(_net.ServerEnd, new FlatCollision(), new ServerOptions
        {
            NamesNeedKeys = true, Store = _store, Admins = [" boss "], AllowShortcuts = true, Clock = () => _clock, SpawnPoint = (id, _) => new Vector3(id * 3f, 0f, 0f),
        });
    }

    private void Stop()
    {
        _server.SaveNow();
        _store!.Flush();
    }

    private ClientSession Join(string name, PlayerKey key)
    {
        var c = new ClientSession(_net.AddClient(), name, null) { Key = key };
        _clients.Add(c);
        Run(20);
        return c;
    }

    private void Run(int ticks, ClientSession? walks = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            _tick++;
            _net.Advance();
            _server.Tick();
            foreach (var c in _clients)
            {
                c.Poll(_tick * (double)SimConfig.TickDelta);
                c.Tick(0, c == walks ? 1 : 0, 0f, Buttons.None, _tick * (double)SimConfig.TickDelta);
            }
        }
    }

    /// <summary>The server has seen everyone once before, so that all names have their keys.</summary>
    private (ClientSession Boss, ClientSession Ann, ClientSession Bob) Everyone()
    {
        Start();
        Join("Boss", _mine);
        Join("Ann", _anns);
        Join("Bob", _bobs);
        Run(400);
        Stop();
        Start();
        return (Join("Boss", _mine), Join("Ann", _anns), Join("Bob", _bobs));
    }

    private string Do(ClientSession who, AdminWish wish, string name = "", string text = "", uint hours = 0)
    {
        string said = "";
        void Hear(string t) => said = t;
        who.Noticed += Hear;
        who.Ask(wish, name, text, hours);
        Run(6);
        who.Noticed -= Hear;
        return said;
    }

    [Fact]
    public void Nobody_becomes_an_admin_by_being_the_first_with_that_name()
    {
        Start();
        Assert.Equal(["boss"], _server.UnknownAdmins);
        var first = Join("Boss", _bobs);
        Assert.True(first.Joined && !first.IsAdmin);
        Do(first, AdminWish.Look);
        Assert.Null(first.Sight);
    }

    [Fact]
    public void Only_an_admin_is_heard()
    {
        var (boss, ann, bob) = Everyone();
        Assert.Empty(_server.UnknownAdmins);
        Assert.True(boss.IsAdmin && !ann.IsAdmin);
        Do(ann, AdminWish.Kick, "Bob");
        Do(ann, AdminWish.Look);
        Assert.True(ann.Sight == null && bob.DisconnectReason == null);
        Do(boss, AdminWish.Look);
        Assert.Equal(["Ann", "Bob", "Boss"], boss.Sight!.Here.Select(p => p.Name));
        Assert.True(boss.Sight.Here[2].Admin && !boss.Sight.Here[0].Admin);
        Assert.Empty(boss.Sight.Deeds);
    }

    [Fact]
    public void Someone_kicked_may_return_but_someone_banned_may_not()
    {
        var (boss, ann, bob) = Everyone();
        Do(boss, AdminWish.Kick, "ann", "Too\nloud");
        Assert.Equal("An admin sent you away: Tooloud", ann.DisconnectReason);
        ann = Join("Ann", _anns);
        Assert.True(ann.Joined);
        Do(boss, AdminWish.Ban, "Ann", "Stealing", 24);
        Assert.Equal("You are banned from this server for another 24 hours: Stealing", ann.DisconnectReason);
        // Nor under another name from the same computer, nor after the server starts again.
        Assert.Contains("banned", Join("Anna", _anns).DisconnectReason);
        Stop();
        Start();
        boss = Join("Boss", _mine);
        _clock += 3600 * 5;
        Assert.Contains("another 19 hours", Join("Ann", _anns).DisconnectReason);
        Do(boss, AdminWish.Look);
        Assert.Equal(("Ann", "Boss", "Stealing", 19u), (boss.Sight!.Bans[0].Name, boss.Sight.Bans[0].By, boss.Sight.Bans[0].Reason, boss.Sight.Bans[0].HoursLeft));
        Assert.Equal(["banned Ann for 24 hours: Stealing", "kicked Ann: Tooloud"], boss.Sight.Deeds.Select(d => d.What));
        Assert.Contains("Ann", boss.Sight.Away);
        _clock += 3600 * 19;
        Assert.True(Join("Ann", _anns).Joined);
        // For good, also of someone who is away
        Do(boss, AdminWish.Ban, "Bob");
        Assert.Equal("You are banned from this server.", Join("Bob", _bobs).DisconnectReason);
        Do(boss, AdminWish.Unban, "Bob");
        Assert.True(Join("Bob", _bobs).Joined);
        Assert.Contains("is an admin", Do(boss, AdminWish.Ban, "Boss"));
        Assert.Contains("Nobody", Do(boss, AdminWish.Ban, "Zoe"));
    }

    [Fact]
    public void Whoever_watches_is_nowhere_and_comes_back_to_where_they_were()
    {
        var (boss, ann, bob) = Everyone();
        uint me = boss.LocalId;
        Run(100, boss);
        Run(30);
        Vector3 stood = _server.StateOf(me)!.Value.Position;
        Assert.Contains(me, ann.Entities.Keys);
        Assert.Equal("", boss.Entities[ann.LocalId].Name);
        Assert.Equal("", Do(boss, AdminWish.Watch, "Ann"));
        Assert.Equal((ann.LocalId, "Ann"), boss.Watching);
        Assert.Null(_server.StateOf(me));
        Run(100, ann);
        Assert.DoesNotContain(me, ann.Entities.Keys);
        Assert.DoesNotContain(me, bob.Entities.Keys);
        Assert.Equal("Ann", boss.Entities[ann.LocalId].Name);
        Assert.True(Vector3.Distance(boss.Predicted.Position, _server.StateOf(ann.LocalId)!.Value.Position) < 2f);
        Assert.Equal(3, _server.PlayerCount);
        // On to someone else, and back
        Do(boss, AdminWish.Watch, "Bob");
        Assert.Equal("Bob", boss.Watching.Name);
        Do(boss, AdminWish.StopWatching);
        Run(30);
        Assert.Equal(0u, boss.Watching.Id);
        Assert.True(Vector3.Distance(stood, _server.StateOf(me)!.Value.Position) < 0.1f);
        Assert.True(Vector3.Distance(stood, boss.Predicted.Position) < 0.1f);
        Assert.Contains(me, ann.Entities.Keys);
        Assert.Equal("", boss.Entities[ann.LocalId].Name);
        Run(30, boss);
        Assert.True(Vector3.Distance(stood, _server.StateOf(me)!.Value.Position) > 1f);
        Do(boss, AdminWish.Look);
        Assert.Equal(["watched Bob", "watched Ann"], boss.Sight!.Deeds.Select(d => d.What));
    }

    [Fact]
    public void Watching_ends_when_either_leaves()
    {
        var (boss, ann, bob) = Everyone();
        uint me = boss.LocalId;
        Vector3 stood = _server.StateOf(me)!.Value.Position;
        Do(boss, AdminWish.Watch, "Ann");
        Do(boss, AdminWish.Kick, "Ann");
        Run(10);
        Assert.Equal(0u, boss.Watching.Id);
        Assert.True(Vector3.Distance(stood, _server.StateOf(me)!.Value.Position) < 0.1f);
        Do(boss, AdminWish.Watch, "Bob");
        Run(60, bob);
        // From the same computer once more, while the old connection still watches
        var again = Join("Boss", _mine);
        Assert.True(again.Joined && boss.DisconnectReason != null);
        Assert.Equal(2, _server.PlayerCount);
        Assert.True(Vector3.Distance(stood, _server.StateOf(again.LocalId)!.Value.Position) < 0.1f);
    }

    [Fact]
    public void An_admin_goes_to_someone_and_back()
    {
        var (boss, ann, _) = Everyone();
        Vector3 stood = _server.StateOf(boss.LocalId)!.Value.Position;
        Run(200, ann);
        Assert.Equal("", Do(boss, AdminWish.GoTo, "Ann"));
        Assert.True(Vector3.Distance(_server.StateOf(ann.LocalId)!.Value.Position, _server.StateOf(boss.LocalId)!.Value.Position) < 0.5f);
        Do(boss, AdminWish.GoBack);
        Assert.True(Vector3.Distance(stood, _server.StateOf(boss.LocalId)!.Value.Position) < 0.1f);
        Assert.Contains("didn't go", Do(boss, AdminWish.GoBack));
        Assert.Contains("not here", Do(boss, AdminWish.GoTo, "Zoe"));
        Assert.Contains("not here", Do(boss, AdminWish.Watch, "Boss"));
    }

    [Fact]
    public void A_freed_name_goes_to_another_computer()
    {
        var (boss, ann, _) = Everyone();
        using var newer = PlayerKey.Create();
        Assert.Contains("plays right now", Do(boss, AdminWish.FreeName, "Ann"));
        Assert.Contains("can't be freed", Do(boss, AdminWish.FreeName, "Boss"));
        _net.ServerEnd.Disconnect(1, "");
        Run(5);
        Assert.Contains("another computer", Join("Ann", newer).DisconnectReason);
        Do(boss, AdminWish.FreeName, "Ann");
        Assert.True(Join("Ann", newer).Joined);
        Assert.Contains("another computer", Join("Ann", _anns).DisconnectReason);
    }

    [Fact]
    public void Everyone_hears_an_announcement()
    {
        var (boss, ann, bob) = Everyone();
        var heard = new List<string>();
        ann.Announced += heard.Add;
        bob.Announced += heard.Add;
        Do(boss, AdminWish.Announce, text: " The world starts anew tomorrow ");
        Assert.Equal(["The world starts anew tomorrow", "The world starts anew tomorrow"], heard);
        Do(ann, AdminWish.Announce, text: "Me too");
        Assert.Equal(2, heard.Count);
    }

    [Fact]
    public void Someone_who_tests_flies_through_everything_and_only_lands_on_something()
    {
        var (boss, ann, _) = Everyone();
        Assert.True(boss.Say(Gesture.Sit));
        Run(10);
        Assert.Equal(Gesture.Sit, ann.Entities[boss.LocalId].Gesture);
        boss.Soar(true);
        Run(5);
        // Nobody goes on sitting where they no longer are.
        Assert.Equal(Gesture.None, boss.Gesture);
        Assert.True(!ann.Entities.TryGetValue(boss.LocalId, out var body) || body.Gesture == Gesture.None);
        Assert.True(boss.Soaring);
        for (int i = 0; i < 30; i++)
        {
            boss.SoarOn(new Vector3(8f, 4f, 0f));
            Run(1);
        }
        Run(5);
        var up = _server.StateOf(boss.LocalId)!.Value.Position;
        Assert.InRange(up.Y, 100f, 121f);
        Assert.Equal(up, boss.Predicted.Position);
        // This world has no land at all.
        string said = "";
        boss.Noticed += t => said = t;
        boss.Soar(false);
        Run(5);
        Assert.True(boss.Soaring && said.Contains("nothing below"));
    }

    [Fact]
    public void Someone_who_tests_lands_and_stays_there()
    {
        var map = new Shared.World.TerrainMap(GatherTests.Land);
        _net = new FakeNetwork();
        _server = new GameServer(_net.ServerEnd, new GatherTests.Ground(map), new ServerOptions { Terrain = map, Data = GatherTests.Data, AllowShortcuts = true, SpawnPoint = (_, _) => new Vector3(0f, map.HeightAt(0f, 0f), 0f) });
        var who = Join("Who", _mine);
        for (int way = 0; way < 2; way++)
        {
            who.Soar(true);
            Run(5);
            Assert.True(who.Soaring);
            for (int i = 0; i < 60; i++)
            {
                who.SoarOn(new Vector3(3f, 1f, 0f));
                // Still flying on while the server hears of it
                if (i == 50 && way == 0)
                    who.Soar(false);
                if (i == 50 && way == 1)
                    who.Teleport(10f, 10f);
                Run(1);
            }
            Run(60);
            var at = _server.StateOf(who.LocalId)!.Value;
            Assert.False(who.Soaring);
            Assert.True(at.Grounded && MathF.Abs(at.Position.Y - map.HeightAt(at.Position.X, at.Position.Z)) < 0.2f);
            Assert.True(Vector3.Distance(at.Position, who.Predicted.Position) < 0.1f);
            Assert.Equal(way == 0, at.Position.X > 100f);
        }
    }
}
