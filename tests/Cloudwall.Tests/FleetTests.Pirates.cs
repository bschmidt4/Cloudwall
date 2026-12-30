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
using Steers = Cloudwall.Server.Captain;

namespace Cloudwall.Tests;

/// <summary>Sky pirates: their ship, how they fly it, whom they hunt, and how to be rid of them.</summary>
public sealed partial class FleetTests
{
    private static PirateRules Pirates => Data.Bandits!.Pirates!;
    private readonly Dictionary<ClientSession, List<PirateNews>> _told = [];

    /// <summary>Without <paramref name="come"/> there are only those that a test puts there.</summary>
    private Session Wild(IWorldStore? store = null, bool? come = null) => new(Start, store, Data, clock: store == null ? null : () => 1_000_000, tame: false, pirates: come) { Predicts = true, Control = c => _keys.GetValueOrDefault(c) };

    /// <summary>A place this far beyond the cliffs, seen from the middle of the land, and which way leads out there.</summary>
    private static (Vector3 At, Vector3 Away) Beyond(Session s, float far)
    {
        var land = s.Map.Land;
        float edge = land.EdgeRadius(1f, 0f);
        return (new Vector3(edge + far, 60f, 0f), Vector3.UnitX);
    }

    private ClientSession Sailor(Session s, Ship ship, string name, Vector3 at)
    {
        var c = Enter(s, name);
        c.BuildRefused += (_refused[c] = []).Add;
        var told = _told[c] = [];
        c.PiratesTold += (news, _) => told.Add(news);
        s.Server.PutAboard(c.LocalId, ship.Id, at);
        s.Run(5);
        return c;
    }

    private static Ship Carrier(Session s, Vector3 at, bool rich = true)
    {
        var ship = Launch(s, at);
        ship.Tied = -1;
        ship.Afloat = true;
        if (rich)
            s.Server.Fill(Part(ship, PieceShape.Chest), new ItemStack(Item("sky_iron"), 20));
        return ship;
    }

    private static float Apart(Session s, Ship a, Ship b) => Vector3.Distance(Now(s, a).Middle, Now(s, b).Middle);
    private static List<WorldCreatures.Creature> CrewOf(Session s, Ship ship) => [.. s.Server.HerdOn(ship.Id)!.All.Values];

    /// <summary>Kills all of a crew, one blow each.</summary>
    private static void Slay(Session s, Ship ship)
    {
        var herd = s.Server.HerdOn(ship.Id)!;
        foreach (var c in herd.All.Values.ToList())
            herd.Hurt(c, 100_000, s.Server.CurrentTick);
    }

    [Theory]
    [InlineData("cutter-", 8)]
    [InlineData("schooner-", 8)]
    [InlineData("corsair-", 5)]
    [InlineData("man-of-war-", 5)]
    public void The_crew_of_a_ship_that_was_thought_up_has_a_place_for_everyone(string size, int all)
    {
        for (int i = 0; i < all; i++)
        {
            var s = Wild();
            var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, size + i)!;
            Assert.All(ship.Home.Pieces, p => Assert.True(p.Strength > 0, $"{size}{i}: {p.Shape} at {p.At}"));
            Assert.InRange((float)ship.Shape.LiftGrams / (ship.Shape.Grams + ship.Cargo), 1.05f, 2f);
            var crew = CrewOf(s, ship);
            Assert.InRange(crew.Count, 5, 14);
            s.Run(30);
            var deck = new Deck(ship.Home);
            Assert.All(crew, c =>
            {
                Assert.True(c.AtPost(s.Server.CurrentTick), size + i);
                Assert.Equal(0f, deck.GroundAt(c.Home.X, c.Home.Y) % 3f);
                Assert.False(deck.Covers(c.Home, 0.35f), $"{size}{i}: {c.Home} is inside of something");
            });
            Assert.NotEmpty(s.Server.InsideOf(Part(ship, PieceShape.Chest)));
        }
    }

    [Fact]
    public void Pirates_do_not_vanish_with_someone_who_sleeps_on_their_ship()
    {
        var s = Wild();
        var bob = Enter(s, "Bob");
        var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, "sloop")!;
        var ann = Enter(s, "Ann");
        ann.GiveItem(Item("sky_iron"), 5);
        s.Run(5);
        s.Server.PutAboard(ann.LocalId, ship.Id, CrewOf(s, ship)[0].Home is var at ? new Vector3(at.X, new Deck(ship.Home).GroundAt(at.X, at.Y) + 0.05f, at.Y) : default);
        s.Run(5);
        s.Clients.Remove(ann);
        s.Net.ServerEnd.Disconnect(1, "");
        s.Run(80 * SimConfig.TickRate);
        Assert.Contains(ship.Id, s.Server.PirateShips);
        Assert.Contains(bob, s.Clients);
        var again = Enter(s, "Ann");
        Assert.Equal((ship.Id, 5), (again.Predicted.Frame, again.Pack.CountOf(Item("sky_iron"))));
    }

    [Theory]
    [InlineData("sloop", 2, 6)]
    [InlineData("brig", 4, 7)]
    [InlineData("frigate", 8, 11)]
    [InlineData("galleon", 6, 9)]
    public void Their_ships_hold_together_and_are_some_that_players_could_build(string name, int guns, int people)
    {
        var s = Wild();
        var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, name)!;
        Assert.All(ship.Home.Pieces, p => Assert.True(p.Strength > 0, $"{p.Shape} at {p.At}"));
        Assert.True(ship.Home.Pieces.Count(p => p.Shape != PieceShape.Figurehead) <= Data.Ships!.Pieces);
        Assert.InRange((float)ship.Shape.LiftGrams / (ship.Shape.Grams + ship.Cargo), 1.05f, 2f);
        var crew = CrewOf(s, ship);
        Assert.Equal(people, crew.Count);
        var stations = new Stations(ship.Home);
        Assert.NotNull(stations.Helm);
        Assert.Equal(guns, stations.Guns.Count);
        Assert.Equal(guns / 2, stations.Guns.Count(g => g.Side == 1));
        s.Run(30);
        // Nobody stands inside of anything, and all are where they belong.
        var deck = new Deck(ship.Home);
        Assert.All(crew, c =>
        {
            Assert.True(c.AtPost(s.Server.CurrentTick));
            Assert.Equal(0f, deck.GroundAt(c.Home.X, c.Home.Y) % 3f);
            Assert.False(deck.Covers(c.Home, 0.35f), $"{c.Home} is inside of something");
        });
        Assert.NotEmpty(s.Server.InsideOf(Part(ship, PieceShape.Chest)));
    }

    [Theory]
    [InlineData("sloop")]
    [InlineData("brig")]
    [InlineData("frigate")]
    [InlineData("galleon")]
    public void Whoever_boards_them_has_the_whole_crew_against_them_wherever_they_were(string name)
    {
        var s = Wild();
        var ship = s.Server.AddPirates(Beyond(s, 500f).At, 0f, name)!;
        s.Run(60);
        var crew = CrewOf(s, ship);
        // Someone who stands still at the bow, with too much health to die of it
        var bow = crew.Where(c => c.Rules.Attack!.Range == 0f).ToDictionary(c => c, c => c.Trail.At(s.Server.CurrentTick));
        var stations = new Stations(ship.Home);
        var at = stations.Lookouts.MinBy(l => l.At.Y).At;
        var ann = Sailor(s, ship, "Ann", new(at.X, new Deck(ship.Home).GroundAt(at.X, at.Y) + 0.05f, at.Y));
        int left = 0, near = 0;
        for (int i = 0; i < 12 * 30; i++)
        {
            s.Server.Refresh(ann.LocalId);
            s.Run(1);
            left = Math.Max(left, crew.Count(c => c.Mood == WorldCreatures.Mood.Hunting));
            near = Math.Max(near, bow.Keys.Count(c => Vector2.Distance(c.Trail.At(s.Server.CurrentTick), new(ann.Predicted.Position.X, ann.Predicted.Position.Z)) < 7f));
            Assert.All(crew, c => Assert.False(float.IsNaN(s.Server.HerdOn(ship.Id)!.PositionOf(c, s.Server.CurrentTick).Y), "one walks on air"));
        }
        Assert.Equal(crew.Count, left);
        Assert.True(near >= Math.Min(3, bow.Count), $"only {near} of {bow.Count} came: " + string.Join(", ", bow.Keys.Select(c => $"{c.Trail.At(s.Server.CurrentTick)} from {c.Home}")) + $", she is at {ann.Predicted.Position}");
        // Once she is gone they go back to the wheel and the cannons.
        // Someone has to be near, as nothing happens where nobody is. They only hunt who has something.
        var other = Carrier(s, Now(s, ship).Middle + new Vector3(90f, 0f, 0f), rich: false);
        s.Server.PutAboard(ann.LocalId, other.Id, new(3f, 0.05f, 2f));
        s.Run(25 * 30);
        var where = string.Join("; ", crew.Select(c => $"{c.Mood} at {c.Trail.At(s.Server.CurrentTick)}, belongs at {c.Home}, {(c.Works ? "works" : "watches")}, {c.Trail.Latest}"));
        Assert.True(crew.Exists(c => c.Home == stations.Helm!.Value.At && c.AtPost(s.Server.CurrentTick)), $"nobody at the helm {stations.Helm}: {where}");
        Assert.All(stations.Guns.Take(2), g => Assert.True(crew.Exists(c => c.Home == g.At && c.AtPost(s.Server.CurrentTick)), $"nobody at {g}: {where}"));
    }

    [Fact]
    public void They_fly_around_a_ship_that_hangs_in_the_air_and_use_both_sides()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 600f);
        var rich = Carrier(s, at);
        rich.Steered = _ => default;
        var ann = Sailor(s, rich, "Ann", new(3f, 0.05f, 2f));
        var pirates = s.Server.AddPirates(at + away * 120f, 0f, "sloop")!;
        var sides = new HashSet<int>();
        var angles = new HashSet<int>();
        int shots = 0;
        ann.Shot += (_, cannon) =>
        {
            if (!cannon)
                return;
            shots++;
            sides.Add(Steers.SideOf(Now(s, pirates), Now(s, rich).Middle));
        };
        for (int i = 0; i < 150 * 30 && s.Server.Ships.ContainsKey(rich.Id) && (sides.Count < 2 || angles.Count < 4); i++)
        {
            s.Server.Refresh(ann.LocalId);
            // Their arrows may push her over the edge.
            if (i % 30 == 0 && ann.Predicted.Frame != rich.Id && s.Server.Ships.ContainsKey(rich.Id))
                s.Server.PutAboard(ann.LocalId, rich.Id, new(3f, 0.05f, 2f));
            s.Run(1);
            var off = Now(s, pirates).Middle - Now(s, rich).Middle;
            angles.Add((int)MathF.Floor(MathF.Atan2(off.X, off.Z) / (MathF.PI / 4f)));
        }
        Assert.True(sides.Count == 2 && angles.Count >= 4, $"{shots} shots from {sides.Count} sides, and {angles.Count} eighths of a circle, {Apart(s, rich, pirates):0} m apart");
    }

    [Fact]
    public void They_hunt_a_ship_with_loot_shoot_at_it_and_never_at_a_poor_one()
    {
        // Their first shots often miss.
        Assert.True(Enumerable.Range(0, 5).Any(_ => HitsRichOnly()), "they never hit anything");
    }

    private bool HitsRichOnly()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 500f);
        Ship rich = Carrier(s, at), poor = Carrier(s, at + new Vector3(0f, 0f, 90f), rich: false);
        ClientSession ann = Sailor(s, rich, "Ann", new(3f, 0.05f, 2f)), ben = Sailor(s, poor, "Ben", new(3f, 0.05f, 2f));
        int shots = 0;
        ann.Shot += (_, cannon) => shots += cannon ? 1 : 0;
        var pirates = s.Server.AddPirates(at + away * 250f, 0f)!;
        s.Run(60);
        Assert.Equal(rich.Id, s.Server.PreyOf(pirates.Id));
        Assert.Equal([PirateNews.Hunts], _told[ann]);
        Assert.Equal(pirates.Id, ann.HuntedBy);
        Assert.Empty(_told[ben]);
        Assert.True(ann.Frames.Ship(pirates.Id)!.Pirates && !ann.Frames.Ship(rich.Id)!.Pirates);
        // A bolt of theirs may hit before the first cannon fires.
        for (int took = 0; took < 220 * 30 && (shots == 0 || rich.Home.Pieces.All(p => s.Server.WornOf(p.Id) < 0.01)); took += 15)
            s.Run(15);
        // Now and then they come alongside with their harpoons, take everything and are gone before any cannon fires.
        if (shots == 0 && s.Server.PreyOf(pirates.Id) == 0)
            return false;
        Assert.True(shots > 0, $"nobody fired, {Apart(s, rich, pirates):0} m apart, {s.Server.HowIs(pirates)}, ropes {ann.Ropes.Count()}");
        if (rich.Home.Pieces.All(p => s.Server.WornOf(p.Id) < 0.01))
            return false;
        // They fire from 120 m at most, and drift on while the ball flies.
        Assert.InRange(Apart(s, rich, pirates), 15f, 135f);
        // One stray ball may hit it, with splinters all around.
        var struck = poor.Home.Pieces.Where(p => s.Server.WornOf(p.Id) > 0.01).Select(poor.Home.MiddleOf).ToList();
        float wide = struck.SelectMany(a => struck.Select(b => Vector3.Distance(a, b))).DefaultIfEmpty(0f).Max();
        Assert.True(wide < 9f, $"{struck.Count} pieces of the poor one hit, {wide:0.0} m apart");
        Assert.All(pirates.Home.Pieces, p => Assert.InRange(s.Server.WornOf(p.Id), 0.0, 0.01));
        return true;
    }

    [Fact]
    public void They_catch_up_with_a_ship_that_flees_but_not_near_land()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 420f);
        var rich = Carrier(s, at);
        rich.Steered = _ => new ShipWish(Now(s, rich).In(-away * 6f), 0f);
        var ann = Sailor(s, rich, "Ann", new(3f, 0.05f, 2f));
        var pirates = s.Server.AddPirates(at + away * 200f, 0f)!;
        s.Run(60);
        Assert.Equal(rich.Id, s.Server.PreyOf(pirates.Id));
        float nearest = float.MaxValue, closest = float.MaxValue;
        for (int i = 0; i < 80 && s.Server.PreyOf(pirates.Id) != 0; i++)
        {
            s.Run(30);
            nearest = MathF.Min(nearest, Apart(s, rich, pirates));
        }
        s.Run(5);
        Assert.True(_told[ann].Last() == PirateNews.GaveUp, $"{string.Join(" ", _told[ann])}, prey {s.Server.PreyOf(pirates.Id)}, {Now(s, rich).Middle.X - at.X + 420f:0} m from the cliffs, frame {ann.Predicted.Frame}, {ann.Vitals?.Health} health");
        Assert.Equal(0, ann.HuntedBy);
        Assert.InRange(nearest, 15f, 130f);
        // They don't come back at once, and stay out there.
        for (int i = 0; i < 30; i++)
        {
            s.Run(30);
            Assert.Equal(0, s.Server.PreyOf(pirates.Id));
            closest = MathF.Min(closest, Now(s, pirates).Middle.X - at.X + 420f);
        }
        Assert.True(closest > 40f, $"they came as close as {closest:0} m to the cliffs");
    }

    [Fact]
    public void Once_someone_is_aboard_they_stop_and_whoever_beats_them_has_the_ship()
    {
        var s = Wild();
        var (at, _) = Beyond(s, 500f);
        var pirates = s.Server.AddPirates(at, 0f)!;
        s.Run(300);
        Assert.True(Now(s, pirates).Speed.Length() > 1f);
        var ann = Sailor(s, pirates, "Ann", new(0.3f, 3.05f, 9f));
        ann.UsePiece(Part(pirates, PieceShape.Helm));
        s.Run(10);
        Assert.Contains(BuildProblem.Crewed, _refused[ann]);
        Assert.NotEqual(Burden.Helm, ann.Predicted.Burden);
        int deaths = 0;
        ann.Died += (_, _) => deaths++;
        s.Run(240);
        Assert.Equal(0f, pirates.Throttle);
        // They don't just stand there either.
        Assert.True(deaths > 0 || ann.Vitals!.Value.Health < 100f);
        var bea = Sailor(s, pirates, "Bea", new(0.3f, 3.05f, 9f));
        Slay(s, pirates);
        s.Run(5);
        Assert.Empty(s.Server.PirateShips);
        Assert.Contains(PirateNews.Beaten, _told[bea]);
        s.Server.PutAboard(bea.LocalId, pirates.Id, new(0f, 3.05f, 9f));
        s.Run(20);
        bea.UsePiece(Part(pirates, PieceShape.Helm));
        s.Run(10);
        Assert.Equal(Burden.Helm, bea.Predicted.Burden);
        Press(s, bea, 75, y: 1f);
        s.Run(300);
        Assert.True(Ahead(s, pirates) > 3f);
        // It is not hers to build on.
        Assert.True(bea.Frames.Ship(pirates.Id)!.Pirates);
    }

    [Fact]
    public void Whoever_boards_those_who_hunt_them_hears_that_they_are_beaten_and_not_that_they_gave_up()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 500f);
        var rich = Carrier(s, at);
        var ann = Sailor(s, rich, "Ann", new(3f, 0.05f, 2f));
        var pirates = s.Server.AddPirates(at + away * 100f, 0f)!;
        s.Run(60);
        Assert.Equal(rich.Id, s.Server.PreyOf(pirates.Id));
        s.Server.PutAboard(ann.LocalId, pirates.Id, new(1.5f, 0.05f, 0.3f));
        s.Run(60);
        Assert.Equal([PirateNews.Hunts], _told[ann]);
        Slay(s, pirates);
        s.Run(10);
        Assert.Equal([PirateNews.Hunts, PirateNews.Beaten], _told[ann]);
        Assert.Equal(0, ann.HuntedBy);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.6f)]
    [InlineData(3.1f)]
    public void Their_blows_land_whichever_way_the_ship_points_and_their_chest_stays_shut(float yaw)
    {
        var s = Wild();
        var pirates = s.Server.AddPirates(Beyond(s, 500f).At, yaw)!;
        // Only those with swords
        foreach (var c in CrewOf(s, pirates).Where(c => c.Rules.Kind == CreatureKind.Archer))
            s.Server.HerdOn(pirates.Id)!.Hurt(c, 100_000, s.Server.CurrentTick);
        var ann = Sailor(s, pirates, "Ann", new(0f, 0.05f, 11.5f));
        int deaths = 0;
        ann.Died += (_, _) => deaths++;
        ann.UsePiece(Part(pirates, PieceShape.Chest));
        s.Run(6);
        Assert.Null(ann.Chest);
        Assert.Equal([BuildProblem.Crewed], _refused[ann]);
        s.Server.PutAboard(ann.LocalId, pirates.Id, new(1.5f, 0.05f, -1.3f));
        s.Run(240);
        Assert.True(deaths > 0 || ann.Vitals!.Value.Health < 85f, "nobody hit her");
    }

    [Fact]
    public void Those_with_bows_shoot_at_people_on_the_ship_beside_theirs()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 500f);
        var rich = Carrier(s, at);
        var ann = Sailor(s, rich, "Ann", new(3f, 0.05f, 2f));
        s.Server.AddPirates(at + away * 45f, 0f);
        int arrows = 0;
        for (int i = 0; i < 300; i++)
        {
            s.Run(1);
            arrows = Math.Max(arrows, ann.Arrows.Count(a => a.Look == ShotLook.Arrow));
        }
        Assert.True(arrows > 0);
    }

    [Fact]
    public void A_ship_taken_from_them_is_hunted_like_any_other_and_goes_once_it_is_left()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 500f);
        var prize = s.Server.AddPirates(at, 0f)!;
        var ann = Sailor(s, prize, "Ann", new(1.5f, 0.05f, 0.3f));
        Slay(s, prize);
        s.Server.Fill(Part(prize, PieceShape.Chest), new ItemStack(Item("sky_iron"), 20));
        s.Run(30);
        var others = s.Server.AddPirates(at + away * 200f, 0f)!;
        s.Run(60);
        Assert.Equal(prize.Id, s.Server.PreyOf(others.Id));
        s.Server.Lose(others);
        s.Server.PutAboard(ann.LocalId, 0, Start);
        prize.Empty = 599f;
        s.Run(150);
        Assert.False(s.Server.Ships.ContainsKey(prize.Id));
    }

    [Fact]
    public void Nobody_can_shoot_them_from_afar_without_being_hunted()
    {
        var s = Wild();
        var (at, away) = Beyond(s, 500f);
        var poor = Carrier(s, at, rich: false);
        var ann = Sailor(s, poor, "Ann", new(3f, 0.05f, 2f));
        var pirates = s.Server.AddPirates(at + away * 200f, 0f)!;
        s.Run(90);
        Assert.Equal(0, s.Server.PreyOf(pirates.Id));
        s.Server.Anger(pirates.Id, ann.LocalId);
        s.Run(30);
        Assert.Equal(poor.Id, s.Server.PreyOf(pirates.Id));
        // A ship that is shot down is gone, and so is all of its crew.
        s.Server.Lose(pirates);
        s.Run(5);
        Assert.Empty(s.Server.PirateShips);
        Assert.Null(s.Server.HerdOn(pirates.Id));
        Assert.Equal(PirateNews.Beaten, _told[ann].Last());
    }

    [Fact]
    public void They_come_while_someone_is_in_the_sky_and_only_there()
    {
        var s = Wild(come: true);
        ClientSession ann = Enter(s, "Ann");
        s.Run(200);
        Assert.Empty(s.Server.Ships);
        var ship = Carrier(s, Beyond(s, 600f).At);
        s.Server.PutAboard(ann.LocalId, ship.Id, new(3f, 0.05f, 2f));
        s.Run(300);
        ushort pirates = Assert.Single(s.Server.PirateShips);
        Assert.InRange(Apart(s, ship, s.Server.Ships[pirates]), 20f, 300f);
        // Another one doesn't come right after this one is beaten.
        Slay(s, s.Server.Ships[pirates]);
        s.Run(300);
        Assert.Empty(s.Server.PirateShips);
        Assert.True(s.Server.Ships.ContainsKey(pirates));
    }

    [Fact]
    public void Without_the_flag_nobody_meets_them_in_the_first_minutes_and_they_go_when_nobody_is_there()
    {
        var s = Wild();
        var ship = Carrier(s, Beyond(s, 600f).At);
        var ann = Sailor(s, ship, "Ann", new(3f, 0.05f, 2f));
        s.Run(400);
        Assert.Empty(s.Server.PirateShips);
        var pirates = s.Server.AddPirates(Beyond(s, 1900f).At, 0f)!;
        s.Server.Lose(ship);
        s.Run(75 * 30);
        Assert.False(s.Server.Ships.ContainsKey(pirates.Id));
    }

    [Fact]
    public void After_a_restart_the_ship_is_there_with_all_of_its_crew()
    {
        string path = Path.Combine(_folder, "pirates.db");
        ushort id;
        using (var store = new SqliteWorldStore(path))
        {
            var s = Wild(store);
            id = s.Server.AddPirates(Beyond(s, 500f).At, 0f)!.Id;
            var herd = s.Server.HerdOn(id)!;
            herd.Hurt(herd.All.Values.First(), 100_000, s.Server.CurrentTick);
            s.Run(40);
            s.Server.SaveNow();
        }
        using (var store = new SqliteWorldStore(path))
        {
            var s = Wild(store);
            var ship = s.Server.Ships[id];
            var ann = Enter(s, "Ann");
            s.Run(40);
            Assert.Equal([id], s.Server.PirateShips);
            Assert.Equal(7, CrewOf(s, ship).Count);
        }
    }

    [Fact]
    public void Whoever_steers_gets_there_and_goes_around_what_is_in_the_way()
    {
        // As they fly: 10 m/s, and the bow turns by at most 0.3 rad/s.
        var me = new Placed(Vector3.Zero, 0f, new Vector3(0f, 0f, -10f), 0f);
        Vector3 goal = new(300f, 0f, 500f);
        var island = new Vector2(140f, 240f);
        float nearest = float.MaxValue, spin = 0f, yaw = 0f;
        var at = Vector3.Zero;
        int ticks = 0;
        for (; ticks < 3000 && Vector3.Distance(at, goal) > 40f; ticks++)
        {
            var course = Steers.To(me, goal);
            float heading = Steers.Around(me, course.Heading, island, 90f, 200f);
            spin += Math.Clamp(-Steers.Rudder(me, heading, 0.3f) * 0.3f - spin, -0.01f, 0.01f);
            yaw += spin / 30f;
            var moving = new Vector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw)) * 10f;
            at += moving / 30f;
            me = new Placed(at, yaw, moving, spin);
            nearest = MathF.Min(nearest, Vector2.Distance(island, new(at.X, at.Z)));
        }
        Assert.InRange(ticks, 1700, 2900);
        Assert.InRange(nearest, 75f, 130f);
    }

    // --- Hideouts -------------------------------------------------------------------------------

    [Fact]
    public void Whoever_beats_a_hideout_may_open_its_chest()
    {
        var s = AboardTests.Start(null, tame: false, seed: 4, any: true);
        s.Predicts = true;
        s.Control = c => _keys.GetValueOrDefault(c);
        var island = s.Server.Islands!.All.Values.First(i => i.Shape.Hideout != null);
        var (middle, turn) = island.Shape.Hideout!.Value;
        var ann = Enter(s, "Ann");
        var told = new List<PirateNews>();
        ann.PiratesTold += (news, _) => told.Add(news);
        var band = s.Server.HideoutOn(island.Id)!;
        Assert.Equal(Pirates.Hideout.Bandits + Pirates.Hideout.Archers + Pirates.Hideout.Chiefs, band.Members.Count);
        Assert.All(band.Members, c =>
        {
            Assert.InRange(Vector2.Distance(c.Home, new(middle.X, middle.Z)), 0f, CampPlan.RadiusOf(IslandShape.HideoutSize));
            var feet = new Vector3(c.Home.X, island.Shape.GroundAt(c.Home.X, c.Home.Y) + 0.3f, c.Home.Y);
            Assert.All(island.Shape.Camp, box => Assert.True(box.DistanceTo(feet) > 0.3f, "someone stands in a tent"));
        });
        // In front of the camp, a little out of their sight.
        Vector2 front = new Vector2(middle.X, middle.Z) + new Vector2(MathF.Sin(turn), MathF.Cos(turn)) * 14f;
        s.Server.PutAboard(ann.LocalId, island.Id, new(front.X, island.Shape.GroundAt(front.X, front.Y) + 0.05f, front.Y));
        s.Run(45);
        Assert.Equal([PirateNews.Hideout], told);
        Assert.True(ann.Creatures.Values.Count(c => c.Kind is CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief) >= 9);
        var chest = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Cache && o.Frame == island.Id && Vector3.Distance(o.Placed.Position, middle) < 15f);
        Assert.Equal(CacheState.Guarded, chest.State);
        var herd = s.Server.HerdOn(island.Id)!;
        foreach (var c in band.Members.ToList())
            herd.Hurt(c, 100_000, s.Server.CurrentTick);
        s.Run(20);
        Assert.Contains(PirateNews.HideoutBeaten, told);
        chest = ann.Objects.Values.Single(o => o.Kind == ObjectKind.Cache && o.Frame == island.Id && Vector3.Distance(o.Placed.Position, middle) < 15f);
        Assert.NotEqual(CacheState.Guarded, chest.State);
        Assert.NotEmpty(s.Objects.ContentsOf(chest.Id)!);
    }

    [Fact]
    public void About_one_in_four_islands_far_out_has_a_hideout_on_level_free_ground()
    {
        var s = AboardTests.Start(null, seed: 4, any: true);
        var far = s.Server.Islands!.All.Values.Where(i => i.Shape.Far).ToList();
        var hideouts = far.Where(i => i.Shape.Hideout != null).ToList();
        Assert.Equal((far.Count + 2) / 4, hideouts.Count);
        Assert.All(s.Server.Islands.All.Values.Where(i => !i.Shape.Far), i => Assert.Null(i.Shape.Hideout));
        foreach (var island in hideouts)
        {
            var shape = island.Shape;
            var things = shape.CampThings().ToList();
            Assert.True(things.Count > 12, $"only {things.Count} things");
            Assert.Single(things, t => t.Form.Kind == ObjectKind.Cache);
            Assert.All(things, t => Assert.InRange(t.Pose.Position.Y - shape.Hideout!.Value.At.Y, -3f, 3f));
            foreach (var t in things)
                Assert.All(shape.Rooted, r => Assert.True(Vector2.Distance(new(r.Position.X, r.Position.Z), new(t.Pose.Position.X, t.Pose.Position.Z)) > r.Radius));
            Assert.NotEmpty(shape.Camp);
        }
    }
}
