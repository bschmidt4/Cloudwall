using System;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Tells the player what sky pirates are up to.</summary>
public partial class PirateField(ClientSession session, Hud hud) : Node
{
    public PirateField() : this(null!, null!) { }

    public override void _Ready() => session.PiratesTold += OnTold;
    public override void _ExitTree() => session.PiratesTold -= OnTold;

    private void OnTold(PirateNews news, ushort ship)
    {
        // Every ship of a fleet tells about itself, but the player only needs to hear of the first two, and of the last one that leaves.
        if (news == PirateNews.Hunts && session.Hunters > 2 || news == PirateNews.GaveUp && session.Hunters > 0)
            return;
        hud.Say(TextFor(news), 6f);
    }

    private string TextFor(PirateNews news) => news switch
    {
        PirateNews.Hunts when session.Hunters > 1 => "It is a whole pirate fleet! They lose heart without their largest ship",
        PirateNews.Beaten when session.Hunters > 0 => "One pirate ship is beaten, but others are still after you",
        PirateNews.Hunts => "Sky pirates are after you! Outrun them, reach land, shoot back or board them",
        PirateNews.GaveUp => "The pirates gave up",
        PirateNews.Beaten => "The pirates are beaten. Whatever is left of their ship is anyone's",
        PirateNews.Hideout => "Sky pirates have their hideout on this island",
        _ => "The hideout is beaten. Their chest is open",
    };

    /// <summary>How far away those are who are after the player, or nothing.</summary>
    /// <param name="where">Says how far something is and which way.</param>
    public string Reminder(double tick, Func<System.Numerics.Vector2, string> where)
    {
        if (session.HuntedBy == 0)
            return "";
        return session.Frames.Ship(session.HuntedBy) is { } ship && ship.PlacedAt(tick, session.Frames).Middle is var at ? $"Pirates after you: {where(new(at.X, at.Z))}" : "Pirates after you";
    }
}
