using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Things that go on somewhere and that everyone near hears of. Only the first to get there has something from it.</summary>
public sealed partial class GameServer
{
    private sealed class Going(Happening what)
    {
        public readonly Happening What = what;
        public WorldCreatures.Band? Band;
        /// <summary>The chest that fell from the sky, once it has landed.</summary>
        public uint Chest;
        /// <summary>What is left of it stays until nobody is near.</summary>
        public bool Over;
    }

    private readonly List<Going> _goings = [];
    private uint _nextHappening = 1;
    private const float FromStarts = 220f, FromHouses = 60f, FromOthers = 300f, OutOfSight = 130f, StillThere = 40f;
    /// <summary>For how long it goes on while someone is busy with it.</summary>
    private const uint GraceTicks = 5 * 60 * SimConfig.TickRate;

    /// <summary>What goes on right now.</summary>
    internal IEnumerable<Happening> Happenings => _goings.Where(g => !g.Over).Select(g => g.What);

    private static Vector2 FlatOf(ServerPlayer p) => new(p.World.X, p.World.Z);

    private bool AnyoneNear(Vector2 at, float distance) => _players.Values.Any(p => Vector2.DistanceSquared(FlatOf(p), at) < distance * distance);

    private void UpdateHappenings()
    {
        if (CurrentTick % SimConfig.TickRate != 0 || Creatures == null || Bandits?.Events is not { } rules)
            return;
        if (_lively)
            foreach (var p in _players.Values)
                Await(p, rules);
        for (int i = _goings.Count - 1; i >= 0; i--)
        {
            var going = _goings[i];
            var what = going.What;
            if (going.Over)
            {
                if (AnyoneNear(what.At, OutOfSight) || going.Band is { Appeared: true })
                    continue;
                if (going.Chest != 0)
                    Objects?.Remove(going.Chest);
                if (going.Band != null)
                {
                    Creatures.Dismiss(going.Band, CurrentTick);
                    _campings.Remove(going.Band);
                }
                _goings.RemoveAt(i);
                continue;
            }
            if (what.Kind == HappeningKind.Star && going.Chest == 0 && CurrentTick >= what.Lands && Objects != null)
            {
                var (found, looks) = (Fill(rules.Star, what.At), new Dice(what.Id * 7919u + 1u));
                going.Chest = Objects.AddProp(new ObjectPose(new Vector3(what.At.X, _terrain!.Map.StandingHeightAt(what.At.X, what.At.Y), what.At.Y), Quaternion.CreateFromAxisAngle(Vector3.UnitY, what.Id)), ChestFor(ChestPlace.Strange, found, ref looks), found);
            }
            bool busy = going.Band is { Appeared: true } band ? band.Members.Any(c => c.Mood != WorldCreatures.Mood.Calm) || band.Beaten && AnyoneNear(what.At, StillThere)
                : what.Kind == HappeningKind.Star && AnyoneNear(what.At, StillThere);
            if (CurrentTick >= what.Ends && (!busy || CurrentTick - what.Ends > GraceTicks))
                End(going, null);
        }
        foreach (var p in _players.Values)
            Tell(p, rules);
    }

    /// <summary>Now and then something begins near someone, unless something else goes on there already.</summary>
    private void Await(ServerPlayer p, HappeningRules rules)
    {
        uint Later() => CurrentTick + Math.Max(1, (uint)(rules.EveryMinutes * (0.5f + Random.Shared.NextSingle()) * 60f * SimConfig.TickRate));
        if (p.QuietUntil == 0)
            p.QuietUntil = Later();
        if (CurrentTick < p.QuietUntil || p.State.Frame != 0)
            return;
        p.QuietUntil = Later();
        if (_goings.Count >= Happening.Most || _goings.Exists(g => !g.Over && Vector2.Distance(g.What.At, FlatOf(p)) < rules.Heard))
            return;
        for (int tries = 0; tries < 30; tries++)
        {
            (float sin, float cos) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
            var at = FlatOf(p) + new Vector2(sin, cos) * (rules.From + (rules.To - rules.From) * Random.Shared.NextSingle());
            if (!Suits(at, rules))
                continue;
            Begin((HappeningKind)Random.Shared.Next(3), at);
            return;
        }
    }

    /// <summary>Whether something could go on at a place: open, level ground, away from houses, camps and where new players arrive.</summary>
    private bool Suits(Vector2 at, HappeningRules rules)
    {
        var map = _terrain!.Map;
        int x = (int)MathF.Floor(at.X), z = (int)MathF.Floor(at.Y);
        float height = map.StandingHeightAt(at.X, at.Y);
        if (!float.IsFinite(height) || map.Land.IsBedrock(x, z) || map.Flora.Covers(x, z) || map.Land.Starts.Any(s => Vector2.Distance(new Vector2(s.X, s.Z), at) < FromStarts))
            return false;
        for (int i = 0; i < 16; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 8f);
            float far = i < 8 ? 2.5f : 5f, px = at.X + sin * far, pz = at.Y + cos * far, there = map.StandingHeightAt(px, pz);
            if (!(MathF.Abs(there - height) < far * 0.4f) || map.Land.WaterAt(px, pz, out _) > there - 0.2f)
                return false;
        }
        return !map.Cellars.Any(c => c.DistanceTo(at.X, at.Y) < 20f) && Builds?.PiecesNear(new Vector3(at.X, height, at.Y), FromHouses, flat: true).Any() != true
            && !Creatures!.Bands.Any(b => !b.IsLost && Vector2.Distance(b.At, at) < 100f) && !_goings.Exists(g => Vector2.Distance(g.What.At, at) < FromOthers)
            && !AnyoneNear(at, MathF.Min(rules.From, 150f)) && Objects?.IsClear(new Vector3(at.X, height, at.Y), 3f) != false;
    }

    internal void Begin(HappeningKind kind, Vector2 at)
    {
        var rules = Bandits!.Events;
        CreatureRules? beast = null;
        if (kind == HappeningKind.Beast)
        {
            var biome = _terrain!.Map.Land.BiomeAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y));
            var beasts = _options.Data.Animals!.Kinds.Where(k => k.Attack is { PackLeast: 1, InCaves: 0 } && k.Lives.GetValueOrDefault(biome) > 0f).ToList();
            if (beasts.Count > 0)
                beast = beasts[Random.Shared.Next(beasts.Count)];
            else
                kind = HappeningKind.Star;
        }
        uint lands = CurrentTick + (kind == HappeningKind.Star ? (uint)(rules.FallSeconds * SimConfig.TickRate) : 0);
        var going = new Going(new Happening(_nextHappening++, kind, at, lands, lands + (uint)(rules.LastsMinutes * 60f * SimConfig.TickRate), beast?.Kind ?? default));
        if (kind == HappeningKind.Beast)
            going.Band = Creatures!.Gather(WorldCreatures.BandKind.Beast, at, 0f, [beast!], CurrentTick, rules.BeastStrength);
        else if (kind == HappeningKind.Robbers)
            going.Band = Creatures!.Gather(WorldCreatures.BandKind.Robbers, at, Random.Shared.NextSingle() * MathF.Tau, Bandits.Of(rules.Robbers), CurrentTick);
        _goings.Add(going);
    }

    /// <summary>Tells someone what goes on near them, if that has changed. Whoever has heard of something still knows of it further away.</summary>
    private void Tell(ServerPlayer p, HappeningRules rules)
    {
        bool news = false;
        foreach (var going in _goings)
            if (!going.Over && Vector2.Distance(going.What.At, FlatOf(p)) < rules.Heard && !p.Heard.Contains(going.What.Id))
            {
                p.Heard.Add(going.What.Id);
                news = true;
                // Not another one right after this.
                p.QuietUntil = Math.Max(p.QuietUntil, CurrentTick + (uint)(rules.EveryMinutes * 30f * SimConfig.TickRate));
            }
        if (!news)
            return;
        var all = _goings.Where(g => !g.Over && p.Heard.Contains(g.What.Id)).Take(Happening.Most).ToList();
        _writer.Begin(MessageType.Happenings).VarUInt((uint)all.Count);
        foreach (var going in all)
            going.What.Write(_writer);
        Send(p.Peer, Delivery.Reliable);
    }

    private void End(Going going, ServerPlayer? winner)
    {
        going.Over = true;
        foreach (var p in _byPeer.Values)
        {
            if (!p.Heard.Remove(going.What.Id))
                continue;
            _writer.Begin(MessageType.HappeningOver).VarUInt(going.What.Id);
            _writer.Byte((byte)(winner == null ? HappeningEnd.TooLate : winner.Key == p.Key || _book.SameClan(winner.Key, p.Key) ? HappeningEnd.Won : HappeningEnd.TakenByOthers));
            Send(p.Peer, Delivery.Reliable);
        }
    }

    /// <summary>Someone took something out of a chest.</summary>
    private void Opened(ServerPlayer p, uint id, uint now)
    {
        foreach (var going in _goings)
            if (going.Chest == id)
            {
                going.Chest = now;
                if (!going.Over)
                    End(going, p);
            }
            else if (!going.Over && going.Band != null && _campings.GetValueOrDefault(going.Band)?.Chest == now && now != 0)
                End(going, p);
    }

    /// <summary>Someone killed one that belongs to a band.</summary>
    private void Slew(ServerPlayer p, WorldCreatures.Creature c, Vector3 where)
    {
        if (_goings.Find(g => g.Band == c.Band) is not { What.Kind: HappeningKind.Beast } going)
            return;
        Leave(0, where + new Vector3(0f, 0.6f, 0f), Fill(Bandits!.Events.Beast, going.What.At), new Vector3(0f, 1.5f, 0f));
        if (!going.Over)
            End(going, p);
    }
}
