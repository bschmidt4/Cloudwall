using System.Numerics;
using Cloudwall.Server;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What people report, what the server suspects, and giving back what was lost.</summary>
public partial class BowTests
{
    private const float Degree = MathF.PI / 180f;

    private static string Said(Session s, ClientSession who, Action does)
    {
        string said = "";
        void Hear(string text) => said = text;
        who.Noticed += Hear;
        does();
        s.Run(6);
        who.Noticed -= Hear;
        return said;
    }

    private static AdminSight Sight(Session s, ClientSession who, string page)
    {
        who.Ask(AdminWish.Look, text: page);
        s.Run(6);
        return who.Sight!;
    }

    private static int LyingAround(Session s, string item) => s.Objects.Ids.SelectMany(id => s.Objects.ContentsOf(id) ?? []).Where(i => !i.Empty && i.Item == Data.Find(item)!.Index).Sum(i => i.Count);

    /// <summary>Ann shoots Ben until he is dead.</summary>
    private static Range Murder(params string[] benWears)
    {
        var r = new Range(keys: true, arrows: 30, benWears: benWears) { AnnDoes = t => t % 50 is >= 2 and < 42 ? Buttons.Attack : Buttons.None };
        bool dead = false;
        r.Ben.Died += (_, _) => dead = true;
        r.Ben.GiveItem(Data.Find("stone")!.Index, 7);
        for (int i = 0; i < 20 && !dead; i++)
            r.Run(50);
        Assert.True(dead);
        r.AnnDoes = _ => Buttons.None;
        r.S.Run(60);
        return r;
    }

    [Fact]
    public void Whoever_was_killed_can_report_who_did_it_without_knowing_their_name()
    {
        var r = Murder();
        var heard = new List<string>();
        r.S.Server.Reported += heard.Add;
        Assert.StartsWith("Thank you", Said(r.S, r.Ben, () => r.Ben.Report(ReportOn.WhoeverHurtMe, ReportKind.Cheating, "Hit me\nevery time")));
        Assert.Equal(["Ben reported Ann (cheating): Hit meevery time"], heard);
        var report = Assert.Single(Sight(r.S, r.Ann, AdminSight.ReportsPage).Reports);
        Assert.Equal(("Ben", "Ann", ReportKind.Cheating), (report.By, report.About, report.Kind));
        Assert.Contains("Ann hurt Ben", report.Happened);
        Assert.Contains("Ann killed Ben", report.Happened);
        // Only on the page where they are shown, but always how many there are
        var other = Sight(r.S, r.Ann, "");
        Assert.True(other.Reports.Count == 0 && other.Open == 1);

        Said(r.S, r.Ann, () => r.Ann.Ask(AdminWish.Settle, hours: report.Id));
        Assert.Equal(0u, Sight(r.S, r.Ann, AdminSight.ReportsPage).Open);
        Assert.Contains("settled the report of Ben about Ann", r.Ann.Sight!.Deeds[0].What);
        Assert.Contains("already", Said(r.S, r.Ann, () => r.Ann.Ask(AdminWish.Settle, hours: report.Id)));
    }

    [Fact]
    public void Reports_need_someone_who_exists_and_come_one_at_a_time()
    {
        var r = new Range(keys: true, arrows: 0);
        string Tells(ReportOn on, uint id = 0, string name = "", ReportKind kind = ReportKind.Insults)
        {
            r.S.Run(60);
            return Said(r.S, r.Ben, () => r.Ben.Report(on, kind, "", id, name));
        }
        Assert.Contains("Nobody has hurt you", Tells(ReportOn.WhoeverHurtMe));
        Assert.Contains("Nobody has played", Tells(ReportOn.Name, name: "Zoe"));
        Assert.Contains("That is you", Tells(ReportOn.Name, name: "ben"));
        Assert.Contains("too far", Tells(ReportOn.Someone, id: 999));
        Assert.StartsWith("Thank you", Tells(ReportOn.Someone, id: r.Ann.LocalId));
        Assert.StartsWith("Wait", Tells(ReportOn.Name, name: "Ann"));
        r.S.Run(15 * 30);
        // About the same again takes the place of the first.
        Assert.StartsWith("Thank you", Tells(ReportOn.Name, name: " ANN "));
        Assert.Single(Sight(r.S, r.Ann, AdminSight.ReportsPage).Reports);
        // Only the server itself is suspicious.
        r.S.Run(15 * 30);
        Assert.Equal("", Tells(ReportOn.Name, name: "Ann", kind: ReportKind.Suspicion));
        Assert.Equal(1u, Sight(r.S, r.Ann, "").Open);
    }

    [Fact]
    public void What_someone_lost_is_given_back_once_and_never_doubled()
    {
        var r = Murder("hide_cap");
        Assert.Equal((7, 0), (LyingAround(r.S, "stone"), r.Ben.Pack.CountOf(Data.Find("stone")!.Index)));
        var loss = Assert.Single(Sight(r.S, r.Ann, AdminSight.LossesPage).Losses);
        Assert.Equal(("Ben", "killed by Ann", false), (loss.Name, loss.How, loss.Given));
        Assert.Contains("7 stone", loss.Items);

        // Ann takes a part of it first. The rest is another object from then on.
        uint bag = r.S.Objects.Ids.Single(id => r.S.Objects.ContentsOf(id)?.Any(i => !i.Empty && i.Item == Data.Find("stone")!.Index) == true);
        r.S.Objects.SetContents(bag, [.. r.S.Objects.ContentsOf(bag)!.Select(i => i.Item == Data.Find("stone")!.Index ? i with { Count = 4 } : i)]);
        Said(r.S, r.Ann, () => r.Ann.Ask(AdminWish.GiveBack, hours: loss.Id));
        Assert.Equal((0, 7), (LyingAround(r.S, "stone"), r.Ben.Pack.CountOf(Data.Find("stone")!.Index)));
        Assert.Equal((0, 1), (LyingAround(r.S, "hide_cap"), r.Ben.Pack.CountOf(Data.Find("hide_cap")!.Index)));
        Assert.Contains("already", Said(r.S, r.Ann, () => r.Ann.Ask(AdminWish.GiveBack, hours: loss.Id)));
        Assert.Equal(7, r.Ben.Pack.CountOf(Data.Find("stone")!.Index));
        Assert.True(Assert.Single(Sight(r.S, r.Ann, AdminSight.LossesPage).Losses).Given);
        Assert.Contains("gave Ben back", r.Ann.Sight!.Deeds[0].What);
    }

    [Fact]
    public void Reports_and_losses_survive_a_restart()
    {
        string folder = Directory.CreateTempSubdirectory("cloudwall").FullName, path = Path.Combine(folder, "world.db");
        try
        {
            long now = 1_800_000_000;
            using (var store = new SqliteWorldStore(path))
            {
                // Everyone begins below the clouds, far beyond the edge of the land, and falls on.
                var s = new Session(new Vector3(8000f, -700f, 8000f), store, Data, clock: () => now, keys: true);
                var (ann, ben) = (s.Join("Ann"), s.Join("Ben"));
                ben.GiveItem(Data.Find("stone")!.Index, 5);
                s.Run(30 * 12);
                ann.Report(ReportOn.Name, ReportKind.Bug, "It is so", name: "Ben");
                s.Run(5);
                s.Server.SaveNow();
            }
            using (var store = new SqliteWorldStore(path))
            {
                var saved = store.Load();
                var loss = Assert.Single(saved.Losses);
                Assert.Equal(("Ben", "fell into the void", 0, false), (loss.Name, loss.How, loss.Bags.Length, loss.Given));
                Assert.Equal(("stone", 5), (loss.Items[0].Item, loss.Items[0].Count));
                var report = Assert.Single(saved.Reports!);
                Assert.Equal(("Ann", "Ben", ReportKind.Bug, "It is so"), (report.By, report.About, report.Kind, report.Note));
                // A bag that is gone by then may have left its number to something else.
                saved.Losses[0] = loss with { Bags = [1] };
                var changes = new WorldChanges { LandId = saved.LandId, LossesFrom = 1, Reports = [] };
                changes.Losses.Add(loss with { Bags = [1], Given = true });
                store.Save(changes);
                store.Flush();
                Assert.True(Assert.Single(store.Load().Losses).Given);
                Assert.Null(store.Load().Reports);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void What_someone_took_back_themselves_is_not_given_again()
    {
        var r = Murder();
        uint bag = r.S.Objects.Ids.Single(id => r.S.Objects.ContentsOf(id)?.Any(i => !i.Empty && i.Item == Data.Find("stone")!.Index) == true);
        var at = r.S.Objects.PoseOf(bag)!.Value.Position;
        r.Ben.Teleport(at.X, at.Z);
        r.S.Run(30);
        r.Ben.PickUp(bag);
        r.S.Run(10);
        Assert.Equal(7, r.Ben.Pack.CountOf(Data.Find("stone")!.Index));
        var loss = Assert.Single(Sight(r.S, r.Ann, AdminSight.LossesPage).Losses);
        Assert.True(loss.Given);
        Assert.Contains("already", Said(r.S, r.Ann, () => r.Ann.Ask(AdminWish.GiveBack, hours: loss.Id)));
        Assert.Equal(7, r.Ben.Pack.CountOf(Data.Find("stone")!.Index));
    }

    [Fact]
    public void A_bag_that_lands_on_an_island_is_still_the_same_bag()
    {
        var r = Murder();
        uint bag = r.S.Objects.Ids.Single(id => r.S.Objects.ContentsOf(id)?.Any(i => !i.Empty && i.Item == Data.Find("stone")!.Index) == true);
        var changes = new List<(uint, uint)>();
        r.S.Objects.Became += (old, next) => changes.Add((old, next));
        // It falls once more, and an island is there by then.
        uint falls = r.S.Objects.Move(bag, 0, r.S.Objects.PoseOf(bag)!.Value);
        var at = r.S.Objects.PoseOf(falls)!.Value.Position;
        r.S.Server.SetFrame(new MovingFrame(1, at - new Vector3(0f, 0.3f, 0f), default, r.S.Server.CurrentTick, 20f, 70f, 20f, ShapeSeed: 5));
        r.S.Run(60);
        Assert.Equal(1, r.S.Objects.FrameOf(changes[^1].Item2));
        var loss = Assert.Single(Sight(r.S, r.Ann, AdminSight.LossesPage).Losses);
        r.Ben.Teleport(Field.X + 40f, Field.Z);
        r.S.Run(20);
        Said(r.S, r.Ann, () => r.Ann.Ask(AdminWish.GiveBack, hours: loss.Id));
        Assert.Equal((0, 7), (LyingAround(r.S, "stone"), r.Ben.Pack.CountOf(Data.Find("stone")!.Index)));
    }

    /// <summary>Ann follows Ben with her aim, who runs to and fro before her, for this many seconds. Returns what the server says about it.</summary>
    /// <param name="off">How much she is off, in radians.</param>
    private static List<string> Follows(Func<int, float> off, int seconds, bool standing = false)
    {
        var r = new Range(12f, arrows: 0, predicts: true);
        var heard = new List<string>();
        r.S.Server.Reported += heard.Add;
        r.BenDoes = t => (standing ? 0f : t / 45 % 2 == 0 ? 1f : -1f, Buttons.None);
        var aims = r.S.Control!;
        r.S.Control = c => aims(c) is var (x, y, yaw, buttons) && c == r.Ann ? (x, y, yaw + off(r.T), buttons) : (x, y, yaw, buttons);
        r.Run(seconds * 30);
        return heard;
    }

    [Fact]
    public void Perfect_aim_is_suspicious()
    {
        var heard = Follows(_ => 0f, 20);
        // Once, however long it goes on
        Assert.Contains("Ann looks suspicious", Assert.Single(heard));
        // Nor does it help to be off by always the same.
        Assert.Single(Follows(_ => 1.5f * Degree, 20));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_aim_of_a_good_player_is_not(int seed)
    {
        var random = new Random(seed);
        float error = 0f;
        // Under a degree off most of the time, and never still
        Assert.Empty(Follows(_ => error = error * 0.85f + (random.NextSingle() - 0.5f) * 1.6f * Degree, 60));
        Assert.Empty(Follows(_ => 0f, 20, standing: true));
    }

    [Fact]
    public void Hitting_whoever_runs_far_away_nearly_every_time_is_suspicious()
    {
        var s = new Suspicion();
        Assert.All(Enumerable.Range(0, 60), i => Assert.Null(s.Shot(i % 4 != 0)));
        string? odd = null;
        for (int i = 0; i < 20 && odd == null; i++)
            odd = s.Shot(true);
        Assert.Contains("of their last 20 shots", odd);
        // It begins anew.
        Assert.Null(s.Shot(true));

        // On the server only those count that were hard.
        var r = new Range(35f, arrows: 30) { Leads = true, BenDoes = _ => (0.8f, Buttons.None), AnnDoes = Fully };
        r.Run(90);
        Assert.Equal([BlowResult.Hit], r.Blows);
    }

    [Fact]
    public void A_game_that_runs_too_fast_is_suspicious_but_a_hiccup_is_not()
    {
        var s = new Suspicion();
        double tick = 100;
        uint sequence = 5;
        string? Minute(float pace)
        {
            string? odd = null;
            for (int i = 0; i < 60; i++)
                odd ??= s.Pace(sequence += (uint)(30 * pace), tick += 30);
            return odd;
        }
        Assert.Null(Minute(1f));
        Assert.Null(Minute(1f));
        Assert.Null(Minute(1.5f));
        Assert.Null(Minute(1f));
        Assert.Null(Minute(1.4f));
        Assert.Contains("1.4 times", Minute(1.4f) ?? Minute(1.4f));
    }

    [Fact]
    public void Whoever_sends_what_the_game_never_does_is_suspicious()
    {
        var r = new Range(arrows: 0);
        var heard = new List<string>();
        r.S.Server.Reported += heard.Add;
        // Without a key nobody is an admin here.
        for (int i = 0; i < 5; i++)
            r.Ben.Ask(AdminWish.Look);
        r.S.Run(5);
        Assert.Contains("Ben looks suspicious", Assert.Single(heard));
    }
}
