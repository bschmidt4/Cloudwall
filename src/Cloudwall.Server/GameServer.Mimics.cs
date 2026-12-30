using System.Globalization;
using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Items;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>
/// What chests on islands look like, and the few that aren't chests. Nothing tells those apart until someone opens or hits one. While it is awake, what is
/// left where it sat is a heap of bones that holds everything it guards, so nothing is lost if the server stops. See <see cref="WorldCreatures.Wake"/>.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>One in this many chests bites. None do on small islands, which are the first that anyone gets to.</summary>
    private const int OneIn = 25;
    private const float SmallIsland = 55f;
    /// <summary>With nobody this close to it, it is a chest again.</summary>
    private const float ForgetsWithin = 45f;
    /// <summary>What an owner is called that isn't one: of a chest that bites, and of the bones where one sat, with its look after that.</summary>
    internal const string Biter = "mimic", Awake = Biter + ":";

    /// <summary>Which are awake, their islands, and what is left where they sat.</summary>
    private readonly Dictionary<uint, (ushort Island, uint Bones)> _mimics = [];
    private bool _slept;

    private ChestLight GradeOf(IReadOnlyList<ItemStack> contents) => contents.Count == 0 ? ChestLight.Plain : contents.Max(s => ChestShow.LightOf(s, _options.Data));

    /// <summary>A chest that fits a place and what is in it.</summary>
    private ObjectForm ChestFor(ChestPlace place, IReadOnlyList<ItemStack> contents, ref Dice dice) => ObjectForm.CacheOf(ChestLook.Any(place, GradeOf(contents), ref dice));

    /// <summary>Gives a look to the chests of an island that have none, as they are from before there were any.</summary>
    private void DressChests(WorldIslands.Island island)
    {
        var dice = Dice.Secret(island.Secret, 22);
        foreach (uint id in Objects!.Aboard(island.Id))
            if (Objects.FormOf(id) is { Kind: ObjectKind.Cache, Look.Shape: ChestShape.Old })
                Objects.Dress(id, ChestFor(ChestLook.PlaceOf(island.Shape), Objects.ContentsOf(id)!, ref dice).Look);
    }

    /// <summary>Some of the chests on a new island bite. They hold more than others, and look like it.</summary>
    private void HideMimics(WorldIslands.Island island)
    {
        if (_options.Tame && _options.Mimics == null || island.Shape.Radius < SmallIsland || !_herds.TryGetValue(island.Id, out var herd) || !_options.Data.Animals!.Kinds.Any(k => k.Kind == CreatureKind.Mimic))
            return;
        var dice = Dice.Secret(island.Secret, 23);
        foreach (uint id in ChestsOn(island.Id).Order())
            if (dice.Next(_options.Mimics ?? OneIn) == 0 && !Objects!.IsGuarded(id) && !Objects.IsProp(id) && Room(herd, id))
                MakeMimic(island, id, ref dice);
    }

    private bool Room(WorldCreatures herd, uint chest) => SitsAt(chest) is var (at, facing) && herd.RoomBefore(new Vector2(at.X, at.Z), facing, at.Y) != null;

    /// <summary>Where a chest is on its island, and which way it would look if it could.</summary>
    private (Vector3 At, float Facing) SitsAt(uint chest)
    {
        var pose = Objects!.LocalOf(chest);
        var front = Vector3.Transform(Vector3.UnitZ, pose.Rotation);
        return (pose.Position, MathF.Atan2(-front.X, -front.Z));
    }

    /// <summary>Returns the new number of the chest.</summary>
    internal uint MakeMimic(WorldIslands.Island island, uint chest, ref Dice dice)
    {
        List<ItemStack> all = [.. Objects!.ContentsOf(chest)!];
        if (_options.Data.Treasure?.ForVault(island.Shape.Far, false, ref dice, Craftwork.Of(island.Frame.ShapeSeed, island.Shape.Far)) is { Length: > 0 } better)
            all.Add(better.MaxBy(s => ChestShow.WorthOf(s, _options.Data)));
        return Objects.Dress(chest, ChestLook.Any(ChestLook.PlaceOf(island.Shape), GradeOf(all), ref dice, bites: true), Biter, [.. all]);
    }

    /// <summary>Someone touched one. Returns whether it was one.</summary>
    /// <param name="struck">With a weapon, so that it has no time to bite.</param>
    private bool WakeMimic(ServerPlayer p, uint chest, bool struck)
    {
        if (Objects?.OwnerOf(chest) != Biter || !_herds.TryGetValue(Objects.FrameOf(chest), out var herd))
            return false;
        var look = Objects.FormOf(chest)!.Value.Look;
        var kind = look.Small ? CreatureKind.Snapper : CreatureKind.Mimic;
        if (_options.Data.Animals!.Kinds.FirstOrDefault(k => k.Kind == kind) is not { } rules)
            return false;
        ushort island = Objects.FrameOf(chest);
        var (at, facing) = SitsAt(chest);
        uint bones = Objects.Dress(chest, look with { Shape = ChestShape.Remains }, Awake + look.Details.ToString(CultureInfo.InvariantCulture));
        var c = herd.Wake(rules, new Vector2(at.X, at.Z), at.Y, facing, look.Details, PreyOf(p, below: false), struck, CurrentTick);
        _mimics[c.Id] = (island, bones);
        // It has to be there in the very moment in which the chest is gone.
        _where.Add((c, island, c.Trail.At(CurrentTick)));
        foreach (var other in _byPeer.Values)
            ShowCreatures(other);
        return true;
    }

    /// <summary>One that someone could hit from where they are, or 0.</summary>
    private uint MimicInFront(ServerPlayer p, Vector3 forward, float reach)
    {
        if (Objects == null || p.State.Frame == 0)
            return 0;
        foreach (uint id in Objects.Biters)
        {
            if (Objects.FrameOf(id) != p.State.Frame)
                continue;
            Vector3 to = Objects.PoseOf(id)!.Value.Position - p.World;
            if (MathF.Abs(to.Y) > 1.2f)
                continue;
            to.Y = 0f;
            float away = to.Length();
            if (away < reach + 0.4f && (away < 0.5f || Vector3.Dot(to / away, forward) > 0.75f))
                return id;
        }
        return 0;
    }

    /// <summary>An arrow or a ball came down somewhere.</summary>
    private void WakeAt(ServerPlayer? by, Vector3 place)
    {
        if (Objects == null || by == null || Objects.Biters.Count == 0)
            return;
        foreach (uint id in Objects.Biters)
            if (Objects.FormOf(id)!.Value.DistanceOutside(Objects.PoseOf(id)!.Value, place) < 0.35f)
            {
                WakeMimic(by, id, struck: true);
                return;
            }
    }

    /// <summary>What one kept for itself, once it is dead.</summary>
    private IEnumerable<ItemStack> KeptBy(WorldCreatures.Creature c)
    {
        if (!_mimics.Remove(c.Id, out var its) || Objects?.FormOf(its.Bones) is not { } form)
            return [];
        var all = Objects.ContentsOf(its.Bones)!;
        Objects.Dress(its.Bones, form.Look, "", []);
        return all;
    }

    /// <summary>Those that nobody is near any more become chests again. Call once per tick.</summary>
    private void UpdateMimics()
    {
        if (Objects == null || !_slept)
        {
            // The server stopped while they were awake.
            _slept = Objects != null;
            foreach (uint id in Objects?.Biters.ToList() ?? [])
                Sleep(id);
            return;
        }
        if (_mimics.Count == 0 || CurrentTick % SimConfig.TickRate != 0)
            return;
        foreach (var (id, (island, bones)) in _mimics.ToList())
        {
            if (!_herds.TryGetValue(island, out var herd) || !herd.All.TryGetValue(id, out var c) || Objects.FormOf(bones) == null)
            {
                _mimics.Remove(id);
                continue;
            }
            var at = PlaceOf(c, CurrentTick, CurrentTick);
            if (_players.Values.Any(p => Vector3.Distance(p.World, at) < ForgetsWithin))
                continue;
            _mimics.Remove(id);
            herd.TakeAway(c, CurrentTick);
            Sleep(bones);
        }
    }

    private void Sleep(uint bones)
    {
        if (Objects!.OwnerOf(bones) is { } owner && owner.StartsWith(Awake, StringComparison.Ordinal) && uint.TryParse(owner.AsSpan(Awake.Length), CultureInfo.InvariantCulture, out uint details) && ChestLook.From(details) is { } look)
            Objects.Dress(bones, look, Biter);
    }
}
