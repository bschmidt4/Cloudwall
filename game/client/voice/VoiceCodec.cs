using System;
using Cloudwall.Shared.Sim;
using Concentus;
using Concentus.Enums;

namespace Cloudwall.Game.Client.Voice;

/// <summary>Packs speech into about 2 KB per second. Works on pieces of <see cref="Samples"/>, from -1 to 1.</summary>
public static class VoiceCodec
{
    /// <summary>All that speech needs. Don't use 24000: Concentus 2.2.2 then packs nothing but silence.</summary>
    public const int Rate = 16000, Samples = Rate * VoiceRules.FrameMs / 1000;
    private const int BitsPerSecond = 16000;

    // Always our own copy, never whatever library of that name lies around on a computer.
    static VoiceCodec() => OpusCodecFactory.AttemptToUseNativeLibrary = false;

    public sealed class Packer : IDisposable
    {
        private readonly IOpusEncoder _encoder;
        private readonly byte[] _packed = new byte[VoiceRules.MaxBytes];

        public Packer()
        {
            _encoder = OpusCodecFactory.CreateEncoder(Rate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
            _encoder.Bitrate = BitsPerSecond;
            _encoder.Complexity = 5;
            _encoder.SignalType = OpusSignal.OPUS_SIGNAL_VOICE;
            // Makes each piece depend less on those before, in case one is lost.
            _encoder.UseInbandFEC = true;
            _encoder.PacketLossPercent = 10;
        }

        /// <summary>Good until the next call. The first byte says how loud it was.</summary>
        public ReadOnlySpan<byte> Pack(ReadOnlySpan<float> sound)
        {
            _packed[0] = (byte)Math.Clamp(MathF.Ceiling(MathF.Sqrt(VoiceGate.Volume(sound)) * 255f), 0f, 255f);
            return _packed.AsSpan(0, 1 + _encoder.Encode(sound, Samples, _packed.AsSpan(1), _packed.Length - 1));
        }

        /// <summary>Forgets what came before, for something new.</summary>
        public void Reset() => _encoder.ResetState();

        public void Dispose() => _encoder.Dispose();
    }

    public sealed class Unpacker : IDisposable
    {
        private readonly IOpusDecoder _decoder = OpusCodecFactory.CreateDecoder(Rate, 1);
        private float _loudest;

        /// <summary>It comes from another player's computer, so it can be anything.</summary>
        /// <param name="before">Get what is left in it of the piece before.</param>
        public void Unpack(ReadOnlySpan<byte> packed, Span<float> sound, bool before = false)
        {
            float loudest = packed.IsEmpty ? 0f : packed[0] / 255f * (packed[0] / 255f);
            // It only tells about itself, not about the piece before.
            _loudest = before ? MathF.Max(_loudest, loudest) : loudest;
            Decode(packed.IsEmpty ? packed : packed[1..], sound, before);
        }

        /// <summary>Makes up something for a piece that was lost.</summary>
        public void Guess(Span<float> sound) => Decode(default, sound, false);

        private void Decode(ReadOnlySpan<byte> packed, Span<float> sound, bool before)
        {
            sound = sound[..Samples];
            try
            {
                if (_decoder.Decode(packed, sound, Samples, before) == Samples)
                {
                    // After a loss it can jump to many times its volume, which hurts.
                    float volume = VoiceGate.Volume(sound), most = _loudest * 1.3f + 0.005f;
                    if (volume > most)
                        foreach (ref float s in sound)
                            s *= most / volume;
                    return;
                }
            }
            catch (Exception e) when (e is OpusException or ArgumentException or IndexOutOfRangeException)
            {
                _decoder.ResetState();
            }
            sound.Clear();
        }

        public void Reset() => _decoder.ResetState();

        public void Dispose() => _decoder.Dispose();
    }
}
