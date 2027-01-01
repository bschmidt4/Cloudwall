using System;
using System.Collections.Generic;
using Cloudwall.Game.Client.Art;
using Cloudwall.Game.Client.Scenery;
using Cloudwall.Game.World;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>Setting up what stands by itself, such as a workbench or a boat: out of the hand, or made right there with the build menu.</summary>
public partial class BuildView
{
    private readonly Node3D _stood = new() { Visible = false };
    private ItemKind? _shown;
    private readonly List<MeshInstance3D> _parts = [];
    private (float Yaw, float Ahead, float Turned)? _stand;
    /// <summary>How far off it stands while they look into the distance: as far as it takes for it to be seen beside the one who sets it up.</summary>
    private const float Far = 2.6f;

    // A campfire or a canoe would be lost in tall grass, so they also show through it a little.
    private readonly StandardMaterial3D _stands = Seen(new Color(0.35f, 0.9f, 0.45f)), _stuck = Seen(new Color(0.95f, 0.3f, 0.25f));

    private static StandardMaterial3D Seen(Color color)
    {
        var (glass, through) = (Glass(color with { A = 0.45f }), Glass(color with { A = 0.3f }));
        through.NoDepthTest = true;
        glass.NextPass = through;
        return glass;
    }

    /// <summary>What a click sets up, over and over.</summary>
    public ItemKind? Raised { get; private set; }

    public void Choose(ItemKind stands)
    {
        Stop();
        if (!HandsFull())
            Raised = stands;
    }

    /// <summary>What it looks like where it stands.</summary>
    private static Node3D Figure(ItemKind kind) => kind.Stands switch
    {
        ObjectKind.Bench => new BenchModel(), ObjectKind.Cart => new CartModel(), ObjectKind.Cannon => new CannonModel(), ObjectKind.Boat => new BoatModel(kind.Boat), _ => Arts.Model("campfire"),
    };

    private void ShowFigure(ItemKind kind)
    {
        if (_shown == kind)
            return;
        _shown = kind;
        foreach (var old in _stood.GetChildren())
            old.QueueFree();
        _parts.Clear();
        var figure = Figure(kind);
        figure.ProcessMode = ProcessModeEnum.Disabled;
        _stood.AddChild(figure);
        void Each(Node node)
        {
            if (node is MeshInstance3D mesh)
            {
                mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                _parts.Add(mesh);
            }
            foreach (var child in node.GetChildren())
                Each(child);
        }
        Each(figure);
    }

    /// <summary>Shows where it would stand, in front of the player and as far away as they look.</summary>
    /// <param name="make">Whether it is made there, and not in hand.</param>
    private void AimStanding(ItemKind kind, bool make, Vector3? at, float yaw, in MoveState me)
    {
        if (kind.Form is not { } form)
            return;
        string name = kind.Name.ToLowerInvariant();
        NVector3 feet = session.Here, to = at is { } seen ? seen.ToShared() - feet : default;
        to.Y = 0f;
        // What they look at right at their feet, or through a wall behind them, says nothing about the direction.
        bool near = to.Length() is > 0.8f and < 6f;
        float way = near ? MathF.Atan2(-to.X, -to.Z) : yaw, ahead = Math.Clamp(near ? to.Length() : Far, Standing.Nearest, Standing.Furthest);
        float turned = form.Wheeled || form.Rideable ? 0f : _turns * (MathF.PI / 4f);
        var pose = me.Grounded ? Standing.Spot(_world, feet, form, way, ahead, turned) : null;
        var lacks = make ? Lacks(kind) : [];
        Problem = me.Frame != 0 && (FrameTable.IsShip(me.Frame) || form.Kind != ObjectKind.Campfire) ? BuildProblem.NotAboard : lacks.Count > 0 ? BuildProblem.Materials : pose == null ? BuildProblem.Blocked : BuildProblem.None;
        _stand = (way, ahead, turned);
        Placing = Problem == BuildProblem.None;
        float far = form.Wheeled ? CartShape.Longest : form.Rideable ? MathF.Max(2.6f, form.Reach + 0.8f) : ahead;
        var stands = pose ?? MountShape.Pose(feet + new NVector3(-MathF.Sin(way), 0f, -MathF.Cos(way)) * far, way + turned);
        // An island is drawn a little further back than where the player's own movement has it.
        if (me.Frame != 0)
            stands = session.Frames.At(me.Frame, _tick).ToWorld(session.Frames.At(me.Frame, session.FrameNow).ToLocal(stands));
        ShowFigure(kind);
        (_stood.Transform, _stood.Visible) = (stands.ToGodot(), true);
        foreach (var part in _parts)
            part.MaterialOverride = Placing ? _stands : _stuck;
        Prompt = lacks.Count > 0 ? $"The {name} takes {Say(lacks)} more" : Placing ? $"Click: set up the {name}" : Problem == BuildProblem.Blocked ? "There is no level, open place for it there" : Why(Problem);
        if (!form.Wheeled && !form.Rideable)
            Prompt += "   R: turn it";
    }

    /// <summary>What is missing in the pack to make something.</summary>
    public List<(ItemKind Kind, int Count)> Lacks(ItemKind made)
    {
        var all = new List<(ItemKind, int)>();
        if (!session.God)
            foreach (var (kind, count) in session.Data.RecipeFor(made)?.Needs ?? [])
                if (count - session.Pack.CountOf(kind.Index) is > 0 and var more)
                    all.Add((kind, more));
        return all;
    }
}
