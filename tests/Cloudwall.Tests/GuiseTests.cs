using Cloudwall.Server;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;
using Xunit;

namespace Cloudwall.Tests;

public class GuiseTests
{
    private static Guise Somebody(int seed) => Guise.Any(seed % 2 == 0 ? Figure.Man : Figure.Woman, new Random(seed));

    [Fact]
    public void A_guise_is_the_same_after_it_was_sent_or_written_down()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var guise = Somebody(seed);
            var writer = new PacketWriter();
            guise.Write(writer.Begin(MessageType.Hello));
            var reader = new PacketReader(writer.Span[1..]);
            Assert.Equal(guise, Guise.Read(ref reader));
            Assert.True(reader.Complete);
            Assert.Equal(guise, Guise.Parse(guise.ToString()));
        }
        Assert.NotEqual(Somebody(1), Somebody(3));
    }

    [Fact]
    public void Nobody_can_look_like_nonsense()
    {
        // With everything that can be said about someone
        byte[] right = Guise.Plain(Figure.Woman).With(new Pulled(Spot.EarTop, true, 0.5f, 1f, -1f)).Bytes.ToArray();
        Assert.Equal(Guise.Size, right.Length);
        Assert.NotNull(Guise.Parse(right));
        for (int i = 0; i < right.Length; i++)
        {
            byte[] wrong = [.. right];
            // The largest that a shape can't have. Every number is a color.
            wrong[i] = 101;
            Assert.Equal(i is >= 7 and < 25, Guise.Parse(wrong) != null);
        }
        Assert.Null(Guise.Parse(right.AsSpan(1)));
        Assert.Null(Guise.Parse([.. right, 0]));
        Assert.Null(Guise.Parse(""));
        Assert.Null(Guise.Parse("not a guise"));
        Assert.Null(Guise.Parse(new string('A', 5000)));
    }

    [Fact]
    public void Shapes_stay_within_bounds_and_height_within_its_own()
    {
        foreach (var figure in Enum.GetValues<Figure>())
        {
            var plain = Guise.Plain(figure);
            Assert.Equal(1f, plain.With(Shape.Fat, 7f)[Shape.Fat]);
            Assert.Equal(-1f, plain.With(Shape.Fat, -7f)[Shape.Fat]);
            Assert.Equal(0f, plain.With(Mark.Age, -7f)[Mark.Age]);
            Assert.Equal(Guise.Shortest, plain.With(Shape.Height, -1f).Tall, 0.001f);
            Assert.Equal(Guise.Tallest, plain.With(Shape.Height, 1f).Tall, 0.001f);
            Assert.Equal(Guise.Usual(figure), plain.Tall, 0.001f);
        }
    }

    [Fact]
    public void Changing_the_figure_keeps_what_someone_changed()
    {
        var man = Guise.Plain(Figure.Man);
        Assert.Equal(Guise.Plain(Figure.Woman), man.As(Figure.Woman));
        var woman = man.With(HairStyle.Afro).With(BeardStyle.Full).With(Shape.EyeTilt, 0.5f).WithSkin(80, 40).As(Figure.Woman);
        Assert.Equal((Figure.Woman, HairStyle.Afro, BeardStyle.Full, 0.5f, 80), (woman.Figure, woman.Hair, woman.Beard, woman[Shape.EyeTilt], woman.Skin));
    }

    [Fact]
    public void Every_place_can_be_pulled_and_most_people_need_no_room_for_it()
    {
        var plain = Guise.Plain(Figure.Man);
        Assert.False(plain.Sculpted);
        Assert.True(plain.Bytes.Length < 130, $"{plain.Bytes.Length} bytes");
        var made = plain;
        var wanted = new List<Pulled>();
        foreach (var place in Enum.GetValues<Spot>())
            foreach (bool right in place < Guise.FirstPair ? [false] : new[] { false, true })
            {
                var pull = new Pulled(place, right, (int)place / 100f, right ? -0.5f : 0.25f, -1f);
                wanted.Add(pull);
                made = made.With(pull);
            }
        // Each for itself, so none has overwritten another.
        foreach (var pull in wanted)
            Assert.Equal(pull, made.At(pull.Spot, pull.Right));
        Assert.Equal(wanted, made.Shares.Pulls.ToArray());
        Assert.Equal(made, Guise.Parse(made.ToString()));
        Assert.Equal(wanted[5], made.As(Figure.Woman).At(wanted[5].Spot));
        Assert.Equal(1f, plain.With(new Pulled(Spot.Chin, false, 7f, 0f, 0f)).At(Spot.Chin).X);
        Assert.Equal(plain, made.Smooth());
        Assert.Equal(plain.ToString(), made.Smooth().ToString());
        // The same person, whether or not the nothing is written out
        Assert.Equal(plain, Guise.Parse([.. plain.Bytes, .. new byte[Guise.Size - plain.Bytes.Length]]));
    }

    [Fact]
    public void Tips_and_the_right_eye_go_along_until_they_have_a_color_of_their_own()
    {
        var man = Guise.Plain(Figure.Man).WithHairColor(0x112233).WithEyeColor(0x445566);
        Assert.Equal((0x112233u, 0x445566u), (man.TipColor, man.RightEyeColor));
        man = man.WithTipColor(0xFF00FF).WithRightEyeColor(0x00FF00).WithHairColor(0x010101).WithEyeColor(0x020202);
        Assert.Equal((0xFF00FFu, 0x00FF00u, 0x010101u, 0x020202u), (man.TipColor, man.RightEyeColor, man.HairColor, man.EyeColor));
    }
}
