using Xunit;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Tests;

/// <summary>What stays behind after a connection hung for a moment.</summary>
public class HiccupTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(11)]
    [InlineData(20)]
    [InlineData(45)]
    public void Nobody_stays_delayed_after_a_hiccup(int ticks)
    {
        var s = new GatherTests.Session(CombatTests.Field);
        var ann = s.Join("Ann");
        s.Run(60);
        for (int round = 0; round < 3; round++)
        {
            s.Silent = ann;
            s.Run(ticks);
            // Everything that was held up arrives at once.
            for (int i = 0; i < ticks; i++)
                ann.Tick(0f, 1f, 0f, Buttons.None, s.Now);
            s.Silent = null;
            s.Run(240);
            Assert.InRange(s.Server.WaitingOf(ann.LocalId), 0, 1);
        }
    }
}
