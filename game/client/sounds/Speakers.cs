using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Plays all <see cref="Sounds"/>. There is one of these for as long as the game runs, so that windows are heard before there is a world.</summary>
public partial class Speakers : Node
{
    /// <summary>More at once than this only costs time. Then the quietest make room.</summary>
    public const int Most = 40;
    private const int FlatOnes = 6;
    /// <summary>Behind a wall something is this many decibels quieter.</summary>
    private const float Muffles = -7f;

    public static Speakers? Now { get; private set; }

    private sealed class Voice
    {
        public readonly AudioStreamPlayer3D Player = new() { Bus = Sounds.World, AttenuationFilterCutoffHz = 9000f, AttenuationFilterDb = -14f, PanningStrength = 0.8f };
        /// <summary>How loud it was at the ears of the player when it began, in decibels.</summary>
        public float Loud;
        public string Name = "";
        public Vector3 At;
        public double Since, Until;
    }

    private sealed class Loop
    {
        public Node Player = null!;
        public float Share, Wanted, Db;
        public double Seen, Looked;
        public bool Muffled;
    }

    private readonly List<Voice> _voices = [];
    private readonly List<AudioStreamPlayer> _flat = [];
    private readonly Dictionary<(object, string), Loop> _loops = [];
    private readonly List<(object, string)> _over = [];
    private double _time;
    private Control? _under;

    /// <summary>How often each name was heard since the start, for checks.</summary>
    public Dictionary<string, int> Count { get; } = [];
    /// <summary>Everything that goes on right now, for checks.</summary>
    public IEnumerable<string> Going
    {
        get
        {
            foreach (var ((_, name), loop) in _loops)
                if (loop.Share > 0.01f)
                    yield return name;
        }
    }
    /// <summary>The most that ever played at once.</summary>
    public int Peak { get; private set; }

    /// <summary>For checks: writes down what was heard once the game ends, and with a file, also records it.</summary>
    public string? Record { get; init; }
    private readonly AudioEffectRecord _tape = new();

    public override void _EnterTree()
    {
        Now = this;
        if (Record is null or "-")
            return;
        // Before everything is made silent for a check
        AudioServer.AddBusEffect(0, _tape, 1);
        _tape.SetRecordingActive(true);
    }

    public override void _ExitTree()
    {
        if (Now == this)
            Now = null;
        Sounds.Forget();
        if (Record == null)
            return;
        GD.Print($"[sounds] {string.Join(" ", Count.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}"))} | at once {Peak} | music {MusicBox.Played}");
        if (Record != "-" && _tape.GetRecording() is { } all)
            all.SaveToWav(Record);
    }

    private Vector3? Ears => GetViewport().GetCamera3D() is { } camera && camera.IsInsideTree() ? camera.GlobalPosition : null;

    /// <summary>What walls leave of it. Whatever it comes from is solid itself.</summary>
    private static bool Hidden(Vector3 ears, Vector3 at)
    {
        float far = ears.DistanceTo(at);
        // Further away than that nobody can tell, and looking would load the ground there.
        const float around = 0.9f, most = 45f;
        return far is > 3f and < most && Sounds.Blocked is { } blocked && blocked(ears, at + (ears - at) * (around / far));
    }

    internal void Play(Sounds.Sound sound, Vector3 at, float louder, float pitch)
    {
        if (Ears is not { } ears)
            return;
        var way = sound.Way;
        float far = ears.DistanceTo(at);
        if (far > way.Heard || !at.IsFinite())
            return;
        float loud = way.Db + louder + Mathf.LinearToDb(Mathf.Min(1f, way.Size / Mathf.Max(far, 0.1f)) * (1f - far / way.Heard));
        Voice? free = null, quietest = null;
        int busy = 0;
        foreach (var voice in _voices)
        {
            if (_time >= voice.Until || !voice.Player.Playing && _time - voice.Since > 0.2)
            {
                free ??= voice;
                continue;
            }
            busy++;
            if (way.Rest > 0f && sound.Name != "" && voice.Name == sound.Name && _time - voice.Since < way.Rest && voice.At.DistanceTo(at) < 1.5f)
                return;
            if (quietest == null || voice.Loud < quietest.Loud)
                quietest = voice;
        }
        if (free == null && _voices.Count < Most)
        {
            _voices.Add(free = new Voice());
            AddChild(free.Player);
        }
        if (free == null && (quietest == null || quietest.Loud > loud))
            return;
        free ??= quietest!;
        Peak = Mathf.Max(Peak, busy + 1);
        bool hidden = Hidden(ears, at);
        float tone = Mathf.Clamp(pitch * (1f + (GD.Randf() * 2f - 1f) * way.Spread), 0.3f, 3f);
        var stream = sound.Next();
        var player = free.Player;
        (player.Stream, player.Position, player.UnitSize, player.MaxDistance) = (stream, at, way.Size, way.Heard);
        float volume = way.Db + louder + (hidden ? Muffles : 0f);
        // Never louder than recorded, however close
        player.MaxDb = Mathf.Clamp(volume, -24f, 6f);
        (player.VolumeDb, player.PitchScale, player.Bus) = (volume, tone, hidden ? Sounds.Muffled : Sounds.World);
        player.Play();
        (free.Loud, free.Name, free.At, free.Since, free.Until) = (loud + (hidden ? Muffles : 0f), sound.Name, at, _time, _time + stream.GetLength() / tone + 0.1);
        Note(sound.Name);
    }

    private void Note(string name) => Count[name] = Count.GetValueOrDefault(name) + 1;

    internal void Flat(Sounds.Sound sound, float louder, float pitch)
    {
        var player = _flat.Find(p => !p.Playing);
        if (player == null)
        {
            if (_flat.Count >= FlatOnes)
                return;
            _flat.Add(player = new AudioStreamPlayer { Bus = Sounds.All, ProcessMode = ProcessModeEnum.Always });
            AddChild(player);
        }
        (player.Stream, player.VolumeDb, player.PitchScale) = (sound.Next(), sound.Way.Db + louder, pitch);
        player.Play();
        Note(sound.Name);
    }

    internal void Keep(object key, Sounds.Sound sound, Vector3? at, float share, float pitch)
    {
        if (!_loops.TryGetValue((key, sound.Name), out var loop))
        {
            if (share <= 0.01f || at is { } place && (Ears is not { } ears || ears.DistanceTo(place) > sound.Way.Heard))
                return;
            var stream = sound.Takes[0];
            if (stream is AudioStreamOggVorbis ogg)
                ogg.Loop = true;
            _loops[(key, sound.Name)] = loop = new Loop
            {
                Db = sound.Way.Db,
                Player = at == null ? new AudioStreamPlayer { Stream = stream, Bus = Sounds.World, VolumeDb = -80f }
                    : new AudioStreamPlayer3D { Stream = stream, Bus = Sounds.World, VolumeDb = -80f, UnitSize = sound.Way.Size, MaxDistance = sound.Way.Heard, Position = at.Value, PanningStrength = 0.8f },
            };
            AddChild(loop.Player);
            // Not all fires in step
            float from = GD.Randf() * (float)stream.GetLength();
            if (loop.Player is AudioStreamPlayer3D there)
                there.Play(from);
            else
                ((AudioStreamPlayer)loop.Player).Play(from);
            Note(sound.Name);
        }
        (loop.Wanted, loop.Seen) = (Mathf.Clamp(share, 0f, 1f), _time);
        if (loop.Player is AudioStreamPlayer3D player)
            (player.Position, player.PitchScale) = (at ?? player.Position, pitch);
        else
            ((AudioStreamPlayer)loop.Player).PitchScale = pitch;
    }

    /// <summary>What belongs to a world stops with it.</summary>
    public void Hush()
    {
        foreach (var loop in _loops.Values)
            loop.Player.QueueFree();
        _loops.Clear();
        foreach (var voice in _voices)
            voice.Player.Stop();
    }

    public override void _Process(double delta)
    {
        _time += delta;
        foreach (var (key, loop) in _loops)
        {
            if (_time - loop.Seen > 0.5)
                loop.Wanted = 0f;
            loop.Share = Mathf.MoveToward(loop.Share, loop.Wanted, (float)delta * (loop.Player is AudioStreamPlayer3D ? 1.2f : 0.45f));
            if (loop.Share <= 0f && loop.Wanted <= 0f)
            {
                loop.Player.QueueFree();
                _over.Add(key);
                continue;
            }
            float db = loop.Db + Mathf.LinearToDb(Mathf.Max(loop.Share, 0.0001f));
            if (loop.Player is AudioStreamPlayer flat)
            {
                flat.VolumeDb = db;
                continue;
            }
            var player = (AudioStreamPlayer3D)loop.Player;
            if (_time - loop.Looked > 0.4 && Ears is { } ears && ears.DistanceTo(player.Position) < player.MaxDistance)
            {
                (loop.Looked, loop.Muffled) = (_time, Hidden(ears, player.Position + new Vector3(0f, 0.5f, 0f)));
                player.Bus = loop.Muffled ? Sounds.Muffled : Sounds.World;
            }
            player.VolumeDb = db + (loop.Muffled ? Muffles : 0f);
            player.MaxDb = Mathf.Clamp(player.VolumeDb, -24f, 6f);
        }
        foreach (var key in _over)
            _loops.Remove(key);
        _over.Clear();

        // The mouse goes over a button
        var under = Input.MouseMode == Input.MouseModeEnum.Captured ? null : GetViewport().GuiGetHoveredControl();
        if (under == _under)
            return;
        _under = under;
        if (under is BaseButton { Disabled: false })
            Sounds.Flat("ui-over");
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } && Input.MouseMode != Input.MouseModeEnum.Captured && GetViewport().GuiGetHoveredControl() is BaseButton button)
            Sounds.Flat(button.Disabled ? "ui-no" : "ui-click");
    }
}
