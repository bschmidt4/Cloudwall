using System.Numerics;
using Cloudwall.Shared;
using Cloudwall.Shared.Building;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.Sim;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Gardens. Crops go by the real clock, so they grow while everyone is away.</summary>
public sealed partial class GameServer
{
    private const uint PlantEveryTicks = 5;
    /// <summary>A little more than the client offers, because the player may have moved since.</summary>
    private const float GardenReach = TerrainMap.DigReach + 1f;

    /// <summary>Null on worlds without land.</summary>
    public CropMap? Crops { get; private set; }
    private readonly HashSet<(int X, int Z)> _unsavedCrops = [];
    private readonly Dictionary<string, int> _cropsOf = [];

    private void LoadCrops(WorldChanges? saved)
    {
        if (_terrain == null)
            return;
        Crops = new CropMap();
        foreach (var c in saved?.Crops ?? [])
            // One that can no longer be planted is gone.
            if (_options.Data.Farming?.Of(_options.Data.Find(c.Item)) is { } kind)
                SetCrop((c.X, c.Z), new Crop(kind, c.Planted, c.Owner));
            else
                _unsavedCrops.Add((c.X, c.Z));
    }

    private void SetCrop((int X, int Z) at, in Crop crop)
    {
        Crops!.Set(at, crop);
        _cropsOf[crop.Owner] = _cropsOf.GetValueOrDefault(crop.Owner) + 1;
    }

    private void SaveCrops(WorldChanges changes)
    {
        foreach (var at in _unsavedCrops)
            if (Crops!.At(at.X, at.Z) is { } crop)
                changes.Crops.Add(new SavedCrop(at.X, at.Z, crop.Kind.Item.Id, (long)crop.Planted, crop.Owner));
            else
                changes.GoneCrops.Add(at);
        _unsavedCrops.Clear();
    }

    private Vector3 MiddleOf((int X, int Z) at) => OnGround(new Vector3(at.X + 0.5f, 0f, at.Z + 0.5f));

    private bool MayGarden(ServerPlayer p, Vector3 at) => Fishing.CanFish(p.State) && Vector3.Distance(at, p.World) <= GardenReach && Sees(p, at + new Vector3(0f, 0.3f, 0f));

    private bool OnPlant(ServerPlayer p, ref PacketReader r)
    {
        int slot = r.Byte();
        ushort item = r.UInt16();
        (int X, int Z) at = (r.Int16(), r.Int16());
        if (!r.Complete)
            return false;
        if (_options.Data.Farming is not { } rules || Crops == null || CurrentTick < p.NextPlantTick || !Holds(p, slot, item)
            || MiddleOf(at) is var middle && !MayGarden(p, middle))
            return true;
        var seed = _options.Data.Forest?.Of(_options.Data.Items[item]);
        if (rules.Of(_options.Data.Items[item]) is not { } kind)
        {
            if (seed != null)
            {
                p.NextPlantTick = CurrentTick + PlantEveryTicks;
                PlantTree(p, slot, seed, at, middle);
            }
            return true;
        }
        p.NextPlantTick = CurrentTick + PlantEveryTicks;
        var problem = MayChange(p, middle, out _, ground: true);
        if (problem == BuildProblem.None)
            problem = Crops.Check(_terrain!.Map, kind, at.X, at.Z);
        if (problem == BuildProblem.None && _cropsOf.GetValueOrDefault(p.Key) >= rules.MostEach)
            problem = BuildProblem.TooManyCrops;
        if (problem != BuildProblem.None)
        {
            RefuseToPlant(p, problem);
            return true;
        }
        p.Pack.Take(slot, 1);
        PackChanged(p);
        SetCrop(at, new Crop(kind, Clock(), p.Key));
        CropChanged(at);
        return true;
    }

    private void RefuseToPlant(ServerPlayer p, BuildProblem problem)
    {
        if (CurrentTick >= p.NextRefusal)
            Refuse(p, problem);
        // Holding the button must not repeat this many times a second.
        p.NextRefusal = CurrentTick + 2 * SimConfig.TickRate;
    }

    private bool OnHarvest(ServerPlayer p, ref PacketReader r)
    {
        (int X, int Z) at = (r.Int16(), r.Int16());
        bool early = r.Bool();
        if (!r.Complete)
            return false;
        var spot = NewTree.SpotOf(at.X, at.Z);
        if (early && _terrain?.Map.Flora.NewAt(spot.Id) is { Grown: false } seedling && seedling.At(spot.Id.Tile) == at)
        {
            if (MiddleOf(at) is var stem && MayGarden(p, stem))
                PullUp(p, spot.Id, seedling.Kind, stem);
            return true;
        }
        // Someone else may have been quicker.
        if (_options.Data.Farming is not { } rules || Crops?.At(at.X, at.Z) is not { } crop || MiddleOf(at) is var middle && !MayGarden(p, middle))
            return true;
        bool ripe = crop.Growth(Clock(), rules) >= 1f;
        if (!ripe && !early)
            return true;
        // Near a base, only its people may. Anywhere else, anyone who comes by.
        if (MayChange(p, middle, out _, ground: true) == BuildProblem.Claimed)
        {
            Refuse(p, BuildProblem.Private);
            return true;
        }
        // All or nothing, or what doesn't fit would be lost.
        var gives = new Shared.Items.ItemStack(crop.Kind.Item.Index, (ushort)(ripe ? crop.Kind.Gives : 1));
        if (p.Pack.RoomFor(gives) < gives.Count)
            return true;
        p.Pack.Add(gives);
        PackChanged(p);
        RemoveCrop(at);
        return true;
    }

    private void RemoveCrop((int X, int Z) at)
    {
        if (Crops!.At(at.X, at.Z) is not { } crop)
            return;
        Crops.Remove(at);
        if (--_cropsOf[crop.Owner] == 0)
            _cropsOf.Remove(crop.Owner);
        CropChanged(at);
    }

    /// <summary>Saves and shows what is there now.</summary>
    private void CropChanged((int X, int Z) at)
    {
        _unsavedCrops.Add(at);
        WriteCrops([at]);
        SendToNear(new GroundRect(at.X, at.Z, at.X, at.Z));
    }

    private void WriteCrops(IReadOnlyCollection<(int X, int Z)> places)
    {
        _writer.Begin(MessageType.Crops).VarUInt((uint)places.Count);
        foreach (var at in places)
        {
            var crop = Crops!.At(at.X, at.Z);
            _writer.Int16((short)at.X);
            _writer.Int16((short)at.Z);
            _writer.VarUInt(crop is { } there ? there.Kind.Item.Index + 1u : 0u);
            if (crop is { } growing)
                _writer.VarUInt((uint)Math.Clamp(Clock() - growing.Planted, 0, uint.MaxValue));
        }
    }

    /// <summary>Tells a player what grows in a tile that just came into range.</summary>
    private void SendCropsIn(ServerPlayer p, (int X, int Z) tile)
    {
        if (Crops?.In(tile) is not { Count: > 0 } there)
            return;
        WriteCrops(there);
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>A player hears nothing more about these tiles, so they must not go on showing what grew there.</summary>
    private void ForgetCropsIn(ServerPlayer p, IEnumerable<(int X, int Z)> tiles)
    {
        if (Crops == null || tiles.Where(t => Crops.In(t).Count > 0).ToList() is not { Count: > 0 } gone)
            return;
        _writer.Begin(MessageType.CropsLeave).VarUInt((uint)gone.Count);
        foreach (var (x, z) in gone)
        {
            _writer.Int16((short)x);
            _writer.Int16((short)z);
        }
        Send(p.Peer, Delivery.Reliable);
    }

    /// <summary>Takes away what nobody came for in time.</summary>
    private void Wither()
    {
        if (Crops == null || _options.Data.Farming is not { } rules)
            return;
        long now = Clock();
        foreach (var (at, crop) in Crops.All.ToList())
            if (now - crop.Planted > rules.GrowSeconds + rules.KeepSeconds)
                RemoveCrop(at);
        // Crops from the future are left alone. If the clock is only wrong for now, their time is right again later.
    }

    /// <summary>Takes away crops under something that was just built or dug.</summary>
    private void ClearCrops(in GroundRect r)
    {
        if (Crops is not { All.Count: > 0 })
            return;
        for (int x = r.MinX - 1; x <= r.MaxX; x++)
            for (int z = r.MinZ - 1; z <= r.MaxZ; z++)
                if (Crops.At(x, z) != null && CropMap.Covered(_terrain!.Map, x, z))
                    RemoveCrop((x, z));
    }
}
