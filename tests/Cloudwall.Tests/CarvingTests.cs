using Xunit;
using System.Numerics;
using Cloudwall.Shared.World;

namespace Cloudwall.Tests;

public class CarvingTests
{
    private static Facet Tri(Vector3 a, Vector3 b, Vector3 c)
    {
        var n = -Vector3.Normalize(Vector3.Cross(b - a, c - a));
        return new Facet(new(a, n, default), new(b, n, default), new(c, n, default));
    }

    /// <summary>A closed stem along Y.</summary>
    private static List<Facet> Stem(float radius, float low, float high, int sides = 9)
    {
        var all = new List<Facet>();
        for (int i = 0; i < sides; i++)
        {
            Vector3 At(int k, float y) => new(MathF.Cos(MathF.Tau * k / sides) * radius, y, MathF.Sin(MathF.Tau * k / sides) * radius);
            Vector3 a = At(i, low), b = At(i + 1, low), c = At(i, high), d = At(i + 1, high);
            all.AddRange([Tri(a, b, d), Tri(a, d, c), Tri(new(0, high, 0), c, d), Tri(new(0, low, 0), b, a)]);
        }
        return all;
    }

    /// <summary>A rough ball.</summary>
    private static List<Facet> Ball(float radius, int rings = 7, int sides = 11)
    {
        var all = new List<Facet>();
        Vector3 At(int r, int s)
        {
            float up = MathF.PI * r / rings, turn = MathF.Tau * (s % sides) / sides;
            return new Vector3(MathF.Sin(up) * MathF.Cos(turn), MathF.Cos(up), MathF.Sin(up) * MathF.Sin(turn)) * radius * (r is 0 || r == rings ? 1f : 0.9f + 0.1f * MathF.Sin(r * 5 + s % sides * 3));
        }
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < sides; s++)
            {
                if (r > 0)
                    all.Add(Tri(At(r, s), At(r + 1, s), At(r, s + 1)));
                if (r < rings - 1)
                    all.Add(Tri(At(r, s + 1), At(r + 1, s), At(r + 1, s + 1)));
            }
        return all;
    }

    /// <summary>In a closed solid, the sides balance each other out.</summary>
    private static void AssertClosed(List<Facet> solid, float size, string what = "")
    {
        var sum = Vector3.Zero;
        foreach (var f in solid)
            sum += Vector3.Cross(f.B.At - f.A.At, f.C.At - f.A.At) / 2f;
        Assert.True(sum.Length() < size * size * 0.002f, $"{what} is open by {sum}");
    }

    [Fact]
    public void A_cut_takes_out_as_much_as_comes_off()
    {
        var stem = Stem(0.32f, -0.5f, 4f);
        float whole = Carving.Volume(stem);
        Assert.InRange(whole, 1.2f, 1.5f);
        AssertClosed(stem, 1f);
        var (left, chip) = Carving.Chop(stem, Scar.At(0.7f, 1.2f, 1), [], 0.32f);
        AssertClosed(left, 1f);
        AssertClosed(chip, 1f);
        Assert.InRange(Carving.Volume(chip), 0.0005f, 0.02f);
        Assert.Equal(whole, Carving.Volume(left) + Carving.Volume(chip), 3);
        Assert.Contains(left, f => f.Fresh);
        // The wood that shows looks outward, away from what is left.
        Assert.All(left.Where(f => f.Fresh), f => Assert.True(Vector3.Dot(Vector3.Cross(f.B.At - f.A.At, f.C.At - f.A.At), f.A.Normal) < 0f));
        // Only where the axe went in
        Assert.All(chip, f => Assert.InRange(f.A.At.Y, 0.9f, 1.5f));
        Assert.All(chip, f => Assert.True(Vector3.Dot(f.A.At, Scar.At(0.7f, 1.2f, 1).Out) > 0.1f));
    }

    [Fact]
    public void Cuts_in_one_place_go_deeper_and_never_through()
    {
        var solid = Stem(0.32f, -0.5f, 4f);
        var before = new List<Scar>();
        float Heart(Vector3 way) => Carving.Reach([.. solid.Select(f => new Facet(Lower(f.A), Lower(f.B), Lower(f.C)))], way) ?? 0f;
        Corner Lower(Corner c) => c with { At = c.At - new Vector3(0f, 1.2f, 0f) };
        float last = Heart(Scar.At(1f, 0f, 1).Out);
        for (int i = 0; i < 6; i++)
        {
            var scar = Scar.At(1f + i % 2 * 0.1f, 1.2f, 1);
            solid = Carving.Chop(solid, scar, before, 0.32f).Left;
            before.Add(scar);
            AssertClosed(solid, 1f);
            float now = Heart(Scar.At(1f, 0f, 1).Out);
            Assert.True(now <= last + 0.001f);
            last = now;
        }
        Assert.InRange(last, 0.02f, 0.12f);
        // Still held up by the far side
        Assert.InRange(Heart(-Scar.At(1f, 0f, 1).Out), 0.28f, 0.33f);
    }

    [Fact]
    public void A_boulder_gets_smaller_with_every_piece()
    {
        const float radius = 1.2f;
        var ball = Ball(radius);
        AssertClosed(ball, radius);
        float whole = Carving.Volume(ball), left = whole;
        var random = new Random(5);
        float side = 0.3f;
        for (int i = 0; i < 14; i++)
        {
            side += 0.8f * (random.Next(2) == 0 ? 1 : -1);
            var (rest, piece) = Carving.Break(ball, Scar.At(side, random.NextSingle() * 1.2f - 0.2f, 1), radius);
            AssertClosed(rest, radius, $"what is left after piece {i} with {piece.Count} sides");
            float off = Carving.Volume(piece);
            Assert.True(off > whole * 0.002f, $"piece {i} is only {off / whole:0.0000} of it");
            Assert.Equal(left, Carving.Volume(rest) + off, 2);
            (ball, left) = (rest, left - off);
        }
        Assert.InRange(left / whole, 0.25f, 0.8f);
    }

    [Fact]
    public void A_pick_leaves_a_hollow_in_a_wall_without_holes()
    {
        // The inside of a room: a ball turned around
        List<Facet> room = [.. Ball(3f).Select(f => Tri(f.A.At, f.C.At, f.B.At))];
        AssertClosed(room, 1f);
        float space = -Carving.Volume(room);
        var random = new Random(3);
        for (int i = 0; i < 12; i++)
        {
            var way = Vector3.Normalize(new Vector3(1f, (random.NextSingle() - 0.5f) * 0.3f, (random.NextSingle() - 0.5f) * 0.3f));
            float far = Carving.Reach(room, way)!.Value;
            var (left, piece) = Carving.Pit(room, way * far, -way, 0.2f, random);
            AssertClosed(left, 1f, $"the room after blow {i}");
            AssertClosed(piece, 1f, $"piece {i}");
            float off = Carving.Volume(piece);
            Assert.InRange(off, 0.0005f, 0.12f);
            Assert.Equal(space + off, -Carving.Volume(left), 2);
            (room, space) = (left, space + off);
        }
    }

    [Fact]
    public void Everyone_gets_the_same_cuts()
    {
        var w = new Cloudwall.Shared.Net.PacketWriter();
        var scar = Scar.At(-2.1f, 1.364f, 3);
        scar.Write(w);
        var r = new Cloudwall.Shared.Net.PacketReader(w.Span);
        Assert.Equal(scar, Scar.Read(ref r));
        Assert.Equal(MathF.IEEERemainder(-2.1f, MathF.Tau), MathF.IEEERemainder(scar.Angle, MathF.Tau), 0.02f);
        Assert.Equal(1.364f, scar.Height, 0.011f);
    }
}
