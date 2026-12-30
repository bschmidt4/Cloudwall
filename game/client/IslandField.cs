using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;

namespace Cloudwall.Game.Client;

/// <summary>All the islands in sight, and the horn that sounds before one leaves.</summary>
public partial class IslandField : Node3D
{
    /// <summary>How long before an island leaves its horn sounds, in seconds. The first only on those far out, where the way home is longer.</summary>
    private static readonly int[] Warnings = [600, 180, 60];
    /// <summary>From how far beyond its edge someone hears and reads about an island.</summary>
    private const float Near = 150f;
    private const float SeenFrom = 2600f;
    /// <summary>The large ones can be made out much further away.</summary>
    private const float FarSeenFrom = 5000f;
    /// <summary>One that is no further away than this beyond its edge has to be there right away.</summary>
    private const float Soon = 600f;
    /// <summary>How close to the vault someone reads what opens it.</summary>
    private const float HintsWithin = 14f;

    private readonly ClientSession _session = null!;
    private readonly Dictionary<ushort, IslandView> _views = [];
    /// <summary>Islands that are being worked out on the side. Keeps them until they are drawn.</summary>
    private readonly Dictionary<ushort, Task<IslandShape>> _shaping = [];
    private readonly HashSet<(ushort Id, int Seconds)> _sounded = [];
    private readonly AudioStreamPlayer3D _horn = new() { Stream = Horn(), UnitSize = 120f, MaxDistance = 1200f, VolumeDb = 4f, Bus = Sounds.World };
    /// <summary>Islands whose vault was still closed when they were last drawn.</summary>
    private readonly HashSet<ushort> _shut = [];

    public IslandField() { }
    public IslandField(ClientSession session) => _session = session;

    /// <summary>What someone on or beside an island has to know about it right now, or nothing. Neither its name nor how long it stays.</summary>
    public string Text { get; private set; } = "";
    /// <summary>Raised with something the player should hear about right away.</summary>
    public event Action<string>? News;

    public override void _Ready()
    {
        Scenery.KitModels.Prepare();
        AddChild(_horn);
        _session.IslandPicked += OnPicked;
        _session.GunAimed += OnAimed;
    }

    public override void _ExitTree()
    {
        _session.IslandPicked -= OnPicked;
        _session.GunAimed -= OnAimed;
    }

    private void OnAimed(ushort island, int gun, float yaw, float pitch, bool fires) => Of(island)?.Town?.Aim(gun, yaw, pitch, fires);

    private void OnPicked(ushort island) => Of(island)?.Update(_session.PickedOn(island));

    /// <summary>Whether an island has come up out of the clouds, so that its ground is where it seems to be.</summary>
    public bool Risen(ushort id, double clock) => _session.Frames.Get(id) is { } frame && frame.PositionAt(_session.FrameTick(clock)) is var at && SunkBy(frame.Origin with { X = at.X, Z = at.Z }, IslandShape.Of(frame.ShapeSeed, frame.Radius)) <= 0f;

    public IslandView? Of(ushort id) => _views.GetValueOrDefault(id);

    /// <param name="tick">The server's tick right now.</param>
    /// <param name="here">Where the player is.</param>
    public void Draw(double tick, Vector3 here)
    {
        foreach (ushort left in _views.Keys.Where(id => _session.Frames.Get(id) == null).ToList())
        {
            _views[left].QueueFree();
            _views.Remove(left);
            _shut.Remove(left);
            _sounded.RemoveWhere(x => x.Id == left);
        }
        foreach (ushort left in _shaping.Keys.Where(id => _session.Frames.Get(id) == null).ToList())
            _shaping.Remove(left);
        ushort aboard = _session.Predicted.Frame;
        bool built = false;
        (MovingFrame Frame, float Away)? nearest = null;
        float Away(MovingFrame f) => f.Id == aboard ? 0f : ((f.PositionAt(tick).ToGodot() - here) with { Y = 0f }).Length();
        foreach (var frame in _session.Frames.All.OrderBy(Away).ToList())
        {
            // Nobody sees the ones on the other side of the land, and each takes a moment to build.
            float far = Away(frame), seen = frame.Radius > IslandShape.FarFrom ? FarSeenFrom : SeenFrom;
            if (!_views.TryGetValue(frame.Id, out var view))
            {
                if (far > seen || built)
                    continue;
                // Working out where everything stands takes longer than a frame.
                if (!_shaping.TryGetValue(frame.Id, out var shaping))
                {
                    var wild = _session.Data.Wild;
                    _shaping[frame.Id] = shaping = Task.Run(() =>
                    {
                        var shape = IslandShape.Of(frame.ShapeSeed, frame.Radius);
                        _ = shape.Rooted.Count + shape.Walls.Count + shape.Small(wild).Count;
                        IslandShell.SidesOf(shape);
                        if (shape.Town is { } town)
                            Scenery.TownView.PlanOf(town);
                        return shape;
                    });
                }
                if (!shaping.IsCompleted && frame.Id != aboard)
                    continue;
                _shaping.Remove(frame.Id);
                built = _views.Count > 0;
                // Walls that can be bumped into should be there to be seen.
                if (frame.Id == aboard)
                    Scenery.Pace.Rush(3);
                AddChild(_views[frame.Id] = view = new IslandView(frame.ShapeSeed, frame.Radius, frame.Wind, _session.Data.Wild, slowly: true));
            }
            else if (far > seen + 300f)
            {
                view.QueueFree();
                _views.Remove(frame.Id);
                continue;
            }
            if (!view.Whole)
            {
                // Whoever is close by would see that it is missing, and whoever only just came is waiting for it.
                bool now = frame.Id == aboard || far < frame.Radius + Soon || Scenery.Pace.Rushes;
                using (var turn = Scenery.Pace.Take("islands", 4))
                    view.Build(now ? null : turn);
                built = true;
                if (view.Whole)
                    view.Update(_session.PickedOn(frame.Id));
            }
            var at = frame.PositionAt(tick);
            if (frame.Open && _shut.Remove(frame.Id) && frame.Id == _session.Predicted.Frame)
                News?.Invoke("The vault of this island is open!");
            else if (!frame.Open)
                _shut.Add(frame.Id);
            view.Puzzle?.Show(_session.PuzzleOn(frame.Id), frame.Open, tick, (float)GetProcessDeltaTime());
            view.Position = at.ToGodot() - new Vector3(0, SunkBy(at, view.Shape!), 0);
            view.Burn(_session.Frames.StruckOn(frame.Id));
            view.Pass(frame.Velocity.ToGodot(), tick * SimConfig.TickDelta, frame.FallsAt != 0 && tick >= frame.FallsAt);
            float away = frame.Id == aboard ? 0f : MathF.Max(0f, ((view.Position - here) with { Y = 0f }).Length() - frame.Radius);
            if (frame.LeavesAt != 0 && away < Near + (frame.Radius > IslandShape.FarFrom ? 150f : 0f) && !(away >= nearest?.Away))
                nearest = (frame, away);
        }
        Text = "";
        if (nearest is not var (island, distance))
            return;
        double left2 = (island.LeavesAt - tick) * SimConfig.TickDelta;
        bool falls = island.FallsAt != 0, big = island.Radius > IslandShape.FarFrom;
        // Nobody is told for how long an island stays. Only once it is too late do they read why.
        Text = left2 > 0 || distance > 0f ? "" : falls ? "The island is falling. Get off it!" : $"The island {(big ? "drifts away for good" : "is out of reach of the land")}. Whoever stays is lost";
        if (aboard == island.Id && _views[aboard].Shape is { HasVault: true } shape && _session.Predicted.Position is var me
            && (me - shape.Site(SiteKind.Vault).At with { Y = me.Y }).Length() < HintsWithin)
            Text += "\n" + PuzzleView.Hint(shape, _session.CluesFor(aboard), island.Open);
        if (_session.Heeds is var heeds && heeds.Says != Whisper.Nothing && heeds.Island == aboard)
            Text += "\n" + PuzzleView.Told(heeds.Says, heeds.Rune);
        if (_session.Carries is var carries && carries.What != Element.None && carries.Until > tick)
            Text += $"\nYou carry {(carries.What == Element.Fire ? "fire" : "water")} in your hands for {(carries.Until - tick) * SimConfig.TickDelta:0} more seconds";
        Text = Text.TrimStart('\n');
        foreach (int seconds in Warnings)
            // Not for someone who only comes near long after.
            if (left2 <= seconds && left2 > seconds - 20 && (big || seconds != 600) && _sounded.Add((island.Id, seconds)))
            {
                _horn.Position = _views[island.Id].Position;
                _horn.Play();
                if (distance == 0f)
                    News?.Invoke(seconds == 60 ? "The horn sounds again. Get off this island, now!" : $"A horn sounds. This island won't {(falls ? "hold" : "be here")} much longer.");
            }
        if (falls && left2 <= 0 && left2 > -20 && distance == 0f && _sounded.Add((island.Id, 0)))
            News?.Invoke("The island breaks loose and falls!");
    }

    /// <summary>Below the upper clouds that fill the void, so that nobody sees one come or go.</summary>
    private const float Hidden = -130f;

    /// <summary>How far an island has sunk into the clouds. They rise out of them far from the land, and sink again long after everyone aboard was lost.</summary>
    private float SunkBy(System.Numerics.Vector3 at, IslandShape shape)
    {
        if (_session.Terrain is not { } land || _session.Data.Islands is not { } rules)
            return 0f;
        float far = MathF.Sqrt(at.X * at.X + at.Z * at.Z), gap = far - land.Land.EdgeRadius(at.X / far, at.Z / far) - shape.Radius;
        // The large ones come out of the haze in the distance.
        var (from, to) = shape.Far && rules.Far is { } distant ? (distant.LostAt + 20f, distant.GoneAt - 10f) : (rules.LostAt + 20f, rules.GoneAt - 10f);
        return Mathf.SmoothStep(from, to, gap) * (at.Y + shape.Highest + 10f - Hidden);
    }

    /// <summary>A deep horn, made of a few tones, until there are real sounds.</summary>
    private static AudioStreamWav Horn()
    {
        const int rate = 22050, length = rate * 4;
        var data = new byte[length * 2];
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate, loud = MathF.Min(1f, t * 3f) * MathF.Min(1f, (4f - t) * 0.8f), tone = 0f;
            for (int k = 1; k <= 6; k++)
                tone += MathF.Sin(MathF.Tau * 87f * k * t + 0.15f * MathF.Sin(MathF.Tau * 4f * t)) / (k * 1.2f);
            short s = (short)(Math.Clamp(tone * loud * 0.4f, -1f, 1f) * 32000f);
            (data[i * 2], data[i * 2 + 1]) = ((byte)s, (byte)(s >> 8));
        }
        return new AudioStreamWav { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate };
    }
}
