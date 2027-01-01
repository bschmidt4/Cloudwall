using System.Numerics;
using Cloudwall.Server;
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

/// <summary>Parts of ships that were found: what is better about them, how they are put on and taken off, and what figureheads do.</summary>
public sealed partial class FleetTests
{
    private static readonly Place OnBow = new(0, 0, -1, 0);

    /// <summary>A found part of this kind, and for figureheads one that does this.</summary>
    private static ItemStack Found(string item, ShipDeed deed = ShipDeed.None, int seed = 1, FindGrade grade = FindGrade.Relic)
    {
        var dice = new Dice((uint)seed);
        for (int i = 0; i < 2000; i++)
            if (Find.Roll(Data.Find(item)!, grade, Craftwork.Any(true, ref dice), ref dice) is var find && (deed == ShipDeed.None || (ShipDeed)find.Deed == deed))
                return new ItemStack(Item(item), 1, Find: find);
        throw new InvalidOperationException($"no {item} does {deed}");
    }

    private static (PieceKind Kind, Place At) Built(in ItemStack part, Place at) => (Data.PieceOf(part)!, at);

    /// <summary>The small ship with a pointed bow and a figurehead that does this.</summary>
    private static Ship Figured(Session s, Vector3 at, ShipDeed deed, string owner = "ann", float yaw = 0f)
    {
        var ship = s.Server.Launch([.. Small.Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), (Data.PieceOf(Data.Find("hull_1"))!, new Place(0, 0, -1)), Built(Found("found_figurehead", deed), OnBow)], at, yaw, owner);
        Assert.All(ship.Home.Pieces, p => Assert.True(p.Strength > 0, $"{p.Shape}"));
        ship.Afloat = true;
        return ship;
    }

    [Fact]
    public void Found_parts_are_better_than_plain_ones_and_say_what_they_do()
    {
        foreach (string id in new[] { "found_figurehead", "found_ship_engine", "found_ship_cannon", "found_helm", "found_sail" })
            for (int seed = 1; seed < 40; seed++)
                foreach (var grade in new[] { FindGrade.Odd, FindGrade.Relic, FindGrade.Wonder })
                {
                    var part = Found(id, seed: seed, grade: grade);
                    var (kind, item) = (Data.PieceOf(part)!, Data.KindOf(part));
                    Assert.True(part.Find.Fine && item.Name.Length > 4);
                    Assert.Equal(part, new Piece(1, kind, default).Stack);
                    Assert.Same(kind, Data.PieceOf(part));
                    var plain = kind.Like;
                    switch (kind.Shape)
                    {
                        case PieceShape.Figurehead: Assert.True(item.Part!.Tells.Length > 10); break;
                        case PieceShape.Helm: Assert.True(item.Part!.Turns > 1.1f); break;
                        case PieceShape.Cannon:
                            var (gun, usual) = (Data.GunOf(kind)!, Data.GunOf(plain!)!);
                            Assert.True(gun.Damage / gun.LoadTicks > usual.Damage / usual.LoadTicks);
                            break;
                        default: Assert.True(kind.Push > plain!.Push, $"{item.Name}: {kind.Push}"); break;
                    }
                }
    }

    [Fact]
    public void A_figurehead_only_fits_onto_a_bow_and_there_is_one()
    {
        var hull = Shipyard.Empty(Data.Hulls);
        uint id = 0;
        void Put(string item, Place at)
        {
            Assert.Equal(BuildProblem.None, hull.Fits(Data.PieceOf(Data.Find(item))!, at));
            hull.Add(new Piece(++id, Data.PieceOf(Data.Find(item))!, at));
        }
        Put("keel", default);
        var figure = Data.PieceOf(Found("found_figurehead"))!;
        Assert.Equal(BuildProblem.NeedsProw, hull.Fits(figure, new Place(0, 0, 0)));
        Assert.Equal(BuildProblem.NeedsProw, hull.Fits(figure, OnBow));
        Put("hull_1", new Place(0, 0, -1));
        Assert.Equal(BuildProblem.None, hull.Fits(figure, OnBow));
        Assert.Equal(BuildProblem.NeedsProw, hull.Fits(figure, OnBow with { Turn = 1 }));
        hull.Add(new Piece(++id, figure, OnBow));
        Assert.Equal(BuildProblem.OneFigurehead, hull.Fits(figure, OnBow));
        // Without the bow it falls.
        var prow = hull.Pieces.Single(p => p.Shape == PieceShape.Prow);
        Assert.Contains(hull.HeldUpBy(prow), p => p.Shape == PieceShape.Figurehead);
    }

    [Fact]
    public void A_part_goes_from_hand_or_shoulder_onto_the_ship_and_back_the_same_as_it_was()
    {
        var s = Sky();
        var ship = Launch(s, High);
        var ann = Aboard(s, ship, "ann", Behind);
        ann.GiveItem(Item("stone_hammer"), 1);
        s.Run(6);
        Holds(s, ann, ToolKind.Hammer);
        var helm = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Helm);
        ann.TakeDown(helm.Id);
        s.Run(8);
        ann.PutDown();
        s.Run(8);
        Assert.False(ship.Shape.Helm);
        float before = Data.Ships!.Spin(ship.Shape);
        // A wheel is small.
        var wheel = Found("found_helm");
        ann.GiveItem(wheel.Item, 1, find: wheel.Find);
        s.Run(6);
        ann.Hold(ann.Pack.Slots.ToList().FindIndex(i => i.Item == wheel.Item));
        s.Run(6);
        ann.Place(new Site(ship.Home.Id, helm.At), fromHand: true);
        s.Run(8);
        Assert.Empty(_refused[ann]);
        Assert.Equal(0, ann.Pack.CountOf(wheel.Item));
        var up = ship.Home.Pieces.Single(p => p.Shape == PieceShape.Helm);
        Assert.Equal(wheel, up.Stack);
        Assert.Equal(wheel, ann.FindPiece(up.Id)!.Value.Piece.Stack);
        Assert.True(Data.Ships!.Spin(ship.Shape) > before * 1.1f);
        Holds(s, ann, ToolKind.Hammer);
        ann.TakeDown(up.Id, apart: true);
        s.Run(8);
        Assert.Empty(_refused[ann]);
        Assert.Equal(wheel, ann.Pack.Slots.First(i => i.Item == wheel.Item));
        // An engine is not.
        var engine = Found("found_ship_engine");
        ann.GiveItem(engine.Item, 1, find: engine.Find);
        s.Run(6);
        Assert.Equal(engine, ann.OnShoulder);
        // Not where she stands.
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Run(8);
        ann.Place(new Site(ship.Home.Id, helm.At));
        s.Run(8);
        Assert.Empty(_refused[ann]);
        up = ship.Home.Pieces.Single(p => p.Stack == engine);
        Assert.True(up.Kind.Push > up.Kind.Like!.Push);
        Holds(s, ann, ToolKind.Hammer);
        ann.TakeDown(up.Id);
        s.Run(8);
        Assert.Equal(engine, ann.OnShoulder);
        ann.PutDown();
        s.Run(30);
        Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id)?.Contains(engine) == true);
    }

    [Fact]
    public void Shot_off_it_drops_whole_and_it_is_still_on_the_ship_after_a_restart()
    {
        string path = Path.Combine(_folder, "parts.db");
        var figure = Found("found_figurehead", ShipDeed.Thunder);
        var sail = Found("found_sail");
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Start, store, Data, clock: () => 1_000_000);
            var ship = s.Server.Launch([.. Small.Where(p => p.Item != "sail").Select(p => (Data.PieceOf(Data.Find(p.Item))!, p.At)), (Data.PieceOf(Data.Find("hull_1"))!, new Place(0, 0, -1)), Built(figure, OnBow), Built(sail, new Place(-1, 0, 2))], High, 0f, "ann");
            s.Run(30);
            s.Server.SaveNow();
            store.Flush();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = new Session(Start, store, Data, clock: () => 1_000_000);
            var ship = Assert.Single(s.Server.Ships.Values);
            Assert.Equal(figure, ship.Home.Pieces.Single(p => p.Shape == PieceShape.Figurehead).Stack);
            var up = ship.Home.Pieces.Single(p => p.Stack == sail);
            s.Server.StrikePiece(up.Id, 100_000f);
            s.Run(2);
            Assert.DoesNotContain(ship.Home.Pieces, p => p.Id == up.Id);
            Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id)?.Contains(sail) == true);
            s.Server.StrikePiece(ship.Home.Pieces.Single(p => p.Shape == PieceShape.Prow).Id, 100_000f);
            s.Run(2);
            Assert.Contains(s.Objects.Ids, id => s.Objects.ContentsOf(id)?.Contains(figure) == true);
            store.Flush();
        }
    }

    /// <summary>Ann at the helm of a ship with such a figurehead, and what she hears of it.</summary>
    private (Session S, Ship Ship, ClientSession Ann, List<FigureInfo> Heard) Helmed(ShipDeed deed, Vector3? at = null)
    {
        var s = Sky();
        var ship = Figured(s, at ?? High, deed);
        var ann = Captain(s, ship);
        ship.Tied = -1;
        var heard = new List<FigureInfo>();
        ann.FigureWoke += heard.Add;
        s.Run(10);
        return (s, ship, ann, heard);
    }

    [Fact]
    public void Whoever_steers_wakes_it_and_then_it_rests_wherever_it_hangs()
    {
        var (s, ship, ann, heard) = Helmed(ShipDeed.Lunge);
        var ben = Aboard(s, ship, "ben", new(3f, 0.05f, 2f));
        var told = new List<FigureInfo>();
        ben.FigureWoke += told.Add;
        ben.WakeFigure();
        s.Run(6);
        Assert.Empty(heard);
        ann.WakeFigure();
        s.Run(6);
        Assert.Equal([ShipDeed.Lunge], heard.Select(h => h.Deed));
        Assert.Equal(heard, told);
        s.Run(80);
        Assert.True(Ahead(s, ship) > Data.Ships!.TopSpeed, $"only {Ahead(s, ship)} m/s");
        ann.WakeFigure();
        s.Run(6);
        Assert.Equal(2, heard.Count);
        Assert.True(heard[1] is { Seconds: 0f, Rest: > 30f and < 45f });
        Assert.Single(told);
        s.Run((int)(heard[1].Rest * SimConfig.TickRate) + 5);
        ann.WakeFigure();
        s.Run(6);
        Assert.True(heard.Count == 3 && heard[2].Seconds > 0f);
    }

    [Fact]
    public void One_leaps_one_wards_and_one_mends()
    {
        var (s, ship, ann, _) = Helmed(ShipDeed.Leap);
        float high = Now(s, ship).Middle.Y;
        ann.WakeFigure();
        s.Run(75);
        Assert.True(Now(s, ship).Middle.Y > high + 9f, $"only {Now(s, ship).Middle.Y - high} m");
        (s, ship, ann, _) = Helmed(ShipDeed.Ward);
        var floors = ship.Home.Pieces.Where(p => p.Shape == PieceShape.Floor).ToList();
        s.Server.StrikePiece(floors[0].Id, 60f);
        ann.WakeFigure();
        s.Run(6);
        s.Server.StrikePiece(floors[1].Id, 60f);
        Assert.Equal(s.Server.WornOf(floors[0].Id) * 0.25, s.Server.WornOf(floors[1].Id), 0.001);
        (s, ship, ann, _) = Helmed(ShipDeed.Mend);
        floors = [.. ship.Home.Pieces.Where(p => p.Shape == PieceShape.Floor)];
        s.Server.StrikePiece(floors[0].Id, 60f);
        double worn = s.Server.WornOf(floors[0].Id);
        ann.WakeFigure();
        s.Run(6);
        Assert.InRange(s.Server.WornOf(floors[0].Id), 0.0, worn * 0.55);
    }

    [Fact]
    public void Others_are_struck_shoved_and_burned_but_not_near_where_people_arrive()
    {
        foreach (var deed in new[] { ShipDeed.Thunder, ShipDeed.Shout, ShipDeed.Breath })
        {
            var s = Wild();
            var (at, away) = Beyond(s, 500f);
            var ship = Figured(s, at, deed);
            // Its bow points to -Z.
            var other = Launch(s, at - new Vector3(0f, 0f, 34f), "ben");
            var friend = Launch(s, at + away * 30f, "ann");
            other.Tied = friend.Tied = -1;
            other.Afloat = friend.Afloat = true;
            var ann = Captain(s, ship);
            ship.Tied = -1;
            var heard = new List<FigureInfo>();
            ann.FigureWoke += heard.Add;
            double Worn(Ship of) => of.Home.Pieces.Sum(p => s.Server.WornOf(p.Id)) + (Small.Length - of.Home.Pieces.Count(p => p.Shape is not (PieceShape.Prow or PieceShape.Figurehead)));
            float gap = Apart(s, ship, other);
            ann.WakeFigure();
            s.Run(150);
            Assert.Equal(deed, Assert.Single(heard).Deed);
            if (deed == ShipDeed.Shout)
                Assert.True(Apart(s, ship, other) > gap + 8f, $"{gap} m before, {Apart(s, ship, other)} after");
            else
                Assert.True(Worn(other) > 0.3, $"{deed} did {Worn(other)}");
            Assert.Equal(0.0, Worn(friend));
            Assert.Equal(0.0, Worn(ship));
            var arrival = s.Map.Land.Starts[0];
            var (near, _, bea, silent) = Helmed(deed, new Vector3(arrival.X, 90f, arrival.Z));
            bea.WakeFigure();
            near.Run(6);
            Assert.Empty(silent);
            Assert.Contains(BuildProblem.NearArrivals, _refused[bea]);
        }
    }

    [Fact]
    public void Pirates_lose_sight_of_a_ship_in_fog()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 500f);
        var ship = Figured(s, at, ShipDeed.Cloak);
        ship.Tied = -1;
        s.Server.Fill(Part(ship, PieceShape.Chest), new ItemStack(Item("sky_iron"), 20));
        var ann = Sailor(s, ship, "ann", Behind);
        s.Run(20);
        ann.UsePiece(Part(ship, PieceShape.Helm));
        var pirates = s.Server.AddPirates(at + away * 160f, 0f)!;
        s.Run(60);
        Assert.Equal(ship.Id, s.Server.PreyOf(pirates.Id));
        ann.WakeFigure();
        for (int i = 0; i < 10; i++)
        {
            s.Run(30);
            Assert.Equal(0, s.Server.PreyOf(pirates.Id));
        }
        Assert.Contains(PirateNews.GaveUp, _told[ann]);
    }

    [Fact]
    public void Some_pirates_have_such_parts_themselves_and_their_ships_still_fly()
    {
        var s = Wild();
        var dice = new Dice(7);
        int figures = 0, parts = 0, all = 0;
        foreach (string name in new[] { "sloop", "brig", "frigate", "galleon" })
            for (int i = 0; i < 50; i++)
            {
                var plan = PirateFleet.PiecesOf(name, Data).ToList();
                var with = GameServer.WithFinds(Data, plan, ref dice);
                var hull = Shipyard.Empty(Data.Hulls);
                uint id = 0;
                foreach (var (kind, at) in with)
                    hull.Add(new Piece(++id, kind, at));
                Assert.All(hull.Pieces, p => Assert.True(p.Strength > 0, $"{p.Shape} of a {name}"));
                Assert.Equal(with.Count, hull.Pieces.Count);
                figures += hull.Pieces.Count(p => p.Shape == PieceShape.Figurehead);
                parts += hull.Pieces.Count(p => p.Kind.Find.Made);
                all++;
                var shape = ShipShape.Of(hull);
                Assert.True(shape.LiftGrams > shape.Grams);
            }
        Assert.InRange((float)figures / all, 0.25f, 0.6f);
        Assert.True(parts > figures + all / 4);
    }

    [Fact]
    public void Wrecks_lie_on_islands_and_what_is_good_on_them_can_be_taken()
    {
        int spots = 0;
        for (int seed = 1; seed <= 3; seed++)
        {
            var s = new Session(Start, null, Data, islands: true, islandSeed: seed) { Predicts = true };
            var ann = Enter(s, "ann");
            ann.GiveItem(Item("stone_hammer"), 1);
            _refused[ann] = [];
            ann.BuildRefused += _refused[ann].Add;
            s.Run(10);
            foreach (var island in s.Server.Islands!.All.Values.ToList())
            {
                if (s.Server.AddWreck(island.Id) is not { } wreck)
                    continue;
                spots++;
                Assert.Equal((int)island.Id, wreck.Tied);
                Assert.All(wreck.Home.Pieces, p => Assert.True(p.Strength > 0, $"{p.Shape} at {p.At}"));
                var good = wreck.Home.Pieces.Single(p => p.Kind.Find.Made);
                Assert.All(wreck.Home.Pieces, p => Assert.True(p == good || s.Server.WornOf(p.Id) > 0.4));
                s.Run(5);
                var on = Now(s, wreck);
                Assert.Equal(island.Frame.VelocityAt(s.Server.CurrentTick), on.Speed);
                if (spots > 4)
                    continue;
                s.Server.PutAboard(ann.LocalId, wreck.Id, wreck.Home.MiddleOf(good) with { Y = 0.1f } + new Vector3(0f, 0f, good.Shape == PieceShape.Figurehead ? 2.5f : 1.3f));
                s.Run(20);
                Holds(s, ann, ToolKind.Hammer);
                _refused[ann].Clear();
                // The rest of it is not hers.
                ann.TakeDown(wreck.Home.Pieces.First(p => !p.Kind.Find.Made && p.Shape == PieceShape.Floor).Id);
                s.Run(8);
                Assert.Equal([BuildProblem.Private], _refused[ann]);
                ann.TakeDown(good.Id);
                s.Run(8);
                Assert.True(_refused[ann].Count == 1, $"seed {seed}, {good.Shape}: {string.Join(" ", _refused[ann])}");
                Assert.True(ann.OnShoulder == good.Stack || ann.Pack.Slots.Contains(good.Stack));
                if (ann.Shoulder != null)
                    ann.PutDown();
                s.Run(8);
            }
        }
        Assert.True(spots > 6, $"only {spots} islands had room");
    }

    [Fact]
    public void A_trader_who_has_one_sells_it_as_it_is()
    {
        var s = Wild();
        for (int i = 0; i < 30; i++)
        {
            var part = s.Server.RarePart();
            Assert.True(part.Find.Fine && !Data.Items[part.Item].Large && Data.PieceOf(part) != null);
            var w = new PacketWriter();
            new ShopView(1, ShopKind.Stall, 3, new ObjectPose(Vector3.Zero, Quaternion.Identity), ShopPhase.Open, default, 20, [new ShopLot(2, part, 90)], null, default, default, [], [], null).Write(w);
            var r = new PacketReader(w.Span);
            var read = ShopView.Read(ref r, Data)!;
            Assert.Equal((part, ShopKind.Stall, (ushort)3), (read.Lots[0].Item, read.Kind, read.Frame));
            Assert.True(r.Complete);
        }
    }
}
