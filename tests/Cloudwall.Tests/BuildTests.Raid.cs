using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Breaking into what others built.</summary>
public sealed partial class BuildTests
{
    private static readonly Vector3 Field = CombatTests.Field;
    /// <summary>Few swings are enough here.</summary>
    private static readonly GameData Soft = LivingTests.With(("wood", "20"), ("stone", "100"), ("awayMinutes", "1"));

    /// <summary>A wall right in front of whoever stands on the field, with a floor behind it and a roof on top.</summary>
    private static void House(Session s, string owner, string material = "wood", GameData? data = null)
    {
        PieceKind Of(string shape) => (data ?? Soft).PieceOf((data ?? Soft).Find($"{material}_{shape}"))!;
        s.Server.AddBuilding(Field + new Vector3(-1.5f, 0.2f, -5f), 0f,
            [(Of("foundation"), new Place(0, 0, 0)), (Of("wall"), new Place(0, 0, 1)), (Of("floor"), new Place(0, 1, 0))], owner);
        s.Run(40);
    }

    private static Piece? The(ClientSession c, PieceShape shape) => c.Builds!.Buildings.Values.SelectMany(b => b.Pieces).SingleOrDefault(p => p.Shape == shape);
    private static ClientSession Raider(Session s, string name, params string[] things)
    {
        var c = s.Join(name);
        foreach (string item in things)
            c.GiveItem(Soft.Find(item)!.Index, 1);
        s.Run(10);
        return c;
    }

    private static readonly Vector3 AtWall = Field + new Vector3(0f, 0f, -2f);
    /// <summary>As many swings as someone manages in this many seconds.</summary>
    private static double Struck(Session s, ClientSession c, uint piece, int seconds = 4)
    {
        double before = s.Server.WornOf(piece);
        s.Run(seconds * SimConfig.TickRate, c, AtWall);
        return s.Server.WornOf(piece) - before;
    }

    [Fact]
    public void A_box_knows_where_a_line_meets_it()
    {
        var box = new SolidBox(new(0f, 1f, 0f), new(2f, 2f, 0.2f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f));
        Assert.Equal(0.49f, box.Meets(new(-5f, 1f, 0f), new(5f, 1f, 0f))!.Value, 0.001f);
        Assert.Null(box.Meets(new(-5f, 2.1f, 0f), new(5f, 2.1f, 0f)));
        Assert.Null(box.Meets(new(-5f, 1f, 0f), new(-1f, 1f, 0f)));
        Assert.Equal(0f, box.Meets(new(0f, 1f, 0f), new(5f, 1f, 0f)));
        Assert.True(Vector3.Distance(new(-0.1f, 1f, 1f), box.Nearest(new(-3f, 1f, 4f))) < 0.001f);
    }

    [Fact]
    public void An_axe_breaks_a_wooden_wall_of_someone_else_with_all_it_held_up()
    {
        var s = new Session(Field, data: Soft);
        ClientSession ann = Raider(s, "Ann", "stone_axe"), ben = Raider(s, "Ben", "stone_axe", "stone_pick", "stone_sword");
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0.6f, 0f, 0f));
        House(s, "ann");
        uint wall = The(ben, PieceShape.Wall)!.Id;
        var heard = new List<(uint By, uint Piece, float Worn, bool Tough)>();
        ann.PieceStruck += (by, piece, worn, tough) => heard.Add((by, piece, worn, tough));
        // Ann's own wall takes no harm from her, and nothing but an axe cuts wood.
        Assert.Equal(0.0, Struck(s, ann, wall), 0.0001);
        ben.Hold(1);
        s.Run(5);
        Assert.Equal(0.0, Struck(s, ben, wall), 0.0001);
        ben.Hold(2);
        s.Run(5);
        Assert.Equal(0.0, Struck(s, ben, wall), 0.0001);
        Assert.Empty(heard);
        ben.Hold(0);
        s.Run(5);
        // Two swings a second, of which each takes a twentieth.
        Assert.InRange(Struck(s, ben, wall), 0.34, 0.46);
        Assert.All(heard, h => Assert.Equal((ben.LocalId, wall, false), (h.By, h.Piece, h.Tough)));
        Assert.True(ben.Pack.Slots[0].Wear >= heard.Count);
        s.Until(() => The(ben, PieceShape.Wall) == null, ben, AtWall);
        Assert.Null(The(ann, PieceShape.Floor));
        Assert.NotNull(The(ann, PieceShape.Foundation));
        Assert.Equal(1f, heard[^1].Worn);
    }

    [Fact]
    public void Stone_takes_a_pick_and_far_longer()
    {
        var s = new Session(Field, data: Soft);
        ClientSession ann = Raider(s, "Ann"), ben = Raider(s, "Ben", "stone_axe", "stone_pick");
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(3f, 0f, 3f));
        House(s, "ann", "stone");
        uint wall = The(ben, PieceShape.Wall)!.Id;
        Assert.Equal(0.0, Struck(s, ben, wall), 0.0001);
        ben.Hold(1);
        s.Run(5);
        Assert.InRange(Struck(s, ben, wall), 0.06, 0.1);
    }

    [Fact]
    public void What_was_just_hit_cannot_be_repaired_and_never_comes_back_whole()
    {
        var s = new Session(Field, data: Soft);
        ClientSession ann = Raider(s, "Ann", "stone_hammer", "plank", "plank", "plank", "plank"), ben = Raider(s, "Ben", "stone_axe");
        House(s, "ann");
        uint wall = The(ben, PieceShape.Wall)!.Id;
        Struck(s, ben, wall);
        double worn = s.Server.WornOf(wall);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.Mend(wall);
        s.Run(10);
        Assert.Equal([BuildProblem.JustHit], refused);
        Assert.Equal(worn, s.Server.WornOf(wall), 0.001);
        // It was built only just now, so an undamaged one would come back.
        ann.TakeDown(The(ann, PieceShape.Floor)!.Id);
        s.Run(10);
        Assert.Equal(1, ann.Pack.CountOf(Soft.Find("wood_floor")!.Index));
        s.Run(60 * SimConfig.TickRate);
        ann.Mend(wall);
        s.Run(10);
        Assert.Equal(0.0, s.Server.WornOf(wall), 0.001);
        Struck(s, ben, wall);
        refused.Clear();
        ann.TakeDown(wall);
        s.Run(10);
        Assert.Equal([BuildProblem.JustHit], refused);
        s.Run(60 * SimConfig.TickRate);
        ann.TakeDown(wall);
        s.Run(10);
        Assert.Null(The(ann, PieceShape.Wall));
        Assert.Equal(0, ann.Pack.CountOf(Soft.Find("wood_wall")!.Index));
    }

    [Fact]
    public void A_hole_that_was_just_broken_cannot_be_closed_at_once()
    {
        var s = new Session(Field, data: Soft);
        var ann = Raider(s, "Ann", "wood_wall");
        House(s, "ann");
        var wall = The(ann, PieceShape.Wall)!;
        uint house = s.Server.Builds!.Buildings.Keys.Single();
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        s.Server.StrikePiece(wall.Id, 1000f);
        s.Run(10);
        Assert.Null(The(ann, PieceShape.Wall));
        ann.PlaceBrought(new Site(house, wall.At));
        s.Run(10);
        Assert.Equal([BuildProblem.JustHit], refused);
        Assert.Equal(1, ann.Pack.CountOf(Soft.Find("wood_wall")!.Index));
        s.Run(60 * SimConfig.TickRate);
        ann.PlaceBrought(new Site(house, wall.At));
        s.Run(10);
        Assert.NotNull(The(ann, PieceShape.Wall));
    }

    [Fact]
    public void Nothing_that_was_just_hit_can_be_replaced_by_taking_down_what_holds_it_up()
    {
        var s = new Session(Field, data: Soft);
        ClientSession ann = Raider(s, "Ann", "stone_hammer"), ben = Raider(s, "Ben", "stone_axe");
        PieceKind Of(string item) => Soft.PieceOf(Soft.Find(item))!;
        s.Server.AddBuilding(Field + new Vector3(-1.5f, 0.2f, -5f), 0f,
            [(Of("wood_foundation"), new Place(0, 0, 0)), (Of("wood_doorway"), new Place(0, 0, 1)), (Of("wood_door"), new Place(0, 0, 1))], "ann");
        s.Run(40);
        uint door = The(ben, PieceShape.Door)!.Id, doorway = The(ben, PieceShape.Doorway)!.Id;
        s.Run(SimConfig.TickRate, ben, AtWall);
        Assert.True(s.Server.WornOf(door) > 0);
        Assert.Equal(0, s.Server.WornOf(doorway), 0.0001);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.TakeDown(doorway);
        s.Run(10);
        Assert.Equal([BuildProblem.JustHit], refused);
        Assert.NotNull(The(ann, PieceShape.Door));
        s.Run(60 * SimConfig.TickRate);
        ann.TakeDown(doorway);
        s.Run(10);
        Assert.Null(The(ann, PieceShape.Door));
    }

    [Fact]
    public void Nobody_breaks_into_anything_from_where_they_cannot_be_hurt()
    {
        var place = Start with { Y = Start.Y + 0.1f };
        var s = new Session(place, data: Soft);
        var ben = Raider(s, "Ben", "stone_axe");
        s.Server.AddBuilding(place + new Vector3(-1.5f, 0.2f, -5f), 0f, [(Soft.PieceOf(Soft.Find("wood_foundation"))!, new Place(0, 0, 0)), (Soft.PieceOf(Soft.Find("wood_wall"))!, new Place(0, 0, 1))], "ann");
        s.Run(40);
        var refused = new List<BuildProblem>();
        ben.BuildRefused += refused.Add;
        s.Run(3 * SimConfig.TickRate, ben, place + new Vector3(0f, 0f, -2f));
        Assert.Equal(0, s.Server.WornOf(The(ben, PieceShape.Wall)!.Id), 0.0001);
        Assert.Equal([BuildProblem.NearArrivals], refused);
        Assert.Equal(0, ben.Pack.Slots[0].Wear);
    }

    [Fact]
    public void Whoever_comes_near_sees_a_charge_that_already_burns()
    {
        var s = new Session(Field, data: LivingTests.Real);
        var ben = Raider(s, "Ben", "powder_charge");
        var ann = s.Join("Ann");
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0f, -230f));
        s.Run(10);
        var seen = new List<float>();
        ann.ChargeSet += (_, _, seconds) => seen.Add(seconds);
        ben.SetCharge(0, Field + new Vector3(0f, 0.8f, -1f));
        s.Run(90);
        Assert.Empty(seen);
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(5f, 0f, 0f));
        s.Run(20);
        Assert.InRange(Assert.Single(seen), 4f, 5.1f);
    }

    private static void Leave(Session s, ClientSession c, int peer)
    {
        s.Clients.Remove(c);
        s.Net.ServerEnd.Disconnect(peer, "");
        s.Run(5);
    }

    [Fact]
    public void A_base_gets_tougher_once_its_owners_are_away_but_not_in_the_middle_of_a_raid()
    {
        var s = new Session(Field, data: Soft);
        ClientSession ann = Raider(s, "Ann"), ben = Raider(s, "Ben", "stone_axe", "stone_axe");
        House(s, "ann", data: LivingTests.With(("wood", "20")));
        uint foundation = The(ben, PieceShape.Foundation)!.Id, wall = The(ben, PieceShape.Wall)!.Id;
        double normal = Struck(s, ben, wall, 2);
        Leave(s, ann, 0);
        // Hitting it now and then keeps it as it was.
        for (int i = 0; i < 3; i++)
        {
            s.Run(40 * SimConfig.TickRate);
            Assert.InRange(Struck(s, ben, wall, 1), 0.04, 0.16);
        }
        Assert.True(s.Server.WornOf(wall) > normal + 0.14);
        s.Run(61 * SimConfig.TickRate);
        var tough = new List<bool>();
        ben.PieceStruck += (_, _, _, t) => tough.Add(t);
        double away = Struck(s, ben, wall, 2);
        Assert.InRange(away, normal * 0.15, normal * 0.27);
        // That it is hit now doesn't change anything until she is back.
        Assert.InRange(Struck(s, ben, wall, 2), normal * 0.1, normal * 0.27);
        Assert.All(tough, Assert.True);
        ann = Raider(s, "Ann");
        tough.Clear();
        Struck(s, ben, wall, 1);
        Assert.All(tough, Assert.False);
        Assert.NotEmpty(tough);
        Assert.Equal(0.0, s.Server.WornOf(foundation), 0.001);
    }

    [Fact]
    public void Anyone_of_the_clan_is_enough_to_look_after_a_base_and_after_a_restart_nobody_has_been_there()
    {
        string file = Path.Combine(_folder, "raid.db");
        double worn;
        using (var store = new SqliteWorldStore(file))
        {
            var s = new Session(Field, store, Soft);
            ClientSession ann = Raider(s, "Ann"), cat = Raider(s, "Cat"), ben = Raider(s, "Ben", "stone_axe");
            Unite(s, ann, cat);
            House(s, "ann");
            Leave(s, ann, 0);
            s.Run(70 * SimConfig.TickRate);
            var tough = new List<bool>();
            ben.PieceStruck += (_, _, _, t) => tough.Add(t);
            uint wall = The(ben, PieceShape.Wall)!.Id;
            Struck(s, ben, wall, 1);
            Assert.All(tough, Assert.False);
            Leave(s, cat, 1);
            s.Run(70 * SimConfig.TickRate);
            tough.Clear();
            Struck(s, ben, wall, 1);
            Assert.All(tough, Assert.True);
            Assert.NotEmpty(tough);
            worn = s.Server.WornOf(wall);
            s.Server.SaveNow();
        }
        using var saved = new SqliteWorldStore(file);
        var again = new Session(Field, saved, Soft);
        var back = Raider(again, "Ben");
        uint same = The(back, PieceShape.Wall)!.Id;
        Assert.Equal(worn, again.Server.WornOf(same), 0.001);
        var after = new List<bool>();
        back.PieceStruck += (_, _, _, t) => after.Add(t);
        Struck(again, back, same, 1);
        Assert.All(after, Assert.True);
        Assert.NotEmpty(after);
    }

    [Fact]
    public void Leaving_a_clan_or_a_restart_makes_nothing_tougher_in_the_middle_of_a_raid()
    {
        string file = Path.Combine(_folder, "raid2.db");
        var tough = new List<bool>();
        using (var store = new SqliteWorldStore(file))
        {
            var s = new Session(Field, store, Soft);
            ClientSession ann = Raider(s, "Ann"), cat = Raider(s, "Cat"), ben = Raider(s, "Ben", "stone_axe");
            Unite(s, ann, cat);
            House(s, "ann");
            Leave(s, ann, 0);
            s.Run(70 * SimConfig.TickRate);
            ben.PieceStruck += (_, _, _, t) => tough.Add(t);
            Ask(s, cat, ClanWish.Leave);
            Assert.Null(cat.Clan);
            Struck(s, ben, The(ben, PieceShape.Wall)!.Id, 1);
            Assert.NotEmpty(tough);
            Assert.All(tough, Assert.False);
            s.Server.SaveNow();
        }
        using var saved = new SqliteWorldStore(file);
        var again = new Session(Field, saved, Soft);
        var back = Raider(again, "Ben");
        tough.Clear();
        back.PieceStruck += (_, _, _, t) => tough.Add(t);
        Struck(again, back, The(back, PieceShape.Wall)!.Id, 1);
        Assert.NotEmpty(tough);
        Assert.All(tough, Assert.False);
        again.Run(62 * SimConfig.TickRate);
        tough.Clear();
        Struck(again, back, The(back, PieceShape.Wall)!.Id, 1);
        Assert.All(tough, Assert.True);
        Assert.NotEmpty(tough);
    }

    // --- Fire powder ----------------------------------------------------------------------------

    private static void Give(Session s, ClientSession c, string item, int count)
    {
        c.GiveItem(Soft.Find(item)!.Index, count);
        s.Run(5);
    }

    [Fact]
    public void A_charge_breaks_wood_at_once_and_stone_after_several()
    {
        foreach (string material in new[] { "wood", "stone" })
        {
            var s = new Session(Field, data: LivingTests.Real);
            ClientSession ann = Raider(s, "Ann"), ben = Raider(s, "Ben");
            House(s, "ann", material, LivingTests.Real);
            Give(s, ben, "powder_charge", 5);
            s.Server.MoveTo(ann.LocalId, Field + new Vector3(30f, 0f, 0f));
            uint wall = The(ben, PieceShape.Wall)!.Id;
            var set = new List<Vector3>();
            var blasts = new List<uint>();
            ann.ChargeSet += (_, at, seconds) => { set.Add(at); Assert.Equal(8f, seconds); };
            ann.Blast += (id, _) => blasts.Add(id);
            for (int i = 1; i <= 4; i++)
            {
                s.Server.MoveTo(ben.LocalId, Field);
                s.Run(3);
                ben.SetCharge(0, AtWall + new Vector3(0f, 0.8f, 0.3f));
                s.Run(5);
                Assert.Equal(i, set.Count);
                Assert.Equal(5 - i, ben.Pack.CountOf(Soft.Find("powder_charge")!.Index));
                s.Server.MoveTo(ben.LocalId, Field + new Vector3(0f, 0f, 20f));
                s.Run(7 * SimConfig.TickRate);
                Assert.Equal(i - 1, blasts.Count);
                s.Run(2 * SimConfig.TickRate);
                Assert.Equal(i, blasts.Count);
                if (material == "wood")
                {
                    Assert.Null(The(ben, PieceShape.Wall));
                    break;
                }
                if (i < 4)
                    Assert.Equal(0.25 * i, s.Server.WornOf(wall), 0.01);
                else
                    Assert.Null(The(ben, PieceShape.Wall));
            }
            // The ground floor is far tougher.
            Assert.NotNull(The(ben, PieceShape.Foundation));
            Assert.Equal(100, ben.Vitals!.Value.Health);
        }
    }

    [Fact]
    public void A_charge_hurts_whoever_is_near_but_not_behind_a_wall()
    {
        var s = new Session(Field, data: LivingTests.Real);
        ClientSession ann = Raider(s, "Ann"), ben = Raider(s, "Ben"), cat = Raider(s, "Cat"), dan = Raider(s, "Dan");
        Give(s, ben, "powder_charge", 2);
        s.Server.MoveTo(ben.LocalId, Field);
        ben.SetCharge(0, Field + new Vector3(0f, 0.8f, -0.5f));
        s.Run(5);
        var causes = new List<(DeathCause, string)>();
        ann.Died += (cause, by) => causes.Add((cause, by));
        s.Server.MoveTo(ann.LocalId, Field + new Vector3(0f, 0f, -1f));
        s.Server.MoveTo(ben.LocalId, Field + new Vector3(0f, 0f, 2.8f));
        s.Server.MoveTo(cat.LocalId, Field + new Vector3(0f, 0f, 5f));
        // A wall protects Dan, although he is just as near as Ann.
        s.Server.MoveTo(dan.LocalId, Field + new Vector3(-1.5f, 0f, -0.5f));
        s.Wall = (from, to) => MathF.Min(from.X, to.X) < -1f && MathF.Max(from.X, to.X) > -1f;
        s.Run(8 * SimConfig.TickRate + 5);
        Assert.Equal([(DeathCause.Blast, "")], causes);
        Assert.InRange(ben.Vitals!.Value.Health, 30, 90);
        Assert.Equal(100, cat.Vitals!.Value.Health);
        Assert.Equal(100, dan.Vitals!.Value.Health);
    }

    [Fact]
    public void Charges_nearby_go_off_together()
    {
        var s = new Session(Field, data: LivingTests.Real);
        var ben = Raider(s, "Ben");
        Give(s, ben, "powder_charge", 3);
        var blasts = new List<uint>();
        ben.Blast += (id, _) => blasts.Add(id);
        ben.SetCharge(0, Field + new Vector3(0f, 0.8f, -1.5f));
        s.Run(4 * SimConfig.TickRate);
        ben.SetCharge(0, Field + new Vector3(1f, 0.8f, -1.5f));
        s.Run(5);
        s.Server.MoveTo(ben.LocalId, Field + new Vector3(0f, 0f, 20f));
        s.Run(4 * SimConfig.TickRate + 10);
        Assert.Equal(2, blasts.Count);
    }

    [Fact]
    public void Nobody_sets_a_charge_out_of_reach_or_near_a_start()
    {
        var s = new Session(Field, data: LivingTests.Real);
        var ben = Raider(s, "Ben");
        Give(s, ben, "powder_charge", 2);
        var refused = new List<BuildProblem>();
        ben.BuildRefused += refused.Add;
        ben.SetCharge(0, Field + new Vector3(0f, 0.8f, -6f));
        s.Run(5);
        s.Server.MoveTo(ben.LocalId, Start);
        s.Run(5);
        ben.SetCharge(0, Start + new Vector3(0f, 0.8f, -1f));
        s.Run(5);
        Assert.Equal([BuildProblem.TooFar, BuildProblem.NotHere], refused);
        Assert.Equal(2, ben.Pack.CountOf(Soft.Find("powder_charge")!.Index));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_charge_is_not_set_on_something_that_can_be_pulled_away(bool cart)
    {
        var s = new Session(Field, data: LivingTests.Real);
        var ben = Raider(s, "Ben");
        Give(s, ben, "powder_charge", 1);
        var refused = new List<BuildProblem>();
        ben.BuildRefused += refused.Add;
        Vector3 at = Field + new Vector3(0f, 0f, -1.8f);
        s.Objects.Add(new ObjectPose(at, cart ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)), resting: true, cart ? ObjectForm.Cart : ObjectForm.Log);
        // Straight down, it is as solid as in the game.
        float top = at.Y + (cart ? CartShape.Bottom + CartShape.Height : LogShape.Radius);
        s.Wall = (from, to) => from.Z == to.Z && MathF.Abs(to.Z - at.Z) < 0.2f && MathF.Abs(to.X - at.X) < 0.5f && to.Y < top;
        s.Run(5);
        ben.SetCharge(0, at + new Vector3(0f, 1.3f, 0f));
        s.Run(5);
        Assert.Equal([BuildProblem.NotHere], refused);
        ben.SetCharge(0, Field + new Vector3(2.5f, 0.8f, 0f));
        s.Run(5);
        Assert.Single(refused);
        Assert.Equal(0, ben.Pack.CountOf(Soft.Find("powder_charge")!.Index));
    }

    [Theory]
    [InlineData("wood", "0")]
    [InlineData("weak", "0")]
    [InlineData("awayTimes", "0")]
    [InlineData("mendWaitSeconds", "100000")]
    public void Bad_numbers_for_raids_are_refused(string name, string value) => Assert.Throws<InvalidDataException>(() => LivingTests.With((name, value)));

    // --- What powder is made of -----------------------------------------------------------------

    [Fact]
    public void Charcoal_is_made_beside_a_burning_fire()
    {
        var s = new Session(Field, data: LivingTests.Real);
        var ann = Raider(s, "Ann");
        Give(s, ann, "branch", 8);
        var charcoal = LivingTests.Real.RecipeFor(LivingTests.Real.Find("charcoal")!)!;
        Assert.True(charcoal.AtFire);
        var problems = new List<CraftProblem>();
        ann.MakingChanged += p => { if (p != CraftProblem.None) problems.Add(p); };
        ann.Craft(charcoal, 1);
        s.Run(10);
        Assert.Equal([CraftProblem.NoFire], problems);
        // One that has burnt out lies nearer.
        s.Objects.Add(new ObjectPose(Field + new Vector3(0.6f, 0f, 0f), Quaternion.Identity), resting: true, ObjectForm.Campfire);
        uint fire = s.Objects.Add(new ObjectPose(Field + new Vector3(0f, 0f, -1.2f), Quaternion.Identity), resting: true, ObjectForm.Campfire);
        s.Objects.SetBurning(fire, 600);
        s.Run(5);
        ann.Craft(charcoal, 2);
        s.Run(13 * SimConfig.TickRate);
        Assert.Equal(4, ann.Pack.CountOf(LivingTests.Real.Find("charcoal")!.Index));
        Assert.Equal(0, ann.Pack.CountOf(LivingTests.Real.Find("branch")!.Index));
    }
}
