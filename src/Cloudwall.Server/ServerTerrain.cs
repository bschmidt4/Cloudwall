using System.Numerics;
using Cloudwall.Shared.Net;
using Cloudwall.Shared.World;

namespace Cloudwall.Server;

/// <summary>Owns the ground: loads it, checks what players may change, and remembers what needs saving.</summary>
internal sealed partial class ServerTerrain
{
    public const uint DigCooldownTicks = 6;

    private readonly HashSet<(int, int)> _dirty = [];
    private readonly HashSet<(int X, int Z)> _taken = [];
    private readonly List<Cellar> _newCellars = [];
    private readonly Dictionary<uint, string> _cellarOwners = [];
    private readonly List<(uint, string)> _newOwners = [];
    private readonly HashSet<uint> _lifted = [];
    /// <summary>When each picked plant and find is back, in seconds since 1970.</summary>
    private readonly Dictionary<PropId, long> _picked = [];
    private readonly HashSet<PropId> _plantsToSave = [];
    private uint _nextCellar = 1;

    public TerrainMap Map { get; }
    /// <summary>The number that the next cellar gets.</summary>
    public uint NextCellar => _nextCellar;
    public bool CavesPlaced { get; private set; }
    private bool _cavesToSave;

    /// <summary>Remembers that the caves of this world have their places.</summary>
    public void CavesArePlaced() => CavesPlaced = _cavesToSave = true;

    public ServerTerrain(TerrainMap map, WorldChanges? saved)
    {
        Map = map;
        if (saved != null)
        {
            bool sameLand = saved.LandId == map.Land.Id || (saved.LandId == 0 && saved.Empty);
            if (!sameLand)
                throw new InvalidDataException("This saved world was built on a different map. Use a new save file, or the map it was made with.");
            foreach (var (x, z, data) in saved.Tiles)
            {
                var r = new PacketReader(data);
                if (!map.ReadPatch(ref r))
                    throw new InvalidDataException($"Saved ground tile {x},{z} is damaged.");
            }
            foreach (var cellar in saved.Cellars)
            {
                map.AddCellar(cellar);
                _nextCellar = Math.Max(_nextCellar, cellar.Id + 1);
            }
            foreach (var (cellar, owner) in saved.CellarOwners)
                _cellarOwners[cellar] = owner;
            LoadRock(saved);
            CavesPlaced = saved.CavesPlaced;
            foreach (var (x, z, gone) in saved.GoneProps)
                map.Flora.SetGone((x, z), gone);
            foreach (var (id, ready) in saved.Plants)
            {
                map.Flora.Remove(id);
                _picked[id] = ready;
            }
        }
        map.Changed += MarkDirty;
        map.Flora.Changed += tile => _taken.Add(tile);
    }

    /// <summary>The ground rose with a cellar in it.</summary>
    public void Lifted(uint cellar) => _lifted.Add(cellar);

    /// <summary>The key of whoever dug a cellar, or null if it is nobody's.</summary>
    public string? OwnerOf(uint cellar) => _cellarOwners.GetValueOrDefault(cellar);

    public bool TryPlaceCellar(Vector3 at, string? owner, out Cellar cellar, out GroundRect rect, uint cave = 0)
    {
        if (!Map.TryPlaceCellar(_nextCellar, at, out cellar, out rect, cave))
            return false;
        _nextCellar++;
        _newCellars.Add(cellar);
        if (owner != null)
        {
            SetOwner(cellar.Id, owner);
        }
        return true;
    }

    /// <summary>Takes away a plant, or puts off its return.</summary>
    public void Pick(PropId id, long ready)
    {
        Map.Flora.Remove(id);
        _picked[id] = ready;
        _plantsToSave.Add(id);
    }

    public void Regrow(PropId id)
    {
        Map.Flora.SetGone(id.Tile, Map.Flora.GoneIn(id.Tile).Without(id.Index));
        _picked.Remove(id);
        _plantsToSave.Add(id);
    }

    /// <summary>Picked plants and finds whose time has come. So has that of any that would take longer than usual, because the clock or the rules changed. A clock is often set back by a moment, which doesn't count.</summary>
    public List<PropId> Ripe(long now, Func<PropId, long> usual) => [.. _picked.Where(p => now >= p.Value || p.Value > now + usual(p.Key) + 60).Select(p => p.Key)];

    /// <summary>Lets finds come back that were picked up before any did.</summary>
    public void FindsReturn(Func<PropId, long> ready)
    {
        foreach (var (tile, gone) in Map.Flora.Gone.ToList())
            foreach (var find in Map.Flora.FindsIn(tile))
                if (gone.Has(find.Index) && new PropId((short)tile.X, (short)tile.Z, find.Index) is var id && _picked.TryAdd(id, ready(id)))
                    _plantsToSave.Add(id);
    }

    private void MarkDirty(GroundRect r)
    {
        var (x0, z0) = TerrainMap.TileOf(r.MinX, r.MinZ);
        var (x1, z1) = TerrainMap.TileOf(r.MaxX, r.MaxZ);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                _dirty.Add((x, z));
    }

    /// <summary>Adds everything unsaved to the next save.</summary>
    public void Collect(WorldChanges changes)
    {
        changes.LandId = Map.Land.Id;
        // Only once, or there would always be something to save.
        changes.CavesPlaced = _cavesToSave;
        _cavesToSave = false;
        var w = new PacketWriter(8192);
        foreach (var (x, z) in _dirty)
        {
            w.Clear();
            Map.WritePatch(w, TerrainMap.RectOf((x, z)));
            changes.Tiles.Add((x, z, w.Span.ToArray()));
        }
        changes.Cellars.AddRange(_newCellars);
        changes.CellarOwners.AddRange(_newOwners);
        _newOwners.Clear();
        CollectRock(changes);
        foreach (uint id in _lifted)
            if (Map.CellarOf(id) is { } lifted)
                changes.LiftedCellars.Add((id, lifted.Height));
        _lifted.Clear();
        foreach (var (x, z) in _taken)
            changes.GoneProps.Add((x, z, Map.Flora.GoneIn((x, z))));
        _taken.Clear();
        foreach (var id in _plantsToSave)
            changes.Plants.Add((id, _picked.GetValueOrDefault(id)));
        _plantsToSave.Clear();
        _dirty.Clear();
        _newCellars.Clear();
    }
}
