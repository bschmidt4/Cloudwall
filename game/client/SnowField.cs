using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>Snowballs: when the player can form some, how they burst, and what sticks to whoever was hit.</summary>
public partial class SnowField(ClientSession session, ChargeField effects, Func<IEnumerable<(uint Id, CharacterView View)>> everyone) : Node3D
{
    private readonly List<RemoteArrow> _ended = [];
    private double _next, _clock;
    private bool _can;

    public SnowField() : this(null!, null!, null!) { }

    /// <summary>How many hit someone so far, for tests.</summary>
    public int Hits { get; private set; }
    public string Prompt => _can ? "E: make snowballs" : "";
    /// <summary>What they look like.</summary>
    public static StandardMaterial3D Powder(float alpha = 1f) => new()
    {
        AlbedoColor = new Color(0.95f, 0.97f, 1f, alpha), Transparency = alpha < 1f ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled, Roughness = 1f,
    };

    public override void _Ready()
    {
        session.ArrowEnded += OnEnded;
        session.SnowFormed += OnFormed;
    }

    public override void _ExitTree()
    {
        session.ArrowEnded -= OnEnded;
        session.SnowFormed -= OnFormed;
    }

    /// <param name="pitch">How far up they look.</param>
    public void Aim(double clock, float pitch, Shared.Sim.ICollisionWorld world, Shared.World.IslandShape? island)
    {
        _clock = clock;
        _can = clock >= _next && pitch < Snowball.LooksDown && session.Data.Snowball != null && !session.Settling && Snowball.Fits(session.Pack, session.Hand) && session.Pack.RoomFor(new(session.Data.Snowball.Index, 1)) > 0
            && Snowball.CanForm(session.Predicted, world, island);
    }

    /// <summary>Forms some, if they can.</summary>
    public bool Act()
    {
        if (!_can)
            return false;
        _can = false;
        _next = _clock + (double)Snowball.Ticks / Shared.SimConfig.TickRate;
        session.FormSnow();
        OnFormed(session.LocalId);
        return true;
    }

    private void OnFormed(uint id)
    {
        foreach (var (who, view) in everyone())
            if (who == id)
                view.Scoop();
    }

    private void OnEnded(RemoteArrow arrow)
    {
        if (arrow.Look == ShotLook.Snow && _ended.Count < 200)
            _ended.Add(arrow);
    }

    /// <param name="now">The moment that islands are drawn at.</param>
    /// <param name="view">The moment that everyone else and whatever flies is shown at.</param>
    public void Draw(double now, double view)
    {
        foreach (var arrow in _ended.Where(a => view >= (a.EndsAt ?? 0)).ToList())
        {
            _ended.Remove(arrow);
            Burst(arrow, now);
        }
    }

    private void Burst(RemoteArrow arrow, double now)
    {
        double ends = arrow.EndsAt ?? 0;
        Vector3 at = arrow.Shown(ends, now, session.Frames).ToGodot(), way = arrow.Flight.VelocityAt(ends).ToGodot();
        // What falls into water or out of the world just is gone.
        if (arrow.End == ArrowEnd.Lost)
            return;
        var back = way.LengthSquared() > 0.1f ? -way.Normalized() : Vector3.Up;
        effects.Burst(at + back * 0.05f, 22, 0.7, 0.8f, 3.6f, -9f, new SphereMesh { Radius = 0.022f, Height = 0.04f, RadialSegments = 5, Rings = 3, Material = Powder() }, (back + Vector3.Up * 0.5f).Normalized(), 75f);
        effects.Burst(at + back * 0.08f, 10, 0.8, 0.3f, 1.3f, -0.8f, new SphereMesh { Radius = 0.11f, Height = 0.2f, RadialSegments = 8, Rings = 5, Material = Powder(0.16f) }, back, 80f);
        Sounds.At("step-snow", at, 5f, 1.15f);
        if (arrow.End != ArrowEnd.Person)
            return;
        Hits++;
        CharacterView? hit = null;
        float nearest = 1.6f;
        foreach (var (id, person) in everyone())
            if (id != arrow.Owner && (person.GlobalPosition + Vector3.Up * 1.1f).DistanceTo(at) is var away && away < nearest)
                (hit, nearest) = (person, away);
        hit?.Snowed(at);
    }
}
