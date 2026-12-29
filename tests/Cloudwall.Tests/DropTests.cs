using System.Numerics;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.World;
using Xunit;

namespace Cloudwall.Tests;

/// <summary>The bodies of things that lie around.</summary>
public sealed class DropTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static Lump Of(string id, int count = 1) => Lying.Of([new ItemStack(Data.Find(id)!.Index, (ushort)count)], Data);

    [Fact]
    public void Everything_that_can_be_dropped_has_a_size()
    {
        foreach (var kind in Data.Items.Where(k => !k.Found && k != Data.Gathering!.Log))
            Assert.True(kind.Lies != default, $"{kind.Id} has no \"lies\" in items.json. Run --measure.");
        foreach (var kind in Data.Items.Where(k => k.Found))
            for (uint seed = 0; seed < 200; seed++)
            {
                var dice = new Dice(seed);
                var find = kind.Fruit ? Find.RollFruit(ref dice) : Find.Roll(kind, FindGrade.Wonder, Craftwork.Any(true, ref dice), ref dice);
                var lump = Lying.Of([new ItemStack(kind.Index, 1, Find: find)], Data);
                // What two people have to haul is as large as they are.
                Assert.InRange(lump.Thin, 0.02f, kind.Large ? 0.6f : kind.Fruit ? 0.25f : 0.2f);
                Assert.InRange(lump.Reach, 0.1f, 1.6f);
            }
    }

    [Fact]
    public void A_spear_is_long_and_a_cannonball_rolls()
    {
        var spear = Of("stone_spear");
        Assert.True(spear is { Round: false } && spear.Size.Z > 1.8f && spear.Size.Y < 0.15f);
        Assert.True(Of("cannonball") is { Round: true } ball && ball.Kg == 6f);
        // Several are a pile, which doesn't roll and is larger, and never thousands of them.
        var pile = Of("cannonball", 5);
        Assert.True(!pile.Round && pile.Size.X > 0.5f && pile.Size.Y > 0.4f);
        Assert.Equal(5, Lying.Places(Data.Find("coin")!, 200).Length);
        Assert.Equal(Of("coin", 60).Size, Of("coin", 200).Size);
        Assert.Equal(Lying.Sack, Lying.Of([new ItemStack(0, 1), new ItemStack(1, 1)], Data).Size);
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(1.2f)]
    [InlineData(2.9f)]
    public void What_is_thin_falls_flat_from_any_angle(float angle)
    {
        var board = Of("wooden_shield");
        var tipped = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 0.2f, 0.4f)), angle);
        foreach (var slope in new[] { Vector3.UnitY, Vector3.Normalize(new Vector3(0.3f, 1f, -0.2f)) })
        {
            var flat = board.Flat(tipped, slope);
            Assert.InRange(MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitY, flat), slope)), 0.999f, 1.001f);
            Assert.InRange(board.Above(flat, slope), board.Thin - 0.002f, board.Thin + 0.002f);
        }
    }

    [Theory]
    [InlineData("\"lies\": [0.1, 0.1]")]
    [InlineData("\"lies\": [0.1, 0.1, 9]")]
    [InlineData("\"lies\": [0.1, 0.1, 0.2], \"rolls\": true")]
    [InlineData("\"rolls\": true")]
    public void A_wrong_size_is_refused(string lies) =>
        Assert.Contains("thing", Assert.ThrowsAny<Exception>(() => GameData.Parse($$"""[{ "id": "thing", "name": "Thing", "kg": 1, {{lies}} }]""", """{ "pack": { "slots": 24, "comfortKg": 40, "maxKg": 60, "slowestPercent": 50 }, "dropMinutes": 60 }""")).Message);
}
