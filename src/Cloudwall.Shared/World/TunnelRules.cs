namespace Cloudwall.Shared.World;

/// <summary>How tunnels are dug, and what is found in their walls.</summary>
/// <param name="BlockHits">How many swings it takes to dig out a block.</param>
/// <param name="BlockStones">How many stones come out of it.</param>
/// <param name="MostBlocks">How many blocks can be dug from one cellar.</param>
/// <param name="VeinChance">How many of the blocks of rock hold a vein of stone, from 0 to 1. Those can't be dug out.</param>
/// <param name="VeinStones">How many stones a full vein holds.</param>
/// <param name="VeinHits">How many swings it takes to get one of them.</param>
/// <param name="VeinDays">How long an empty vein takes to fill up again.</param>
/// <param name="IdleDays">After how long a cellar is nobody's any more, if none of its people come near.</param>
public sealed record TunnelRules(int BlockHits, int BlockStones, int MostBlocks, float VeinChance, int VeinStones, int VeinHits, float VeinDays, float IdleDays)
{
    /// <summary>Whether a block of rock holds a vein. The same every time it is asked.</summary>
    public bool IsVein(in Cellar cellar, RockCell cell)
    {
        // Nobody should find their very first tunnel blocked.
        if (cell.IsStairs || cell.Stays || cell.InRoom || Enumerable.Range(0, 4).Any(side => cell.Next(side) is { IsStairs: true } stairs && stairs.Next(stairs.Down) == cell))
            return false;
        var at = Tunnels.CornerOf(cellar, cell);
        uint h = (uint)(int)at.X * 0x9E3779B1u ^ (uint)(int)at.Y * 0x85EBCA77u ^ 0x5bd1e995u;
        h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
        h = (h ^ (h >> 12)) * 0x297A2D39u;
        h ^= h >> 15;
        return h / 4294967296.0 < VeinChance;
    }

    /// <summary>How full a vein looks. One with any stone left never looks empty.</summary>
    public byte Fullness(double stones) => stones < 1.0 ? (byte)0 : (byte)Math.Clamp(Math.Ceiling(stones / VeinStones * RockState.Full), 1.0, RockState.Full);
}
