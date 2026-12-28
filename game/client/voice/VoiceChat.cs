using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client.Voice;

/// <summary>Sends what the player says, and plays what others say from where they stand.</summary>
public sealed partial class VoiceChat(ClientSession session, GodotCollision collision) : Node
{
    /// <summary>Sound reaches us a moment after it was made, so go on for this many pieces after the key is let go.</summary>
    private const int Tail = 3;
    /// <summary>How much is handed to the sound card ahead of time.</summary>
    private const float Queued = 0.06f;
    /// <summary>With less than this left, something must be played now, even if it has to be made up.</summary>
    private const float Urgent = 0.012f;
    private const double ForgetAfter = 10, LookEvery = 0.25;
    /// <summary>Someone indoors has walls or rock at most this far away.</summary>
    private const float Indoors = 14f;
    private const float Muffles = 0.55f, HeadHeight = 1.6f;

    /// <summary>Someone who talks nearby.</summary>
    private sealed class Speaker(AudioStreamPlayer3D player) : IDisposable
    {
        public readonly VoiceStream Stream = new();
        public readonly AudioStreamPlayer3D Player = player;
        public AudioStreamGeneratorPlayback Playback = null!;
        public int Capacity;
        public Loudness Loudness;
        public double Heard, Looked = double.MinValue;
        public bool Muffled, Echoes;

        public void Dispose()
        {
            Stream.Dispose();
            Player.QueueFree();
        }
    }

    private readonly Dictionary<uint, Speaker> _speakers = [];
    private readonly List<uint> _gone = [];
    private readonly VoiceCodec.Packer _packer = new();
    private readonly VoiceGate _gate = new();
    private readonly WhistleEar _ear = new(VoiceCodec.Rate);
    private readonly Microphone _microphone = new();
    private readonly List<float> _sound = [];
    private readonly float[] _piece = new float[VoiceCodec.Samples], _before = new float[VoiceCodec.Samples];
    private readonly Vector2[] _frames = new Vector2[VoiceCodec.Samples];
    private double _now, _wantedSince = -1, _lastSound, _lastArrived;
    private int _tail;
    /// <summary>For how long there may be perfect silence before the player is told. While they hold the key, they surely say something.</summary>
    private double Patience => Held ? 3 : 45;

    public VoiceChat() : this(null!, null!) { }

    public Loudness Loudness { get; private set; } = Loudness.Talk;
    /// <summary>Whether the microphone is always on, and decides itself what is speech.</summary>
    public bool Open { get; private set; }
    /// <summary>The key to talk is held.</summary>
    public bool Held { get; set; }
    /// <summary>Whether others can hear the player right now.</summary>
    public bool Talking { get; private set; }
    /// <summary>Used instead of a microphone in tests: the sound at some moment, in seconds.</summary>
    public Func<double, float>? Instead { get; set; }
    private long _made;
    /// <summary>The player whistled, as one does for a bird. Only heard while the microphone is on anyway.</summary>
    public event Action? Whistled;

    /// <summary>How loudly someone talks right now, or null if they don't.</summary>
    public Loudness? HowLoud(uint id) => _speakers.TryGetValue(id, out var s) && s.Stream.Playing ? s.Loudness : null;
    /// <summary>What is between them and the player, and around them.</summary>
    public (bool Muffled, bool Echoes)? Surroundings(uint id) => _speakers.TryGetValue(id, out var s) ? (s.Muffled, s.Echoes) : null;

    public override void _Ready()
    {
        AddChild(_microphone);
        foreach (bool muffled in new[] { false, true })
            foreach (bool echoes in new[] { false, true })
                AddBus(muffled, echoes);
        Settings.ApplySound();
        var settings = Settings.Open();
        Open = Instead == null && settings.GetValue("voice", "open", false).AsBool();
        Loudness = (Loudness)Math.Clamp(settings.GetValue("voice", "loudness", (int)Loudness.Talk).AsInt32(), 0, 2);
        session.Heard += OnHeard;
    }

    public override void _ExitTree()
    {
        session.Heard -= OnHeard;
        foreach (var speaker in _speakers.Values)
            speaker.Dispose();
        _speakers.Clear();
        _packer.Dispose();
    }

    private static string BusFor(bool muffled, bool echoes) => (muffled ? "Muffled voices" : "Voices") + (echoes ? " indoors" : "");

    private static void AddBus(bool muffled, bool echoes)
    {
        string name = BusFor(muffled, echoes);
        if (AudioServer.GetBusIndex(name) >= 0)
            return;
        AudioServer.AddBus();
        int bus = AudioServer.BusCount - 1;
        AudioServer.SetBusName(bus, name);
        if (muffled)
            AudioServer.AddBusEffect(bus, new AudioEffectLowPassFilter { CutoffHz = 700f, Db = AudioEffectFilter.FilterDB.Filter12Db });
        if (echoes)
            AudioServer.AddBusEffect(bus, new AudioEffectReverb { RoomSize = 0.65f, Damping = 0.35f, Wet = 0.3f, Dry = 0.85f });
    }

    public void Switch(Loudness loudness)
    {
        Loudness = loudness;
        Save();
    }

    public void SetOpen(bool open)
    {
        Open = open;
        Save();
    }

    private void Save()
    {
        if (Instead != null || Settings.File == "")
            return;
        var settings = Settings.Open();
        settings.SetValue("voice", "open", Open);
        settings.SetValue("voice", "loudness", (int)Loudness);
        settings.Save(Settings.File);
    }

    /// <summary>What to tell the player about their own voice.</summary>
    public string Text
    {
        get
        {
            if (session.Data.Voice is not { } rules)
                return "";
            string how = $"{Loudness.ToString().ToLowerInvariant()}, up to {rules.Range(Loudness):0} m (Y)";
            if (_wantedSince >= 0 && _now - Math.Max(_wantedSince, _lastSound) > Patience)
                return "Nothing comes from your microphone.\nIs it plugged in, and does Windows let games use it?";
            return Talking ? $"● Talking: {how}" : Open ? $"Microphone open: {how}\nO: only while holding T" : $"Hold T to {how}";
        }
    }

    // --- Talking -------------------------------------------------------------------------------

    /// <param name="self">Where the player stands.</param>
    /// <param name="find">Where someone else stands as they are drawn, or null if they are gone.</param>
    public void Update(double now, double delta, Vector3 self, Func<uint, Vector3?> find)
    {
        _now = now;
        if (session.Data.Voice is not { } rules)
            return;
        Record(delta);
        Play(rules, delta, self + new Vector3(0, HeadHeight, 0), find);
    }

    private void Record(double delta)
    {
        bool wanted = Held || Open;
        int waiting = _sound.Count;
        if (Instead is { } made)
        {
            _lastSound = _now;
            for (; _made < _now * VoiceCodec.Rate; _made++)
                _sound.Add(made(_made / (double)VoiceCodec.Rate));
        }
        else if (_microphone.Listen(wanted, delta, _sound))
        {
            _lastSound = _now;
        }
        if (_sound.Count > waiting)
            _lastArrived = _now;
        _wantedSince = !wanted ? -1 : _wantedSince < 0 ? _now : _wantedSince;

        // After a long frame there is no point in sending what is old by now.
        if (_sound.Count > VoiceCodec.Rate / 2)
            _sound.RemoveRange(0, _sound.Count - VoiceCodec.Samples);
        while (_sound.Count >= VoiceCodec.Samples)
        {
            _sound.CopyTo(0, _piece, 0, VoiceCodec.Samples);
            _sound.RemoveRange(0, VoiceCodec.Samples);
            bool speech = _gate.Hears(_piece);
            if (_ear.Hears(_piece) && wanted)
                Whistled?.Invoke();
            _tail = Held ? Tail : Math.Max(0, _tail - 1);
            bool says = _tail > 0 || (Open && speech);
            if (says && !Talking)
            {
                session.Pause();
                _packer.Reset();
                // The gate only opens once a word has begun.
                if (!Held)
                    session.Say(Loudness, _packer.Pack(_before));
            }
            if (says)
                session.Say(Loudness, _packer.Pack(_piece));
            Talking = says;
            _piece.CopyTo(_before, 0);
        }
        // The microphone was switched off or unplugged in the middle of a word.
        if (Talking && _now - _lastArrived > 0.5)
            (_tail, Talking) = (0, false);
    }

    // --- Listening -----------------------------------------------------------------------------

    private void OnHeard(uint id, ushort sequence, Loudness loudness, ReadOnlySpan<byte> sound)
    {
        if (session.Entities.GetValueOrDefault(id)?.Muted != false || loudness > Loudness.Shout)
            return;
        if (!_speakers.TryGetValue(id, out var speaker))
        {
            // We decide ourselves how loud it is, so that nobody hears further than the server lets them.
            var player = new AudioStreamPlayer3D
            {
                Stream = new AudioStreamGenerator { MixRate = VoiceCodec.Rate, BufferLength = 0.25f }, Bus = BusFor(false, false), VolumeDb = -80f,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, AttenuationFilterCutoffHz = 20500f,
            };
            AddChild(player);
            player.Play();
            _speakers[id] = speaker = new Speaker(player) { Playback = (AudioStreamGeneratorPlayback)player.GetStreamPlayback() };
            speaker.Capacity = speaker.Playback.GetFramesAvailable();
        }
        speaker.Stream.Add(sequence, sound, _now);
        (speaker.Loudness, speaker.Heard) = (loudness, _now);
    }

    private void Play(VoiceRules rules, double delta, Vector3 ears, Func<uint, Vector3?> find)
    {
        _gone.Clear();
        foreach (var (id, speaker) in _speakers)
        {
            if (_now - speaker.Heard > ForgetAfter || find(id) is not { } feet || session.Entities.GetValueOrDefault(id)?.Muted != false)
            {
                _gone.Add(id);
                continue;
            }
            Vector3 head = feet + new Vector3(0, HeadHeight, 0);
            if (speaker.Stream.Playing || _now - speaker.Heard < 1)
                Look(speaker, ears, head);
            speaker.Player.GlobalPosition = head;
            float gain = rules.Gain(speaker.Loudness, ears.DistanceTo(head)) * speaker.Loudness switch { Loudness.Whisper => 0.5f, Loudness.Talk => 0.8f, _ => 1f }
                * (speaker.Muffled ? Muffles : 1f);
            speaker.Player.VolumeDb = gain < 0.0001f ? -80f : Mathf.LinearToDb(gain);
            speaker.Player.Bus = BusFor(speaker.Muffled, speaker.Echoes);
            while ((speaker.Capacity - speaker.Playback.GetFramesAvailable()) / (float)VoiceCodec.Rate is var left && left < Queued
                // Before the next frame is drawn it would run out.
                && speaker.Stream.Next(_piece, _now, left < Urgent + Math.Min(delta, 0.04)))
            {
                for (int i = 0; i < _frames.Length; i++)
                    _frames[i] = new Vector2(_piece[i], _piece[i]);
                speaker.Playback.PushBuffer(_frames);
            }
        }
        foreach (uint id in _gone)
        {
            _speakers.Remove(id, out var speaker);
            speaker!.Dispose();
        }
    }

    private static readonly Vector3[] Around = [Vector3.Right, Vector3.Left, Vector3.Forward, Vector3.Back];

    /// <summary>Finds out what is between someone and the player, and whether they are indoors. Now and then is enough.</summary>
    private void Look(Speaker speaker, Vector3 ears, Vector3 head)
    {
        if (_now - speaker.Looked < LookEvery)
            return;
        speaker.Looked = _now;
        bool Blocked(Vector3 to) => collision.Ray(head.ToShared(), to.ToShared(), out _);
        speaker.Muffled = Blocked(ears);
        speaker.Echoes = Blocked(head + Vector3.Up * Indoors) && Around.Count(way => Blocked(head + way * Indoors)) >= 3;
    }
}
