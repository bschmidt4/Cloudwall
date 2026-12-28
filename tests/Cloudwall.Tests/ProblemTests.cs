using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Storage;
using Xunit;
using Session = Cloudwall.Tests.GatherTests.Session;

namespace Cloudwall.Tests;

/// <summary>What players tell about problems with the game, on its way to a folder of whoever runs the server.</summary>
public sealed class ProblemTests : IDisposable
{
    private static readonly Vector3 Field = new(-800f, GatherTests.Land.SurfaceAt(-800f, -268f) + 0.05f, -268f);
    private readonly string _folder = Directory.CreateTempSubdirectory("cloudwall-problems").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static Problem Of(string note, bool crash = false) => new(note, crash, "1.0", "A card", "A system", "12:00:00 One\n12:00:01 Two");

    private static byte[] Jpeg(int length)
    {
        var picture = new byte[length];
        new Random(1).NextBytes(picture);
        (picture[0], picture[1], picture[2]) = (0xFF, 0xD8, 0xFF);
        return picture;
    }

    private static (Session S, ClientSession Ann, List<SentProblem> Came, List<string> Told) Begin()
    {
        var s = new Session(Field);
        var ann = s.Join("Ann");
        s.Run(10);
        List<SentProblem> came = [];
        List<string> told = [];
        s.Server.ProblemSent += came.Add;
        ann.Noticed += told.Add;
        return (s, ann, came, told);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(Problem.PictureStep)]
    [InlineData(130_001)]
    public void A_note_and_its_picture_arrive_whole(int size)
    {
        var (s, ann, came, told) = Begin();
        var picture = size == 0 ? [] : Jpeg(size);
        ann.Send(Of("It broke.\r\nTwice\u0007"), picture);
        s.Run(90);
        var one = Assert.Single(came);
        Assert.Equal(("Ann", "It broke.\nTwice", false), (one.By, one.What.Note, one.What.Crash));
        Assert.Equal("12:00:00 One\n12:00:01 Two", one.What.Events);
        Assert.Equal(picture, one.Picture);
        Assert.True(Vector3.Distance(one.At, ann.Predicted.Position) < 1f);
        Assert.Equal(["Thank you. It has arrived."], told);
        Assert.Contains("It broke.", one.Text());
    }

    [Fact]
    public void Nobody_can_send_one_after_another()
    {
        var (s, ann, came, told) = Begin();
        ann.Send(Of("One"), []);
        s.Run(10);
        ann.Send(Of("Two"), Jpeg(20_000));
        s.Run(30);
        Assert.Single(came);
        Assert.StartsWith("Wait", told[^1]);
        s.Run(60 * 30);
        ann.Send(Of("Three"), Jpeg(20_000));
        s.Run(30);
        Assert.Equal(["One", "Three"], came.Select(c => c.What.Note));
        Assert.Equal(20_000, came[1].Picture.Length);
        Assert.True(ann.Joined);
    }

    [Fact]
    public void What_is_no_picture_is_not_kept_and_a_long_note_is_cut()
    {
        var (s, ann, came, _) = Begin();
        ann.Send((Of(new string('n', 5000)) with { Events = new string('a', 9000) + "end" }).Fitting(), new byte[5000]);
        s.Run(30);
        var one = Assert.Single(came);
        Assert.Empty(one.Picture);
        Assert.Equal((Problem.MaxNote, Problem.MaxEvents), (one.What.Note.Length, one.What.Events.Length));
        Assert.EndsWith("end", one.What.Events);
    }

    [Fact]
    public void They_lie_beside_the_world_and_only_the_newest_are_kept()
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var problems = new ProblemFolder(Path.Combine(_folder, "world.db"), () => now, most: 3);
        Assert.Equal(Path.Combine(_folder, "world-problems"), problems.Folder);
        // Names can hold what no file may be called.
        Assert.Equal("2026-12-01_12-00-00_AB.txt", problems.Keep(new SentProblem("A:/B", Of("One"), default, Jpeg(10))));
        Assert.Equal("2026-12-01_12-00-00_AB_2.txt", problems.Keep(new SentProblem("A:/B", Of("Two"), default, [])));
        Assert.True(File.Exists(Path.Combine(problems.Folder, "2026-12-01_12-00-00_AB.jpg")));
        File.WriteAllText(Path.Combine(problems.Folder, "mine.txt"), "Someone's own");
        for (int i = 0; i < 2; i++)
        {
            now += TimeSpan.FromMinutes(1);
            problems.Keep(new SentProblem("Ben", Of("Later", crash: true), default, []));
        }
        Assert.Equal(["2026-12-01_12-00-00_AB_2.txt", "2026-12-01_12-01-00_Ben.txt", "2026-12-01_12-02-00_Ben.txt", "mine.txt"], Directory.GetFiles(problems.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Contains("stopped by itself", File.ReadAllText(Path.Combine(problems.Folder, "2026-12-01_12-02-00_Ben.txt")));
    }

    [Fact]
    public void Nobody_can_push_out_what_others_sent()
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var problems = new ProblemFolder(Path.Combine(_folder, "world.db"), () => now, most: 10, each: 3);
        problems.Keep(new SentProblem("Ann", Of("Mine"), default, []));
        problems.Keep(new SentProblem("Annie", Of("Mine too"), default, []));
        for (int i = 0; i < 20; i++)
            problems.Keep(new SentProblem("Ben", Of($"Nothing {i}"), default, []));
        Assert.Equal((1, 1, 3), (Of2("Ann"), Of2("Annie"), Of2("Ben")));
        int Of2(string name) => Directory.GetFiles(problems.Folder).Count(f => Path.GetFileNameWithoutExtension(f).Split('_')[2] == name);
    }

    [Fact]
    public void One_that_is_still_on_its_way_is_kept_and_joining_again_is_no_way_around_the_wait()
    {
        var (s, ann, came, told) = Begin();
        ann.Send(Of("One"), Jpeg(200_000));
        s.Run(10);
        ann.Send(Of("Two"), []);
        s.Run(20);
        Assert.Equal(("One", 0), (Assert.Single(came).What.Note, came[0].Picture.Length));
        Assert.StartsWith("Wait", told[^1]);
        ann.Dispose();
        s.Run(60);
        var again = s.Join("Ann");
        s.Run(10);
        again.Send(Of("Three"), []);
        s.Run(20);
        Assert.Single(came);
    }
}
