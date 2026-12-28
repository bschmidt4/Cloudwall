using System.Numerics;
using Cloudwall.Shared.Building;
using Xunit;

namespace Cloudwall.Tests;

public sealed class SailTests
{
    public static TheoryData<PieceShape> Sails => [.. Enum.GetValues<PieceShape>().Where(PieceForm.IsSail)];

    private static Vector3 Middle(SailCloth cloth) => cloth.Points.ToArray().Aggregate((a, b) => a + b) / SailCloth.Count;

    private static SailCloth After(PieceShape shape, float seconds, Vector3 wind, Vector3 hurries = default, bool unrolls = false)
    {
        var cloth = new SailCloth(shape, 7, unrolls);
        for (int i = 0; i < seconds * 60f; i++)
            cloth.Move(1f / 60f, wind, hurries);
        return cloth;
    }

    /// <summary>Whatever pulls at it, it stays where it is tied, and no thread gets much longer than it was cut.</summary>
    [Theory, MemberData(nameof(Sails))]
    public void Cloth_holds_together_in_any_wind(PieceShape shape)
    {
        var rest = new SailCloth(shape, 0).Points.ToArray();
        var cut = SailCut.Of(shape);
        foreach (var wind in new[] { new Vector3(0f, 0f, -12f), new Vector3(0f, 0f, 14f), new Vector3(12f, 0f, 3f), new Vector3(-9f, 0f, -9f), default })
        {
            var now = After(shape, 5f, wind, new Vector3(6f, 0f, -6f)).Points.ToArray();
            for (int j = 0; j < SailCloth.Side; j++)
                for (int i = 0; i < SailCloth.Side; i++)
                {
                    int here = j * SailCloth.Side + i;
                    Assert.True(float.IsFinite(now[here].LengthSquared()) && Vector3.Distance(now[here], rest[here]) < 3.2f, $"{i} {j} went from {rest[here]} to {now[here]} in {wind}");
                    if (cut.Held(i / (SailCloth.Side - 1f), j / (SailCloth.Side - 1f)))
                        Assert.True(Vector3.Distance(now[here], rest[here]) < 1e-3f);
                    if (i + 1 < SailCloth.Side)
                        Assert.True(Vector3.Distance(now[here], now[here + 1]) < Vector3.Distance(rest[here], rest[here + 1]) * 1.25f + 0.05f, $"{i} {j} is torn in {wind}");
                }
        }
    }

    [Theory, MemberData(nameof(Sails))]
    public void Wind_fills_sails_to_the_side_that_it_blows_to(PieceShape shape)
    {
        if (SailCut.Of(shape).Square)
        {
            // Even from ahead they never press against the mast.
            Assert.True(Middle(After(shape, 4f, new Vector3(0f, 0f, -10f))).Z < Middle(After(shape, 4f, default)).Z - 0.05f);
            Assert.All(After(shape, 4f, new Vector3(0f, 0f, 10f)).Points.ToArray(), p => Assert.True(p.Z < 0.05f));
            return;
        }
        Assert.True(Middle(After(shape, 4f, new Vector3(-10f, 0f, 0f))).X < Middle(After(shape, 4f, new Vector3(10f, 0f, 0f))).X - 0.04f);
    }

    [Theory, MemberData(nameof(Sails))]
    public void A_sail_that_is_let_go_falls_open(PieceShape shape)
    {
        var wind = new Vector3(-6f, 0f, -6f);
        float Off(SailCloth cloth) => new SailCloth(shape, 0).Points.ToArray().Zip(cloth.Points.ToArray(), Vector3.Distance).Average();
        float start = Off(After(shape, 0f, wind, unrolls: true)), end = Off(After(shape, 5f, wind, unrolls: true));
        Assert.True(end < start * 0.6f && end < 0.7f, $"{start:0.00} to {end:0.00}");
    }
}
