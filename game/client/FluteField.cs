using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>
/// The flutes of everyone who plays. The player blows for as long as the button is held, and looks up for higher notes. Each note is a breath of a real
/// flute. Whoever blows longer than that takes another one.
/// </summary>
/// <param name="find">How someone is drawn, the player too.</param>
public partial class FluteField(ClientSession session, Func<uint, CharacterView?> find) : Node3D
{
    private const string Name_ = "flute";
    /// <summary>How long before the end of a breath the next one begins, and how fast one note gives way to the next.</summary>
    private const double Overlaps = 1.3;
    private const float Ends = 0.11f, Breathes = 0.9f;

    private sealed class Breath
    {
        public required AudioStreamPlayer3D Player;
        public required float Db;
        public float Share = 1f;
        /// <summary>In how many seconds it fades, or 0 as long as it goes on.</summary>
        public float Fades;
    }

    private sealed class Player
    {
        public byte Note;
        public readonly List<Breath> Breaths = [];
        public double Until, Looked;
        public bool Hidden;
    }

    private readonly Dictionary<uint, Player> _players = [];
    private readonly List<uint> _silent = [];
    private bool _blows;
    private double _time;
    /// <summary>They know how by now.</summary>
    private int _played;

    public FluteField() : this(null!, _ => null) { }

    /// <summary>How many notes were heard since the start, for checks.</summary>
    public int Heard { get; private set; }
    public bool Blows => _blows;

    public string Prompt => session.CanPlay && !_blows && _played < 12 ? "Hold the click: play. Look up for higher notes, and down for lower ones" : "";

    /// <summary>Begins to play. Returns false if there is nothing to play on.</summary>
    public bool Click() => session.CanPlay && (_blows = true);

    /// <param name="holds">Whether the button is still held.</param>
    /// <param name="pitch">How far up they look.</param>
    public void Aim(bool holds, float pitch)
    {
        _blows &= holds && session.CanPlay;
        byte before = session.Note;
        session.Play(_blows ? Flute.At(pitch, before) : (byte)0);
        if (session.Note != 0 && session.Note != before)
            _played++;
    }

    public override void _Process(double delta)
    {
        if (session == null)
            return;
        _time += delta;
        _silent.Clear();
        _silent.AddRange(_players.Keys);
        _silent.Remove(session.LocalId);
        Sound(session.LocalId, session.Note);
        foreach (var (id, entity) in session.Entities)
        {
            _silent.Remove(id);
            Sound(id, entity.Muted ? (byte)0 : entity.Note);
        }
        // Those who are out of sight
        for (int i = _silent.Count - 1; i >= 0; i--)
            Sound(_silent[i], 0);
        foreach (uint id in _players.Keys.ToList())
        {
            var player = _players[id];
            if (find(id) is { } view && view.IsInsideTree())
                foreach (var breath in player.Breaths)
                    breath.Player.Position = view.Mouth;
            for (int i = player.Breaths.Count - 1; i >= 0; i--)
            {
                var breath = player.Breaths[i];
                if (breath.Fades > 0f)
                    breath.Share = Mathf.MoveToward(breath.Share, 0f, (float)delta / breath.Fades);
                breath.Player.VolumeDb = breath.Db + Mathf.LinearToDb(Mathf.Max(breath.Share, 0.001f));
                if (breath.Share > 0f && (breath.Player.Playing || breath.Player.GetPlaybackPosition() == 0f && breath.Fades == 0f))
                    continue;
                breath.Player.QueueFree();
                player.Breaths.RemoveAt(i);
            }
            if (player.Note == 0 && player.Breaths.Count == 0)
                _players.Remove(id);
        }
    }

    private void Sound(uint id, byte note)
    {
        if (!_players.TryGetValue(id, out var player))
        {
            if (note == 0)
                return;
            _players[id] = player = new Player();
        }
        bool again = note != 0 && note == player.Note && _time >= player.Until;
        if (note == player.Note && !again)
            return;
        foreach (var breath in player.Breaths)
            if (breath.Fades == 0f)
                breath.Fades = again ? Breathes : Ends;
        player.Note = note;
        if (note == 0 || find(id) is not { } view || !view.IsInsideTree() || Sounds.Of(Name_) is not { } sound || sound.Takes.Length < note || GetViewport().GetCamera3D() is not { } ears)
            return;
        var stream = sound.Takes[note - 1];
        player.Until = _time + stream.GetLength() - Overlaps;
        Vector3 at = view.Mouth;
        float far = ears.GlobalPosition.DistanceTo(at);
        if (far > sound.Way.Heard)
            return;
        // It comes out of the end of the flute, so whoever plays doesn't stand in the way.
        bool hidden = id != session.LocalId && far is > 3f and < 45f && Sounds.Blocked is { } blocked && blocked(ears.GlobalPosition, at + (ears.GlobalPosition - at) * (0.9f / far));
        float db = sound.Way.Db + (hidden ? -9f : 0f);
        var plays = new AudioStreamPlayer3D
        {
            Stream = stream, Bus = hidden ? Sounds.Muffled : Sounds.World, UnitSize = sound.Way.Size, MaxDistance = sound.Way.Heard, MaxDb = db, VolumeDb = db, Position = at, PanningStrength = 0.6f,
            AttenuationFilterCutoffHz = 9000f, AttenuationFilterDb = -10f,
        };
        AddChild(plays);
        plays.Play();
        player.Breaths.Add(new Breath { Player = plays, Db = db });
        Heard++;
        // The music of the game waits until nobody plays any more.
        if (far < 40f)
            MusicBox.Now?.Yield();
    }
}
