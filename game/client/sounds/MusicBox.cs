using System;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Plays the pieces in assets/music when the <see cref="MusicPlan"/> says so. It goes on from the menu to the world, so it belongs to neither.</summary>
public partial class MusicBox : Node
{
    public static MusicBox? Now { get; private set; }

    private static readonly string[] Menu = ["above-the-clouds"], Day = ["morning-field", "still-water", "drifting", "the-old-road"], Night = ["embers", "far-lanterns", "still-water"];
    private readonly MusicPlan _plan = new(Menu, Day, Night, new Random());
    private readonly AudioStreamPlayer _player = new() { Bus = Sounds.Music, ProcessMode = ProcessModeEnum.Always };
    private string? _on;
    private bool _dark, _fight;

    /// <summary>What is being played, or null. For checks.</summary>
    public string? Playing => _player.Playing ? _on : null;
    /// <summary>What was played so far, for checks.</summary>
    public static string Played { get; private set; } = "";
    /// <summary>Whether the first menu is there, or null while there is nothing to play for.</summary>
    public bool? InMenu { get; set; }

    public override void _EnterTree() => Now = this;
    public override void _ExitTree() => Now = Now == this ? null : Now;

    public override void _Ready()
    {
        AddChild(_player);
        _player.Finished += () =>
        {
            _on = null;
            _plan.Ended();
        };
    }

    private double _yields;
    private float _loud = 1f;

    /// <summary>Someone plays close by. The music becomes quiet until a while after that.</summary>
    public void Yield() => _yields = 8;

    /// <summary>How things are in the world.</summary>
    public void Tell(bool dark, bool fight) => (_dark, _fight) = (dark, fight);

    public override void _Process(double delta)
    {
        if (InMenu is not { } menu)
            return;
        _yields -= delta;
        _loud = Mathf.MoveToward(_loud, _yields > 0 ? 0f : 1f, (float)delta * (_yields > 0 ? 0.8f : 0.25f));
        // A picture that took long to draw must not cut anything off.
        _plan.Step(Mathf.Min((float)delta, 0.1f), menu, _dark, _fight);
        if (_plan.Playing != _on)
        {
            _on = _plan.Playing;
            _player.Stop();
            if (_on != null)
            {
                _player.Stream = GD.Load<AudioStream>($"res://assets/music/{_on}.ogg");
                _player.Play();
                Played += (Played == "" ? "" : ",") + _on;
                Diary.Note($"Music: {_on}");
            }
        }
        if (_on != null)
            _player.VolumeDb = -5f + Mathf.LinearToDb(Mathf.Max(_plan.Share * _loud, 0.001f));
    }
}
