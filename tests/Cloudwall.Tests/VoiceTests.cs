using System.Numerics;
using Cloudwall.Game.Client.Voice;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Xunit;

namespace Cloudwall.Tests;

public class VoiceTests
{
    private static readonly GameData Data = LivingTests.Real;
    private static readonly VoiceRules Rules = Data.Voice!;
    private static readonly byte[] Sound = [1, 2, 3, 4];

    /// <summary>Everyone stands in a row, each this many meters from the first.</summary>
    private static (LivingTests.World World, List<ClientSession> People, List<(int By, int To, Loudness Loudness)> Heard) Row(GameData data, params float[] far)
    {
        var world = new LivingTests.World(CombatTests.Field, data);
        var people = far.Select((_, i) => world.Join("Person" + i)).ToList();
        for (int i = 1; i < far.Length; i++)
            people[i].Teleport(CombatTests.Field.X + far[i], CombatTests.Field.Z);
        world.Run(60);
        var heard = new List<(int, int, Loudness)>();
        for (int i = 0; i < far.Length; i++)
        {
            int to = i;
            people[i].Heard += (by, _, loudness, sound) =>
            {
                Assert.Equal(Sound, sound.ToArray());
                heard.Add((people.FindIndex(p => p.LocalId == by), to, loudness));
            };
        }
        return (world, people, heard);
    }

    [Fact]
    public void Louder_voices_carry_further()
    {
        var (world, people, heard) = Row(Data, 0f, Rules.Whisper - 1f, Rules.Talk - 1f, Rules.Shout - 1f, Rules.Shout + 2f);
        for (var loudness = Loudness.Whisper; loudness <= Loudness.Shout; loudness++)
        {
            heard.Clear();
            people[0].Say(loudness, Sound);
            world.Run(5);
            Assert.Equal(Enumerable.Range(1, 1 + (int)loudness).Select(to => (0, to, loudness)), heard.OrderBy(h => h.To));
        }
    }

    [Fact]
    public void Voices_fade_to_nothing_at_the_end_of_their_range()
    {
        foreach (var loudness in Enum.GetValues<Loudness>())
        {
            float range = Rules.Range(loudness);
            Assert.Equal(1f, Rules.Gain(loudness, 0f));
            Assert.Equal(0f, Rules.Gain(loudness, range));
            Assert.Equal(0f, Rules.Gain(loudness, range * 2f));
            for (float d = 0f; d < range; d += range / 20f)
                Assert.True(Rules.Gain(loudness, d + range / 20f) <= Rules.Gain(loudness, d));
        }
    }

    [Fact]
    public void Only_the_nearest_are_heard_when_many_talk()
    {
        var data = LivingTests.With(("voices", "2"));
        var (world, people, heard) = Row(data, 0f, 4f, 10f, 16f, 22f);
        void AllTalk(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                if (i % 2 == 0)
                    for (int who = people.Count - 1; who > 0; who--)
                        people[who].Say(Loudness.Talk, Sound);
                world.Run(1);
            }
        }
        AllTalk(20);
        heard.Clear();
        AllTalk(20);
        Assert.Equal([1, 2], heard.Where(h => h.To == 0).Select(h => h.By).Distinct().Order());
        // Someone who stops talking leaves their place to others.
        world.Run(30);
        heard.Clear();
        people[4].Say(Loudness.Talk, Sound);
        world.Run(5);
        Assert.Contains((4, 0, Loudness.Talk), heard);
    }

    [Fact]
    public void Nobody_can_send_more_than_they_can_say()
    {
        var (world, people, heard) = Row(Data, 0f, 3f);
        for (int i = 0; i < 90; i++)
        {
            for (int n = 0; n < 5; n++)
                people[0].Say(Loudness.Talk, Sound);
            world.Run(1);
        }
        Assert.InRange(heard.Count, 75, 100);
        Assert.True(people[0].Joined);
        // And what someone really says always gets through.
        world.Run(30);
        heard.Clear();
        int said = 0;
        for (int i = 0; i < 300; i++)
        {
            if (said < i * VoiceRules.FramesPerSecond / SimConfig.TickRate)
            {
                people[0].Say(Loudness.Talk, Sound);
                said++;
            }
            world.Run(1);
        }
        world.Run(5);
        Assert.Equal(said, heard.Count);
    }

    [Fact]
    public void Broken_messages_count_as_mistakes()
    {
        var world = new LivingTests.World(CombatTests.Field, Data);
        var end = world.Net.AddClient();
        var bad = new ClientSession(end, "Bad", null, GatherTests.Land);
        world.Clients.Add(bad);
        world.Run(10);
        var w = new PacketWriter();
        for (int i = 0; i < 12; i++)
        {
            w.Begin(MessageType.Voice).UInt16(1);
            w.Byte((byte)(i % 2 == 0 ? 7 : 1));
            w.Bytes(i % 2 == 0 ? Sound : []);
            end.Send(0, w.Span, Delivery.Unreliable);
        }
        world.Run(10);
        Assert.False(bad.Joined);
    }

    [Fact]
    public void Muted_people_stay_silent_even_if_they_come_back()
    {
        var (world, people, heard) = Row(Data, 0f, 3f, 5f);
        bool? told = null;
        people[1].MuteChanged += (_, muted) => told = muted;
        people[1].Mute(people[0].LocalId, true);
        world.Run(5);
        Assert.True(told);
        Assert.True(people[1].Entities[people[0].LocalId].Muted);
        people[0].Say(Loudness.Talk, Sound);
        world.Run(5);
        Assert.Equal([2], heard.Select(h => h.To));
        // They join again, and so get another number.
        told = null;
        heard.Clear();
        var again = world.Join("Person0");
        again.Teleport(CombatTests.Field.X, CombatTests.Field.Z);
        world.Run(40);
        Assert.True(people[1].Entities[again.LocalId].Muted);
        // Or muting someone would be a way to be told when they come near.
        Assert.Null(told);
        again.Say(Loudness.Talk, Sound);
        world.Run(5);
        Assert.Equal([2], heard.Select(h => h.To));
        people[1].Mute(again.LocalId, false);
        world.Run(5);
        heard.Clear();
        again.Say(Loudness.Talk, Sound);
        world.Run(5);
        Assert.Equal([1, 2], heard.Select(h => h.To).Order());
    }

    private const int N = VoiceCodec.Samples;

    /// <summary>Something that sounds a little like a voice: a tone with overtones.</summary>
    private static float[] Tone(int piece, float loud = 0.3f, double hertz = 200)
    {
        var sound = new float[N];
        for (int i = 0; i < N; i++)
        {
            double t = (piece * N + i) / (double)VoiceCodec.Rate;
            sound[i] = loud * (float)(0.6 * Math.Sin(2 * Math.PI * hertz * t) + 0.3 * Math.Sin(4 * Math.PI * hertz * t) + 0.1 * Math.Sin(6 * Math.PI * hertz * t));
        }
        return sound;
    }

    [Fact]
    public void Speech_survives_packing_and_lost_pieces()
    {
        using var packer = new VoiceCodec.Packer();
        using var stream = new VoiceStream();
        var random = new Random(3);
        var sound = new float[N];
        int silent = 0, bytes = 0, lost = 0;
        for (int i = 0; i < 250; i++)
        {
            var packed = packer.Pack(Tone(i));
            bytes += packed.Length;
            Assert.InRange(packed.Length, 1, VoiceRules.MaxBytes);
            // One in 12 is lost.
            if (random.Next(12) != 0)
                stream.Add((ushort)(65400 + i), packed, i * 0.04);
            else
                lost++;
            if (stream.Next(sound, i * 0.04) && i > 10)
                silent += VoiceGate.Volume(sound) < 0.05f ? 1 : 0;
            else if (i > 10)
                silent++;
        }
        // Never more than what was lost, and some of that is made up well enough.
        Assert.InRange(silent, 0, lost);
        Assert.InRange(bytes / 10f, 1000f, 2600f);
    }

    [Fact]
    public void Nothing_ever_gets_much_louder_after_a_loss()
    {
        using var packer = new VoiceCodec.Packer();
        using var stream = new VoiceStream();
        var random = new Random(1);
        var recent = new Queue<float>();
        var sound = new float[N];
        double phase = 0;
        for (int p = 0; p < 1500; p++)
        {
            // Its pitch and volume change all the time, which the codec finds hard to guess.
            var said = new float[N];
            for (int i = 0; i < N; i++)
            {
                double t = (p * N + i) / (double)VoiceCodec.Rate;
                phase += Math.Tau * (250 + (100 + t % 8 * 60) * Math.Sin(t * 5)) / VoiceCodec.Rate;
                said[i] = (float)((0.55 + 0.45 * Math.Sin(t * 9)) * 0.3 * (Math.Sin(phase) * 0.6 + Math.Sin(2 * phase) * 0.3 + 0.1 * Math.Sin(8 * phase)));
            }
            recent.Enqueue(VoiceGate.Volume(said));
            if (recent.Count > 12)
                recent.Dequeue();
            var packed = packer.Pack(said);
            if (random.Next(12) != 0)
                stream.Add((ushort)p, packed, p * 0.04);
            if (stream.Next(sound, p * 0.04))
                Assert.InRange(VoiceGate.Volume(sound), 0f, recent.Max() * 1.35f + 0.01f);
        }
    }

    [Fact]
    public void Late_and_mixed_up_pieces_still_make_sense()
    {
        using var packer = new VoiceCodec.Packer();
        using var stream = new VoiceStream();
        var random = new Random(4);
        var due = new List<(double At, ushort Number, byte[] Packed)>();
        // Each is up to 70 ms late, so some overtake others.
        for (int i = 0; i < 250; i++)
            due.Add((i * 0.04 + random.NextDouble() * 0.07, (ushort)i, packer.Pack(Tone(i)).ToArray()));
        var sound = new float[N];
        int played = 0;
        for (int i = 0; i < 260; i++)
        {
            foreach (var (_, number, packed) in due.Where(d => d.At <= i * 0.04 && d.At > (i - 1) * 0.04).OrderBy(d => d.At))
                stream.Add(number, packed, i * 0.04);
            played += stream.Next(sound, i * 0.04) && VoiceGate.Volume(sound) > 0.05f ? 1 : 0;
        }
        Assert.InRange(played, 235, 255);
        Assert.False(stream.Playing);
        Assert.False(stream.Next(sound, 99));
    }

    /// <summary>As it is in the game: server and client look at the network 30 times a second, and the sound card is kept filled for 60 ms.</summary>
    [Theory, InlineData(30, 0), InlineData(60, 0), InlineData(144, 0), InlineData(60, 20)]
    public void Short_sentences_are_not_chopped_up(int fps, int jitterMs)
    {
        using var packer = new VoiceCodec.Packer();
        using var stream = new VoiceStream();
        var random = new Random(fps + jitterMs);
        var sound = new float[N];
        var due = new Queue<(double At, ushort Number, byte[] Packed)>();
        double Round(double t, double offset) => Math.Ceiling((t - offset) * 30) / 30 + offset;
        const int sentences = 60;
        ushort number = 0;
        for (int s = 0; s < sentences; s++)
        {
            double start = s * 3 + random.NextDouble(), server = random.NextDouble() / 30, client = random.NextDouble() / 30, last = 0;
            number += 100;
            for (int i = 0; i < 50; i++)
            {
                double at = Round(Round(start + i * 0.04 + random.NextDouble() * jitterMs / 1000, server) + 0.05 + random.NextDouble() * jitterMs / 1000, client);
                due.Enqueue((last = Math.Max(last, at), ++number, packer.Pack(Tone(i)).ToArray()));
            }
        }
        double queued = 0;
        int dry = 0;
        for (double now = 0; now < sentences * 3 + 2; now += 1.0 / fps)
        {
            while (due.TryPeek(out var next) && next.At <= now)
            {
                due.Dequeue();
                stream.Add(next.Number, next.Packed, now);
            }
            queued -= 1.0 / fps;
            if (queued < 0)
            {
                dry += stream.Playing ? 1 : 0;
                queued = 0;
            }
            while (queued < 0.06 && stream.Next(sound, now, queued < 0.012 + Math.Min(1.0 / fps, 0.04)))
                queued += 0.04;
        }
        Assert.InRange(stream.Late, 0, jitterMs == 0 ? 0 : sentences * 50 / 100);
        Assert.InRange(dry, 0, 2);
    }

    [Fact]
    public void A_pile_after_a_hiccup_does_not_delay_the_rest()
    {
        using var packer = new VoiceCodec.Packer();
        using var stream = new VoiceStream();
        var sound = new float[N];
        ushort next = 0;
        void Say() => stream.Add(next, packer.Pack(Tone(next++)), next * 0.04);
        for (int i = 0; i < 20; i++)
        {
            Say();
            stream.Next(sound, next * 0.04);
        }
        for (int i = 0; i < 12; i++)
            Say();
        for (int i = 0; i < 20; i++)
        {
            Say();
            Assert.True(stream.Next(sound, next * 0.04));
        }
        int left = 0;
        while (stream.Next(sound, next * 0.04))
            left++;
        // Two of them are only guessed.
        Assert.InRange(left, 2, 7);
    }

    [Fact]
    public void Garbage_is_just_noise()
    {
        using var stream = new VoiceStream();
        var random = new Random(5);
        var sound = new float[N];
        for (int i = 0; i < 3000; i++)
        {
            var packed = new byte[random.Next(1, VoiceRules.MaxBytes)];
            random.NextBytes(packed);
            stream.Add((ushort)(random.Next(4) == 0 ? random.Next(65536) : i), packed, i * 0.04);
            stream.Next(sound, i * 0.04);
            Assert.All(sound, s => Assert.True(float.IsFinite(s)));
        }
    }

    [Theory, InlineData(48000), InlineData(44100), InlineData(16000)]
    public void Microphones_of_any_rate_sound_the_same(int rate)
    {
        float Loudness(double hertz)
        {
            var resampler = new Resampler(rate, VoiceCodec.Rate);
            var result = new List<float>();
            int at = 0;
            foreach (int size in Enumerable.Range(0, 100).Select(i => 300 + i * 7))
            {
                var some = new float[size];
                for (int i = 0; i < size; i++)
                    some[i] = (float)Math.Sin(2 * Math.PI * hertz * at++ / rate);
                resampler.Add(some, result);
            }
            Assert.InRange(result.Count, at * (double)VoiceCodec.Rate / rate - 40, at * (double)VoiceCodec.Rate / rate + 1);
            return VoiceGate.Volume(result.Skip(100).ToArray());
        }
        Assert.InRange(Loudness(300), 0.69f, 0.72f);
        Assert.InRange(Loudness(5000), 0.68f, 0.73f);
        // Too high to be sent, and would come back as another tone.
        if (rate > 2 * 15000)
            Assert.InRange(Loudness(15000), 0f, 0.02f);
    }

    [Fact]
    public void An_open_microphone_sends_speech_but_not_the_room()
    {
        var gate = new VoiceGate();
        var random = new Random(6);
        float[] Noise(float loud) => Enumerable.Range(0, N).Select(_ => loud * (random.NextSingle() * 2f - 1f)).ToArray();
        int open = 0;
        for (int i = 0; i < 250; i++)
            open += gate.Hears(Noise(0.01f)) ? 1 : 0;
        Assert.Equal(0, open);
        // Speech with a gap after each word
        for (int i = 0; i < 250; i++)
            open += gate.Hears(i % 20 < 14 ? Tone(i, 0.15f) : Noise(0.01f)) ? 1 : 0;
        Assert.Equal(250, open);
        for (int i = 0; i < 100; i++)
            open += gate.Hears(Noise(0.01f)) ? 1 : 0;
        Assert.InRange(open, 250, 262);
        // A fan is switched on. It is taken for speech, but not for long.
        int fan = 0;
        for (int i = 0; i < 500; i++)
            fan += gate.Hears(Noise(0.06f)) ? 1 : 0;
        Assert.InRange(fan, 0, 200);
    }
}
