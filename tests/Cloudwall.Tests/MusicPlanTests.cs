using Cloudwall.Shared.World;
using Xunit;

namespace Cloudwall.Tests;

public class MusicPlanTests
{
    private const float Step = 0.1f;
    private static MusicPlan New(int seed) => new(["menu"], ["a", "b", "c", "d"], ["x", "y"], new Random(seed));

    private static float Until(MusicPlan plan, bool playing, bool menu = false, bool dark = false, bool fight = false, float most = 2000f)
    {
        for (float t = 0; t < most; t += Step)
        {
            if (plan.Playing != null == playing)
                return t;
            plan.Step(Step, menu, dark, fight);
        }
        return most;
    }

    [Fact]
    public void MenuHasMusicSoonAndAgain()
    {
        var plan = New(1);
        Assert.InRange(Until(plan, true, menu: true), 0.5f, 3f);
        Assert.Equal("menu", plan.Playing);
        plan.Ended();
        Assert.InRange(Until(plan, true, menu: true), MusicPlan.InMenu.Least - 1f, MusicPlan.InMenu.Most + 1f);
        Assert.Equal("menu", plan.Playing);
    }

    [Fact]
    public void MinutesOfSilenceLieBetweenPiecesInTheWorld()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var plan = New(seed);
            Assert.InRange(Until(plan, true), MusicPlan.First.Least - 1f, MusicPlan.First.Most + 1f);
            plan.Ended();
            Assert.InRange(Until(plan, true), MusicPlan.Between.Least - 1f, MusicPlan.Between.Most + 1f);
        }
    }

    [Fact]
    public void MenuMusicFadesOnTheWayIntoTheWorld()
    {
        var plan = New(2);
        Until(plan, true, menu: true);
        plan.Step(Step, false, false, false);
        Assert.InRange(plan.Share, 0.9f, 1f);
        float before = 1f;
        for (float t = Step; t < MusicPlan.FadeSeconds - 0.5f; t += Step)
        {
            plan.Step(Step, false, false, false);
            Assert.True(plan.Share < before && plan.Playing != null);
            before = plan.Share;
        }
        Assert.True(Until(plan, false) < 1f);
        Assert.True(Until(plan, true) > MusicPlan.First.Least - MusicPlan.FadeSeconds - 1f);
    }

    [Fact]
    public void NoneBeginsInAFightAndOneThatPlaysFades()
    {
        var plan = New(3);
        Assert.Equal(1000f, Until(plan, true, fight: true, most: 1000f), 1f);
        Assert.InRange(Until(plan, true), MusicPlan.AfterFight - 1f, MusicPlan.First.Most + 1f);
        Assert.InRange(Until(plan, false, fight: true), MusicPlan.FadeSeconds - 1f, MusicPlan.FadeSeconds + 1f);
        Assert.InRange(Until(plan, true), MusicPlan.Between.Least - 1f, MusicPlan.Between.Most + 1f);
    }

    [Fact]
    public void NightsHaveTheirOwnAndNothingPlaysTwiceInARow()
    {
        foreach (bool dark in new[] { false, true })
        {
            var plan = New(4);
            string? last = null;
            HashSet<string> heard = [];
            for (int i = 0; i < 40; i++)
            {
                Until(plan, true, dark: dark);
                Assert.NotEqual(last, plan.Playing);
                heard.Add(last = plan.Playing!);
                plan.Ended();
            }
            Assert.Equal(dark ? ["x", "y"] : ["a", "b", "c", "d"], heard.Order());
        }
    }
}
