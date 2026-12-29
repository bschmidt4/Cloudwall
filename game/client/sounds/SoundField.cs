using System;
using System.Collections.Generic;
using System.Linq;
using Cloudwall.Game.World;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;
using Godot;
using NVector3 = System.Numerics.Vector3;

namespace Cloudwall.Game.Client;

/// <summary>
/// Lets what happens in the world be heard. It only knows what the player is shown anyway, so nobody hears more than they could see. What people,
/// animals, buildings and guns sound like is with whatever draws them, and what is all around with <see cref="Surroundings"/>.
/// </summary>
/// <param name="find">How someone is drawn, the player too.</param>
/// <param name="solved">Whether the puzzle of an island is.</param>
public partial class SoundField(ClientSession session, ICollisionWorld collision, Func<uint, CharacterView?> find, Func<ushort, bool> solved) : Node
{
    /// <summary>Seconds after arriving somewhere in which nothing new is news.</summary>
    private const double Settles = 3.0;
    private const float NearHands = 14f;

    private double _time, _settled = Settles, _made = -10, _fought = -1000, _nextBlow;
    private Vector3 _here;
    private bool _joined;
    private readonly Dictionary<ushort, int> _had = [];
    private readonly HashSet<ushort> _worn = [];
    private ushort? _held;
    private readonly HashSet<uint> _seen = [], _rolling = [];
    private readonly Dictionary<uint, double> _burning = [];
    /// <summary>Whether the puzzle of each island was solved when it was last looked at.</summary>
    private readonly Dictionary<ushort, bool> _open = [];
    /// <summary>Trunks that have come down already.</summary>
    private readonly HashSet<uint> _fallen = [];
    /// <summary>The player was hurt, and cries out unless it turns out that they died of it.</summary>
    private bool _cries;
    private (MakingInfo Job, double Since)? _job;
    private LineState _line;
    private uint _chest;
    private bool _trading;
    private int _left;

    public SoundField() : this(null!, null!, _ => null, _ => false) { }

    private bool New => _joined && _time > _settled;

    public override void _Ready()
    {
        Sounds.Blocked = (from, to) => collision.Ray(from.ToShared(), to.ToShared(), out _);
        Sounds.Underfoot = Underfoot;
        session.Struck += OnStruck;
        session.PieceStruck += OnPieceStruck;
        session.HitReceived += OnHit;
        session.Hurt += OnHurt;
        session.Died += OnDied;
        session.PackChanged += OnPack;
        session.MakingChanged += OnMaking;
        session.ToolBroke += OnBroke;
        session.Strengthened += OnStrong;
        session.Learned += OnLearned;
        session.Revealed += OnRevealed;
        session.ChestChanged += OnChest;
        session.WaresChanged += OnWares;
        session.Dealt += OnDealt;
        session.BuildRefused += OnRefused;
        session.ObjectChanged += OnObject;
        session.ObjectGone += OnGone;
        session.PotChanged += OnPot;
        session.ArrowEnded += OnArrow;
        session.Caught += OnCaught;
        session.PuzzleChanged += OnPuzzle;
        session.TabletRead += OnTablet;
        session.Announced += OnNews;
        session.HappeningBegan += OnBegan;
        session.Met += OnMet;
    }

    public override void _ExitTree()
    {
        (Sounds.Blocked, Sounds.Underfoot, Sounds.Settled) = (null, null, false);
        Sounds.Echo(0f);
        Speakers.Now?.Hush();
        session.Struck -= OnStruck;
        session.PieceStruck -= OnPieceStruck;
        session.HitReceived -= OnHit;
        session.Hurt -= OnHurt;
        session.Died -= OnDied;
        session.PackChanged -= OnPack;
        session.MakingChanged -= OnMaking;
        session.ToolBroke -= OnBroke;
        session.Strengthened -= OnStrong;
        session.Learned -= OnLearned;
        session.Revealed -= OnRevealed;
        session.ChestChanged -= OnChest;
        session.WaresChanged -= OnWares;
        session.Dealt -= OnDealt;
        session.BuildRefused -= OnRefused;
        session.ObjectChanged -= OnObject;
        session.ObjectGone -= OnGone;
        session.PotChanged -= OnPot;
        session.ArrowEnded -= OnArrow;
        session.Caught -= OnCaught;
        session.PuzzleChanged -= OnPuzzle;
        session.TabletRead -= OnTablet;
        session.Announced -= OnNews;
        session.HappeningBegan -= OnBegan;
        session.Met -= OnMet;
        if (_ground != null)
            _ground.Changed -= OnDug;
    }

    // --- Ground --------------------------------------------------------------------------------

    private TerrainMap? _ground;

    private string Underfoot(Vector3 at)
    {
        var feet = at.ToShared();
        double tick = session.FrameNow;
        foreach (var ship in session.Frames.Ships)
            if (ship.Hull != null && ship.PlacedAt(tick, session.Frames).ToLocal(feet) is var local && ship.Box is var (least, most)
                && local.X > least.X - 1f && local.X < most.X + 1f && local.Z > least.Z - 1f && local.Z < most.Z + 1f && local.Y > least.Y - 1f && local.Y < most.Y + 1f)
                return "wood";
        if (session.Frames.IslandFor(feet, 0, tick) is var on and not 0 && session.Frames.Get(on) is { ShapeSeed: not 0 } island)
        {
            var shape = IslandShape.Of(island.ShapeSeed, island.Radius);
            var there = feet - island.PositionAt(tick);
            // Whatever is above the ground there was built.
            return there.Y > shape.GroundAt(there.X, there.Z) + 0.45f ? "stone" : GroundOf(shape.Biome, there.Y);
        }
        if (session.Terrain is not { } map)
            return "grass";
        if (session.Builds?.PiecesNear(feet, 0.35f).Select(p => p.Piece).FirstOrDefault(p => p.Shape is PieceShape.Foundation or PieceShape.Floor or PieceShape.Stairs or PieceShape.Roof or PieceShape.Hatch) is { } floor)
            return floor.Kind.Material == PieceMaterial.Stone ? "stone" : "wood";
        if (map.Land.WaterAt(feet.X, feet.Z, out _) is var water && water > feet.Y)
            return "water";
        float ground = map.StandingHeightAt(feet.X, feet.Z);
        if (feet.Y < ground - 1f)
            return "stone";
        var (x, z) = ((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Z));
        if (map.Land.IsRoad(x, z))
            return "gravel";
        // Too steep for anything to grow
        if (MathF.Abs(map.StandingHeightAt(feet.X + 1f, feet.Z) - ground) + MathF.Abs(map.StandingHeightAt(feet.X, feet.Z + 1f) - ground) > 1.5f)
            return "stone";
        return GroundOf(map.Land.BiomeAt(x, z), feet.Y);
    }

    private static string GroundOf(Biome region, float height) => region switch
    {
        Biome.Forest or Biome.Jungle => "leaves", Biome.Canyon => "sand", Biome.Swamp => "mud", Biome.Volcanic => "gravel",
        // As high up as the snow that is drawn there
        Biome.Mountains => height > 74f ? "snow" : "gravel", _ => "grass",
    };

    private void OnDug(GroundRect rect)
    {
        var at = new Vector3((rect.MinX + rect.MaxX) / 2f, _here.Y, (rect.MinZ + rect.MaxZ) / 2f);
        if (!New || rect.Empty || rect.MaxX - rect.MinX > 12 || rect.MaxZ - rect.MinZ > 12 || at.DistanceTo(_here) > 45f)
            return;
        at.Y = _ground!.HeightAt(at.X, at.Z);
        Sounds.At("dig", at);
    }

    // --- Work ----------------------------------------------------------------------------------

    private Vector3? Before(uint who, float up = 1.1f) => find(who) is { } view ? view.GlobalPosition - view.GlobalBasis.Z * 0.9f + new Vector3(0f, up, 0f) : null;

    private void OnStruck(StruckInfo struck)
    {
        if (Before(struck.By) is not { } at)
            return;
        bool done = struck.Progress >= 1f;
        if (struck.Rock != null)
        {
            Sounds.At("mine", at);
            if (done)
                Sounds.At("rock-breaks", at);
            return;
        }
        bool wood = struck.Prop is not { } id || (session.Terrain?.Flora.InTile(id.Tile).Where(p => p.Index == id.Index).Select(p => p.IsTree).DefaultIfEmpty(false).First() ?? false);
        Sounds.At(wood ? "chop" : "mine", at, struck.OnNotch ? 2f : 0f);
        if (done)
            Sounds.At(wood ? "tree-cracks" : "boulder-breaks", at, struck.Prop == null ? -4f : 0f);
        else if (wood && struck.Progress > 0.7f)
            Sounds.At("tree-cracks", at, -7f, 1.15f);
        if (GD.Randf() < 0.3f)
            find(struck.By)?.Speak("effort", -6f);
    }

    private void OnPieceStruck(uint by, uint id, float worn, bool tough)
    {
        if (session.FindPiece(id) is not { } it)
            return;
        var middle = it.Building.MiddleOf(it.Piece);
        Vector3 at = (it.Ship == null ? middle : it.Ship.PlacedAt(session.FrameNow, session.Frames).ToWorld(middle)).ToGodot();
        if (it.Piece.Shape == PieceShape.Balloon)
            return;
        bool near = find(by) is { } view && view.GlobalPosition.DistanceTo(at) < 6f;
        if (worn >= 1f)
            BuildingField.Broken.Add(id);
        if (worn >= 1f)
            Sounds.At(it.Ship != null && !near ? "ship-breaks" : "piece-breaks", at);
        else if (near)
            Sounds.At(it.Piece.Kind.Material == PieceMaterial.Stone ? "mine" : "piece-hit", at, tough ? -4f : 0f);
    }

    private void OnBroke(ItemKind tool) => Sounds.Flat("tool-breaks");

    private void OnMaking(CraftProblem problem)
    {
        if (problem != CraftProblem.None)
        {
            Sounds.Flat("ui-no");
            _left = 0;
            return;
        }
        int left = session.Making?.Left ?? 0;
        // Stopping early also leaves nothing to do.
        if (left < _left && _job is var (job, since) && _time - since > job.Ticks * SimConfig.TickDelta * 0.85f)
        {
            _made = _time;
            // Nothing new gets into the pack.
            if (Repairs(job) || session.Data.Items[job.Item].Large)
                Sounds.Flat("craft-done", 2f);
        }
        if (left > _left)
            _nextBlow = _time + 0.25;
        if (left != _left)
            _job = session.Making is { } next ? (next, _time) : null;
        _left = left;
    }

    /// <summary>Loading a gun and cutting a rope are jobs without a recipe too.</summary>
    private bool Repairs(in MakingInfo job) => job.Recipe == null && !session.Data.IsBall(session.Data.Items[job.Item]) && job.Item != session.Data.Cooking?.Makes.Index;

    /// <summary>The sound of a pair of hands at work goes on for as long as they are.</summary>
    private void Work()
    {
        if (session.Making is not { } making || _time < _nextBlow || find(session.LocalId) is not { } me)
            return;
        var makes = session.Data.Items[making.Item];
        // Loading and cutting rope sound of leather and cord.
        string with = making.Recipe == null ? Repairs(making) ? "hammer" : "climb" : makes.Metal || makes.Id.StartsWith("iron") ? "anvil" : makes.Id is "plank" ? "saw" : makes.Stands != null || makes.Tool != ToolKind.None ? "hammer" : "craft";
        _nextBlow = _time + (with is "saw" or "anvil" ? 2.4 : 0.7 + 0.5 * GD.Randf());
        Sounds.At(with, me.GlobalPosition - me.GlobalBasis.Z * 0.6f + Vector3.Up, -3f);
    }

    // --- Things --------------------------------------------------------------------------------

    private static string TakeOf(ItemKind item) => item.Id == "coin" ? "coins" : item.Metal ? "take-metal" : item.Id.Contains("stone") || item.Id.Contains("ore") || item.Id is "coal" or "flint" ? "take-stone"
        : item.Id.Contains("log") || item.Id.Contains("plank") || item.Id.Contains("branch") ? "take-wood" : item.Id is "berries" or "herb" or "grain" or "mushroom" or "reed" or "lotus" or "root" ? "pluck" : "take";

    private void OnPack()
    {
        Dictionary<ushort, int> has = [];
        foreach (var slot in session.Pack.Slots)
            if (!slot.Empty)
                has[slot.Item] = has.GetValueOrDefault(slot.Item) + slot.Count;
        var worn = session.Pack.Worn.Where(s => !s.Empty).Select(s => s.Item).ToHashSet();
        bool dressed = !worn.SetEquals(_worn), was = _had.Count > 0;
        // What moves between them is in neither or both for a moment.
        ItemKind? more = null;
        if (!dressed)
            foreach (var (item, count) in has)
                if (count > _had.GetValueOrDefault(item))
                    more = session.Data.Items[item];
        bool fewer = _had.Any(h => has.GetValueOrDefault(h.Key) < h.Value);
        _had.Clear();
        foreach (var (item, count) in has)
            _had[item] = count;
        _worn.Clear();
        _worn.UnionWith(worn);
        if (!New || !was && more == null)
            return;
        if (dressed)
            Sounds.Flat("wear", 6f);
        else if (more != null && _time - _made < 0.6 && !more.Large)
        {
            _made = -10;
            Sounds.Flat("craft-done", 2f);
        }
        else if (more != null)
            Sounds.Flat(TakeOf(more), 3f);
        else if (fewer && session.Chest != null)
            Sounds.Flat("take", 0f);
    }

    private void OnChest()
    {
        if (session.ChestId == _chest)
            return;
        Sounds.Flat(session.ChestId != 0 ? "chest-opens" : "chest-closes", 2f);
        _chest = session.ChestId;
    }

    private void OnWares()
    {
        if (session.Wares != null != _trading)
            Sounds.Flat((_trading = !_trading) ? "ui-open" : "ui-close");
    }

    private void OnDealt(TradeResult result, int coins) => Sounds.Flat(result is TradeResult.Bought or TradeResult.Sold or TradeResult.Paid or TradeResult.Thanks or TradeResult.Ate or TradeResult.TollPaid ? "coins" : result is TradeResult.Gift or TradeResult.FoundAll or TradeResult.RaceWon or TradeResult.CreptUp or TradeResult.Revered or TradeResult.Listened or TradeResult.Overheard or TradeResult.Reconciled ? "ui-learned"
        : result is TradeResult.HideBegins or TradeResult.Found or TradeResult.RaceBegins or TradeResult.Tagged or TradeResult.Caught or TradeResult.TollAsked or TradeResult.GunsAim or TradeResult.GunsWarn or TradeResult.GunsWake or TradeResult.GunsSilent ? "ui-news" : result is TradeResult.TookJob ? "page" : result is TradeResult.GaveUp ? "ui-close" : "ui-no", 4f);
    private void OnRefused(BuildProblem problem) => Sounds.Flat("ui-no");
    private void OnStrong(Power power) => Sounds.Flat("ui-strong", 4f);
    private void OnLearned(Gift gift) => Sounds.Flat("ui-strong", 4f, 0.8f);
    private void OnMet(uint id, string name) => Sounds.Flat("ui-learned");
    private void OnNews(string text) => Sounds.Flat("ui-news", 3f);

    private void OnBegan(Happening what)
    {
        if (New)
            Sounds.Flat("ui-news", 3f);
    }

    private void OnRevealed(IReadOnlyList<Recipe> recipes)
    {
        // All those known from before come right after joining.
        if (New)
            Sounds.Flat("ui-learned", 2f);
    }

    /// <summary>Someone ate or drank out of their hand, or bandaged themselves.</summary>
    public static void Swallow(ItemKind food) => Sounds.Flat(food.Cures && !food.Edible ? "bandage" : food.Holds > 0 || food.Water > food.Food ? "drink" : "eat", 4f);

    private void OnObject(RemoteObject item)
    {
        Vector3 at = item.Latest.Position.ToGodot();
        bool first = _seen.Add(item.Id), near = at.DistanceTo(_here) < NearHands;
        if (item.Kind is ObjectKind.Trunk or ObjectKind.Log)
        {
            // One that lay there already when it came into view fell long ago.
            if (first && item.Resting || item.Kind == ObjectKind.Log)
                _fallen.Add(item.Id);
            if (!item.Resting)
                _rolling.Add(item.Id);
            else if (_rolling.Remove(item.Id) && New)
                Sounds.At("put-down", at, item.Kind == ObjectKind.Trunk ? -2f : 3f, item.Kind == ObjectKind.Trunk ? 0.7f : 0.8f);
            return;
        }
        if (item.Kind == ObjectKind.Drop && !item.Resting)
        {
            _falling.TryAdd(item.Id, (_time, float.NaN, 0f));
            return;
        }
        if (first && near && New && item.Frame == 0 && item.Kind is ObjectKind.Drop or ObjectKind.Bench or ObjectKind.Campfire or ObjectKind.Cart)
            Sounds.At("put-down", at, item.Kind == ObjectKind.Drop ? -4f : 2f, item.Kind == ObjectKind.Drop ? 1.2f : 0.9f);
    }

    private void OnGone(uint id)
    {
        _seen.Remove(id);
        _falling.Remove(id);
        _rolling.Remove(id);
        _fallen.Remove(id);
        _burning.Remove(id);
    }

    /// <summary>Dropped things in the air: when each was last looked at, how high it was then and how fast it rose.</summary>
    private readonly Dictionary<uint, (double Since, float Height, float Rises)> _falling = [];

    /// <summary>Lets what was dropped be heard each time it hits something, by what it is made of and how fast it was.</summary>
    private void Land(double tick)
    {
        foreach (uint id in _falling.Keys.ToList())
        {
            if (!session.Objects.TryGetValue(id, out var item))
            {
                _falling.Remove(id);
                continue;
            }
            var (since, height, rises) = _falling[id];
            // Shorter than this, two pictures say little about how fast it is.
            if (_time - since < 0.045)
                continue;
            float now = item.Lay(tick).Position.Y, speed = float.IsNaN(height) ? 0f : (now - height) / (float)(_time - since);
            if (rises < -1.2f && speed > rises * 0.4f && New && item.Latest.Position.ToGodot() is var at && at.DistanceTo(_here) < 25f)
                Sounds.At(LandOf(item.Items), at, Quieter(-rises, 6f), 0.85f);
            if (item.Resting && tick >= item.LatestTick)
                _falling.Remove(id);
            else
                _falling[id] = (_time, now, speed);
        }
    }

    /// <summary>A bag of several things is soft too.</summary>
    private string LandOf(ItemStack items) => items.Empty ? "land" : TakeOf(session.Data.KindOf(items)) is var taken && taken is "take-metal" or "take-stone" or "take-wood" or "coins" ? taken : "land";

    /// <summary>A felled tree crashes once it has tipped over, not when it lies still.</summary>
    private void Topple()
    {
        foreach (uint id in _rolling)
            if (!_fallen.Contains(id) && session.Objects.GetValueOrDefault(id) is { } trunk && Mathf.Abs(NVector3.Transform(NVector3.UnitY, trunk.Latest.Rotation).Y) < 0.3f)
            {
                _fallen.Add(id);
                Sounds.At("tree-falls", trunk.Latest.Position.ToGodot());
            }
    }

    private string VesselOf(PotView pot) => session.Data.Items[pot.Vessel].Id == "pan" ? "pan" : "pot";

    private void OnPot(RemoteObject fire, PotView? before)
    {
        Vector3 at = fire.Latest.Position.ToGodot() + new Vector3(0f, 0.6f, 0f);
        if (fire.Pot is not { } pot)
        {
            if (before != null)
                Sounds.At("take-stone", at);
            return;
        }
        if (before == null)
            Sounds.At("put-down", at, 0f, 0.8f);
        else if (pot.In.Count > before.In.Count)
            Sounds.At(VesselOf(pot) + "-drop", at);
        else if (before.Ready.Empty && !pot.Ready.Empty)
            Sounds.At("craft-done", at);
    }

    private void OnPuzzle(ushort island)
    {
        if (New && session.Predicted.Frame == island)
            Sounds.At("puzzle-turn", _here + Vector3.Up);
    }

    private void OnTablet(ushort island) => Sounds.Flat("page", 6f);

    private void OnCaught(ItemKind what)
    {
        if (find(session.LocalId) is { } me)
            Sounds.At("splash", session.Line.State == LineState.None ? me.GlobalPosition - me.GlobalBasis.Z * 3f : session.Line.Float.ToGodot(), -3f);
    }

    // --- Fights --------------------------------------------------------------------------------

    private void OnHit(uint attacker, uint target, bool killed, BlowResult result)
    {
        _fought = _time;
        if (find(target) is not { } them)
            return;
        Vector3 at = them.GlobalPosition + new Vector3(0f, 1.2f, 0f);
        switch (result)
        {
            case BlowResult.Hit or BlowResult.Broken:
                // What hurts the player themselves is told apart, with why.
                if (target == session.LocalId)
                    break;
                Sounds.At(result == BlowResult.Broken ? "hit-heavy" : "hit", at);
                them.Speak(killed ? "dies" : "hurt");
                break;
            case BlowResult.Blocked:
                Sounds.At("block", at);
                break;
            case BlowResult.Parried:
                Sounds.At("parry", at);
                break;
        }
    }

    private void OnHurt(DeathCause cause, int amount, float? from)
    {
        if (find(session.LocalId) is not { } me)
            return;
        bool blow = cause is DeathCause.Slain or DeathCause.Boar or DeathCause.Wolf or DeathCause.Bear or DeathCause.Scorpion or DeathCause.Crawler or DeathCause.Cat or DeathCause.Toad or DeathCause.Lizard;
        if (blow)
            _fought = _time;
        Vector3 at = me.GlobalPosition + new Vector3(0f, 1.2f, 0f);
        if (cause is DeathCause.Fell)
            Sounds.At("land", me.GlobalPosition, 5f);
        else if (blow || from != null)
            Sounds.At(amount >= 25 ? "hit-heavy" : "hit", at);
        // Hunger, thirst and the like take a little again and again. That needs no cry each time.
        if (blow || from != null || cause is DeathCause.Fell || GD.Randf() < 0.35f)
            _cries = true;
    }

    private void OnDied(DeathCause cause, string by)
    {
        _cries = false;
        // They are somewhere else already, so it is heard as if from themselves.
        if (cause is not (DeathCause.Void or DeathCause.Lost))
            Sounds.Flat($"{(session.Guise.Figure == Figure.Woman ? "woman" : "man")}-dies", 2f);
    }

    private void OnArrow(RemoteArrow arrow)
    {
        if (arrow.Look is not (ShotLook.Arrow or ShotLook.FireArrow or ShotLook.Orb) || arrow.EndsAt is not { } ends || arrow.End == ArrowEnd.Lost)
            return;
        Vector3 at = arrow.Shown(ends, session.FrameNow, session.Frames).ToGodot();
        if (arrow.Look != ShotLook.Orb || arrow.End != ArrowEnd.Stuck)
        {
            Sounds.At(arrow.End == ArrowEnd.Stuck ? "arrow-hit" : arrow.Look == ShotLook.Orb ? "hit" : "arrow-hit-body", at);
            return;
        }
        float fast = arrow.Flight.VelocityAt(ends).Length();
        Sounds.At(arrow.Find.Form switch { BladeForm.Smooth => "ball-bounces", BladeForm.Hollow => "ball-hollow", BladeForm.Studded => "ball-sticks", _ => "ball-heavy" }, at, Quieter(fast, 16f));
    }

    /// <summary>In decibels, for something that was slower than what it was recorded for.</summary>
    private static float Quieter(float speed, float full) => Mathf.Clamp(20f * MathF.Log10(MathF.Max(speed, 0.1f) / full), -18f, 2f);

    // --- All the time --------------------------------------------------------------------------

    /// <summary>Whether anyone is after the player, or was a moment ago. Then there is no music.</summary>
    public bool Fight => _time - _fought < 15.0;

    private float _breath;
    private double _look;

    /// <param name="tick">The time on the server.</param>
    public void Draw(double tick, float delta)
    {
        _time += delta;
        if (find(session.LocalId) is not { } me)
            return;
        // Whoever comes somewhere else finds everything there as it was.
        if (!_joined || me.GlobalPosition.DistanceTo(_here) > 40f)
            _settled = _time + Settles;
        (_joined, _here) = (true, me.GlobalPosition);
        Sounds.Settled = New;
        if (_cries)
            me.Speak("hurt");
        _cries = false;
        Topple();
        Land(tick);
        if (_ground != session.Terrain)
        {
            if (_ground != null)
                _ground.Changed -= OnDug;
            if ((_ground = session.Terrain) != null)
                _ground.Changed += OnDug;
        }
        Work();
        if (session.InHand?.Index != _held)
        {
            _held = session.InHand?.Index;
            if (New && session.InHand is { } drawn && (drawn.Weapon != null || drawn.Bow != null))
                Sounds.At("draw-weapon", _here + Vector3.Up);
        }
        if (session.Line.State != _line)
        {
            if (session.Line.State == LineState.Bite)
                Sounds.At("fish-bites", session.Line.Float.ToGodot());
            else if (_line == LineState.None)
                Sounds.At("swim", session.Line.Float.ToGodot(), -3f, 1.4f);
            _line = session.Line.State;
        }
        if (session.Predicted.Frame is var island and not 0 && !FrameTable.IsShip(island) && solved(island) is var open)
        {
            if (open && _open.TryGetValue(island, out bool before) && !before)
                Sounds.Flat("puzzle-solved", 4f);
            _open[island] = open;
        }

        // Out of breath
        var state = session.Predicted;
        float tired = state.Has(MoveFlags.Exhausted) ? 1f : Mathf.Clamp(1f - state.Stamina / (state.MostStamina * 0.3f), 0f, 1f);
        _breath = Mathf.MoveToward(_breath, state.Swimming || state.Down > 0 || session.Soaring || session.Watching.Id != 0 ? 0f : tired, delta * (tired > _breath ? 0.8f : 0.25f));
        if (_breath > 0.05f)
            Sounds.Keep(this, $"{(session.Guise.Figure == Figure.Woman ? "woman" : "man")}-breath", _here + Vector3.Up * 1.6f, _breath);

        if ((_look -= delta) > 0.0)
            return;
        _look = 0.2;
        Fires(tick);
        if (Dangers(tick))
            _fought = _time;
    }

    private bool Dangers(double tick)
    {
        if (session.Terrain is not { } ground)
            return false;
        foreach (var c in session.Creatures.Values)
            if (c.Kind is not (CreatureKind.Guard or CreatureKind.Trader or CreatureKind.Villager or CreatureKind.Horse or CreatureKind.Mule) && c.Trail.LegAt(tick).Stance is Stance.Warns or Stance.Readies or Stance.Strikes
                && session.Frames.At(c.Frame, session.FrameNow).ToWorld(c.PositionAt(tick, ground)).ToGodot().DistanceTo(_here) < 35f)
                return true;
            // A pirate ship without pirates is only a ship.
            else if (c.Kind is CreatureKind.Bandit or CreatureKind.Archer or CreatureKind.Chief && session.Frames.Ship(c.Frame) is { Pirates: true } ship
                && ship.PlacedAt(session.FrameNow, session.Frames).Middle.ToGodot().DistanceTo(_here) < 130f)
                return true;
        return false;
    }

    private void Fires(double tick)
    {
        foreach (var item in session.Objects.Values)
        {
            if (item.Kind != ObjectKind.Campfire || item.Latest.Position.ToGodot() is var at && at.DistanceTo(_here) > 40f)
                continue;
            float left = item.SecondsLeft(tick);
            bool burns = left > 0f, known = _burning.TryGetValue(item.Id, out double before);
            Vector3 middle = item.Latest.Position.ToGodot() + new Vector3(0f, 0.4f, 0f);
            if (known && New && burns != before > 0.0)
                Sounds.At(burns ? "fire-lights" : "fire-dies", middle);
            _burning[item.Id] = left;
            if (!burns)
                continue;
            Sounds.Keep(item, "fire", middle, 0.55f + Mathf.Min(0.45f, left / 130f));
            if (item.Pot is { Bare: false } pot)
                Sounds.Keep(item, VesselOf(pot) == "pan" ? "frying" : "boiling", middle + new Vector3(0f, 0.3f, 0f), 0.9f);
        }
        // Burning grass is heard where the nearest of it is.
        (float Far, Vector3 At) nearest = (45f, default);
        int many = 0;
        foreach (var (square, blaze) in session.Frames.Fires.Squares)
        {
            if (Wildfire.Burning(blaze, tick) < 0.2f)
                continue;
            var middle = Wildfire.MiddleOf(square);
            var at = new Vector3(middle.X, blaze.Ground + 0.5f, middle.Y);
            float far = at.DistanceTo(_here);
            if (far > 45f)
                continue;
            many++;
            if (far < nearest.Far)
                nearest = (far, at);
        }
        if (many > 0)
            Sounds.Keep(session.Frames.Fires, "fire", nearest.At, Mathf.Min(1f, 0.6f + many * 0.05f), 0.85f);
    }
}
