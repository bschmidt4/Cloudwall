using System.Numerics;
using System.Reflection;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>
/// Several people do whatever comes to their minds, with everything they can see, in a world with islands, pirates, ships and storms, which is saved and
/// loaded again and again. Nothing in particular has to come of it, but the server must not stop, nobody may end up nowhere, and all of it must be saved.
/// Set CHAOS to a number of rounds to do much more of that, and CHAOS_SEED to do the same again.
/// </summary>
public sealed class ChaosTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-chaos").FullName;
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    private static readonly GameData Data = LivingTests.Real;
    private static readonly HashSet<string> Never = ["Dispose", "Poll", "Tick", "Send"];
    private static readonly MethodInfo[] Wishes = [.. typeof(ClientSession).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName && !m.IsGenericMethod && !Never.Contains(m.Name) && (m.ReturnType == typeof(void) || m.Name is "Say" or "TakeOff")
            && m.GetParameters().All(p => !p.ParameterType.IsByRefLike))];
    private static readonly string[] Names = ["Ann", "Ben", "Cid", "Dot", "Eve", "Fay"];

    private readonly Dictionary<ClientSession, int> _peers = [];
    private Random _random = new(1);
    private readonly List<string> _done = [];

    private T One<T>(IEnumerable<T> all, T otherwise) => all.ToList() is { Count: > 0 } list ? list[_random.Next(list.Count)] : otherwise;
    private float Part(float most) => (_random.NextSingle() * 2f - 1f) * most;

    /// <summary>Something that could be meant, and now and then something that couldn't.</summary>
    private object? Any(ClientSession c, ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        type = type.IsByRef ? type.GetElementType()! : type;
        string name = parameter.Name!.ToLowerInvariant();
        if (type == typeof(bool))
            return _random.Next(2) == 0;
        if (type == typeof(uint))
            return _random.Next(12) switch
            {
                0 => (uint)_random.Next(),
                1 => 0u,
                < 4 => One(c.Entities.Keys, 1u),
                < 7 => One(c.Creatures.Keys, 1u),
                < 8 => One(c.Shops.Keys, 1u),
                < 10 => One(c.Built.SelectMany(b => b.Map.Buildings.Values).SelectMany(b => b.Pieces).Select(p => p.Id), 1u),
                _ => One(c.Objects.Keys, 1u),
            };
        if (type == typeof(ushort))
            return name.Contains("island") ? One(c.Frames.All.Select(f => f.Id), (ushort)1) : (ushort)_random.Next(name.Contains("item") ? Data.Items.Count + 1 : 2000);
        if (type == typeof(int))
            return name is "x" ? (int)c.Predicted.Position.X + _random.Next(-3, 4) : name is "z" ? (int)c.Predicted.Position.Z + _random.Next(-3, 4)
                : name.Contains("count") ? _random.Next(1, 30) : _random.Next(20) == 0 ? _random.Next(-1, 300) : _random.Next(30);
        if (type == typeof(float))
            return name is "x" ? c.Predicted.Position.X + Part(40f) : name is "z" ? c.Predicted.Position.Z + Part(40f) : Part(4f);
        if (type == typeof(Vector3))
            return (name == "by" ? default : c.Predicted.Position) + new Vector3(Part(4f), Part(2f), Part(4f));
        if (type == typeof(string))
            return One([.. Names, "", "nobody"], "");
        if (type == typeof(PropId))
            return c.Terrain is { } map && One(map.Flora.InTile(((int)MathF.Floor(c.Predicted.Position.X / TerrainMap.TileSize), (int)MathF.Floor(c.Predicted.Position.Z / TerrainMap.TileSize))), default) is var prop
                ? new PropId((short)MathF.Floor(prop.Position.X / TerrainMap.TileSize), (short)MathF.Floor(prop.Position.Z / TerrainMap.TileSize), prop.Index) : default;
        if (type == typeof(Recipe))
            return One(Data.Recipes, null!);
        if (type == typeof(PieceKind))
            return One(Data.Pieces, null!);
        if (type == typeof(ShopView))
            return One(c.Shops.Values, null!);
        if (type == typeof(ShopLot))
            return One(c.Shops.Values.SelectMany(s => s.Lots), default);
        if (type == typeof(Site))
        {
            var built = One(c.Built.SelectMany(b => b.Map.Buildings.Values), null!);
            var at = built == null || built.Pieces.Count() == 0 ? default : One(built.Pieces, null!).At;
            return new Site(built != null && _random.Next(4) > 0 ? built.Id : 0, new Place(at.X + _random.Next(-1, 2), at.Level + _random.Next(-1, 2), at.Z + _random.Next(-1, 2), _random.Next(4)),
                c.Predicted.Position + new Vector3(Part(3f), 0.2f, Part(3f)), Part(3f), _random.Next(8) == 0);
        }
        if (type.IsEnum)
            return One(Enum.GetValues(type).Cast<object>(), 0);
        if (Nullable.GetUnderlyingType(type) is { })
            return null;
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }

    private static string Told(object? o) => o switch
    {
        PieceKind kind => kind.Item?.Id ?? "piece", Recipe recipe => recipe.Makes.Id, ShopView or ShopLot => o.GetType().Name, _ => $"{o}",
    };

    private void Wish(ClientSession c)
    {
        var wish = Wishes[_random.Next(Wishes.Length)];
        var with = wish.GetParameters().Select(p => Any(c, p)).ToArray();
        if (wish.GetParameters().Zip(with).Any(p => p.Second == null && !p.First.HasDefaultValue))
            return;
        if (wish.Name == "Ask" && with[0] is AdminWish.Kick or AdminWish.Ban && _random.Next(8) > 0)
            return;
        // These change too much to happen as often as all else.
        if (wish.Name is "SkipTime" or "Teleport" or "Call" or "ChangeSky" or "Soar" or "SetGod" && _random.Next(12) > 0)
            return;
        _done.Add($"{c.Name}.{wish.Name}({string.Join(", ", with.Select(Told))})");
        try
        {
            wish.Invoke(c, with);
        }
        catch (TargetInvocationException e) when (e.InnerException is ArgumentException or OverflowException)
        {
            // The game itself never asks for that.
        }
    }

    private static readonly Fate[] Fates = Enum.GetValues<Fate>();

    /// <summary>What happens to them without being asked.</summary>
    private void Fall(Session s, ClientSession c)
    {
        if (s.Server.StateOf(c.LocalId) is not { } state)
            return;
        switch (_random.Next(9))
        {
            case 0:
                var fate = One(Fates, Fate.Nothing);
                _done.Add($"{fate} for {c.Name}");
                s.Server.Bring(c.LocalId, fate);
                break;
            case 1:
                var hex = One(Enum.GetValues<Hex>(), Hex.None);
                if (hex != Hex.None)
                    s.Server.Curse(c.LocalId, hex, 3f);
                break;
            case 2 when s.Server.Islands is { All.Count: > 0 } islands:
                var island = One(islands.All.Values, null!);
                var at = new Vector2(Part(island.Shape.Radius * 0.6f), Part(island.Shape.Radius * 0.6f));
                if (!float.IsFinite(island.Shape.GroundAt(at.X, at.Y)))
                    break;
                _done.Add($"{c.Name} to island {island.Id}");
                s.Server.MoveTo(c.LocalId, s.Server.Frames.At(island.Id, s.Server.CurrentTick).ToWorld(new Vector3(at.X, island.Shape.GroundAt(at.X, at.Y) + 0.3f, at.Y)));
                break;
            case 3:
                _done.Add($"{c.Name} learns");
                c.LearnGift(Gift.Roll([], Data.Gifts!, _random.Next));
                break;
            default:
                for (int i = 0; i < 3; i++)
                    c.GiveItem((ushort)_random.Next(Data.Items.Count), _random.Next(1, 12));
                break;
        }
    }

    private void Enter(Session s, string name)
    {
        _done.Add($"{name} comes");
        int peer = _joined++;
        var c = s.Join(name);
        _peers[c] = peer;
    }

    private int _joined;
    private readonly Dictionary<string, string> _were = [];
    private readonly Dictionary<string, PlayerKey> _keys = [];

    private void Leave(Session s)
    {
        // Those who were sent away are gone as well.
        var c = s.Clients.Find(c => c.DisconnectReason != null) ?? One(s.Clients, null!);
        if (c == null)
            return;
        _done.Add($"{c.Name} leaves");
        s.Clients.Remove(c);
        s.Net.ServerEnd.Disconnect(_peers[c], "");
    }

    /// <summary>Something that no real game would send.</summary>
    private void Babble(Session s)
    {
        if (One(s.Clients, null!) is not { } c)
            return;
        var packet = new byte[_random.Next(1, 40)];
        _random.NextBytes(packet);
        packet[0] = (byte)One(Enum.GetValues<MessageType>(), MessageType.Input);
        // Mostly small numbers, so that some of it is about something
        for (int i = 1; i < packet.Length; i++)
            if (_random.Next(3) > 0)
                packet[i] = (byte)_random.Next(4);
        if ((MessageType)packet[0] is MessageType.Hello or MessageType.Prove)
            return;
        _done.Add($"{c.Name} says {(MessageType)packet[0]} {Convert.ToHexString(packet)}");
        s.Net.ServerEnd.RaisePacket(_peers[c], packet);
    }

    /// <summary>A house, two ships and a few animals around where they start.</summary>
    private static void Furnish(Session s, Vector3 start)
    {
        PieceKind Of(string item) => Data.PieceOf(Data.Find(item))!;
        s.Server.AddBuilding(start + new Vector3(6f, 0.4f, 0f), 0.3f, [(Of("wood_foundation"), default), (Of("wood_foundation"), new Place(1, 0, 0)), (Of("wood_wall"), new Place(0, 0, 0)), (Of("chest"), new Place(0, 0, 0, 1))], "ann");
        s.Server.Launch(FleetTests.SmallShip, start + new Vector3(-12f, 3f, 0f), 0.4f, "ann");
        s.Server.Launch(FleetTests.SmallShip, start + new Vector3(0f, 60f, 20f), 0.4f, "ben");
    }

    private void Live(int seed, int ticks)
    {
        _random = new Random(seed);
        _done.Clear();
        string path = Path.Combine(_folder, $"world{seed}.db");
        var land = GatherTests.Land.Starts[0];
        var start = new Vector3(land.X, GatherTests.Land.HeightAt((int)land.X, (int)land.Z) + 0.1f, land.Z);
        uint tick = 1;
        for (int life = 0; life < 2; life++)
        {
            using var store = new SqliteWorldStore(path);
            var s = new Session(start, store, Data, caves: true, tame: false, tick: tick, islands: true, islandSeed: seed, pirates: seed % 3 == 0, keys: true) { Predicts = true, Snow = _ => true };
            _peers.Clear();
            _joined = 0;
            s._keys = _keys;
            var moves = new Dictionary<ClientSession, (float X, float Y, float Yaw, Buttons Buttons, int Left)>();
            s.Control = c =>
            {
                var now = moves.GetValueOrDefault(c);
                if (--now.Left <= 0)
                    now = (_random.Next(-1, 2), _random.Next(-1, 2), Part(3.1f), (Buttons)_random.Next(ushort.MaxValue + 1) & (Buttons)_random.Next(ushort.MaxValue + 1), _random.Next(5, 60));
                moves[c] = now;
                return (now.X, now.Y, now.Yaw, now.Buttons);
            };
            foreach (string name in Names.Take(3))
                Enter(s, name);
            Furnish(s, start);
            for (int i = 0; i < ticks; i++)
            {
                foreach (var c in s.Clients)
                {
                    if (_random.Next(4) == 0)
                        Wish(c);
                    if (_random.Next(150) == 0)
                        Fall(s, c);
                }
                if (_random.Next(300) == 0 || s.Clients.Exists(c => c.DisconnectReason != null))
                    Leave(s);
                if (s.Clients.Count < 4 || s.Clients.Count < 6 && _random.Next(200) == 0)
                    Enter(s, One(Names.Where(n => s.Clients.All(c => c.Name != n)), Names[0]));
                if (_random.Next(40) == 0)
                    Babble(s);
                s.Run(1);
                foreach (var c in s.Clients)
                    if (s.Server.StateOf(c.LocalId) is { } state)
                    {
                        Assert.True(float.IsFinite(state.Position.LengthSquared()) && float.IsFinite(state.Velocity.LengthSquared()) && float.IsFinite(state.Facing), $"{c.Name} is at {state.Position} in {state.Frame} with {state.Velocity}, {state.Flags} {state.Burden} {state.Hex} {state.Gift}, was {_were.GetValueOrDefault(c.Name)}, after {string.Join("; ", _done.Where(d => d.StartsWith(c.Name)).TakeLast(12))}");
                        _were[c.Name] = $"{state.Position} in {state.Frame} {state.Flags} {state.Burden}";
                    }
            }
            s.Server.SaveNow();
            tick = s.Server.CurrentTick;
        }
    }

    [Fact]
    public void Whatever_people_do_the_server_goes_on()
    {
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("CHAOS"), out int r) ? r : 1;
        int first = int.TryParse(Environment.GetEnvironmentVariable("CHAOS_SEED"), out int f) ? f : 1;
        for (int seed = first; seed < first + rounds; seed++)
            try
            {
                Live(seed, 1200);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"seed {seed}: {string.Join("; ", _done.TakeLast(25))}", e);
            }
    }
}
