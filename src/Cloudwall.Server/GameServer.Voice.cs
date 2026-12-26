using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;

namespace Cloudwall.Server;

/// <summary>Passes voices on to whoever is near enough. The server never listens to them, nor keeps them.</summary>
public sealed partial class GameServer
{
    /// <summary>A little more than anyone needs, as clocks differ. Messages also come in bursts after a hiccup.</summary>
    private const float VoicePerTick = 1.15f * VoiceRules.FramesPerSecond / SimConfig.TickRate, MostVoice = 10f;
    /// <summary>After this long without a word, someone else's voice can take the place.</summary>
    private const uint VoiceEnds = SimConfig.TickRate / 2;
    /// <summary>With all places taken, another voice must be this much closer to take one. Otherwise two about as far away would cut each other off.</summary>
    private const float Closer = 0.75f;
    private readonly List<uint> _near = [];
    /// <summary>Everyone for whom something waits to be sent.</summary>
    private readonly List<ServerPlayer> _hearing = [];
    /// <summary>Who doesn't want to hear whom, by their keys. Forgotten when the server restarts.</summary>
    private readonly Dictionary<string, HashSet<string>> _muted = [];
    private const int MostMuted = 500;

    private bool OnVoice(ServerPlayer p, ref PacketReader r)
    {
        ushort sequence = r.UInt16();
        var loudness = (Loudness)r.Byte();
        var sound = r.Bytes(VoiceRules.MaxBytes);
        if (!r.Complete || loudness > Loudness.Shout || sound.IsEmpty)
            return false;
        if (_options.Data.Voice is not { } rules)
            return true;
        p.VoiceLeft = MathF.Min(MostVoice, p.VoiceLeft + (CurrentTick - p.VoiceTick) * VoicePerTick);
        p.VoiceTick = CurrentTick;
        if (p.VoiceLeft < 1f)
            return true;
        p.VoiceLeft--;
        if (CurrentTick >= p.ListenersUntil || loudness != p.ListenersFor)
            FindListeners(p, loudness, rules);
        foreach (var listener in p.Listeners)
        {
            // They may have left, muted them, or hear someone closer by now.
            int at = listener.Voices.FindIndex(v => v.Speaker == p.Id);
            if (at < 0)
                continue;
            listener.Voices[at] = listener.Voices[at] with { Tick = CurrentTick };
            var w = listener.ToHear;
            if (w.Length + sound.Length + 10 > SimConfig.MaxDatagram)
                SendHeard(listener);
            if (w.Length == 0)
            {
                w.Begin(MessageType.Heard);
                _hearing.Add(listener);
            }
            w.VarUInt(p.Id);
            w.UInt16(sequence);
            w.Byte((byte)loudness);
            w.Bytes(sound);
        }
        return true;
    }

    /// <summary>Sends what everyone hears in this tick, in as few messages as possible.</summary>
    private void SendVoices()
    {
        foreach (var listener in _hearing)
            SendHeard(listener);
        _hearing.Clear();
    }

    private void SendHeard(ServerPlayer listener)
    {
        if (listener.ToHear.Length == 0 || !_players.ContainsKey(listener.Id))
            return;
        _net.Send(listener.Peer, listener.ToHear.Span, Delivery.Unreliable);
        Metrics.AddBytes(listener.ToHear.Length);
        listener.ToHear.Clear();
    }

    /// <summary>With many people around this takes a while, so it isn't done for every piece of speech.</summary>
    private void FindListeners(ServerPlayer p, Loudness loudness, VoiceRules rules)
    {
        (p.ListenersUntil, p.ListenersFor) = (CurrentTick + InterestEveryTicks, loudness);
        p.Listeners.Clear();
        float range = rules.Range(loudness);
        _near.Clear();
        _grid.Query(p.World, range, _near);
        foreach (uint id in _near)
        {
            if (id == p.Id || !_players.TryGetValue(id, out var listener))
                continue;
            float part = Vector3.Distance(p.World, listener.World) / range;
            // Nobody can tell where a voice comes from if they don't know of the speaker yet.
            if (part < 1f && listener.Visible.ContainsKey(p.Id) && !Muted(listener, p) && MakeRoom(listener, p.Id, part, rules.Voices))
                p.Listeners.Add(listener);
        }
    }

    /// <summary>Whether someone still has an ear for this voice.</summary>
    /// <param name="part">How far away it is, as a part of how far it carries.</param>
    private bool MakeRoom(ServerPlayer listener, uint speaker, float part, int most)
    {
        var voices = listener.Voices;
        int at = voices.FindIndex(v => v.Speaker == speaker);
        if (at < 0)
        {
            voices.RemoveAll(v => CurrentTick - v.Tick > VoiceEnds);
            if (voices.Count >= most)
            {
                int worst = 0;
                for (int i = 1; i < voices.Count; i++)
                    if (voices[i].Part > voices[worst].Part)
                        worst = i;
                if (part > voices[worst].Part * Closer)
                    return false;
                voices.RemoveAt(worst);
            }
            at = voices.Count;
            voices.Add(default);
        }
        voices[at] = (speaker, CurrentTick, part);
        return true;
    }

    private bool Muted(ServerPlayer listener, ServerPlayer speaker) => _muted.Count > 0 && _muted.TryGetValue(listener.Key, out var them) && them.Contains(speaker.Key);

    private bool OnMute(ServerPlayer p, ref PacketReader r)
    {
        uint id = r.VarUInt();
        bool mute = r.Bool();
        if (!r.Complete)
            return false;
        if (id == p.Id || !p.Visible.ContainsKey(id) || !TryPerson(id, out var other))
            return true;
        if (!_muted.TryGetValue(p.Key, out var them))
            _muted[p.Key] = them = [];
        if (mute && them.Count < MostMuted)
        {
            them.Add(other.Key);
            p.Voices.RemoveAll(v => v.Speaker == id);
        }
        else if (!mute)
            them.Remove(other.Key);
        if (them.Count == 0)
            _muted.Remove(p.Key);
        SendMuted(p, other);
        return true;
    }

    private void SendMuted(ServerPlayer to, ServerPlayer about)
    {
        _writer.Begin(MessageType.Muted).VarUInt(about.Id);
        _writer.Bool(Muted(to, about));
        Send(to.Peer, Delivery.Reliable);
    }
}
