using System.Numerics;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>Clans, and what their members share.</summary>
public sealed partial class BuildTests
{
    private static readonly long Noon = 1_800_000_000;
    private long _now = Noon;

    private Session Clans(SqliteWorldStore? store = null) => new(Start, store, Data, clock: () => _now);

    private static List<ClanProblem> Problems(ClientSession c)
    {
        var list = new List<ClanProblem>();
        c.ClanRefused += list.Add;
        return list;
    }

    private static void Meet(Session s, ClientSession a, ClientSession b)
    {
        a.Greet(b.LocalId);
        s.Run(20);
        b.Greet(a.LocalId);
        s.Run(20);
    }

    private static void Ask(Session s, ClientSession c, ClanWish wish, string name = "")
    {
        c.AskClan(wish, name);
        s.Run(20);
    }

    /// <summary>The first founds a clan, and the others join it.</summary>
    private static void Unite(Session s, params ClientSession[] people)
    {
        Ask(s, people[0], ClanWish.Found, "Foxes");
        foreach (var other in people.Skip(1))
        {
            Meet(s, people[0], other);
            Ask(s, people[0], ClanWish.Invite, s.Server.NameOf(other.LocalId));
            Ask(s, other, ClanWish.Accept, "Foxes");
            Assert.Equal("Foxes", other.Clan?.Name);
        }
    }

    private static IEnumerable<string> Names(ClientSession c) => c.Clan?.Members.Select(m => m.Name) ?? [];

    [Fact]
    public void Members_open_doors_and_build_at_each_others_place_until_they_leave_also_after_a_restart()
    {
        uint door, chest;
        using (var store = new SqliteWorldStore(Path.Combine(_folder, "clan.db")))
        {
            var s = Clans(store);
            ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben", "stone_hammer");
            Build(s, ann, "wood_foundation", Foundation(Ahead));
            uint house = Assert.Single(ann.Builds!.Buildings.Keys);
            Build(s, ann, "wood_doorway", new Site(house, new Place(0, 0, 1)));
            Build(s, ann, "wood_door", new Site(house, new Place(0, 0, 1)));
            Build(s, ann, "chest", new Site(house, new Place(0, 0, 0)));
            door = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Door).Id;
            chest = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Chest).Id;
            var wall = new Site(house, new Place(0, 0, 0, 1));
            Assert.Equal(BuildProblem.Claimed, Build(s, ben, "wood_wall", wall));
            Unite(s, ann, ben);
            Assert.Equal(BuildProblem.None, Build(s, ben, "wood_wall", wall));
            ben.UsePiece(door);
            s.Run(10);
            Assert.True(ann.Builds.Find(door)!.Value.Piece.Open);
            s.Server.SaveNow();
        }
        using var saved = new SqliteWorldStore(Path.Combine(_folder, "clan.db"));
        var again = Clans(saved);
        var back = Join(again, "Ben");
        Assert.Equal(["Ann", "Ben"], Names(back));
        Assert.Equal([false, true], back.Clan!.Members.Select(m => m.Online));
        Assert.False(back.Clan.Leads);
        // In front of it, as Ben built a wall on that side.
        again.Server.MoveTo(back.LocalId, back.Builds!.Find(chest)!.Value.Building.ToWorld(new Vector3(1.5f, 0.4f, 2f)));
        back.UsePiece(chest);
        again.Run(10);
        Assert.NotNull(back.Chest);
        // Whoever leaves can't look on.
        Ask(again, back, ClanWish.Leave);
        Assert.Null(back.Clan);
        Assert.Null(back.Chest);
        var refused = new List<BuildProblem>();
        back.BuildRefused += refused.Add;
        back.UsePiece(door);
        again.Run(10);
        Assert.Equal([BuildProblem.Private], refused);
        // The one who was away leads what is left of it.
        var first = Join(again, "Ann");
        Assert.Equal(["Ann"], Names(first));
        Assert.True(first.Clan!.Leads);
    }

    [Fact]
    public void Whoever_is_sent_away_keeps_what_they_built_beside_the_leaders_house()
    {
        var s = Clans();
        ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben", "stone_hammer");
        Build(s, ann, "wood_foundation", Foundation(Ahead));
        uint house = Assert.Single(ann.Builds!.Buildings.Keys);
        Unite(s, ann, ben);
        Assert.Equal(BuildProblem.None, Build(s, ben, "wood_doorway", new Site(house, new Place(0, 0, 1))));
        Assert.Equal(BuildProblem.None, Build(s, ben, "wood_door", new Site(house, new Place(0, 0, 1))));
        uint door = ann.Builds.Buildings[house].Pieces.Single(p => p.Shape == PieceShape.Door).Id;
        // But not a bed on somebody else's floor, or they would wake up in there.
        Assert.Equal(BuildProblem.None, Build(s, ben, "bed", new Site(house, new Place(0, 0, 0))));
        Assert.NotEqual(0u, ben.Bed.Piece);
        Ask(s, ann, ClanWish.Expel, "Ben");
        Assert.Null(ben.Clan);
        Assert.Equal(0u, ben.Bed.Piece);
        ben.UsePiece(door);
        s.Run(10);
        Assert.True(ann.Builds.Find(door)!.Value.Piece.Open);
        var refused = new List<BuildProblem>();
        ann.BuildRefused += refused.Add;
        ann.UsePiece(door);
        s.Run(10);
        Assert.Equal([BuildProblem.Private], refused);
    }

    [Fact]
    public void Only_the_leader_asks_people_who_stand_close_by_and_know_them()
    {
        var s = Clans();
        ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben"), cat = Join(s, "Cat");
        List<ClanProblem> anns = Problems(ann), bens = Problems(ben), cats = Problems(cat);
        var asked = new List<(string, string)>();
        cat.Invited += (clan, by) => asked.Add((clan, by));
        Ask(s, ann, ClanWish.Found, "  ");
        Ask(s, ann, ClanWish.Found, "a\u200bb");
        Assert.Equal([ClanProblem.BadName, ClanProblem.BadName], anns);
        Unite(s, ann, ben);
        anns.Clear();
        Ask(s, cat, ClanWish.Found, "FOXES");
        Assert.Equal([ClanProblem.NameTaken], cats);
        // A stranger, and someone who isn't there
        Ask(s, ann, ClanWish.Invite, "Cat");
        Ask(s, ann, ClanWish.Invite, "Dan");
        Assert.Equal([ClanProblem.TooFar, ClanProblem.TooFar], anns);
        Assert.Empty(asked);
        Meet(s, ann, cat);
        Meet(s, ben, cat);
        Ask(s, ben, ClanWish.Invite, "Cat");
        Assert.Empty(asked);
        // Nobody joins without being asked.
        cats.Clear();
        Ask(s, cat, ClanWish.Accept, "Foxes");
        Assert.Equal([ClanProblem.TooLate], cats);
        // From afar it would tell whether someone is playing.
        s.Server.MoveTo(cat.LocalId, cat.Predicted.Position + new Vector3(30f, 0f, 0f));
        Ask(s, ann, ClanWish.Invite, "Cat");
        Assert.Equal(3, anns.Count);
        s.Server.MoveTo(cat.LocalId, s.Server.StateOf(ann.LocalId)!.Value.Position);
        Ask(s, ann, ClanWish.Invite, "Cat");
        Assert.Equal([("Foxes", "Ann")], asked);
        // It doesn't hold forever.
        s.Run(61 * 30);
        Ask(s, cat, ClanWish.Accept, "Foxes");
        Assert.Null(cat.Clan);
        Ask(s, ann, ClanWish.Invite, "Cat");
        Ask(s, cat, ClanWish.Decline);
        Ask(s, cat, ClanWish.Accept, "Foxes");
        Assert.Null(cat.Clan);
        Ask(s, ann, ClanWish.Invite, "Cat");
        Ask(s, cat, ClanWish.Accept, "Foxes");
        Assert.Equal(["Ann", "Ben", "Cat"], Names(ben));
        // Only the leader sends people away.
        Ask(s, ben, ClanWish.Expel, "Cat");
        Ask(s, ann, ClanWish.Expel, "Ann");
        Assert.Equal(3, Names(cat).Count());
        Ask(s, ann, ClanWish.Expel, "cat");
        Assert.Null(cat.Clan);
        Assert.Equal(["Ann", "Ben"], Names(ben));
        // The next one leads once she is gone, and the last one takes the clan with them.
        Ask(s, ann, ClanWish.Leave);
        Assert.True(ben.Clan!.Leads);
        Ask(s, ben, ClanWish.Leave);
        Ask(s, cat, ClanWish.Found, "Foxes");
        Assert.Equal(["Cat"], Names(cat));
    }

    [Fact]
    public void Members_know_each_other_and_whoever_leaves_has_to_wait()
    {
        var s = Clans();
        ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben"), cat = Join(s, "Cat");
        Assert.Equal("", ben.Entities[cat.LocalId].Name);
        Unite(s, ann, ben, cat);
        // Those two never met.
        Assert.Equal("Cat", ben.Entities[cat.LocalId].Name);
        Assert.Equal("Ben", cat.Entities[ben.LocalId].Name);
        Ask(s, ben, ClanWish.Leave);
        var problems = Problems(ben);
        Ask(s, ben, ClanWish.Found, "Owls");
        Ask(s, ann, ClanWish.Invite, "Ben");
        Ask(s, ben, ClanWish.Accept, "Foxes");
        Assert.Equal([ClanProblem.TooSoon, ClanProblem.TooSoon], problems);
        Assert.InRange(ben.ClanWait, 3500, 3600);
        // The time that is left is always the latest.
        _now += 3000;
        Ask(s, ben, ClanWish.Found, "Owls");
        Assert.InRange(ben.ClanWait, 500, 600);
        // Leaving the game is no way around it.
        s.Clients.Remove(ben);
        s.Net.ServerEnd.Disconnect(1, "");
        s.Run(40);
        ben = Join(s, "Ben");
        Assert.InRange(ben.ClanWait, 500, 600);
        Ask(s, ben, ClanWish.Found, "Owls");
        Assert.Null(ben.Clan);
        Ask(s, ann, ClanWish.Invite, "Ben");
        _now += 601;
        Ask(s, ben, ClanWish.Accept, "Foxes");
        Assert.Equal(["Ann", "Cat", "Ben"], Names(ben));
    }

    [Fact]
    public void Whoever_joins_knows_members_who_are_asleep_there()
    {
        var s = new Session(CombatTests.Field, data: LivingTests.Real);
        ClientSession ann = s.Join("Ann"), ben = s.Join("Ben"), cat = s.Join("Cat");
        Unite(s, ann, ben);
        s.Clients.Remove(ben);
        s.Net.ServerEnd.Disconnect(1, "");
        s.Run(40);
        var body = cat.Entities.Values.Single(e => e.Slumber != Slumber.Awake);
        Assert.Equal("", body.Name);
        Meet(s, ann, cat);
        Ask(s, ann, ClanWish.Invite, "Cat");
        Ask(s, cat, ClanWish.Accept, "Foxes");
        Assert.Equal("Ben", body.Name);
    }

    [Fact]
    public void Nobody_joins_another_clan_than_the_one_they_mean()
    {
        var s = Clans();
        ClientSession ann = Join(s, "Ann"), ben = Join(s, "Ben"), cat = Join(s, "Cat");
        Unite(s, ann);
        Ask(s, ben, ClanWish.Found, "Owls");
        Meet(s, ann, cat);
        Meet(s, ben, cat);
        Ask(s, ann, ClanWish.Invite, "Cat");
        Ask(s, ben, ClanWish.Invite, "Cat");
        var problems = Problems(cat);
        // They answer Ann, before they hear of the other.
        Ask(s, cat, ClanWish.Accept, "Foxes");
        Assert.Equal([ClanProblem.TooLate], problems);
        Assert.Null(cat.Clan);
        Ask(s, cat, ClanWish.Accept, "Owls");
        Assert.Equal("Owls", cat.Clan?.Name);
    }

    [Fact]
    public void A_clan_has_room_for_eight()
    {
        var s = Clans();
        var all = Enumerable.Range(0, 9).Select(i => Join(s, $"P{i}")).ToArray();
        Unite(s, all[..8]);
        Assert.Equal(8, Names(all[7]).Count());
        var problems = Problems(all[0]);
        Meet(s, all[0], all[8]);
        Ask(s, all[0], ClanWish.Invite, "P8");
        Assert.Equal([ClanProblem.Full], problems);
        Assert.Null(all[8].Clan);
    }
}
