using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Tunnels dug from cellars, and the stone in their walls.</summary>
public sealed class TunnelTests : IDisposable
{
    private static readonly LandMap Land = GatherTests.Land;
    private static readonly GameData Data = LivingTests.With(("blockHits", "3"), ("maxKg", "600"));
    private static readonly TunnelRules Rules = Data.Tunnels!;
    private static readonly RockCell Stairs = new(-1, 0), First = new(-2, 0);
    private static readonly ushort Stone = Data.Find("stone")!.Index;
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-tunnels").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>A map with a cellar on level ground, where a certain block is a vein.</summary>
    private static (TerrainMap Map, Cellar Cellar) Place(RockCell? vein = null, uint id = 1)
    {
        for (int ring = 90; ring < 700; ring += 3)
            for (int i = 0; i < 60; i++)
            {
                var start = Land.Starts[0];
                int x = (int)(start.X + ring * MathF.Cos(i * MathF.Tau / 60f)), z = (int)(start.Z + ring * MathF.Sin(i * MathF.Tau / 60f));
                if (Land.Starts.Any(s => new Vector2(s.X - x, s.Z - z).Length() < 90f) || (vein is { } v && !Rules.IsVein(new Cellar(id, x, z, 0f), v)))
                    continue;
                var map = new TerrainMap(Land);
                if (map.TryPlaceCellar(id, new Vector3(x, 0f, z), out var c, out _) && Enumerable.Range(-5, 5).All(cx => Enumerable.Range(-2, 5).All(cz =>
                    new RockCell((sbyte)cx, (sbyte)cz) is var cell && (cell.Stays || map.CanDig(c, cell) == RockProblem.None))))
                    return (map, c);
            }
        throw new InvalidOperationException("none");
    }

    /// <summary>A server with that cellar, someone's or nobody's, and players who start in its room or a tunnel.</summary>
    private Session Below(TerrainMap map, Cellar cellar, string? owner, RockCell at, out SqliteWorldStore store, params RockCell[] dug)
    {
        store = new SqliteWorldStore(Path.Combine(_folder, "below.db"));
        var changes = new WorldChanges { LandId = Land.Id };
        foreach (var tile in map.ChangedTiles)
        {
            var w = new PacketWriter(8192);
            map.WritePatch(w, TerrainMap.RectOf(tile));
            changes.Tiles.Add((tile.X, tile.Z, w.Span.ToArray()));
        }
        changes.Cellars.Add(cellar);
        if (owner != null)
            changes.CellarOwners.Add((cellar.Id, owner));
        foreach (var cell in dug)
            changes.Rock.Add(new SavedRock(cellar.Id, cell, null, 0));
        store.Save(changes);
        store.Flush();
        return new Session(In(cellar, at), store, Data);
    }

    private static ClientSession Join(Session s, string name, params string[] tools)
    {
        var c = s.Join(name);
        foreach (string tool in tools)
            c.GiveItem(Data.Find(tool)!.Index, 1);
        s.Run(10);
        return c;
    }

    private static Vector3 In(Cellar c, RockCell cell) => Tunnels.MiddleOf(c, cell) with { Y = c.Height - (cell.InRoom ? Cellar.FloorDepth : Tunnels.FloorDepth) + 0.05f };

    private static bool Solid(IEnumerable<(Vector3 Center, Vector3 Size)> boxes, Vector3 at) =>
        boxes.Any(b => Vector3.Abs(at - b.Center) is var d && d.X < b.Size.X / 2f && d.Y < b.Size.Y / 2f && d.Z < b.Size.Z / 2f);

    [Fact]
    public void Every_tunnel_is_closed_all_around_and_open_where_it_should_be()
    {
        var c = new Cellar(1, 0, 0, 0f);
        var random = new Random(5);
        for (int round = 0; round < 40; round++)
        {
            var dug = new HashSet<RockCell>();
            bool Open(RockCell cell) => cell.InRoom || dug.Contains(cell);
            for (int i = 0; i < 25; i++)
            {
                var from = dug.Append(new RockCell(0, 0)).Append(new RockCell(1, 0)).Append(new RockCell(0, 1)).Append(new RockCell(1, 1)).ElementAt(random.Next(dug.Count + 4));
                int side = random.Next(4);
                var next = from.Next(side);
                if (!next.Stays && !next.InRoom && Tunnels.Joined(from, side, cell => cell == next || Open(cell)))
                    dug.Add(next);
            }
            Assert.NotEmpty(dug);
            var boxes = c.Boxes(dug).Concat(Tunnels.Boxes(c, dug)).ToList();
            foreach (var cell in dug)
            {
                var middle = Tunnels.MiddleOf(c, cell);
                // Room to stand and walk, also on stairs
                for (float x = -1.3f; x <= 1.3f; x += 0.65f)
                    for (float z = -1.3f; z <= 1.3f; z += 0.65f)
                    {
                        var at = middle + new Vector3(x + 0.03f, 0f, z + 0.03f);
                        float floor = Enumerable.Range(0, 80).Select(i => c.Height - Tunnels.FloorDepth - 0.1f + i * 0.05f).First(y => !Solid(boxes, at with { Y = y }));
                        Assert.InRange(c.Height - floor, cell.IsStairs ? Cellar.FloorDepth : Tunnels.FloorDepth - 0.06f, Tunnels.FloorDepth + 0.01f);
                        for (float up = 0f; up < 2.4f; up += 0.2f)
                            Assert.False(Solid(boxes, at with { Y = floor + up }), $"{cell} {x} {z} {up}");
                        Assert.True(Solid(boxes, at with { Y = Tunnels.RoofOf(c, cell) - 0.1f }));
                    }
                for (int side = 0; side < 4; side++)
                {
                    var to = Tunnels.MiddleOf(c, cell.Next(side)) - middle;
                    for (float along = -1.4f; along <= 1.4f; along += 0.4f)
                    {
                        var edge = middle + to * 0.55f + Vector3.Normalize(new Vector3(to.Z, 0f, to.X)) * along;
                        bool joined = Tunnels.Joined(cell, side, Open);
                        Assert.Equal(joined, Tunnels.Joined(cell.Next(side), side ^ 1, Open));
                        // Where stairs begin, the way is higher up.
                        float y = c.Height - (cell.Next(side).InRoom || (cell.IsStairs && cell.Next(side).IsStairs) ? 3f : Tunnels.FloorDepth - 1f);
                        if (!(cell.IsStairs && cell.Next(side).IsStairs))
                            Assert.True(Solid(boxes, edge with { Y = y }) != joined, $"{cell} side {side} along {along}");
                    }
                }
            }
        }
    }

    [Fact]
    public void The_ground_above_a_tunnel_keeps_its_ceiling()
    {
        var (map, c) = Place();
        foreach (var cell in new[] { Stairs, First, new RockCell(-3, 0) })
            Assert.True(map.SetRock(c.Id, cell, RockState.Dug));
        Assert.False(map.SetRock(c.Id, First, new RockState(5)));
        Assert.False(map.SetRock(c.Id, new RockCell(-1, 2), RockState.Dug));
        var above = Tunnels.MiddleOf(c, new RockCell(-3, 0)) with { Y = 0f };
        for (int i = 0; i < 40; i++)
            map.Dig(above, raise: false);
        for (float x = -1.8f; x <= 1.8f; x += 0.2f)
            for (float z = -1.8f; z <= 1.8f; z += 0.2f)
                Assert.True(map.HeightAt(above.X + x, above.Z + z) >= c.Height - Tunnels.CeilingDepth + Tunnels.Wall + 0.55f);
        Assert.True(map.HeightAt(above.X, above.Z) < c.Height - 1f);
        // Nor does a pit beside it lay the wall bare.
        for (int i = 0; i < 40; i++)
            map.Dig(above + new Vector3(0f, 0f, 3.5f), raise: false);
        Assert.True(map.HeightAt(above.X, above.Z + 1.8f) >= c.Height - Tunnels.CeilingDepth + Tunnels.Wall);
        // So no tunnel fits below where it was dug away before.
        var beside = Place();
        var spot = Tunnels.MiddleOf(beside.Cellar, First) with { Y = 0f };
        for (int i = 0; i < 12; i++)
            beside.Map.Dig(spot, raise: false);
        Assert.Equal(RockProblem.TooThin, beside.Map.CanDig(beside.Cellar, First));
    }

    [Fact]
    public void Someone_in_a_tunnel_is_not_lifted_to_the_surface()
    {
        var (map, c) = Place();
        map.SetRock(c.Id, Stairs, RockState.Dug);
        map.SetRock(c.Id, First, RockState.Dug);
        Assert.True(float.IsNaN(map.DiggableHeightAt(In(c, First))));
        Assert.True(float.IsFinite(map.DiggableHeightAt(In(c, First) with { Y = c.Height - 0.5f })));
        Assert.Equal(First, map.Inside(In(c, First))!.Value.Cell);
        Assert.Null(map.Inside(In(c, First) with { Y = c.Height }));
        Assert.Null(map.Inside(In(c, new RockCell(-3, 0))));
        // West from the room there are stairs, and beyond the first tunnel rock again.
        var west = -Vector3.UnitX;
        Assert.Null(map.RockInFront(In(c, First) + west * 0.5f, Vector3.UnitX, 2f));
        Assert.Equal(new RockCell(-3, 0), map.RockInFront(In(c, First), west, 2f)!.Value.Cell);
        Assert.Null(map.RockInFront(In(c, First), west, 1f));
        // Stairs have walls that nobody can dig through.
        Assert.Null(map.RockInFront(In(c, Stairs), Vector3.UnitZ * -1f, 2f));
        Assert.Equal(new RockCell(-1, 1), map.RockInFront(In(c, new RockCell(0, 1)), west, 2f)!.Value.Cell);
        Assert.Null(map.RockInFront(In(c, First) with { Y = c.Height + 0.1f }, west, 2f));
    }

    [Fact]
    public void New_cellars_and_foundations_stay_out_of_tunnels()
    {
        var (map, c) = Place();
        var builds = new BuildingMap(Data.Building);
        builds.Protect(map);
        var foundation = Data.PieceOf(Data.Find("wood_foundation"))!;
        // Right beside the room it leaves space for stairs that may be dug one day.
        var over = Tunnels.MiddleOf(c, Stairs) with { Y = c.Height };
        var site = builds.Snap(foundation, over, 0f, 0, map)!.Value;
        Assert.True(builds.TryOpen(site, out var house));
        Assert.Equal(BuildProblem.None, BuildingMap.Check(house, foundation, site.At, map, out bool shallow));
        Assert.True(shallow);
        var made = builds.Open(1, house.Origin, house.Yaw);
        Assert.True(builds.Add(made, new Piece(1, foundation, site.At) { Shallow = true }));
        Assert.Equal(RockProblem.None, map.CanDig(c, Stairs));
        builds.Remove(1);
        // One from before there were tunnels reaches further down.
        made = builds.Open(1, house.Origin, house.Yaw);
        Assert.True(builds.Add(made, new Piece(2, foundation, site.At)));
        Assert.Equal(RockProblem.BuiltAbove, map.CanDig(c, Stairs));
        builds.Remove(2);
        foreach (var cell in new[] { Stairs, First, new RockCell(-3, 0), new RockCell(-4, 0), new RockCell(-5, 0), new RockCell(-6, 0) })
            map.SetRock(c.Id, cell, RockState.Dug);
        // Its room would be above that tunnel, but the way down into it is not deep enough to touch. One dug lower is.
        var there = Tunnels.MiddleOf(c, new RockCell(-6, 0));
        for (int i = 0; i < 3; i++)
            for (int x = -6; x <= 6; x += 2)
                for (int z = -8; z <= 10; z += 2)
                    map.Dig(there + new Vector3(x, 0f, z), raise: false);
        Assert.False(map.CanPlaceCellar(there - new Vector3(1f, 0f, 8f)));
    }

    [Fact]
    public void People_of_a_cellar_dig_and_strangers_cant()
    {
        var (map, c) = Place(new RockCell(-3, 0));
        var s = Below(map, c, "ann", new RockCell(0, 0), out var store);
        using var _ = store;
        ClientSession ann = Join(s, "Ann", "stone_pick"), ben = Join(s, "Ben", "stone_pick");
        var refused = new List<BuildProblem>();
        ben.BuildRefused += refused.Add;
        var west = Tunnels.MiddleOf(c, Stairs);
        s.Run(120, ben, west);
        Assert.Equal(BuildProblem.Claimed, Assert.Single(refused.Distinct()));
        Assert.Empty(s.Map.DugFrom(c.Id));
        s.Until(() => s.Map.DugFrom(c.Id).Contains(Stairs), ann, west);
        Assert.All(s.Clients, client => Assert.Equal(s.Map.Fingerprint(), client.Terrain!.Fingerprint()));
        Assert.Equal(Rules.BlockStones, s.Objects.Ids.Sum(id => s.Objects.ContentsOf(id) is [var stones] && stones.Item == Stone ? stones.Count : 0));
        s.Server.SaveNow();
        var world = store.Load();
        Assert.Equal(new SavedRock(c.Id, Stairs, null, 0), Assert.Single(world.Rock));
    }

    [Fact]
    public void A_vein_gives_stone_runs_out_and_fills_up_again()
    {
        var vein = new RockCell(-3, 0);
        var (map, c) = Place(vein);
        // Before today, or the server would think that the clock was set back.
        long now = 1_700_000_000;
        var s = Below(map, c, "ann", First, out var store, Stairs, First);
        s.Server.Clock = () => now;
        var ann = Join(s, "Ann", "stone_pick", "stone_pick", "stone_pick");
        var at = Tunnels.MiddleOf(c, vein);
        s.Until(() => ann.Pack.CountOf(Stone) >= 25, ann, at, 3000);
        Assert.InRange(ann.Terrain!.RockAt(c.Id, vein)!.Value.Left!.Value, 7, 8);
        s.Until(() => ann.Pack.KindIn(0) == null, ann, at, 6000);
        ann.Hold(1);
        s.Until(() => ann.Pack.CountOf(Stone) >= Rules.VeinStones || ann.Terrain.RockAt(c.Id, vein)!.Value.Left == 0, ann, at, 12000);
        Assert.Equal(0, (int)ann.Terrain.RockAt(c.Id, vein)!.Value.Left!.Value);
        int had = ann.Pack.CountOf(Stone);
        Assert.Equal(Rules.VeinStones, had);
        s.Run(120, ann, at);
        Assert.Equal(had, ann.Pack.CountOf(Stone));
        // It stays as rock, however empty.
        Assert.DoesNotContain(vein, s.Map.DugFrom(c.Id));
        now += (long)(Rules.VeinDays * 86400 * 0.45);
        s.Run(11 * SimConfig.TickRate);
        Assert.Equal(5, (int)ann.Terrain.RockAt(c.Id, vein)!.Value.Left!.Value);
        s.Server.SaveNow();
        store.Dispose();
        // Also while the server is off
        using var again = new SqliteWorldStore(Path.Combine(_folder, "below.db"));
        var later = new Session(In(c, First), again, Data);
        later.Server.Clock = () => now + (long)(Rules.VeinDays * 86400 * 0.3);
        later.Run(11 * SimConfig.TickRate);
        Assert.Equal(8, (int)later.Map.RockAt(c.Id, vein)!.Value.Left!.Value);
        // A clock that was wrong and is set back doesn't stop it.
        later.Server.Clock = () => now - 100_000_000;
        later.Run(11 * SimConfig.TickRate);
        later.Server.Clock = () => now - 100_000_000 + (long)(Rules.VeinDays * 86400);
        later.Run(11 * SimConfig.TickRate);
        Assert.Equal(10, (int)later.Map.RockAt(c.Id, vein)!.Value.Left!.Value);
    }

    [Fact]
    public void An_abandoned_cellar_is_nobodys_and_whoever_digs_there_takes_it_over()
    {
        var (map, c) = Place();
        // Long before that, those who come by keep it.
        var data = LivingTests.With(("blockHits", "3"), ("idleDays", "0.002"));
        var s = Below(map, c, "ann", new RockCell(0, 0), out var store);
        s.Server.SaveNow();
        store.Dispose();
        using (var second = new SqliteWorldStore(Path.Combine(_folder, "below.db")))
        {
            var t = new Session(In(c, new RockCell(0, 0)), second, data);
            t.Run(130 * SimConfig.TickRate);
            Assert.Equal((c.Id, "ann"), Assert.Single(second.Load().CellarOwners));
            t.Server.SaveNow();
            Assert.InRange(Assert.Single(second.Load().IdleCellars).Seconds, 60, 130);
            var ben = Join(t, "Ben", "stone_pick");
            t.Run(70 * SimConfig.TickRate);
            t.Server.SaveNow();
            Assert.Empty(second.Load().CellarOwners);
            t.Until(() => t.Map.DugFrom(c.Id).Contains(Stairs), ben, Tunnels.MiddleOf(c, Stairs));
            t.Server.SaveNow();
            Assert.Equal((c.Id, "ben"), Assert.Single(second.Load().CellarOwners));
            t.Run(200 * SimConfig.TickRate);
            t.Server.SaveNow();
            Assert.Equal((c.Id, "ben"), Assert.Single(second.Load().CellarOwners));
        }
    }

    [Fact]
    public void A_friend_who_digs_in_an_abandoned_cellar_keeps_it_for_the_house_above()
    {
        var (map, c) = Place(new RockCell(-3, 0));
        var s = Below(map, c, null, First, out var store, Stairs, First);
        using var _ = store;
        var wall = Data.PieceOf(Data.Find("stone_foundation"))!;
        s.Server.AddBuilding(new Vector3(c.X, c.Height + 0.1f, c.Z + 6f), 0f, [(wall, new Place(0, 0, 0))], "ann");
        ClientSession ann = Join(s, "Ann", "stone_pick"), ben = Join(s, "Ben", "stone_pick");
        ann.Greet(ben.LocalId);
        s.Run(10);
        ben.Greet(ann.LocalId);
        s.Run(10);
        ann.Allow("Ben", true);
        s.Run(10);
        s.Until(() => ben.Pack.CountOf(Stone) > 0, ben, Tunnels.MiddleOf(c, new RockCell(-3, 0)));
        s.Server.SaveNow();
        Assert.Equal((c.Id, "ann"), Assert.Single(store.Load().CellarOwners));
    }

    [Fact]
    public void A_stranger_cant_take_over_an_abandoned_cellar_beside_a_house()
    {
        // The vein is far from the house, but the cellar is not.
        var vein = new RockCell(-5, 0);
        var dug = new[] { Stairs, First, new RockCell(-3, 0), new RockCell(-4, 0) };
        var (map, c) = Place(vein);
        var s = Below(map, c, null, dug[^1], out var store, dug);
        using var _ = store;
        s.Server.AddBuilding(new Vector3(c.MaxX + 2f, c.Height + 0.1f, c.Z), 0f, [(Data.PieceOf(Data.Find("stone_foundation"))!, default)], "ann");
        var above = Tunnels.MiddleOf(c, vein) with { Y = c.Height };
        Assert.Empty(s.Server.Builds!.PiecesNear(above, Data.Building.ClaimReach, flat: true));
        ClientSession ben = Join(s, "Ben", "stone_pick"), ann = Join(s, "Ann", "stone_pick");
        var refused = new List<BuildProblem>();
        ben.BuildRefused += refused.Add;
        s.Run(120, ben, Tunnels.MiddleOf(c, vein));
        s.Run(120, ben, Tunnels.MiddleOf(c, new RockCell(-4, 1)));
        Assert.Equal(BuildProblem.Claimed, Assert.Single(refused.Distinct()));
        Assert.Equal(0, ben.Pack.CountOf(Stone));
        s.Server.SaveNow();
        Assert.Empty(store.Load().CellarOwners);
        s.Until(() => ann.Pack.CountOf(Stone) > 0, ann, Tunnels.MiddleOf(c, vein));
        s.Server.SaveNow();
        Assert.Equal((c.Id, "ann"), Assert.Single(store.Load().CellarOwners));
    }

    [Fact]
    public void No_boulder_hangs_into_a_tunnel()
    {
        int found = 0;
        for (int x = -900; x < 900 && found < 3; x += 23)
            for (int z = -900; z < 900 && found < 3; z += 23)
            {
                var map = new TerrainMap(Land);
                if (!map.TryPlaceCellar(1, new Vector3(x, 0f, z), out var c, out _))
                    continue;
                for (sbyte cx = -6; cx <= 7; cx++)
                    for (sbyte cz = 3; cz <= 7; cz++)
                    {
                        var cell = new RockCell(cx, cz);
                        var (middle, size) = Tunnels.SpaceOf(c, cell);
                        var rock = map.Flora.InTile(TerrainMap.TileOf((int)middle.X, (int)middle.Z)).FirstOrDefault(p => p.Kind == PropKind.Rock
                            && MathF.Abs(p.Position.X - middle.X) < 1f && MathF.Abs(p.Position.Z - middle.Z) < 1f && p.Position.Y - p.Radius < middle.Y + size.Y / 2f - 0.3f);
                        if (rock.Kind != PropKind.Rock || rock.Radius == 0f)
                            continue;
                        found++;
                        Assert.NotEqual(RockProblem.None, map.CanDig(c, cell));
                    }
            }
        Assert.True(found > 0);
    }

    [Fact]
    public void News_of_rock_reads_back_as_written()
    {
        var w = new PacketWriter();
        var struck = new StruckInfo(7, null, 0, 0f, null, false, (9, new RockCell(-3, 12)));
        struck.Write(w);
        var r = new PacketReader(w.Span);
        Assert.Equal(struck, StruckInfo.Read(ref r));
        Assert.True(r.Complete);
    }
}
