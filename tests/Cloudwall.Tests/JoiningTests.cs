using Xunit;
using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;

namespace Cloudwall.Tests;

/// <summary>The password, and names that belong to a computer.</summary>
public partial class JoiningTests
{
    private sealed class Door(ServerOptions options)
    {
        public readonly FakeNetwork Net = new(0, 0);
        public GameServer Server = null!;
        private readonly List<ClientSession> _clients = [];
        private int _tick;

        public Door Open()
        {
            Server = new GameServer(Net.ServerEnd, new FlatCollision(), options);
            return this;
        }

        public ClientSession Join(string name, PlayerKey? key = null, string password = "")
        {
            var c = new ClientSession(Net.AddClient(), name, null) { Key = key, Password = password };
            _clients.Add(c);
            Run(20);
            return c;
        }

        public double Now => _tick * (double)SimConfig.TickDelta;

        public void Run(int ticks, Action? drive = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                Net.Advance();
                Server.Tick();
                foreach (var c in _clients)
                    c.Poll(Now);
                drive?.Invoke();
            }
        }
    }

    [Fact]
    public void Only_those_who_know_the_password_come_in()
    {
        var door = new Door(new ServerOptions { Password = "cloud nine" }).Open();
        using var key = PlayerKey.Create();
        Assert.Contains("needs a password", door.Join("Ann", key).DisconnectReason);
        Assert.Contains("wrong", door.Join("Ann", key, "cloud ten").DisconnectReason);
        Assert.Equal(0, door.Server.PlayerCount);
        Assert.True(door.Join("Ann", key, " cloud nine ").Joined);
        // Without a key too, where names need none
        Assert.True(door.Join("Ben", null, "cloud nine").Joined);
    }

    [Fact]
    public void Nobody_can_try_many_passwords()
    {
        var door = new Door(new ServerOptions { Password = "cloud nine" }).Open();
        using var key = PlayerKey.Create();
        for (int i = 0; i < 5; i++)
            Assert.Contains("password is wrong", door.Join("Ann", key, $"guess {i}").DisconnectReason);
        Assert.Contains("Wait a minute", door.Join("Ann", key, "cloud nine").DisconnectReason);
        door.Run(61 * SimConfig.TickRate);
        Assert.True(door.Join("Ann", key, "cloud nine").Joined);
    }

    [Fact]
    public void A_name_belongs_to_whoever_used_it_first()
    {
        var door = new Door(new ServerOptions { NamesNeedKeys = true }).Open();
        using PlayerKey hers = PlayerKey.Create(), other = PlayerKey.Create();
        var ann = door.Join("Ann", hers);
        Assert.True(ann.Joined);
        // Neither while she is there, nor in other letters, nor without any key. She stays where she is.
        Assert.Contains("another computer", door.Join("Ann", other).DisconnectReason);
        Assert.Contains("another computer", door.Join("ANN", other).DisconnectReason);
        Assert.Contains("did not say who you are", door.Join("Ann").DisconnectReason);
        Assert.True(ann.Joined && ann.DisconnectReason == null);
        // From the same computer, the newer one takes over.
        Assert.True(door.Join("Ann", hers).Joined);
        Assert.Equal("You joined from somewhere else.", ann.DisconnectReason);
        Assert.Equal(1, door.Server.PlayerCount);
    }

    [Fact]
    public void What_someone_overhears_is_of_no_use()
    {
        using PlayerKey hers = PlayerKey.Create(), thief = PlayerKey.Create();
        byte[] once = new byte[PlayerKey.NonceSize], again = [.. once.Select(b => (byte)(b + 1))], salt = new byte[PlayerKey.SaltSize];
        byte[] heard = PlayerKey.Words(once, "Ann", hers.Public), asked = PlayerKey.Words(again, "Ann", hers.Public);
        byte[] signature = hers.Sign(heard);
        Assert.True(PlayerKey.Signed(hers.Public, heard, signature));
        Assert.False(PlayerKey.Signed(hers.Public, asked, signature));
        Assert.False(PlayerKey.Signed(hers.Public, asked, thief.Sign(asked)));
        Assert.False(PlayerKey.Signed(new byte[PlayerKey.Size], asked, signature));
        byte[] secret = PlayerKey.Stretch("cloud nine", salt);
        Assert.NotEqual(PlayerKey.Prove(secret, heard), PlayerKey.Prove(secret, asked));
    }

    [Fact]
    public void Playing_back_an_old_answer_does_not_let_anyone_in()
    {
        var door = new Door(new ServerOptions { Password = "cloud nine", NamesNeedKeys = true }).Open();
        using var hers = PlayerKey.Create();
        byte[]? heard = null;
        var line = door.Net.AddClient();
        line.PacketReceived += (_, data) =>
        {
            if (data[0] != (byte)MessageType.Challenge)
                return;
            var r = new PacketReader(data[1..]);
            byte[] words = PlayerKey.Words(r.Bytes(PlayerKey.NonceSize), "Ann", hers.Public);
            var w = new PacketWriter();
            w.Begin(MessageType.Prove).Bytes(PlayerKey.Prove(PlayerKey.Stretch("cloud nine", r.Bytes(PlayerKey.SaltSize)), words));
            w.Bytes(hers.Sign(words));
            heard = w.Span.ToArray();
            line.Send(0, heard, Delivery.Reliable);
        };
        var hello = new PacketWriter();
        hello.Begin(MessageType.Hello).UInt16(SimConfig.ProtocolVersion);
        hello.String("Ann");
        hello.Byte(0);
        hello.Bytes(hers.Public);
        line.Send(0, hello.Span, Delivery.Reliable);
        for (int i = 0; i < 10; i++) { line.Poll(); door.Run(1); }
        Assert.Equal(1, door.Server.PlayerCount);
        door.Net.ServerEnd.Disconnect(0, "");
        door.Run(5);
        Assert.Equal(0, door.Server.PlayerCount);

        var thief = door.Net.AddClient();
        string? why = null;
        thief.PeerDisconnected += (_, reason) => why = reason;
        thief.Send(0, hello.Span, Delivery.Reliable);
        for (int i = 0; i < 5; i++) { thief.Poll(); door.Run(1); }
        thief.Send(0, heard!, Delivery.Reliable);
        for (int i = 0; i < 5; i++) { thief.Poll(); door.Run(1); }
        Assert.Contains("password is wrong", why);
        Assert.Equal(0, door.Server.PlayerCount);
    }

    [Fact]
    public void Nonsense_instead_of_a_proof_is_refused()
    {
        var door = new Door(new ServerOptions { NamesNeedKeys = true }).Open();
        var line = door.Net.AddClient();
        // An answer before the question, a key of a wrong size, and a second greeting
        line.Send(0, [(byte)MessageType.Prove, 0, 0], Delivery.Reliable);
        line.Send(0, [(byte)MessageType.Hello, .. BitConverter.GetBytes(SimConfig.ProtocolVersion), 3, (byte)'E', (byte)'v', (byte)'e', 0, 2, 9, 9], Delivery.Reliable);
        for (int i = 0; i < 2; i++)
            line.Send(0, [(byte)MessageType.Hello, .. BitConverter.GetBytes(SimConfig.ProtocolVersion), 3, (byte)'E', (byte)'v', (byte)'e', 0, 64, .. new byte[64]], Delivery.Reliable);
        line.Send(0, [(byte)MessageType.Prove, 0, 64, .. new byte[64]], Delivery.Reliable);
        door.Run(10);
        Assert.Equal(0, door.Server.PlayerCount);
    }

    [Fact]
    public void Names_and_keys_survive_a_restart()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall").FullName, world = Path.Combine(folder, "world.db"), file = Path.Combine(folder, "player.key");
        try
        {
            using (var made = PlayerKey.Load(file))
            using (var same = PlayerKey.Load(file))
                Assert.Equal(made.Public, same.Public);
            using var hers = PlayerKey.Load(file);
            using var other = PlayerKey.Create();
            for (int run = 0; run < 2; run++)
            {
                using var store = new SqliteWorldStore(world);
                var door = new Door(new ServerOptions { NamesNeedKeys = true, Store = store }).Open();
                if (run == 1)
                    Assert.Contains("another computer", door.Join("Ann", other).DisconnectReason);
                var ann = door.Join("Ann", hers);
                Assert.True(ann.Joined);
                // Whoever only looks in for a moment is not remembered.
                door.Run(400, () => ann.Tick(0, 1, 0f, Buttons.None, door.Now));
                door.Server.SaveNow();
            }
            File.WriteAllText(file, "broken");
            Assert.Throws<InvalidDataException>(() => PlayerKey.Load(file));
            Assert.Equal("broken", File.ReadAllText(file));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
        }
    }
}
