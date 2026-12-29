using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// Hostile people: what stands in their camps, their chests, and their arrows. How they live and fight is in <see cref="WorldCreatures"/>.
/// None of it is saved, so after a restart every camp is as if nobody had been there.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>What stands where a band is.</summary>
    private sealed class Camping
    {
        public readonly List<uint> Things = [];
        public uint Chest, Fire;
        /// <summary>What is in the chest while nobody is near.</summary>
        public ItemStack[] Loot = [];
    }

    private readonly Dictionary<WorldCreatures.Band, Camping> _campings = [];
    private const uint StokeEvery = 60 * SimConfig.TickRate;
    /// <summary>How fast their arrows fly, and how far off they are at most, in radians, up to this distance. Further away it is more.</summary>
    private const float BanditArrow = 32f, BanditMiss = 0.018f, SureShot = 20f;

    private BanditRules? Bandits => _options.Data.Bandits;
    /// <summary>Whether this land has roads, and so everything that is new since there are any.</summary>
    private bool _lively;

    private void StartBands()
    {
        if (Creatures == null || Bandits is not { } bandits)
            return;
        Creatures.Settled = (at, reach) => Builds?.PiecesNear(new Vector3(at.X, 0f, at.Y), reach, flat: true).Any() == true;
        Creatures.Shields = InTheWay;
        Creatures.Came += SetUp;
        Creatures.Went += TakeDown;
        Creatures.Beaten += band =>
        {
            if (Objects != null && _campings.TryGetValue(band, out var camping) && camping.Chest != 0)
                Rename(camping, camping.Chest, Objects.Unlock(camping.Chest));
        };
        if (_options.Roads is not { } roads || roads.Land != _terrain?.Map.Land.Id || _options.Tame)
            return;
        _lively = true;
        Creatures.SettleBands(roads, bandits);
    }

    /// <summary>How fast an arrow has to leave to fall onto something, and after how many seconds it does.</summary>
    private static (Vector3 Speed, float Seconds) Lob(Vector3 from, Vector3 to)
    {
        float seconds = MathF.Max(0.02f, Vector3.Distance(from, to) / BanditArrow);
        return ((to - from) / seconds + new Vector3(0f, ArrowFlight.Gravity / 2f * seconds, 0f), seconds);
    }

    /// <summary>Whether an arrow of theirs would hit something solid on its way. It flies in an arc, so it gets over the stakes around their camp.</summary>
    private bool InTheWay(Vector3 from, Vector3 to)
    {
        var (speed, seconds) = Lob(from, to);
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(from, to) / 8f));
        Vector3 At(int i) => i * seconds / steps is var t ? from + speed * t - new Vector3(0f, ArrowFlight.Gravity / 2f * t * t, 0f) : from;
        for (int i = 0; i < steps; i++)
            if (_collision.Ray(At(i), At(i + 1), out _))
                return true;
        return false;
    }

    private static void Rename(Camping camping, uint old, uint id)
    {
        camping.Things[camping.Things.IndexOf(old)] = id;
        camping.Chest = id;
    }

    /// <summary>Someone comes near, so everything has to be there.</summary>
    private void SetUp(WorldCreatures.Band band)
    {
        if (Objects == null || band.Things is not { Count: > 0 } things)
            return;
        if (!_campings.TryGetValue(band, out var camping))
            _campings[band] = camping = new Camping();
        if (band.Fresh)
            camping.Loot = Fill(band.Kind == WorldCreatures.BandKind.Robbers ? Bandits!.Events.Robbed : Bandits!.Camps.Loot[band.Size], band.At);
        band.Fresh = false;
        var looks = new Dice((uint)HashCode.Combine(band.At.X, band.At.Y));
        foreach (var (form, off, yaw) in things)
        {
            var at = band.At + off;
            var place = new Vector3(at.X, _terrain!.Map.StandingHeightAt(at.X, at.Y), at.Y);
            // Nobody who left the game in the middle of it wakes up inside a tent, and nobody who sleeps there is buried under one.
            if (!float.IsFinite(place.Y) || form.Kind != ObjectKind.Cache && People.Any(p => Vector3.Distance(p.World, place) < form.Reach + 0.8f))
                continue;
            uint id = Objects.AddProp(new ObjectPose(place, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)), form.Kind == ObjectKind.Cache ? ChestFor(ChestPlace.Camp, camping.Loot, ref looks) : form, form.Kind == ObjectKind.Cache ? camping.Loot : null, guarded: form.Kind == ObjectKind.Cache && !band.Beaten);
            camping.Things.Add(id);
            if (form.Kind == ObjectKind.Cache)
                camping.Chest = id;
            else if (form.Kind == ObjectKind.Campfire)
                camping.Fire = id;
        }
        Stoke(band, camping);
    }

    private void TakeDown(WorldCreatures.Band band)
    {
        if (Objects == null || !_campings.TryGetValue(band, out var camping))
            return;
        if (camping.Chest != 0)
            camping.Loot = [.. Objects.ContentsOf(camping.Chest) ?? []];
        foreach (uint id in camping.Things)
            Objects.Remove(id);
        camping.Things.Clear();
        (camping.Chest, camping.Fire) = (0, 0);
    }

    /// <summary>There is more to get where it is more dangerous.</summary>
    private ItemStack[] Fill(LootTable table, Vector2 at)
    {
        var dice = new Dice((uint)Random.Shared.Next());
        float more = 1f + (_options.Data.Animals?.Danger is { } danger ? danger.Stronger * danger.At(at.X, at.Y) : 0f);
        return [.. table.Fill(ref dice).Select(s => _options.Data.KindOf(s) is { Uses: 0, Stack: > 1 and var most } ? s with { Count = (ushort)Math.Clamp(MathF.Round(s.Count * more), 1f, most) } : s)];
    }

    private void Stoke(WorldCreatures.Band band, Camping camping)
    {
        if (camping.Fire != 0 && !band.Beaten && _options.Data.Fires is { } fires)
            Objects!.SetBurning(camping.Fire, fires.MostSeconds);
    }

    private void UpdateBands()
    {
        if (CurrentTick % StokeEvery == 0)
            foreach (var (band, camping) in _campings)
                Stoke(band, camping);
        UpdateHappenings();
    }

    /// <summary>Someone took something out of a chest, which has a new number since.</summary>
    private void Took(ServerPlayer p, uint id, uint now)
    {
        foreach (var camping in _campings.Values)
            if (camping.Chest == id)
                Rename(camping, id, now);
        Opened(p, id, now);
    }

    /// <summary>One of them lets an arrow fly at whoever it is after.</summary>
    private void LooseAt(WorldCreatures.Creature c, FierceRules attack)
    {
        if (!_players.TryGetValue(c.Prey, out var target) || _options.Data.Items.FirstOrDefault(i => i.Arrow != null) is not { } arrow)
            return;
        Vector3 at = PlaceOf(c, CurrentTick, CurrentTick), chest = target.World + new Vector3(0f, ArrowFlight.SizeOf(target.State).Height * 0.6f, 0f), from = at + new Vector3(0f, WorldCreatures.ShootsFrom(c), 0f);
        var (speed, seconds) = Lob(from, chest);
        // They guess where someone who runs will be, some better than others.
        chest += Under(_ships.GetValueOrDefault(target.State.Frame)).Out(target.State.Velocity with { Y = 0f }) * seconds * Random.Shared.NextSingle();
        // How fast a ship is that someone stands on they know.
        if (FrameTable.IsShip(target.State.Frame))
            (speed, _) = Lob(from, chest + Under(_ships.GetValueOrDefault(target.State.Frame)).VelocityAt(target.World) * seconds);
        // From one ship to another most of them miss. The cannons are what to be afraid of there.
        float far = BanditMiss * MathF.Max(1f, Vector3.Distance(from, chest) / SureShot);
        float miss = (Random.Shared.NextSingle() * 2f - 1f) * far, high = (Random.Shared.NextSingle() * 2f - 1f) * far / 2f;
        speed = Vector3.Transform(speed, Quaternion.CreateFromAxisAngle(Vector3.UnitY, miss)) + new Vector3(0f, high * BanditArrow, 0f);
        Launch(null, 0, ArrowFlight.Launch(CurrentTick - 1, from, speed), new Shot(arrow, attack.Damage * c.Strength, ShotLook.Arrow));
    }

    /// <summary>For testing: hostile people in front of someone.</summary>
    private void SummonBandits(ServerPlayer p, CreatureKind kind)
    {
        if (Creatures == null || Bandits is not { } bandits || p.State.Frame != 0)
            return;
        (float sin, float cos) = MathF.SinCos(FacingOf(p));
        Vector2 here = new(p.World.X, p.World.Z), ahead = new(-sin, -cos);
        if (kind == CreatureKind.Bandit)
            Creatures.Gather(WorldCreatures.BandKind.Ambush, here + ahead * 20f, FacingOf(p), bandits.Of(bandits.Ambushes.Crews[2 % bandits.Ambushes.Crews.Count]), CurrentTick, now: true);
        else if (kind == CreatureKind.Archer)
            Creatures.Gather(WorldCreatures.BandKind.Camp, here + ahead * 32f, MathF.Atan2(-ahead.X, -ahead.Y), bandits.Of(bandits.Camps.Sizes[0]), CurrentTick, now: true);
        else
            Begin((HappeningKind)(_summoned++ % 3), here + ahead * 60f);
    }

    private int _summoned;
}
